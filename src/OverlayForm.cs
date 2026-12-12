using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SKeeper
{
    internal sealed class OverlayForm : Form
    {
        private readonly Bitmap _frozenScreen;
        private readonly Rectangle _virtualBounds;
        private readonly List<Native.WindowInfo> _windows;
        private readonly string _captureHotkeyLabel;

        private const int WM_DPICHANGED = 0x02E0;

        private bool _isDragging;
        private Point _dragStartScreen;
        private Point _currentMouseScreen;
        private Rectangle _highlightedRectScreen;
        private bool _isFullWindowMode;

        private readonly Font _hudFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        private readonly Font _hintFont = new Font("Segoe UI", 9f, FontStyle.Regular);

        public Rectangle SelectedRegion { get; private set; }
        public bool FullScreenRequested { get; private set; }

        public OverlayForm(
            Bitmap frozenScreen,
            Rectangle virtualBounds,
            List<Native.WindowInfo> windows,
            string captureHotkeyLabel)
        {
            _frozenScreen = frozenScreen;
            _virtualBounds = virtualBounds;
            _windows = windows ?? new List<Native.WindowInfo>();
            _captureHotkeyLabel = string.IsNullOrEmpty(captureHotkeyLabel) || captureHotkeyLabel == "Aucun"
                ? "Raccourci de capture"
                : captureHotkeyLabel;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = virtualBounds;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            Cursor = Cursors.Cross;

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        public void TriggerFullScreenFromHotkey()
        {
            FullScreenRequested = true;
            SelectedRegion = _virtualBounds;
            DialogResult = DialogResult.OK;
            Close();
        }

        // La fenêtre couvre tous les écrans, qui peuvent avoir des résolutions DPI différentes :
        // on empêche Windows de la redimensionner (le dessin se fait en pixels réels, comme la capture).
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DPICHANGED) return;
            base.WndProc(ref m);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds = _virtualBounds;
            Activate();
            _currentMouseScreen = Cursor.Position;
            UpdateAutoHighlight();
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                SelectedRegion = Rectangle.Empty;
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                SelectedRegion = Rectangle.Empty;
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            if (e.Button == MouseButtons.Left)
            {
                _isDragging = true;
                _dragStartScreen = Cursor.Position;
                _currentMouseScreen = _dragStartScreen;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            _currentMouseScreen = Cursor.Position;
            if (!_isDragging)
            {
                UpdateAutoHighlight();
            }
            Invalidate();
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _isDragging)
            {
                _isDragging = false;
                _currentMouseScreen = Cursor.Position;

                Rectangle dragRect = GetNormalizedRect(_dragStartScreen, _currentMouseScreen);
                if (dragRect.Width >= 6 || dragRect.Height >= 6)
                {
                    SelectedRegion = Rectangle.Intersect(_virtualBounds, dragRect);
                }
                else
                {
                    // Simple clic : on capture exactement ce qui était surligné
                    // (zone interne ou fenêtre complète) à l'endroit du clic.
                    _currentMouseScreen = _dragStartScreen;
                    UpdateAutoHighlight();
                    if (!_highlightedRectScreen.IsEmpty)
                    {
                        SelectedRegion = Rectangle.Intersect(_virtualBounds, _highlightedRectScreen);
                    }
                }

                if (SelectedRegion.Width > 0 && SelectedRegion.Height > 0)
                {
                    DialogResult = DialogResult.OK;
                }
                else
                {
                    DialogResult = DialogResult.Cancel;
                }
                Close();
                return;
            }
            base.OnMouseUp(e);
        }

        private Native.WindowInfo FindWindowAt(Point pt)
        {
            // _windows est classée du premier plan vers l'arrière-plan : la première
            // fenêtre qui contient le point est celle qui est réellement visible à cet endroit.
            for (int i = 0; i < _windows.Count; i++)
            {
                if (_windows[i].Bounds.Contains(pt)) return _windows[i];
            }
            return null;
        }

        private static Rectangle FindSmallestChildAt(Native.WindowInfo win, Point pt)
        {
            Rectangle best = Rectangle.Empty;
            long bestArea = long.MaxValue;
            for (int i = 0; i < win.Children.Count; i++)
            {
                Rectangle r = win.Children[i];
                if (!r.Contains(pt)) continue;
                long area = (long)r.Width * r.Height;
                if (area < bestArea)
                {
                    bestArea = area;
                    best = r;
                }
            }
            return best;
        }

        private void UpdateAutoHighlight()
        {
            Point pt = _currentMouseScreen;
            _isFullWindowMode = false;

            Native.WindowInfo win = FindWindowAt(pt);
            if (win == null)
            {
                _highlightedRectScreen = Screen.FromPoint(pt).Bounds;
                return;
            }

            // Barre de titre et boutons système : fenêtre complète.
            // Ailleurs : la plus petite zone interne sous le curseur (liste de fichiers, volet de navigation...).
            if (!Native.IsCaptionHit(win.Handle, pt))
            {
                Rectangle child = FindSmallestChildAt(win, pt);
                if (!child.IsEmpty)
                {
                    _highlightedRectScreen = child;
                    return;
                }
            }

            _highlightedRectScreen = win.Bounds;
            _isFullWindowMode = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;

            // Dimensions de la capture en pixels : la zone dessinée correspond exactement à l'écran figé.
            int imgW = _frozenScreen.Width;
            int imgH = _frozenScreen.Height;

            // DrawImage avec rectangle source/destination explicite : DrawImageUnscaled tiendrait compte
            // de la résolution (DPI) enregistrée dans l'image et pourrait la redimensionner.
            g.DrawImage(_frozenScreen, new Rectangle(0, 0, imgW, imgH), 0, 0, imgW, imgH, GraphicsUnit.Pixel);

            using (var dimBrush = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
            {
                g.FillRectangle(dimBrush, 0, 0, imgW, imgH);
            }

            Rectangle activeScreenRect = _isDragging
                ? GetNormalizedRect(_dragStartScreen, _currentMouseScreen)
                : _highlightedRectScreen;

            if (activeScreenRect.Width > 0 && activeScreenRect.Height > 0)
            {
                Rectangle localRect = new Rectangle(
                    activeScreenRect.X - _virtualBounds.X,
                    activeScreenRect.Y - _virtualBounds.Y,
                    activeScreenRect.Width,
                    activeScreenRect.Height);

                localRect = Rectangle.Intersect(new Rectangle(0, 0, imgW, imgH), localRect);

                if (localRect.Width > 0 && localRect.Height > 0)
                {
                    g.DrawImage(_frozenScreen, localRect, localRect, GraphicsUnit.Pixel);

                    Color borderColor = _isDragging
                        ? Color.FromArgb(0, 180, 255)
                        : (_isFullWindowMode ? Color.FromArgb(60, 210, 110) : Color.FromArgb(255, 140, 0));

                    using (var pen = new Pen(borderColor, 2f))
                    {
                        g.DrawRectangle(pen, localRect.X, localRect.Y, localRect.Width - 1, localRect.Height - 1);
                    }

                    string modeText = _isDragging
                        ? "Zone manuelle"
                        : (_isFullWindowMode ? "Fenêtre (clic)" : "Zone (clic)");
                    string label = localRect.Width + " × " + localRect.Height + "  (" + modeText + ")";
                    SizeF txtSize = g.MeasureString(label, _hudFont);
                    int badgeW = (int)txtSize.Width + 14;
                    int badgeH = (int)txtSize.Height + 6;
                    int bx = localRect.X;
                    int by = localRect.Y - badgeH - 4;
                    if (by < 4) by = localRect.Y + 4;
                    if (bx + badgeW > imgW - 4) bx = imgW - badgeW - 4;

                    using (var bg = new SolidBrush(Color.FromArgb(215, 20, 24, 30)))
                    using (var fg = new SolidBrush(Color.White))
                    {
                        g.FillRectangle(bg, bx, by, badgeW, badgeH);
                        g.DrawString(label, _hudFont, fg, bx + 7, by + 3);
                    }
                }
            }

            Rectangle primary = Screen.PrimaryScreen.Bounds;
            int px = primary.X - _virtualBounds.X + 16;
            int py = primary.Y - _virtualBounds.Y + 14;
            string hint = "Glisser = zone libre  |  Clic = zone ou fenêtre survolée  |  2e " + _captureHotkeyLabel + " = plein écran  |  Échap = annuler";
            SizeF hs = g.MeasureString(hint, _hintFont);
            using (var bg = new SolidBrush(Color.FromArgb(210, 20, 24, 30)))
            using (var fg = new SolidBrush(Color.FromArgb(235, 240, 245)))
            {
                g.FillRectangle(bg, px, py, hs.Width + 16, hs.Height + 8);
                g.DrawString(hint, _hintFont, fg, px + 8, py + 4);
            }
        }

        private static Rectangle GetNormalizedRect(Point a, Point b)
        {
            int x1 = Math.Min(a.X, b.X);
            int y1 = Math.Min(a.Y, b.Y);
            int x2 = Math.Max(a.X, b.X);
            int y2 = Math.Max(a.Y, b.Y);
            return new Rectangle(x1, y1, x2 - x1, y2 - y1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _hudFont.Dispose();
                _hintFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

