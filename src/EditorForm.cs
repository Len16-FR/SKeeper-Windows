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
            Rectangle,
            Highlight,
            Blur,
            StepNumber
        }

        private sealed class Annotation
        {
            public ToolKind Kind;
            public Point Start;
            public Point End;
            public Color Color;
            public int Thickness;
            public int StepNumber;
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
        private int _nextStep = 1;
        private bool _overwriteConfirmed; // la confirmation de remplacement n'est demandée qu'une fois par session

        private bool _isDrawing;
        private Annotation _activeItem;

        private readonly Panel _toolbar;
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

            int w = Math.Min(Screen.PrimaryScreen.WorkingArea.Width - 80, Math.Max(680, _baseImage.Width + 48));
            int h = Math.Min(Screen.PrimaryScreen.WorkingArea.Height - 80, Math.Max(460, _baseImage.Height + 110));
            Size = new Size(w, h);

            _toolbar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 44,
                BackColor = Color.FromArgb(40, 43, 50),
                Padding = new Padding(8, 6, 8, 6)
            };

            _statusLabel = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 24,
                BackColor = Color.FromArgb(25, 27, 32),
                ForeColor = Color.Silver,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 10, 0),
                Text = "Ctrl+Z = Annuler  |  Ctrl+S = Enregistrer  |  Ctrl+C = Copier"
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
            int x = 8;

            x = AddToolButton("Flèche", ToolKind.Arrow, x, 72);
            x = AddToolButton("Cadre", ToolKind.Rectangle, x, 68);
            x = AddToolButton("Surligner", ToolKind.Highlight, x, 82);
            x = AddToolButton("Flouter", ToolKind.Blur, x, 72);
            x = AddToolButton("Numéro", ToolKind.StepNumber, x, 76);

            x += 10;
            x = AddColorSwatch(Color.FromArgb(235, 45, 45), x);
            x = AddColorSwatch(Color.FromArgb(255, 165, 0), x);
            x = AddColorSwatch(Color.FromArgb(255, 220, 0), x);
            x = AddColorSwatch(Color.FromArgb(40, 190, 90), x);
            x = AddColorSwatch(Color.FromArgb(35, 145, 255), x);

            x += 12;
            var btnUndo = CreateActionButton("Annuler", x, 74);
            btnUndo.Click += (s, e) => UndoLast();
            _toolbar.Controls.Add(btnUndo);
            x += 78;

            var btnCopy = CreateActionButton("Copier", x, 68);
            btnCopy.Click += (s, e) => CopyRendered();
            _toolbar.Controls.Add(btnCopy);
            x += 72;

            var btnSave = CreateActionButton("Enregistrer", x, 92);
            btnSave.BackColor = Color.FromArgb(0, 120, 215);
            btnSave.Click += (s, e) => SaveOverwrite();
            _toolbar.Controls.Add(btnSave);
            x += 96;

            var btnSaveCopy = CreateActionButton("Copie PNG", x, 86);
            btnSaveCopy.Click += (s, e) => SaveAsCopy();
            _toolbar.Controls.Add(btnSaveCopy);
        }

        private int AddToolButton(string text, ToolKind kind, int x, int width)
        {
            var btn = CreateActionButton(text, x, width);
            btn.Tag = kind;
            btn.Click += (s, e) =>
            {
                _currentTool = kind;
                RefreshToolHighlights();
            };
            _toolbar.Controls.Add(btn);
            RefreshToolHighlights();
            return x + width + 4;
        }

        private int AddColorSwatch(Color c, int x)
        {
            var btn = new Button
            {
                Left = x,
                Top = 8,
                Width = 24,
                Height = 26,
                FlatStyle = FlatStyle.Flat,
                BackColor = c,
                Text = ""
            };
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = Color.White;
            btn.Click += (s, e) =>
            {
                _currentColor = c;
                _statusLabel.Text = "Couleur sélectionnée mise à jour.";
            };
            _toolbar.Controls.Add(btn);
            return x + 28;
        }

        private static Button CreateActionButton(string text, int x, int width)
        {
            var btn = new Button
            {
                Text = text,
                Left = x,
                Top = 7,
                Width = width,
                Height = 28,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                BackColor = Color.FromArgb(58, 62, 72),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular)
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

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.Z)
            {
                e.Handled = true;
                UndoLast();
                return;
            }
            if (e.Control && e.KeyCode == Keys.S)
            {
                e.Handled = true;
                SaveOverwrite();
                return;
            }
            if (e.Control && e.KeyCode == Keys.C)
            {
                e.Handled = true;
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

            Point origin = ClampToImage(e.Location);

            if (_currentTool == ToolKind.StepNumber)
            {
                _items.Add(new Annotation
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
            if (!_isDrawing || _activeItem == null) return;
            _activeItem.End = ClampToImage(e.Location);
            _canvas.Invalidate();
        }

        private void Canvas_MouseUp(object sender, MouseEventArgs e)
        {
            if (!_isDrawing || _activeItem == null) return;
            _activeItem.End = ClampToImage(e.Location);
            _isDrawing = false;

            if (Math.Abs(_activeItem.End.X - _activeItem.Start.X) >= 3 ||
                Math.Abs(_activeItem.End.Y - _activeItem.Start.Y) >= 3)
            {
                _items.Add(_activeItem);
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

        private void Canvas_Paint(object sender, PaintEventArgs e)
        {
            RenderScene(e.Graphics, _baseImage, _items, _activeItem);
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

        private void UndoLast()
        {
            if (_items.Count == 0) return;
            var last = _items[_items.Count - 1];
            _items.RemoveAt(_items.Count - 1);
            if (last.Kind == ToolKind.StepNumber && _nextStep > 1) _nextStep--;
            _canvas.Invalidate();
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
                ? "Image annotée copiée dans le presse-papiers."
                : "Échec de la copie : " + ScreenCapture.LastClipboardError;
        }

        // Remplace le fichier d'origine par l'image annotée. Renvoie true si c'est fait.
        private bool SaveOverwrite()
        {
            if (_items.Count == 0)
            {
                _statusLabel.Text = "Aucune annotation à enregistrer.";
                return false;
            }

            // Les annotations sont incorporées définitivement dans le PNG d'origine :
            // on le confirme une fois, en proposant l'alternative sans risque.
            if (!_overwriteConfirmed)
            {
                DialogResult choice = MessageBox.Show(
                    this,
                    "« Enregistrer » remplace le fichier d'origine :\n" + Path.GetFileName(_filePath) +
                    "\n\nLes annotations seront définitivement incorporées à l'image.\n\n" +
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

                _baseImage.Dispose();
                _baseImage = ScreenCapture.LoadBitmap(_filePath);
                _items.Clear();
                _nextStep = 1;
                _canvas.Invalidate();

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

                // Les annotations sont maintenant sauvegardées : plus d'avertissement à la fermeture.
                _items.Clear();
                _nextStep = 1;
                _canvas.Invalidate();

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
            if (e.CloseReason == CloseReason.UserClosing && _items.Count > 0)
            {
                DialogResult choice = MessageBox.Show(
                    this,
                    "Des annotations n'ont pas été enregistrées.\n\n" +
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
            if (disposing && _baseImage != null)
            {
                _baseImage.Dispose();
                _baseImage = null;
            }
            base.Dispose(disposing);
        }
    }
}

