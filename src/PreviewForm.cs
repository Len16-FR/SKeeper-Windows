using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace SKeeper
{
    // Aperçu agrandi d'une capture, affiché à côté de la galerie quand le curseur reste dessus.
    // Simple fenêtre d'affichage : elle ne prend jamais le focus et laisse passer les clics.
    internal sealed class PreviewForm : Form
    {
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WM_NCHITTEST = 0x0084;
        private const int HTTRANSPARENT = -1;

        private const int Frame = 6;            // marge autour de l'image
        private const int CaptionHeight = 24;
        private const int Gap = 8;              // espace entre la galerie et l'aperçu
        private const int MinSideSpace = 300;   // en dessous, l'aperçu passe au-dessus de la galerie

        private readonly Font _font;
        private Bitmap _image;
        private string _caption = "";

        public PreviewForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(28, 30, 36);
            _font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST)
            {
                m.Result = new IntPtr(HTTRANSPARENT);
                return;
            }
            base.WndProc(ref m);
        }

        // Taille maximale de l'image pour une galerie placée en 'gallery' (coordonnées écran).
        public static Size MaxImageSize(Rectangle gallery)
        {
            Rectangle wa = Screen.FromRectangle(gallery).WorkingArea;
            int side = Math.Max(gallery.Left - wa.Left, wa.Right - gallery.Right) - 2 * Gap;
            int w = wa.Width * 2 / 5;
            if (side >= MinSideSpace) w = Math.Min(w, side);
            return new Size(
                Math.Max(1, w - 2 * Frame),
                Math.Max(1, wa.Height / 2 - 2 * Frame - CaptionHeight));
        }

        // Charge la capture à la taille de l'aperçu (appelable hors du thread d'interface).
        // Les grandes captures sont réduites ; les petites restent à 100 %, ou sont agrandies
        // juste assez pour rester plus lisibles que leur miniature.
        public static Bitmap LoadScaled(string path, Size max, out Size original)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (Image src = Image.FromStream(fs, false, false))
            {
                original = src.Size;

                double larger = Math.Min(
                    2.0 * ThumbnailCache.ThumbWidth / src.Width,
                    2.0 * ThumbnailCache.ThumbHeight / src.Height);
                double fit = Math.Min((double)max.Width / src.Width, (double)max.Height / src.Height);
                double ratio = Math.Min(fit, Math.Max(1.0, larger));

                int w = Math.Max(1, (int)(src.Width * ratio));
                int h = Math.Max(1, (int)(src.Height * ratio));
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                try
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    using (var ia = new ImageAttributes())
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        ia.SetWrapMode(WrapMode.TileFlipXY); // évite le liseré clair sur les bords
                        g.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                    }
                    return bmp;
                }
                catch
                {
                    bmp.Dispose();
                    throw;
                }
            }
        }

        // Affiche l'image (dont la fenêtre prend possession) à côté de la galerie, à hauteur de la capture.
        public void ShowImage(Form gallery, Rectangle cell, Bitmap image, string caption)
        {
            ReleaseImage();
            _image = image;
            _caption = caption;

            int textWidth = TextRenderer.MeasureText(caption, _font).Width + 2 * Frame;
            int maxWidth = MaxImageSize(gallery.Bounds).Width + 2 * Frame;
            int width = Math.Max(image.Width + 2 * Frame, Math.Min(textWidth, maxWidth));
            int height = image.Height + 2 * Frame + CaptionHeight;

            Bounds = Place(gallery.Bounds, cell, new Size(width, height));
            Invalidate();
            if (!Visible) Show(gallery);
        }

        private static Rectangle Place(Rectangle gallery, Rectangle cell, Size size)
        {
            Rectangle wa = Screen.FromRectangle(gallery).WorkingArea;
            int left = gallery.Left - wa.Left;
            int right = wa.Right - gallery.Right;

            int x;
            if (Math.Max(left, right) >= size.Width + Gap)
            {
                x = left >= right ? gallery.Left - Gap - size.Width : gallery.Right + Gap;
            }
            else
            {
                // Pas assez de place à côté : par-dessus la galerie, sans couvrir la capture survolée.
                bool toLeft = cell.Left - wa.Left >= wa.Right - cell.Right;
                x = toLeft ? cell.Left - Gap - size.Width : cell.Right + Gap;
            }
            int y = cell.Top + (cell.Height - size.Height) / 2;

            x = Math.Max(wa.Left, Math.Min(x, wa.Right - size.Width));
            y = Math.Max(wa.Top, Math.Min(y, wa.Bottom - size.Height));
            return new Rectangle(new Point(x, y), size);
        }

        public void HideImage()
        {
            if (Visible) Hide();
            ReleaseImage(); // rien ne reste en mémoire quand l'aperçu est fermé
        }

        private void ReleaseImage()
        {
            if (_image != null) _image.Dispose();
            _image = null;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (var pen = new Pen(Color.FromArgb(0, 120, 215)))
            {
                g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            }
            if (_image == null) return;

            g.DrawImage(_image, new Rectangle((ClientSize.Width - _image.Width) / 2, Frame, _image.Width, _image.Height));

            var textRect = new Rectangle(Frame, ClientSize.Height - CaptionHeight - 2, ClientSize.Width - 2 * Frame, CaptionHeight);
            TextRenderer.DrawText(g, _caption, _font, textRect, Color.Silver,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                ReleaseImage();
                _font.Dispose();
            }
        }
    }
}
