using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SKeeper
{
    internal static class ScreenCapture
    {
        private const uint CF_DIB = 8;
        private const uint GMEM_MOVEABLE = 0x0002;
        private const uint BI_RGB = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll")]
        private static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr hMem);

        // Fenêtre propriétaire du presse-papiers (renseignée par TrayApp).
        // Avec OpenClipboard(NULL), EmptyClipboard met le propriétaire à NULL et
        // SetClipboardData échoue ensuite : le presse-papiers reste vide.
        public static IntPtr ClipboardOwner = IntPtr.Zero;

        // Enregistre une image dans le dossier temporaire (nettoyé après 1 jour) pour pouvoir
        // la joindre au presse-papiers quand elle n'existe pas encore sur le disque.
        public static string SaveTempPng(Bitmap bmp)
        {
            string dir = Path.Combine(Path.GetTempPath(), "SKeeper");
            Directory.CreateDirectory(dir);

            try
            {
                foreach (string old in Directory.GetFiles(dir, "*.png"))
                {
                    if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) File.Delete(old);
                }
            }
            catch { }

            return SavePng(bmp, dir);
        }

        // Détail de la dernière erreur de copie (vide si la dernière copie a réussi).
        public static string LastClipboardError = "";

        public static Rectangle GetVirtualScreenBounds()
        {
            return SystemInformation.VirtualScreen;
        }

        // Écran « actif » : celui qui contient le pointeur de la souris.
        // Screen.FromPoint s'appuie sur MonitorFromPoint : aucune API sensible.
        public static Rectangle GetActiveMonitorBounds()
        {
            Rectangle bounds = Screen.FromPoint(Cursor.Position).Bounds;
            Rectangle clipped = Rectangle.Intersect(bounds, GetVirtualScreenBounds());
            return clipped.Width > 0 && clipped.Height > 0 ? clipped : GetVirtualScreenBounds();
        }

        public static Bitmap CaptureVirtualScreen()
        {
            Rectangle bounds = GetVirtualScreenBounds();
            return CaptureRegion(bounds);
        }

        public static Bitmap CaptureRegion(Rectangle region)
        {
            if (region.Width <= 0 || region.Height <= 0)
                throw new ArgumentException("Région invalide.");

            var bmp = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(region.Left, region.Top, 0, 0, region.Size, CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        // Enregistre l'image en PNG sous un nom capture_AAAA-MM-JJ_HH-MM-SS[_n].png.
        // L'écriture se fait d'abord dans un fichier temporaire, renommé seulement à la fin :
        // un disque plein ou un plantage ne laisse jamais de PNG tronqué dans le dossier
        // (et la galerie ne voit jamais un fichier à moitié écrit).
        public static string SavePng(Bitmap bmp, string folder)
        {
            Directory.CreateDirectory(folder);
            string baseName = "capture_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture);
            string path = Path.Combine(folder, baseName + ".png");
            int idx = 1;
            while (File.Exists(path))
            {
                path = Path.Combine(folder, baseName + "_" + idx + ".png");
                idx++;
            }

            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                bmp.Save(tmp, ImageFormat.Png);
                File.Move(tmp, path);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
            return path;
        }

        // Supprime les restes de fichiers temporaires d'une écriture interrompue (plantage, coupure).
        public static void CleanupStaleTempFiles(string folder)
        {
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
                DateTime limit = DateTime.UtcNow.AddHours(-1);
                foreach (string f in Directory.GetFiles(folder, "capture_*.tmp"))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(f) < limit) File.Delete(f);
                    }
                    catch { }
                }
            }
            catch { }
        }

        // Charge une image sans garder le fichier verrouillé : on peut ensuite le modifier,
        // le remplacer ou le supprimer pendant qu'elle est affichée. Le fichier est ouvert en
        // partage complet pour ne pas gêner d'autres programmes (antivirus, synchronisation cloud...).
        public static Bitmap LoadBitmap(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (Image img = Image.FromStream(fs, false, true))
            {
                return new Bitmap(img);
            }
        }

        public static bool CopyImageToClipboard(Image img)
        {
            return CopyImageToClipboard(img, null);
        }

        // Copie l'image dans le presse-papiers. Si filePath est fourni, le fichier y est ajouté
        // aussi : c'est ce qui permet de coller dans l'Explorateur et sur le Bureau,
        // qui n'acceptent pas une image seule (Chrome, Paint, Word... prennent l'image).
        public static bool CopyImageToClipboard(Image img, string filePath)
        {
            LastClipboardError = "";
            if (img == null)
            {
                LastClipboardError = "image vide";
                return false;
            }

            try
            {
                using (var srcBmp = new Bitmap(img.Width, img.Height, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(srcBmp))
                    {
                        g.Clear(Color.White);
                        g.DrawImage(img, 0, 0, img.Width, img.Height);
                    }

                    // 1) Méthode standard WinForms
                    string errWinForms = TrySetClipboardWinForms(srcBmp, filePath);
                    if (errWinForms == null) return true;

                    // 2) Méthode native (DIB 24 bits, fenêtre propriétaire valide)
                    string errNative = TrySetClipboardDib(srcBmp);
                    if (errNative == null) return true;

                    LastClipboardError = "WinForms (" + errWinForms + ") ; natif (" + errNative + ")";
                    return false;
                }
            }
            catch (Exception ex)
            {
                LastClipboardError = ex.GetType().Name + " : " + ex.Message;
                return false;
            }
        }

        // Copie plusieurs captures d'un coup, sous forme de fichiers (comme une copie depuis
        // l'Explorateur) : le presse-papiers ne peut contenir qu'une seule image à la fois.
        public static bool CopyFilesToClipboard(string[] paths)
        {
            LastClipboardError = "";
            try
            {
                var data = new DataObject();
                data.SetData(DataFormats.FileDrop, paths);
                data.SetData("Preferred DropEffect", new MemoryStream(new byte[] { 1, 0, 0, 0 })); // copier
                Clipboard.SetDataObject(data, true, 10, 100);
                return true;
            }
            catch (Exception ex)
            {
                LastClipboardError = ex.GetType().Name + " : " + ex.Message;
                return false;
            }
        }

        // Renvoie null en cas de succès, sinon la description de l'erreur.
        private static string TrySetClipboardWinForms(Bitmap bmp, string filePath)
        {
            try
            {
                var data = new DataObject();
                data.SetImage(bmp);

                if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                {
                    data.SetData(DataFormats.FileDrop, new string[] { filePath });
                    // "Copier" (et non "Déplacer") lors du collage dans l'Explorateur
                    data.SetData("Preferred DropEffect", new MemoryStream(new byte[] { 1, 0, 0, 0 }));
                }

                Clipboard.SetDataObject(data, true, 10, 100);

                if (Clipboard.ContainsImage()) return null;
                return "image absente après la copie";
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + " " + ex.Message;
            }
        }

        // Renvoie null en cas de succès, sinon la description de l'erreur.
        private static string TrySetClipboardDib(Bitmap bmp24)
        {
            if (ClipboardOwner == IntPtr.Zero) return "fenêtre propriétaire non définie";

            IntPtr hDib = CreateDib24Handle(bmp24);
            if (hDib == IntPtr.Zero) return "allocation du DIB impossible";

            bool done = false;
            string lastError = "inconnue";

            for (int attempt = 0; attempt < 10 && !done; attempt++)
            {
                if (!OpenClipboard(ClipboardOwner))
                {
                    lastError = "OpenClipboard erreur " + Marshal.GetLastWin32Error();
                    System.Threading.Thread.Sleep(30);
                    continue;
                }

                try
                {
                    if (!EmptyClipboard())
                    {
                        lastError = "EmptyClipboard erreur " + Marshal.GetLastWin32Error();
                    }
                    else if (SetClipboardData(CF_DIB, hDib) == IntPtr.Zero)
                    {
                        lastError = "SetClipboardData erreur " + Marshal.GetLastWin32Error();
                    }
                    else
                    {
                        // Le presse-papiers est maintenant propriétaire de hDib.
                        done = true;
                    }
                }
                finally
                {
                    CloseClipboard();
                }

                if (!done) System.Threading.Thread.Sleep(30);
            }

            if (!done)
            {
                GlobalFree(hDib);
                return lastError;
            }

            return IsClipboardFormatAvailable(CF_DIB) ? null : "DIB absent après la copie";
        }

        private static IntPtr CreateDib24Handle(Bitmap bmp)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            int dibStride = ((w * 24 + 31) / 32) * 4;
            int pixelBytesSize = dibStride * h;
            int headerSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            int totalSize = headerSize + pixelBytesSize;

            IntPtr hMem = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)totalSize);
            if (hMem == IntPtr.Zero) return IntPtr.Zero;

            IntPtr ptr = GlobalLock(hMem);
            if (ptr == IntPtr.Zero)
            {
                GlobalFree(hMem);
                return IntPtr.Zero;
            }

            try
            {
                var hdr = new BITMAPINFOHEADER
                {
                    biSize = (uint)headerSize,
                    biWidth = w,
                    biHeight = h, // DIB "bottom-up" : le format le plus largement accepté au collage
                    biPlanes = 1,
                    biBitCount = 24,
                    biCompression = BI_RGB,
                    biSizeImage = (uint)pixelBytesSize
                };
                Marshal.StructureToPtr(hdr, ptr, false);

                var rect = new Rectangle(0, 0, w, h);
                BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try
                {
                    IntPtr dstPixels = new IntPtr(ptr.ToInt64() + headerSize);
                    int copyLen = Math.Min(Math.Abs(data.Stride), dibStride);
                    byte[] row = new byte[copyLen];
                    for (int y = 0; y < h; y++)
                    {
                        IntPtr srcRow = new IntPtr(data.Scan0.ToInt64() + y * data.Stride);
                        IntPtr dstRow = new IntPtr(dstPixels.ToInt64() + (long)(h - 1 - y) * dibStride);
                        Marshal.Copy(srcRow, row, 0, copyLen);
                        Marshal.Copy(row, 0, dstRow, copyLen);
                    }
                }
                finally
                {
                    bmp.UnlockBits(data);
                }
            }
            finally
            {
                GlobalUnlock(hMem);
            }

            return hMem;
        }
    }
}

