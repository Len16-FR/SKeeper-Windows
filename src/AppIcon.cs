using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace SKeeper
{
    internal static class AppIcon
    {
        // Ressource embarquée par build.cmd (assets\SKeeper.ico)
        private const string ResourceName = "SKeeper.icon.ico";

        private static Icon _windowIcon;
        private static bool _windowIconLoaded;

        // Icône complète (toutes les tailles du .ico) pour les fenêtres :
        // barre de titre, barre des tâches, Alt+Tab. Partagée : ne pas la libérer.
        public static Icon ForWindows()
        {
            if (_windowIconLoaded) return _windowIcon;
            _windowIconLoaded = true;

            try
            {
                using (Stream s = typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName))
                {
                    if (s != null)
                    {
                        _windowIcon = new Icon(s);
                        return _windowIcon;
                    }
                }
            }
            catch { }

            try
            {
                _windowIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }

            if (_windowIcon == null) _windowIcon = Generated();
            return _windowIcon;
        }

        // Icône de la zone de notification, à la taille exacte attendue par Windows.
        // L'appelant en est propriétaire (il doit la libérer).
        public static Icon ForTray()
        {
            Icon sized = Sized(SystemInformation.SmallIconSize.Width);
            if (sized != null) return sized;

            try
            {
                Icon associated = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (associated != null) return associated;
            }
            catch { }

            return Generated();
        }

        // Icône à une taille précise (le .ico contient plusieurs tailles : on prend la plus adaptée).
        // Renvoie null si la ressource est absente. L'appelant en est propriétaire.
        public static Icon Sized(int size)
        {
            try
            {
                using (Stream s = typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName))
                {
                    if (s != null) return new Icon(s, size, size);
                }
            }
            catch { }
            return null;
        }

        // Dernier recours si le .ico n'est pas embarqué : une icône dessinée.
        private static Icon Generated()
        {
            using (var bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (var bg = new SolidBrush(Color.FromArgb(0, 120, 215)))
                {
                    g.FillRectangle(bg, 2, 2, 28, 28);
                }
                using (var pen = new Pen(Color.White, 2.2f))
                {
                    g.DrawRectangle(pen, 7, 9, 18, 14);
                    g.DrawEllipse(pen, 13, 13, 6, 6);
                }

                // Icon.FromHandle ne possède pas le handle : on en fait une copie autonome
                // puis on libère le handle d'origine (sinon il fuit).
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    try { Native.DestroyIcon(hIcon); } catch { }
                }
            }
        }
    }
}
