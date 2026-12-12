using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace SKeeper
{
    // Cache disque des miniatures de la galerie : <dossier de captures>\.thumbs\
    //
    // - Une miniature par capture, nommée d'après la capture ET sa date de modification + sa taille :
    //   si la capture est modifiée (éditeur) ou remplacée, l'ancienne miniature n'est plus utilisée.
    // - Le dossier est masqué et peut être supprimé à tout moment : tout est reconstruit à la demande.
    // - Rien ici ne peut échouer bruyamment : un cache inutilisable (disque en lecture seule...)
    //   se traduit simplement par des miniatures recalculées à chaque ouverture.
    internal static class ThumbnailCache
    {
        public const int ThumbWidth = 180;
        public const int ThumbHeight = 112;
        public const string FolderName = ".thumbs";

        // capture_....png.<ticks hexa>-<taille hexa>.180x112.png
        private static readonly Regex ThumbNameRegex = new Regex(
            @"^capture_.+\.png\.[0-9a-f]+-[0-9a-f]+\.[0-9]+x[0-9]+\.png\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string CacheDir(string saveFolder)
        {
            return Path.Combine(saveFolder, FolderName);
        }

        public static string ThumbFileName(CaptureEntry e)
        {
            return e.Name
                + "." + e.LastWriteUtc.Ticks.ToString("x", CultureInfo.InvariantCulture)
                + "-" + e.Length.ToString("x", CultureInfo.InvariantCulture)
                + "." + ThumbWidth + "x" + ThumbHeight + ".png";
        }

        // Renvoie la miniature de la capture (à libérer par l'appelant), ou null si l'image est illisible.
        public static Bitmap GetOrCreate(string saveFolder, CaptureEntry e)
        {
            string dir = CacheDir(saveFolder);
            string thumbPath = Path.Combine(dir, ThumbFileName(e));

            if (File.Exists(thumbPath))
            {
                try
                {
                    return ScreenCapture.LoadBitmap(thumbPath);
                }
                catch
                {
                    // miniature corrompue : on la refait
                    try { File.Delete(thumbPath); } catch { }
                }
            }

            Bitmap thumb;
            try
            {
                using (var fs = new FileStream(e.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (Image src = Image.FromStream(fs, false, false))
                {
                    thumb = Build(src);
                }
            }
            catch
            {
                return null; // fichier disparu, en cours d'écriture ou pas une image valide
            }

            TrySave(dir, thumbPath, thumb);
            return thumb;
        }

        // Dessine l'image dans une vignette de taille fixe, centrée, sur fond sombre.
        public static Bitmap Build(Image src)
        {
            int w = ThumbWidth;
            int h = ThumbHeight;
            var canvas = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.Clear(Color.FromArgb(40, 43, 50));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                if (src.Width > 0 && src.Height > 0)
                {
                    float ratio = Math.Min((float)(w - 8) / src.Width, (float)(h - 8) / src.Height);
                    int nw = Math.Max(1, (int)(src.Width * ratio));
                    int nh = Math.Max(1, (int)(src.Height * ratio));
                    int nx = (w - nw) / 2;
                    int ny = (h - nh) / 2;

                    using (var ia = new ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY); // évite le liseré clair sur les bords
                        g.DrawImage(src, new Rectangle(nx, ny, nw, nh), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                    }
                }

                using (var pen = new Pen(Color.FromArgb(75, 80, 92)))
                {
                    g.DrawRectangle(pen, 0, 0, w - 1, h - 1);
                }
            }
            return canvas;
        }

        private static void TrySave(string dir, string thumbPath, Bitmap thumb)
        {
            string tmp = null;
            try
            {
                if (!Directory.Exists(dir))
                {
                    DirectoryInfo di = Directory.CreateDirectory(dir);
                    try { di.Attributes |= FileAttributes.Hidden; } catch { }
                }

                // Nom unique : deux chargements simultanés ne s'écrasent jamais.
                tmp = thumbPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                thumb.Save(tmp, ImageFormat.Png);

                if (File.Exists(thumbPath))
                {
                    File.Delete(tmp); // déjà créée entre-temps
                }
                else
                {
                    File.Move(tmp, thumbPath);
                }
            }
            catch
            {
                try { if (tmp != null && File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        // Supprime les miniatures dont la capture n'existe plus (ou a changé).
        // 'captures' doit être la liste COMPLÈTE des captures du dossier (pas seulement celles affichées).
        public static void Prune(string saveFolder, IList<CaptureEntry> captures)
        {
            try
            {
                string dir = CacheDir(saveFolder);
                if (!Directory.Exists(dir)) return;

                var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (CaptureEntry e in captures) expected.Add(ThumbFileName(e));

                DateTime tmpLimit = DateTime.UtcNow.AddHours(-1);
                foreach (string f in Directory.GetFiles(dir))
                {
                    try
                    {
                        string name = Path.GetFileName(f);
                        if (ThumbNameRegex.IsMatch(name))
                        {
                            if (!expected.Contains(name)) File.Delete(f);
                        }
                        else if (name.StartsWith("capture_", StringComparison.OrdinalIgnoreCase)
                              && name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                              && File.GetLastWriteTimeUtc(f) < tmpLimit)
                        {
                            File.Delete(f);
                        }
                        // tout autre fichier est laissé tel quel : on ne touche qu'à ce que SKeeper a créé
                    }
                    catch { }
                }
            }
            catch { }
        }

        // Supprime les miniatures d'une capture précise (après sa suppression).
        public static void RemoveFor(string saveFolder, string captureName)
        {
            try
            {
                string dir = CacheDir(saveFolder);
                if (!Directory.Exists(dir) || !Settings.IsCaptureFileName(captureName)) return;

                foreach (string f in Directory.GetFiles(dir, captureName + ".*"))
                {
                    try
                    {
                        if (ThumbNameRegex.IsMatch(Path.GetFileName(f))) File.Delete(f);
                    }
                    catch { }
                }
            }
            catch { }
        }
    }
}
