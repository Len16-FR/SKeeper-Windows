using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace SKeeper
{
    // Galerie des captures récentes.
    //
    // Conçue pour des milliers de captures sans ralentir ni gonfler en mémoire :
    //  - la liste est "virtuelle" : seules les cellules visibles sont dessinées ;
    //  - les miniatures viennent du cache disque (.thumbs) et sont chargées par un thread de fond ;
    //  - seules ~300 miniatures restent en mémoire (cache LRU) ;
    //  - la liste des fichiers est lue hors du thread d'interface.
    internal sealed class GalleryForm : Form
    {
        // Cellule : 196 x 150 px. L'image de l'ImageList (188 x 142) est la zone que la liste réserve
        // à chaque capture : on y dessine tout (fond, miniature, date), donc rien ne dépend de la
        // hauteur du libellé natif, que Windows calcule à sa façon.
        private const int CellWidth = 196;
        private const int CellHeight = 150;
        private const int IconWidth = 188;
        private const int IconHeight = 142;
        private const int LruCapacity = 300;
        private const int MaxQueuedRequests = 64;

        private static readonly Color PanelBack = Color.FromArgb(28, 30, 36);
        private static readonly Color SelectedFocusedBack = Color.FromArgb(0, 96, 170);
        private static readonly Color SelectedBack = Color.FromArgb(62, 66, 78);
        private static readonly Color ThumbBack = Color.FromArgb(40, 43, 50);
        private static readonly Color ThumbBorder = Color.FromArgb(75, 80, 92);

        private sealed class Row
        {
            public CaptureEntry Entry;
            public string Key;      // nom de la miniature : change si la capture change
            public string Label;    // date et heure affichées sous la miniature (calculées à la demande)
            public int Index;
            public ListViewItem Item;
        }

        private sealed class ThumbRequest
        {
            public string Folder;
            public Row Row;
        }

        // ListView en double tampon, avec une taille de cellule imposée.
        private sealed class ThumbListView : ListView
        {
            public ThumbListView()
            {
                DoubleBuffered = true;
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                Native.SetListViewIconSpacing(Handle, CellWidth, CellHeight);
            }
        }

        private readonly Settings _settings;
        private readonly Action _onNewRegionCapture;
        private readonly Action _onRepeatLastCapture;
        private readonly Action _onFullCapture;

        private readonly ListView _listView;
        private readonly ImageList _iconList;
        private readonly Bitmap _blankIcon;   // référencée par _iconList : ne pas libérer avant elle
        private readonly Label _infoLabel;
        private readonly Font _labelFont;

        // État de la liste (thread d'interface uniquement)
        private List<Row> _rows = new List<Row>();
        private readonly Dictionary<string, int> _indexByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly BitmapLru _lru = new BitmapLru(LruCapacity);
        private readonly HashSet<string> _pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private long _signature;
        private bool _loaded;
        private int _selectIndexAfterReload = -1;

        // Chargement des miniatures
        private int _generation;
        private readonly object _queueLock = new object();
        private readonly List<ThumbRequest> _queue = new List<ThumbRequest>(); // pile : le plus récent d'abord
        private Thread _worker;
        private bool _stopWorker;

        private Point _dragStartPoint;
        private string _dragCandidatePath;
        private bool _dragStarted;

        public GalleryForm(
            Settings settings,
            Action onNewRegionCapture,
            Action onRepeatLastCapture,
            Action onFullCapture)
        {
            _settings = settings;
            _onNewRegionCapture = onNewRegionCapture;
            _onRepeatLastCapture = onRepeatLastCapture;
            _onFullCapture = onFullCapture;

            Text = "SKeeper — Captures récentes";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(460, 520);
            MinimumSize = new Size(380, 360);
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = PanelBack;
            ForeColor = Color.White;
            KeyPreview = true;

            _labelFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);

            var topBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 42,
                BackColor = Color.FromArgb(38, 41, 48),
                Padding = new Padding(8, 6, 8, 6)
            };

            var btnZone = CreateTopButton("Zone", 8, 64, Color.FromArgb(0, 120, 215));
            btnZone.Click += (s, e) => { Hide(); _onNewRegionCapture(); };

            var btnRepeat = CreateTopButton("Refaire zone", 76, 94, Color.FromArgb(58, 62, 72));
            btnRepeat.Click += (s, e) => { Hide(); _onRepeatLastCapture(); };

            var btnFull = CreateTopButton("Plein écran", 174, 88, Color.FromArgb(58, 62, 72));
            btnFull.Click += (s, e) => { Hide(); _onFullCapture(); };

            var btnFolder = CreateTopButton("Dossier", 266, 68, Color.FromArgb(58, 62, 72));
            btnFolder.Click += (s, e) => OpenFolder();

            var btnRefresh = CreateTopButton("↻", 338, 34, Color.FromArgb(58, 62, 72));
            btnRefresh.Click += (s, e) => ReloadItems(true);

            topBar.Controls.AddRange(new Control[] { btnZone, btnRepeat, btnFull, btnFolder, btnRefresh });

            _infoLabel = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 26,
                BackColor = Color.FromArgb(22, 24, 29),
                ForeColor = Color.Silver,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Padding = new Padding(10, 0, 10, 0),
                Text = "Chargement…"
            };

            // La liste native a besoin d'une ImageList de la bonne taille pour calculer ses zones
            // cliquables ; les miniatures elles-mêmes sont dessinées à la main (voir DrawItem).
            _iconList = new ImageList
            {
                ImageSize = new Size(IconWidth, IconHeight),
                ColorDepth = ColorDepth.Depth32Bit
            };
            // Attention : sous Windows, ImageList.Images.Add() ne copie pas l'image tout de suite, il
            // garde une référence jusqu'à la création du handle natif (au premier affichage de la liste).
            // L'image doit donc rester vivante aussi longtemps que l'ImageList : elle n'est libérée
            // que dans Dispose.
            _blankIcon = new Bitmap(IconWidth, IconHeight);
            _iconList.Images.Add(_blankIcon);

            _listView = new ThumbListView
            {
                Dock = DockStyle.Fill,
                View = View.LargeIcon,
                LargeImageList = _iconList,
                VirtualMode = true,
                OwnerDraw = true,
                MultiSelect = false,
                HideSelection = false,
                ShowItemToolTips = true,
                BackColor = PanelBack,
                ForeColor = Color.White,
                BorderStyle = BorderStyle.None,
                Font = _labelFont
            };

            _listView.RetrieveVirtualItem += ListView_RetrieveVirtualItem;
            _listView.DrawItem += ListView_DrawItem;
            _listView.DoubleClick += (s, e) => EditSelected();
            _listView.KeyDown += ListView_KeyDown;
            _listView.MouseDown += ListView_MouseDown;
            _listView.MouseMove += ListView_MouseMove;
            _listView.MouseUp += ListView_MouseUp;
            _listView.GotFocus += (s, e) => _listView.Invalidate();
            _listView.LostFocus += (s, e) => _listView.Invalidate();

            var ctx = new ContextMenuStrip();
            ctx.Items.Add("Copier dans le presse-papiers", null, (s, e) => CopySelected());
            ctx.Items.Add("Modifier (éditeur)", null, (s, e) => EditSelected());
            ctx.Items.Add("Afficher dans l'Explorateur", null, (s, e) => RevealSelected());
            ctx.Items.Add(new ToolStripSeparator());
            ctx.Items.Add("Supprimer (corbeille)", null, (s, e) => DeleteSelected());
            ctx.Opening += (s, e) =>
            {
                // Le clic droit doit viser une capture : on la sélectionne, sinon pas de menu.
                int idx = IndexAt(_listView.PointToClient(Cursor.Position));
                if (idx < 0) { e.Cancel = true; return; }
                if (!_listView.SelectedIndices.Contains(idx))
                {
                    _listView.SelectedIndices.Clear();
                    _listView.SelectedIndices.Add(idx);
                }
            };
            _listView.ContextMenuStrip = ctx;

            Controls.Add(_listView);
            Controls.Add(topBar);
            Controls.Add(_infoLabel);

            // Le handle doit exister avant le premier chargement : les résultats du thread de fond
            // sont renvoyés vers l'interface avec BeginInvoke.
            if (!IsHandleCreated) CreateHandle();

            PositionNearTray();
            ReloadItems();
        }

        // ------------------------------------------------------------------
        // Liste des captures
        // ------------------------------------------------------------------

        public void ReloadItems()
        {
            ReloadItems(false);
        }

        // Relit le dossier. Sans 'force', l'affichage n'est refait que si le contenu du dossier a changé.
        public void ReloadItems(bool force)
        {
            if (IsDisposed) return;

            int gen = Interlocked.Increment(ref _generation);
            string folder = _settings.SaveFolder;
            int max = _settings.GalleryMaxItems;
            bool alreadyLoaded = _loaded;
            long previousSignature = _signature;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    List<CaptureEntry> all = Settings.ListCaptureFiles(folder);
                    long signature = ComputeSignature(folder, all, max);

                    if (!force && alreadyLoaded && signature == previousSignature) return;

                    ThumbnailCache.Prune(folder, all);
                    Post(delegate { ApplyListing(gen, folder, max, all, signature); });
                }
                catch (Exception ex)
                {
                    ErrorLog.Write("Galerie : lecture du dossier", ex);
                    Post(delegate { SetInfo("Erreur de lecture du dossier : " + ex.Message); });
                }
            });
        }

        private void ApplyListing(int gen, string folder, int max, List<CaptureEntry> all, long signature)
        {
            if (IsDisposed || gen != _generation) return; // un rechargement plus récent est en route

            string keepPath = GetSelectedPath();
            int keepIndex = _selectIndexAfterReload;
            _selectIndexAfterReload = -1;

            int n = Math.Min(all.Count, Math.Max(1, max));
            var rows = new List<Row>(n);
            _indexByKey.Clear();
            for (int i = 0; i < n; i++)
            {
                var row = new Row { Entry = all[i], Key = ThumbnailCache.ThumbFileName(all[i]), Index = i };
                rows.Add(row);
                _indexByKey[row.Key] = i;
            }

            _signature = signature;
            _loaded = true;
            _rows = rows;

            _listView.BeginUpdate();
            try
            {
                _listView.SelectedIndices.Clear();
                _listView.VirtualListSize = 0;
                _listView.VirtualListSize = n;

                int select = -1;
                if (keepPath != null)
                {
                    for (int i = 0; i < n; i++)
                    {
                        if (string.Equals(rows[i].Entry.FullPath, keepPath, StringComparison.OrdinalIgnoreCase)) { select = i; break; }
                    }
                }
                if (select < 0 && keepIndex >= 0 && n > 0) select = Math.Min(keepIndex, n - 1);
                if (select >= 0) _listView.SelectedIndices.Add(select);
            }
            finally
            {
                _listView.EndUpdate();
            }
            _listView.Invalidate();

            if (all.Count == 0)
            {
                SetInfo("Aucune capture dans " + folder);
            }
            else if (all.Count > n)
            {
                SetInfo(n + " captures affichées sur " + all.Count + "  |  Double-clic = éditer  |  Glisser = copier");
            }
            else
            {
                SetInfo(n + " capture(s)  |  Double-clic = éditer  |  Glisser = copier  |  Suppr = corbeille");
            }
        }

        private static long ComputeSignature(string folder, List<CaptureEntry> all, int max)
        {
            unchecked
            {
                const long prime = 1099511628211L;
                long h = 1469598103934665603L;
                h = (h ^ all.Count) * prime;
                h = (h ^ max) * prime;
                h = (h ^ StringComparer.OrdinalIgnoreCase.GetHashCode(folder ?? "")) * prime;
                foreach (CaptureEntry e in all)
                {
                    h = (h ^ StringComparer.OrdinalIgnoreCase.GetHashCode(e.Name)) * prime;
                    h = (h ^ e.LastWriteUtc.Ticks) * prime;
                    h = (h ^ e.Length) * prime;
                }
                return h;
            }
        }

        private void ListView_RetrieveVirtualItem(object sender, RetrieveVirtualItemEventArgs e)
        {
            if (e.ItemIndex >= 0 && e.ItemIndex < _rows.Count)
            {
                Row row = _rows[e.ItemIndex];
                if (row.Item == null)
                {
                    row.Item = new ListViewItem(GetLabel(row), 0)
                    {
                        ToolTipText = row.Entry.FullPath + "\n"
                            + row.Entry.LastWriteUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
                    };
                }
                e.Item = row.Item;
            }
            else
            {
                e.Item = new ListViewItem(string.Empty, 0);
            }
        }

        // ------------------------------------------------------------------
        // Dessin et miniatures
        // ------------------------------------------------------------------

        private static string GetLabel(Row row)
        {
            if (row.Label == null) row.Label = Settings.FormatCaptureLabel(row.Entry.Name, row.Entry.LastWriteUtc);
            return row.Label;
        }

        private void ListView_DrawItem(object sender, DrawListViewItemEventArgs e)
        {
            int index = e.ItemIndex;
            if (index < 0 || index >= _rows.Count) return;

            Row row = _rows[index];
            Graphics g = e.Graphics;

            // Zone réservée à la capture : l'image de l'ImageList, en haut et au centre des limites
            // de l'élément. On ne dessine que là, quelle que soit la hauteur du libellé natif.
            Rectangle eb = e.Bounds;
            var b = new Rectangle(eb.X + (eb.Width - IconWidth) / 2, eb.Y, IconWidth, IconHeight);
            bool selected = (e.State & ListViewItemStates.Selected) != 0 || _listView.SelectedIndices.Contains(index);
            bool focused = _listView.Focused;

            Color back = selected ? (focused ? SelectedFocusedBack : SelectedBack) : PanelBack;
            using (var br = new SolidBrush(back))
            {
                g.FillRectangle(br, b);
            }

            int tw = ThumbnailCache.ThumbWidth;
            int th = ThumbnailCache.ThumbHeight;
            int tx = b.X + (b.Width - tw) / 2;
            int ty = b.Y + 6;
            var thumbRect = new Rectangle(tx, ty, tw, th);

            Bitmap thumb = _lru.Get(row.Key);
            if (thumb != null)
            {
                g.DrawImage(thumb, thumbRect, 0, 0, thumb.Width, thumb.Height, GraphicsUnit.Pixel);
            }
            else
            {
                using (var br = new SolidBrush(ThumbBack))
                {
                    g.FillRectangle(br, thumbRect);
                }
                using (var pen = new Pen(ThumbBorder))
                {
                    g.DrawRectangle(pen, tx, ty, tw - 1, th - 1);
                }
                bool failed = _failed.Contains(row.Key);
                TextRenderer.DrawText(g, failed ? "Image illisible" : "…", _labelFont, thumbRect, Color.Gray,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                if (!failed) RequestThumbnail(row);
            }

            int textTop = ty + th + 4;
            var textRect = new Rectangle(b.X + 4, textTop, Math.Max(1, b.Width - 8), Math.Max(1, b.Bottom - textTop - 2));
            TextRenderer.DrawText(g, GetLabel(row), _labelFont, textRect, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

            if (selected && focused)
            {
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(b, -1, -1));
            }
        }

        private void RequestThumbnail(Row row)
        {
            if (_pending.Contains(row.Key)) return;
            _pending.Add(row.Key);

            var req = new ThumbRequest { Folder = _settings.SaveFolder, Row = row };
            lock (_queueLock)
            {
                _queue.Add(req);

                // File bornée : une demande trop ancienne correspond à une cellule déjà sortie de l'écran.
                // Elle sera redemandée si la cellule redevient visible.
                while (_queue.Count > MaxQueuedRequests)
                {
                    _pending.Remove(_queue[0].Row.Key);
                    _queue.RemoveAt(0);
                }

                if (_worker == null)
                {
                    _worker = new Thread(WorkerLoop);
                    _worker.IsBackground = true;
                    _worker.Name = "SKeeper miniatures";
                    _worker.Start();
                }
                Monitor.Pulse(_queueLock);
            }
        }

        private void WorkerLoop()
        {
            while (true)
            {
                ThumbRequest req;
                lock (_queueLock)
                {
                    while (_queue.Count == 0 && !_stopWorker) Monitor.Wait(_queueLock);
                    if (_stopWorker) return;
                    req = _queue[_queue.Count - 1];
                    _queue.RemoveAt(_queue.Count - 1);
                }

                Bitmap bmp = null;
                try
                {
                    bmp = ThumbnailCache.GetOrCreate(req.Folder, req.Row.Entry);
                }
                catch (Exception ex)
                {
                    ErrorLog.Write("Galerie : miniature de " + req.Row.Entry.Name, ex);
                }

                ThumbRequest done = req;
                Bitmap result = bmp;
                if (!Post(delegate { ThumbnailReady(done, result); }) && result != null)
                {
                    result.Dispose();
                }
            }
        }

        private void ThumbnailReady(ThumbRequest req, Bitmap bmp)
        {
            string key = req.Row.Key;

            // Les miniatures sont nommées d'après le contenu de la capture : un résultat reste
            // valable même si la liste a été rechargée entre-temps.
            if (IsDisposed)
            {
                if (bmp != null) bmp.Dispose();
                return;
            }

            _pending.Remove(key);

            if (bmp == null)
            {
                _failed.Add(key);
            }
            else
            {
                _lru.Put(key, bmp);
            }

            int idx;
            if (_indexByKey.TryGetValue(key, out idx) && idx < _rows.Count)
            {
                _listView.RedrawItems(idx, idx, false);
            }
        }

        // Exécute une action sur le thread d'interface. Renvoie false si la fenêtre n'existe plus.
        private bool Post(Action action)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return false;
                BeginInvoke(action);
                return true;
            }
            catch (InvalidOperationException) { return false; } // inclut ObjectDisposedException
        }

        private void SetInfo(string text)
        {
            _infoLabel.Text = text;
        }

        // ------------------------------------------------------------------
        // Souris, clavier, actions
        // ------------------------------------------------------------------

        private int IndexAt(Point pt)
        {
            ListViewHitTestInfo hit = _listView.HitTest(pt);
            if (hit == null || hit.Item == null) return -1;
            int idx = hit.Item.Index;
            return (idx >= 0 && idx < _rows.Count) ? idx : -1;
        }

        private void ListView_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int idx = IndexAt(e.Location);
                if (idx >= 0)
                {
                    _dragStartPoint = e.Location;
                    _dragCandidatePath = _rows[idx].Entry.FullPath;
                    _dragStarted = false;
                }
                else
                {
                    _dragCandidatePath = null;
                }
            }
        }

        private void ListView_MouseMove(object sender, MouseEventArgs e)
        {
            if ((e.Button & MouseButtons.Left) == 0 || string.IsNullOrEmpty(_dragCandidatePath) || _dragStarted)
                return;

            int dx = Math.Abs(e.X - _dragStartPoint.X);
            int dy = Math.Abs(e.Y - _dragStartPoint.Y);
            if (dx < SystemInformation.DragSize.Width && dy < SystemInformation.DragSize.Height)
                return;

            _dragStarted = true;
            string path = _dragCandidatePath;
            _dragCandidatePath = null;

            if (!File.Exists(path)) return;

            try
            {
                // Le glisser-déposer n'utilise pas le presse-papiers : ce que l'utilisateur
                // a copié avant n'est pas écrasé.
                using (Bitmap bmp = ScreenCapture.LoadBitmap(path))
                {
                    var data = new DataObject();
                    data.SetImage(bmp);
                    data.SetData(DataFormats.FileDrop, new[] { path });

                    SetInfo("Glisser : " + Path.GetFileName(path));
                    _listView.DoDragDrop(data, DragDropEffects.Copy);
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Galerie : glisser-déposer", ex);
                SetInfo("Glisser-déposer impossible : " + ex.Message);
            }
        }

        private void ListView_MouseUp(object sender, MouseEventArgs e)
        {
            _dragCandidatePath = null;
            _dragStarted = false;
        }

        private static Button CreateTopButton(string text, int left, int width, Color back)
        {
            var btn = new Button
            {
                Text = text,
                Left = left,
                Top = 7,
                Width = width,
                Height = 28,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                BackColor = back,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular)
            };
            btn.FlatAppearance.BorderSize = 0;
            return btn;
        }

        public void PositionNearTray()
        {
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
        }

        private string GetSelectedPath()
        {
            if (_listView.SelectedIndices.Count == 0) return null;
            int idx = _listView.SelectedIndices[0];
            return (idx >= 0 && idx < _rows.Count) ? _rows[idx].Entry.FullPath : null;
        }

        private void EditSelected()
        {
            string path = GetSelectedPath();
            if (string.IsNullOrEmpty(path)) return;
            if (!File.Exists(path))
            {
                SetInfo("Cette capture n'existe plus.");
                ReloadItems(true);
                return;
            }

            try
            {
                var editor = new EditorForm(path);
                editor.ImageSaved += p => ReloadItems();
                editor.Show();
                editor.Activate();
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Galerie : ouverture de l'éditeur", ex);
                MessageBox.Show(this, "Impossible d'ouvrir l'éditeur : " + ex.Message, "SKeeper", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void CopySelected()
        {
            string path = GetSelectedPath();
            if (string.IsNullOrEmpty(path)) return;
            if (!File.Exists(path))
            {
                SetInfo("Cette capture n'existe plus.");
                ReloadItems(true);
                return;
            }

            try
            {
                bool copied;
                using (Bitmap img = ScreenCapture.LoadBitmap(path))
                {
                    copied = ScreenCapture.CopyImageToClipboard(img, path);
                }
                SetInfo(copied
                    ? "Copié dans le presse-papiers : " + Path.GetFileName(path)
                    : "Échec de la copie : " + ScreenCapture.LastClipboardError);
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Galerie : copie", ex);
                SetInfo("Échec de la copie : " + ex.Message);
            }
        }

        private void RevealSelected()
        {
            FileOps.RevealFile(GetSelectedPath());
        }

        private void DeleteSelected()
        {
            if (_listView.SelectedIndices.Count == 0) return;
            int index = _listView.SelectedIndices[0];
            string path = GetSelectedPath();
            if (string.IsNullOrEmpty(path)) return;

            if (!File.Exists(path))
            {
                ReloadItems(true);
                return;
            }

            bool recyclable = FileOps.IsRecycleBinAvailable(path);
            DialogResult answer = MessageBox.Show(
                this,
                (recyclable
                    ? "Envoyer cette capture à la corbeille ?"
                    : "Supprimer DÉFINITIVEMENT cette capture ? (ce lecteur n'a pas de corbeille Windows)") +
                "\n\n" + Path.GetFileName(path),
                "SKeeper",
                MessageBoxButtons.YesNo,
                recyclable ? MessageBoxIcon.Question : MessageBoxIcon.Warning,
                recyclable ? MessageBoxDefaultButton.Button1 : MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;

            string error;
            if (!FileOps.MoveToRecycleBin(path, out error))
            {
                ErrorLog.Write("Galerie : suppression de " + path + " (" + error + ")", null);
                MessageBox.Show(this, "Suppression impossible : " + error, "SKeeper", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            ThumbnailCache.RemoveFor(_settings.SaveFolder, Path.GetFileName(path));
            _selectIndexAfterReload = index; // la sélection passe à la capture suivante
            ReloadItems(true);
        }

        private void OpenFolder()
        {
            string error;
            if (!FileOps.TryOpenFolder(_settings.SaveFolder, out error))
            {
                MessageBox.Show(this, "Impossible d'ouvrir le dossier : " + error, "SKeeper", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ListView_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || (e.Control && e.KeyCode == Keys.C))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                CopySelected();
            }
            else if (e.KeyCode == Keys.Delete)
            {
                e.Handled = true;
                DeleteSelected();
            }
            else if (e.KeyCode == Keys.F5)
            {
                e.Handled = true;
                ReloadItems(true);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                Hide();
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (_queueLock)
                {
                    _stopWorker = true;
                    _queue.Clear();
                    Monitor.PulseAll(_queueLock);
                }
            }

            // Les contrôles enfants sont libérés ici : ce qu'ils utilisent (police, liste d'images,
            // miniatures) ne doit être libéré qu'après eux.
            base.Dispose(disposing);

            if (disposing)
            {
                _lru.Dispose();
                _iconList.Dispose();
                _blankIcon.Dispose();
                _labelFont.Dispose();
            }
        }
    }
}
