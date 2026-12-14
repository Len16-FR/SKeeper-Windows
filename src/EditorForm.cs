using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace SKeeper
{
    internal sealed class EditorForm : Form
    {
        private enum ToolKind
        {
            Arrow,
            Line,
            Rectangle,
            Ellipse,
            Highlight,
            Blur,
            StepNumber,
            Text,
            Crop
        }

        private sealed class Annotation
        {
            public ToolKind Kind;
            public Point Start;
            public Point End;
            public Color Color;
            public int Thickness;
            public int StepNumber;
            public string Text;
            public float FontSize;      // en pixels de l'image (outil Texte)
        }

        // Une entrée d'historique : soit une annotation ajoutée (l'annuler la retire),
        // soit un recadrage / redimensionnement (l'annuler rend l'image et les annotations d'avant).
        private sealed class UndoEntry
        {
            public Annotation Added;
            public Bitmap PrevImage;
            public List<Annotation> PrevItems;
            public int PrevNextStep;
        }

        private sealed class CanvasBox : Control
        {
            public CanvasBox()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }
        }

        private readonly string _filePath;
        private Bitmap _baseImage;
        private readonly List<Annotation> _items = new List<Annotation>();
        private ToolKind _currentTool = ToolKind.Arrow;
        private Color _currentColor = Color.FromArgb(235, 45, 45);
        private int _thickness = 3;
        private float _fontSize = 22f;
        private int _sizeIndex = 1;
        private Button _sizeButton;
        private int _nextStep = 1;
        private bool _overwriteConfirmed; // la confirmation de remplacement n'est demandée qu'une fois par session

        private bool _isDrawing;
        private Annotation _activeItem;

        private const string DefaultStatus = "Ctrl+Z = Annuler  |  Ctrl+S = Enregistrer  |  Ctrl+C = Copier";
        private const string TextStatus = "Texte : cliquez sur l'image et tapez. Entrée pour valider, Maj+Entrée pour aller à la ligne, Échap pour abandonner.";
        private const int MaxUndoEntries = 200;
        private const int MaxImageUndo = 8;     // images d'avant-modification gardées pour « Annuler »
        // ...dans la limite d'un budget mémoire : une capture 4K pèse ~33 Mo, une double 4K ~66 Mo.
        private static long _maxUndoImageBytes = 200L * 1024 * 1024;
        private const int MinCropSize = 8;

        // Tailles proposées par le bouton « Taille » : épaisseur des traits et hauteur du texte (px).
        private static readonly string[] SizeNames = { "S", "M", "L" };
        private static readonly int[] SizeThickness = { 2, 3, 5 };
        private static readonly float[] SizeFont = { 16f, 22f, 32f };

        // Outil Texte : zone de saisie posée sur l'image tant que le texte n'est pas validé.
        private TextBox _textEditor;
        private Point _textOrigin;

        private readonly List<UndoEntry> _undo = new List<UndoEntry>();
        private bool _imageEditsTrimmed;        // une modification d'image est sortie de l'historique

        // Recadrage : zone choisie (pas encore appliquée) tant que _hasCrop est vrai
        private bool _hasCrop;
        private Rectangle _cropRect;
        private bool _cropDragging;
        private bool _cropMoved;
        private Point _cropAnchor;

        private readonly FlowLayoutPanel _toolbar;
        private readonly Panel _scrollHost;
        private readonly CanvasBox _canvas;
        private readonly Label _statusLabel;

        public event Action<string> ImageSaved;

        public EditorForm(string filePath)
        {
            _filePath = filePath;
            _baseImage = ScreenCapture.LoadBitmap(filePath);

            Text = "SKeeper — Éditeur (" + Path.GetFileName(filePath) + ")";
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            Icon = AppIcon.ForWindows();
            BackColor = Color.FromArgb(30, 32, 38);

            int w = Math.Min(Screen.PrimaryScreen.WorkingArea.Width - 80, Math.Max(1140, _baseImage.Width + 48));
            int h = Math.Min(Screen.PrimaryScreen.WorkingArea.Height - 80, Math.Max(460, _baseImage.Height + 110));
            Size = new Size(w, h);

            // La barre passe à la ligne quand la fenêtre est étroite : aucun bouton n'est jamais coupé.
            _toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight,
                BackColor = Color.FromArgb(40, 43, 50),
                Padding = new Padding(8, 5, 8, 5)
            };

            _statusLabel = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 24,
                BackColor = Color.FromArgb(25, 27, 32),
                ForeColor = Color.Silver,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 10, 0),
                Text = DefaultStatus
            };

            _scrollHost = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Color.FromArgb(30, 32, 38)
            };

            _canvas = new CanvasBox
            {
                Size = _baseImage.Size,
                Location = new Point(16, 16),
                Cursor = Cursors.Cross
            };

            _canvas.Paint += Canvas_Paint;
            _canvas.MouseDown += Canvas_MouseDown;
            _canvas.MouseMove += Canvas_MouseMove;
            _canvas.MouseUp += Canvas_MouseUp;

            _scrollHost.Controls.Add(_canvas);
            Controls.Add(_scrollHost);
            Controls.Add(_toolbar);
            Controls.Add(_statusLabel);

            BuildToolbar();
        }

        private void BuildToolbar()
        {
            AddToolButton("Flèche", ToolKind.Arrow, 72);
            AddToolButton("Ligne", ToolKind.Line, 64);
            AddToolButton("Cadre", ToolKind.Rectangle, 68);
            AddToolButton("Ellipse", ToolKind.Ellipse, 70);
            AddToolButton("Surligner", ToolKind.Highlight, 82);
            AddToolButton("Flouter", ToolKind.Blur, 72);
            AddToolButton("Numéro", ToolKind.StepNumber, 76);
            AddToolButton("Texte", ToolKind.Text, 64);
            AddToolButton("Recadrer", ToolKind.Crop, 80);

            _sizeButton = CreateActionButton("Taille : M", 78, true);
            _sizeButton.Click += (s, e) => CycleSize();
            _toolbar.Controls.Add(_sizeButton);

            AddColorSwatch(Color.FromArgb(235, 45, 45), true);
            AddColorSwatch(Color.FromArgb(255, 165, 0), false);
            AddColorSwatch(Color.FromArgb(255, 220, 0), false);
            AddColorSwatch(Color.FromArgb(40, 190, 90), false);
            AddColorSwatch(Color.FromArgb(35, 145, 255), false);

            var btnUndo = CreateActionButton("Annuler", 74, true);
            btnUndo.Click += (s, e) => UndoLast();
            _toolbar.Controls.Add(btnUndo);

            var btnResize = CreateActionButton("Redimensionner…", 118, false);
            btnResize.Click += (s, e) => ShowResizeDialog();
            _toolbar.Controls.Add(btnResize);

            var btnCopy = CreateActionButton("Copier", 68, false);
            btnCopy.Click += (s, e) => { FinishPendingEdits(); CopyRendered(); };
            _toolbar.Controls.Add(btnCopy);

            var btnSave = CreateActionButton("Enregistrer", 92, false);
            btnSave.BackColor = Color.FromArgb(0, 120, 215);
            btnSave.Click += (s, e) => { FinishPendingEdits(); SaveOverwrite(); };
            _toolbar.Controls.Add(btnSave);

            var btnSaveCopy = CreateActionButton("Copie PNG", 86, false);
            btnSaveCopy.Click += (s, e) => { FinishPendingEdits(); SaveAsCopy(); };
            _toolbar.Controls.Add(btnSaveCopy);
        }

        private void AddToolButton(string text, ToolKind kind, int width)
        {
            var btn = CreateActionButton(text, width, false);
            btn.Tag = kind;
            btn.Click += (s, e) =>
            {
                CommitTextEdit();
                if (_currentTool == ToolKind.Crop && kind != ToolKind.Crop)
                {
                    _hasCrop = false;
                    _cropDragging = false;
                    _canvas.Invalidate();
                }
                _currentTool = kind;
                _canvas.Cursor = kind == ToolKind.Text ? Cursors.IBeam : Cursors.Cross;
                RefreshToolHighlights();
                if (kind == ToolKind.Crop)
                    _statusLabel.Text = "Recadrer : tracez la zone à garder, puis Entrée (ou double-clic) pour valider, Échap pour annuler.";
                else if (kind == ToolKind.Text)
                    _statusLabel.Text = TextStatus;
                else
                    _statusLabel.Text = DefaultStatus;
            };
            _toolbar.Controls.Add(btn);
            RefreshToolHighlights();
        }

        private void AddColorSwatch(Color c, bool firstOfGroup)
        {
            var btn = new Button
            {
                Width = 24,
                Height = 26,
                FlatStyle = FlatStyle.Flat,
                BackColor = c,
                Text = "",
                Margin = new Padding(firstOfGroup ? 14 : 0, 4, 4, 4)
            };
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = Color.White;
            btn.Click += (s, e) =>
            {
                _currentColor = c;
                if (_textEditor != null)
                {
                    _textEditor.ForeColor = c;
                    _textEditor.Focus();
                }
                _statusLabel.Text = "Couleur sélectionnée mise à jour.";
            };
            _toolbar.Controls.Add(btn);
        }

        private static Button CreateActionButton(string text, int width, bool firstOfGroup)
        {
            var btn = new Button
            {
                Text = text,
                Width = width,
                Height = 28,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                BackColor = Color.FromArgb(58, 62, 72),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                Margin = new Padding(firstOfGroup ? 14 : 0, 3, 4, 3)
            };
            btn.FlatAppearance.BorderSize = 0;
            return btn;
        }

        private void RefreshToolHighlights()
        {
            foreach (Control c in _toolbar.Controls)
            {
                var btn = c as Button;
                if (btn != null && btn.Tag is ToolKind)
                {
                    bool active = (ToolKind)btn.Tag == _currentTool;
                    btn.BackColor = active ? Color.FromArgb(0, 120, 215) : Color.FromArgb(58, 62, 72);
                }
            }
        }

        // Pendant qu'un recadrage est en attente : Entrée le valide, Échap l'annule (et ne ferme pas l'éditeur).
        // ProcessCmdKey passe avant les boutons de la barre d'outils, qui sinon « mangent » ces touches.
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Saisie de texte en cours : Entrée valide (Maj+Entrée va à la ligne), Échap abandonne.
            if (_textEditor != null)
            {
                if (keyData == Keys.Enter)
                {
                    CommitTextEdit();
                    return true;
                }
                if (keyData == Keys.Escape)
                {
                    CancelTextEdit();
                    return true;
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }
            if (_hasCrop)
            {
                if (keyData == Keys.Enter)
                {
                    ApplyCrop();
                    return true;
                }
                if (keyData == Keys.Escape)
                {
                    CancelCrop();
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            // Pendant la saisie d'un texte, Ctrl+Z / Ctrl+C... agissent dans la zone de saisie
            // (Ctrl+S, lui, valide le texte puis enregistre).
            if (_textEditor != null && !(e.Control && e.KeyCode == Keys.S))
            {
                base.OnKeyDown(e);
                return;
            }
            if (e.Control && e.KeyCode == Keys.Z)
            {
                e.Handled = true;
                UndoLast();
                return;
            }
            if (e.Control && e.KeyCode == Keys.S)
            {
                e.Handled = true;
                FinishPendingEdits();
                SaveOverwrite();
                return;
            }
            if (e.Control && e.KeyCode == Keys.C)
            {
                e.Handled = true;
                FinishPendingEdits();
                CopyRendered();
                return;
            }
            if (e.KeyCode == Keys.Escape)
            {
                Close();
                return;
            }
            base.OnKeyDown(e);
        }

        private void Canvas_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;

            // Un clic hors de la zone de saisie valide le texte en cours (sans en commencer un autre).
            if (_textEditor != null)
            {
                CommitTextEdit();
                return;
            }

            if (_currentTool == ToolKind.Crop)
            {
                // Double-clic dans la zone choisie : on valide le recadrage.
                if (e.Clicks >= 2 && _hasCrop && _cropRect.Contains(e.Location))
                {
                    ApplyCrop();
                    return;
                }
                // La zone en place n'est remplacée que si la souris bouge vraiment (voir MouseMove) :
                // un simple clic, premier temps d'un double-clic, ne l'efface donc pas.
                _cropDragging = true;
                _cropMoved = false;
                _cropAnchor = ClampToImageEdge(e.Location);
                return;
            }

            Point origin = ClampToImage(e.Location);

            if (_currentTool == ToolKind.Text)
            {
                BeginTextEdit(origin);
                return;
            }

            if (_currentTool == ToolKind.StepNumber)
            {
                AddAnnotation(new Annotation
                {
                    Kind = ToolKind.StepNumber,
                    Start = origin,
                    End = origin,
                    Color = _currentColor,
                    Thickness = _thickness,
                    StepNumber = _nextStep++
                });
                _canvas.Invalidate();
                return;
            }

            _isDrawing = true;
            _activeItem = new Annotation
            {
                Kind = _currentTool,
                Start = origin,
                End = origin,
                Color = _currentColor,
                Thickness = _thickness
            };
            _canvas.Invalidate();
        }

        private void Canvas_MouseMove(object sender, MouseEventArgs e)
        {
            if (_cropDragging)
            {
                Point p = ClampToImageEdge(e.Location);
                if (!_cropMoved && (Math.Abs(p.X - _cropAnchor.X) >= 3 || Math.Abs(p.Y - _cropAnchor.Y) >= 3))
                {
                    _cropMoved = true;
                }
                if (_cropMoved)
                {
                    _cropRect = NormalizeRect(_cropAnchor, p);
                    _hasCrop = true;
                    _statusLabel.Text = "Recadrage : " + _cropRect.Width + " × " + _cropRect.Height + " px";
                    _canvas.Invalidate();
                }
                return;
            }

            if (!_isDrawing || _activeItem == null) return;
            _activeItem.End = ClampToImage(e.Location);
            _canvas.Invalidate();
        }

        private void Canvas_MouseUp(object sender, MouseEventArgs e)
        {
            if (_cropDragging)
            {
                _cropDragging = false;
                if (_hasCrop)
                {
                    _statusLabel.Text = "Recadrage : " + _cropRect.Width + " × " + _cropRect.Height +
                        " px. Entrée (ou double-clic dans la zone) pour valider, Échap pour annuler.";
                }
                return;
            }

            if (!_isDrawing || _activeItem == null) return;
            _activeItem.End = ClampToImage(e.Location);
            _isDrawing = false;

            if (Math.Abs(_activeItem.End.X - _activeItem.Start.X) >= 3 ||
                Math.Abs(_activeItem.End.Y - _activeItem.Start.Y) >= 3)
            {
                AddAnnotation(_activeItem);
            }
            _activeItem = null;
            _canvas.Invalidate();
        }

        private Point ClampToImage(Point p)
        {
            int x = Math.Max(0, Math.Min(_baseImage.Width - 1, p.X));
            int y = Math.Max(0, Math.Min(_baseImage.Height - 1, p.Y));
            return new Point(x, y);
        }

        // Pour le recadrage : les bords de l'image (0 et largeur / hauteur) sont des positions valides,
        // ce qui permet de garder jusqu'au dernier pixel.
        private Point ClampToImageEdge(Point p)
        {
            int x = Math.Max(0, Math.Min(_baseImage.Width, p.X));
            int y = Math.Max(0, Math.Min(_baseImage.Height, p.Y));
            return new Point(x, y);
        }

        private void Canvas_Paint(object sender, PaintEventArgs e)
        {
            RenderScene(e.Graphics, _baseImage, _items, _activeItem);
            if (_hasCrop) DrawCropOverlay(e.Graphics);
        }

        // Assombrit ce qui sera supprimé, entoure la zone gardée et indique sa taille.
        private void DrawCropOverlay(Graphics g)
        {
            Rectangle r = Rectangle.Intersect(_cropRect, new Rectangle(0, 0, _baseImage.Width, _baseImage.Height));
            if (r.Width <= 0 || r.Height <= 0) return;

            int W = _baseImage.Width;
            int H = _baseImage.Height;
            g.SmoothingMode = SmoothingMode.None;
            using (var shade = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
            {
                g.FillRectangle(shade, 0, 0, W, r.Top);
                g.FillRectangle(shade, 0, r.Bottom, W, H - r.Bottom);
                g.FillRectangle(shade, 0, r.Top, r.Left, r.Height);
                g.FillRectangle(shade, r.Right, r.Top, W - r.Right, r.Height);
            }

            using (var pen = new Pen(Color.White, 1f))
            {
                pen.DashStyle = DashStyle.Dash;
                g.DrawRectangle(pen, r.X, r.Y, Math.Max(1, r.Width - 1), Math.Max(1, r.Height - 1));
            }

            string label = r.Width + " × " + r.Height;
            using (var font = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (var back = new SolidBrush(Color.FromArgb(200, 20, 22, 28)))
            using (var fore = new SolidBrush(Color.White))
            {
                SizeF sz = g.MeasureString(label, font);
                var box = new Rectangle(r.X + 4, r.Y + 4, (int)sz.Width + 8, (int)sz.Height + 2);
                g.FillRectangle(back, box);
                g.DrawString(label, font, fore, box.X + 4, box.Y + 1);
            }
        }

        private Bitmap RenderFinalBitmap()
        {
            var result = new Bitmap(_baseImage.Width, _baseImage.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(result))
            {
                RenderScene(g, _baseImage, _items, null);
            }
            return result;
        }

        private static void RenderScene(Graphics g, Bitmap baseImg, List<Annotation> items, Annotation preview)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // Rectangle source/destination explicite, en pixels : DrawImageUnscaled tiendrait compte
            // de la résolution (DPI) stockée dans l'image et la dessinerait agrandie ou réduite.
            g.DrawImage(baseImg, new Rectangle(0, 0, baseImg.Width, baseImg.Height), 0, 0, baseImg.Width, baseImg.Height, GraphicsUnit.Pixel);

            for (int i = 0; i < items.Count; i++)
            {
                DrawAnnotation(g, baseImg, items[i]);
            }
            if (preview != null)
            {
                DrawAnnotation(g, baseImg, preview);
            }
        }

        private static void DrawAnnotation(Graphics g, Bitmap baseImg, Annotation item)
        {
            Rectangle rect = NormalizeRect(item.Start, item.End);

            switch (item.Kind)
            {
                case ToolKind.Rectangle:
                    if (rect.Width > 0 && rect.Height > 0)
                    {
                        using (var pen = new Pen(item.Color, item.Thickness))
                        {
                            g.DrawRectangle(pen, rect);
                        }
                    }
                    break;

                case ToolKind.Ellipse:
                    if (rect.Width > 0 && rect.Height > 0)
                    {
                        using (var pen = new Pen(item.Color, item.Thickness))
                        {
                            g.DrawEllipse(pen, rect);
                        }
                    }
                    break;

                case ToolKind.Line:
                    using (var pen = new Pen(item.Color, item.Thickness))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawLine(pen, item.Start, item.End);
                    }
                    break;

                case ToolKind.Text:
                    DrawText(g, item);
                    break;

                case ToolKind.Highlight:
                    if (rect.Width > 0 && rect.Height > 0)
                    {
                        using (var brush = new SolidBrush(Color.FromArgb(90, item.Color)))
                        {
                            g.FillRectangle(brush, rect);
                        }
                    }
                    break;

                case ToolKind.Blur:
                    if (rect.Width >= 4 && rect.Height >= 4)
                    {
                        DrawSmoothBlur(g, baseImg, rect);
                    }
                    break;

                case ToolKind.Arrow:
                    using (var pen = new Pen(item.Color, item.Thickness + 1))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.CustomEndCap = new AdjustableArrowCap(5f, 6f, true);
                        g.DrawLine(pen, item.Start, item.End);
                    }
                    break;

                case ToolKind.StepNumber:
                    int r = 14;
                    var badgeRect = new Rectangle(item.Start.X - r, item.Start.Y - r, r * 2, r * 2);
                    using (var fill = new SolidBrush(item.Color))
                    using (var border = new Pen(Color.White, 2f))
                    using (var font = new Font("Segoe UI", 10f, FontStyle.Bold))
                    using (var txtBrush = new SolidBrush(Color.White))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        g.FillEllipse(fill, badgeRect);
                        g.DrawEllipse(border, badgeRect);
                        g.DrawString(item.StepNumber.ToString(), font, txtBrush, badgeRect, sf);
                    }
                    break;
            }
        }

        private const string TextFontName = "Segoe UI";

        // Contour du texte, en pixels de l'image (indépendant du DPI de l'écran).
        private static GraphicsPath BuildTextPath(Annotation item)
        {
            var path = new GraphicsPath();
            using (var family = new FontFamily(TextFontName))
            using (var sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                path.AddString(item.Text ?? "", family, (int)FontStyle.Bold, item.FontSize, item.Start, sf);
            }
            return path;
        }

        // Texte plein de la couleur choisie, cerné d'un liseré contrasté : lisible sur tout fond.
        private static void DrawText(Graphics g, Annotation item)
        {
            if (string.IsNullOrEmpty(item.Text)) return;
            using (GraphicsPath path = BuildTextPath(item))
            using (var outline = new Pen(OutlineColorFor(item.Color), Math.Max(2f, item.FontSize / 7f)))
            using (var fill = new SolidBrush(item.Color))
            {
                outline.LineJoin = LineJoin.Round;
                g.DrawPath(outline, path);
                g.FillPath(fill, path);
            }
        }

        private static Color OutlineColorFor(Color c)
        {
            int luma = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
            return luma > 150 ? Color.FromArgb(220, 20, 20, 24) : Color.FromArgb(235, 255, 255, 255);
        }

        private void CycleSize()
        {
            _sizeIndex = (_sizeIndex + 1) % SizeNames.Length;
            _thickness = SizeThickness[_sizeIndex];
            _fontSize = SizeFont[_sizeIndex];
            _sizeButton.Text = "Taille : " + SizeNames[_sizeIndex];
            if (_textEditor != null)
            {
                Font old = _textEditor.Font;
                _textEditor.Font = new Font(TextFontName, _fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
                old.Dispose();
                ResizeTextEditor();
                _textEditor.Focus();
            }
            _statusLabel.Text = "Taille " + SizeNames[_sizeIndex] + " : trait de " + _thickness + " px, texte de " + (int)_fontSize + " px.";
        }

        // ------------------------------------------------------------------
        // Outil Texte : saisie directement sur l'image
        // ------------------------------------------------------------------

        private void BeginTextEdit(Point origin)
        {
            _textOrigin = origin;
            _textEditor = new TextBox
            {
                Multiline = true,
                AcceptsReturn = true,
                WordWrap = false,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.FromArgb(40, 43, 50),
                ForeColor = _currentColor,
                Font = new Font(TextFontName, _fontSize, FontStyle.Bold, GraphicsUnit.Pixel),
                // la zone de saisie est décalée de sa marge intérieure : le texte apparaît là où il sera dessiné
                Location = new Point(origin.X - 3, origin.Y - 3)
            };
            _textEditor.TextChanged += (s, e) => ResizeTextEditor();
            ResizeTextEditor();
            _canvas.Controls.Add(_textEditor);
            _textEditor.Focus();
            _statusLabel.Text = TextStatus;
        }

        private void ResizeTextEditor()
        {
            if (_textEditor == null) return;
            string t = _textEditor.Text;
            if (t.Length == 0 || t.EndsWith("\n")) t += " ";
            Size sz = TextRenderer.MeasureText(t + "  ", _textEditor.Font);
            _textEditor.Size = new Size(Math.Max(60, sz.Width + 10), sz.Height + 8);
        }

        private void CommitTextEdit()
        {
            if (_textEditor == null) return;
            string text = _textEditor.Text.TrimEnd();
            Color color = _textEditor.ForeColor;
            float size = _textEditor.Font.Size;
            CloseTextEditor();

            if (text.Trim().Length == 0)
            {
                _statusLabel.Text = TextStatus;
                return;
            }
            AddAnnotation(new Annotation
            {
                Kind = ToolKind.Text,
                Start = _textOrigin,
                End = _textOrigin,
                Color = color,
                Thickness = _thickness,
                Text = text.Replace("\r\n", "\n"),
                FontSize = size
            });
            _statusLabel.Text = "Texte ajouté (Ctrl+Z pour annuler).";
            _canvas.Invalidate();
        }

        private void CancelTextEdit()
        {
            if (_textEditor == null) return;
            CloseTextEditor();
            _statusLabel.Text = "Texte abandonné.";
        }

        private void CloseTextEditor()
        {
            TextBox box = _textEditor;
            _textEditor = null;
            _canvas.Controls.Remove(box);
            Font f = box.Font;
            box.Dispose();
            f.Dispose();
            Focus();
        }

        // Avant une copie, un enregistrement, une fermeture : le texte en cours et la zone
        // de recadrage affichée sont considérés comme voulus et appliqués.
        private void FinishPendingEdits()
        {
            CommitTextEdit();
            ApplyPendingCrop();
        }

        private static void DrawSmoothBlur(Graphics g, Bitmap src, Rectangle area)
        {
            Rectangle clipped = Rectangle.Intersect(new Rectangle(0, 0, src.Width, src.Height), area);
            if (clipped.Width <= 2 || clipped.Height <= 2) return;

            int downW = Math.Max(2, clipped.Width / 7);
            int downH = Math.Max(2, clipped.Height / 7);

            using (var patch = new Bitmap(clipped.Width, clipped.Height, PixelFormat.Format32bppArgb))
            {
                using (Graphics pg = Graphics.FromImage(patch))
                {
                    pg.DrawImage(src, new Rectangle(0, 0, clipped.Width, clipped.Height), clipped, GraphicsUnit.Pixel);
                }

                using (var small = new Bitmap(downW, downH, PixelFormat.Format32bppArgb))
                using (var pass2 = new Bitmap(downW, downH, PixelFormat.Format32bppArgb))
                {
                    using (Graphics sg = Graphics.FromImage(small))
                    {
                        sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        sg.DrawImage(patch, 0, 0, downW, downH);
                    }

                    using (Graphics p2g = Graphics.FromImage(pass2))
                    {
                        p2g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        p2g.DrawImage(small, 0, 0, downW, downH);
                    }

                    InterpolationMode prevMode = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(pass2, clipped);
                    g.InterpolationMode = prevMode;
                }
            }
        }

        // ------------------------------------------------------------------
        // Historique (Annuler), recadrage, redimensionnement
        // ------------------------------------------------------------------

        private bool ImageEdited
        {
            get
            {
                if (_imageEditsTrimmed) return true;
                for (int i = 0; i < _undo.Count; i++)
                {
                    if (_undo[i].PrevImage != null) return true;
                }
                return false;
            }
        }

        // Annotations posées, ou image recadrée / redimensionnée, pas encore enregistrées.
        private bool HasUnsavedChanges
        {
            get { return _items.Count > 0 || ImageEdited; }
        }

        private void AddAnnotation(Annotation a)
        {
            _items.Add(a);
            PushUndo(new UndoEntry { Added = a });
        }

        private void PushUndo(UndoEntry entry)
        {
            _undo.Add(entry);

            int images = 0;
            long bytes = 0;
            for (int i = 0; i < _undo.Count; i++)
            {
                if (_undo[i].PrevImage != null)
                {
                    images++;
                    bytes += (long)_undo[i].PrevImage.Width * _undo[i].PrevImage.Height * 4;
                }
            }

            // Mémoire bornée : on oublie les opérations les plus anciennes (la dernière image
            // d'avant-modification est toujours gardée, même si elle dépasse seule le budget).
            while (_undo.Count > MaxUndoEntries || images > MaxImageUndo || (bytes > _maxUndoImageBytes && images > 1))
            {
                UndoEntry first = _undo[0];
                _undo.RemoveAt(0);
                if (first.PrevImage != null)
                {
                    bytes -= (long)first.PrevImage.Width * first.PrevImage.Height * 4;
                    first.PrevImage.Dispose();
                    first.PrevImage = null;
                    images--;
                    _imageEditsTrimmed = true;
                }
            }
        }

        private void ClearHistory()
        {
            for (int i = 0; i < _undo.Count; i++)
            {
                if (_undo[i].PrevImage != null) _undo[i].PrevImage.Dispose();
            }
            _undo.Clear();
            _items.Clear();
            _nextStep = 1;
            _imageEditsTrimmed = false;
        }

        private void UndoLast()
        {
            if (_textEditor != null)
            {
                CancelTextEdit();
                return;
            }

            // Une zone de recadrage choisie mais pas validée : le premier « Annuler » l'abandonne.
            if (_hasCrop)
            {
                CancelCrop();
                return;
            }

            if (_undo.Count == 0)
            {
                if (_items.Count == 0) return;
                var lastItem = _items[_items.Count - 1];
                _items.RemoveAt(_items.Count - 1);
                if (lastItem.Kind == ToolKind.StepNumber && _nextStep > 1) _nextStep--;
                _canvas.Invalidate();
                return;
            }

            UndoEntry entry = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);

            if (entry.PrevImage != null)
            {
                Bitmap current = _baseImage;
                _items.Clear();
                _items.AddRange(entry.PrevItems);
                _nextStep = entry.PrevNextStep;
                SetBaseImage(entry.PrevImage);
                current.Dispose();
                _statusLabel.Text = "Annulé : image de " + _baseImage.Width + " × " + _baseImage.Height + " px.";
            }
            else
            {
                _items.Remove(entry.Added);
                if (entry.Added.Kind == ToolKind.StepNumber && _nextStep > 1) _nextStep--;
            }
            _canvas.Invalidate();
        }

        private void SetBaseImage(Bitmap img)
        {
            _baseImage = img;
            _canvas.Size = img.Size;
            _canvas.Invalidate();
        }

        private void CancelCrop()
        {
            _hasCrop = false;
            _cropDragging = false;
            _statusLabel.Text = "Recadrage annulé.";
            _canvas.Invalidate();
        }

        // Avant une copie ou un enregistrement lancé par l'utilisateur : une zone de recadrage
        // encore affichée est considérée comme voulue et appliquée d'abord.
        private void ApplyPendingCrop()
        {
            if (_hasCrop) ApplyCrop();
        }

        private static Annotation CloneAnnotation(Annotation a)
        {
            return new Annotation
            {
                Kind = a.Kind,
                Start = a.Start,
                End = a.End,
                Color = a.Color,
                Thickness = a.Thickness,
                StepNumber = a.StepNumber,
                Text = a.Text,
                FontSize = a.FontSize
            };
        }

        // Zone occupée par une annotation (avec une marge pour le trait), pour savoir si elle reste visible.
        private static Rectangle AnnotationBounds(Annotation a)
        {
            if (a.Kind == ToolKind.StepNumber)
            {
                return new Rectangle(a.Start.X - 15, a.Start.Y - 15, 30, 30);
            }
            if (a.Kind == ToolKind.Text)
            {
                using (GraphicsPath path = BuildTextPath(a))
                {
                    Rectangle tr = Rectangle.Ceiling(path.GetBounds());
                    tr.Inflate(4, 4);
                    return tr;
                }
            }
            Rectangle r = NormalizeRect(a.Start, a.End);
            r.Inflate(a.Thickness + 6, a.Thickness + 6);
            return r;
        }

        // Remplace l'image par newImage et les annotations par newItems, en gardant de quoi tout annuler.
        private void CommitImageChange(Bitmap newImage, List<Annotation> newItems, string status)
        {
            var entry = new UndoEntry
            {
                PrevImage = _baseImage,
                PrevItems = new List<Annotation>(_items),
                PrevNextStep = _nextStep
            };

            _items.Clear();
            _items.AddRange(newItems);
            SetBaseImage(newImage);
            PushUndo(entry);
            _statusLabel.Text = status + " (Ctrl+Z pour annuler)";
        }

        private void ApplyCrop()
        {
            if (!_hasCrop) return;

            Rectangle r = Rectangle.Intersect(_cropRect, new Rectangle(0, 0, _baseImage.Width, _baseImage.Height));
            _hasCrop = false;
            _cropDragging = false;

            if (r.Width < MinCropSize || r.Height < MinCropSize)
            {
                _statusLabel.Text = "Zone trop petite pour recadrer (minimum " + MinCropSize + " × " + MinCropSize + " px).";
                _canvas.Invalidate();
                return;
            }
            if (r.Width == _baseImage.Width && r.Height == _baseImage.Height)
            {
                _statusLabel.Text = "La zone couvre toute l'image : rien à recadrer.";
                _canvas.Invalidate();
                return;
            }

            Bitmap cropped = null;
            try
            {
                cropped = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(cropped))
                {
                    g.DrawImage(_baseImage, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel);
                }
            }
            catch (Exception ex)
            {
                if (cropped != null) cropped.Dispose();
                ErrorLog.Write("Éditeur : recadrage", ex);
                MessageBox.Show(this, "Impossible de recadrer : " + ex.Message, "SKeeper", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _canvas.Invalidate();
                return;
            }

            // Les annotations suivent l'image ; celles qui sortent entièrement de la zone disparaissent.
            var bounds = new Rectangle(0, 0, r.Width, r.Height);
            var kept = new List<Annotation>();
            for (int i = 0; i < _items.Count; i++)
            {
                Annotation t = CloneAnnotation(_items[i]);
                t.Start = new Point(t.Start.X - r.X, t.Start.Y - r.Y);
                t.End = new Point(t.End.X - r.X, t.End.Y - r.Y);
                if (AnnotationBounds(t).IntersectsWith(bounds)) kept.Add(t);
            }

            CommitImageChange(cropped, kept, "Recadré : " + r.Width + " × " + r.Height + " px");
        }

        private void ShowResizeDialog()
        {
            CommitTextEdit();
            if (_hasCrop) CancelCrop();
            using (var dlg = new ResizeForm(_baseImage.Width, _baseImage.Height))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    ApplyResize(dlg.NewWidth, dlg.NewHeight);
                }
            }
        }

        private void ApplyResize(int newW, int newH)
        {
            if (newW < 1 || newH < 1 || newW > ResizeForm.MaxSide || newH > ResizeForm.MaxSide ||
                (long)newW * newH > ResizeForm.MaxPixels)
            {
                _statusLabel.Text = "Taille demandée non valide.";
                return;
            }
            if (newW == _baseImage.Width && newH == _baseImage.Height) return;

            Bitmap scaled = null;
            try
            {
                scaled = new Bitmap(newW, newH, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(scaled))
                using (var attrs = new ImageAttributes())
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    // évite un liseré clair sur les bords de l'image
                    attrs.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(_baseImage, new Rectangle(0, 0, newW, newH),
                        0, 0, _baseImage.Width, _baseImage.Height, GraphicsUnit.Pixel, attrs);
                }
            }
            catch (Exception ex)
            {
                if (scaled != null) scaled.Dispose();
                ErrorLog.Write("Éditeur : redimensionnement", ex);
                MessageBox.Show(this, "Impossible de redimensionner : " + ex.Message, "SKeeper", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // Les positions des annotations suivent l'échelle ; l'épaisseur des traits ne change pas.
            double sx = (double)newW / _baseImage.Width;
            double sy = (double)newH / _baseImage.Height;
            var moved = new List<Annotation>();
            for (int i = 0; i < _items.Count; i++)
            {
                Annotation t = CloneAnnotation(_items[i]);
                t.Start = new Point((int)Math.Round(t.Start.X * sx), (int)Math.Round(t.Start.Y * sy));
                t.End = new Point((int)Math.Round(t.End.X * sx), (int)Math.Round(t.End.Y * sy));
                // Le texte fait partie du contenu : il suit l'échelle de l'image.
                if (t.Kind == ToolKind.Text) t.FontSize = Math.Max(6f, (float)(t.FontSize * Math.Sqrt(sx * sy)));
                moved.Add(t);
            }

            CommitImageChange(scaled, moved, "Redimensionné : " + newW + " × " + newH + " px");
        }

        private void CopyRendered()
        {
            bool copied;
            using (Bitmap bmp = RenderFinalBitmap())
            {
                // Fichier temporaire joint au presse-papiers pour pouvoir coller dans l'Explorateur / le Bureau
                string tempPath = null;
                try { tempPath = ScreenCapture.SaveTempPng(bmp); } catch { }
                copied = ScreenCapture.CopyImageToClipboard(bmp, tempPath);
            }
            _statusLabel.Text = copied
                ? "Image copiée dans le presse-papiers."
                : "Échec de la copie : " + ScreenCapture.LastClipboardError;
        }

        // Remplace le fichier d'origine par l'image annotée. Renvoie true si c'est fait.
        private bool SaveOverwrite()
        {
            if (!HasUnsavedChanges)
            {
                _statusLabel.Text = "Aucune modification à enregistrer.";
                return false;
            }

            // Les modifications sont incorporées définitivement dans le PNG d'origine :
            // on le confirme une fois, en proposant l'alternative sans risque.
            if (!_overwriteConfirmed)
            {
                DialogResult choice = MessageBox.Show(
                    this,
                    "« Enregistrer » remplace le fichier d'origine :\n" + Path.GetFileName(_filePath) +
                    "\n\nLes modifications (annotations, recadrage, redimensionnement) seront définitivement appliquées à l'image.\n\n" +
                    "Oui : remplacer le fichier\n" +
                    "Non : enregistrer une copie (le fichier d'origine reste intact)\n" +
                    "Annuler : revenir à l'éditeur",
                    "SKeeper",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2);

                if (choice == DialogResult.Cancel) return false;
                if (choice == DialogResult.No) return SaveAsCopy();
                _overwriteConfirmed = true;
            }

            string tmp = null;
            try
            {
                bool copied;
                using (Bitmap bmp = RenderFinalBitmap())
                {
                    // Écriture complète dans un fichier temporaire, puis remplacement du fichier d'origine :
                    // si l'écriture échoue (disque plein...), l'original n'est pas touché.
                    tmp = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    bmp.Save(tmp, ImageFormat.Png);
                    File.Replace(tmp, _filePath, null);
                    tmp = null;
                }

                ReloadOriginal();

                copied = ScreenCapture.CopyImageToClipboard(_baseImage, _filePath);
                _statusLabel.Text = copied
                    ? "Enregistré et copié dans le presse-papiers."
                    : "Enregistré, mais échec de la copie : " + ScreenCapture.LastClipboardError;
                if (ImageSaved != null) ImageSaved(_filePath);
                return true;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Éditeur : enregistrement", ex);
                MessageBox.Show(this, "Impossible d'enregistrer : " + ex.Message, "SKeeper", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            finally
            {
                if (tmp != null)
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
        }

        // Enregistre l'image annotée dans un nouveau fichier ; l'original n'est pas modifié.
        private bool SaveAsCopy()
        {
            try
            {
                string dir = Path.GetDirectoryName(_filePath);
                string savedPath;
                bool copied;
                using (Bitmap bmp = RenderFinalBitmap())
                {
                    savedPath = ScreenCapture.SavePng(bmp, dir);
                    copied = ScreenCapture.CopyImageToClipboard(bmp, savedPath);
                }
                _statusLabel.Text = copied
                    ? "Copie enregistrée : " + Path.GetFileName(savedPath)
                    : "Copie enregistrée : " + Path.GetFileName(savedPath) + " (échec de la copie presse-papiers : " + ScreenCapture.LastClipboardError + ")";

                // Les modifications sont maintenant sauvegardées dans la copie : plus d'avertissement
                // à la fermeture, et l'éditeur revient à l'image du fichier d'origine, resté intact.
                ReloadOriginal();

                if (ImageSaved != null) ImageSaved(savedPath);
                return true;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Éditeur : copie", ex);
                MessageBox.Show(this, "Impossible d'enregistrer la copie : " + ex.Message, "SKeeper", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        // Fermeture avec des annotations non enregistrées : on demande, on ne perd rien en silence.
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            CommitTextEdit();
            if (e.CloseReason == CloseReason.UserClosing && HasUnsavedChanges)
            {
                DialogResult choice = MessageBox.Show(
                    this,
                    "Des modifications n'ont pas été enregistrées.\n\n" +
                    "Oui : enregistrer une copie (le fichier d'origine reste intact)\n" +
                    "Non : fermer sans enregistrer\n" +
                    "Annuler : revenir à l'éditeur",
                    "SKeeper",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button1);

                if (choice == DialogResult.Cancel)
                {
                    e.Cancel = true;
                    return;
                }
                if (choice == DialogResult.Yes && !SaveAsCopy())
                {
                    e.Cancel = true;
                    return;
                }
            }
            base.OnFormClosing(e);
        }

        // Relit le fichier d'origine (qui vient d'être remplacé, ou qui est resté intact) et repart d'un
        // historique vide. Si la relecture échoue (fichier déplacé...), on garde l'image affichée.
        private void ReloadOriginal()
        {
            Bitmap fresh = null;
            try { fresh = ScreenCapture.LoadBitmap(_filePath); }
            catch (Exception ex) { ErrorLog.Write("Éditeur : relecture du fichier", ex); }

            if (fresh != null)
            {
                Bitmap old = _baseImage;
                SetBaseImage(fresh);
                old.Dispose();
            }
            _hasCrop = false;
            _cropDragging = false;
            ClearHistory();
            _canvas.Invalidate();
        }

        private static Rectangle NormalizeRect(Point a, Point b)
        {
            return new Rectangle(
                Math.Min(a.X, b.X),
                Math.Min(a.Y, b.Y),
                Math.Abs(b.X - a.X),
                Math.Abs(b.Y - a.Y));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                for (int i = 0; i < _undo.Count; i++)
                {
                    if (_undo[i].PrevImage != null) _undo[i].PrevImage.Dispose();
                }
                _undo.Clear();
                if (_baseImage != null)
                {
                    _baseImage.Dispose();
                    _baseImage = null;
                }
            }
            base.Dispose(disposing);
        }
    }
}

