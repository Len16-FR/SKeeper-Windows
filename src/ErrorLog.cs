using System;
using System.IO;
using System.Text;

namespace SKeeper
{
    // Journal d'erreurs local (%LOCALAPPDATA%\SKeeper\SKeeper.log), jamais envoyé nulle part.
    // Ne lève jamais d'exception : un souci de journal ne doit pas aggraver un autre problème.
    internal static class ErrorLog
    {
        private const long MaxBytes = 256 * 1024;
        private static readonly object Sync = new object();

        public static string FilePath
        {
            get { return Path.Combine(Settings.ConfigDir, "SKeeper.log"); }
        }

        public static void Write(string context, Exception ex)
        {
            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(Settings.ConfigDir);
                    string path = FilePath;

                    try
                    {
                        var fi = new FileInfo(path);
                        if (fi.Exists && fi.Length > MaxBytes) File.Delete(path); // on repart d'un fichier vide
                    }
                    catch { }

                    var sb = new StringBuilder();
                    sb.AppendLine("[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + context);
                    if (ex != null) sb.AppendLine(ex.ToString());
                    sb.AppendLine();
                    File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
                }
            }
            catch { }
        }
    }
}
