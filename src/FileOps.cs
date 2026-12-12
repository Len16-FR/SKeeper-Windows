using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace SKeeper
{
    // Opérations sur les fichiers qui touchent au shell Windows : corbeille, Explorateur.
    internal static class FileOps
    {
        private const uint FO_DELETE = 0x0003;
        private const ushort FOF_SILENT = 0x0004;
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_ALLOWUNDO = 0x0040;
        private const ushort FOF_NOERRORUI = 0x0400;

        // SHFILEOPSTRUCT est compactée (Pack = 1) en 32 bits et alignée normalement en 64 bits :
        // deux déclarations, choisies à l'exécution selon la taille d'un pointeur.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT64
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
        private struct SHFILEOPSTRUCT32
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
        private static extern int SHFileOperation64(ref SHFILEOPSTRUCT64 lpFileOp);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
        private static extern int SHFileOperation32(ref SHFILEOPSTRUCT32 lpFileOp);

        // Envoie un fichier à la corbeille, sans aucune fenêtre. Renvoie true si le fichier n'existe
        // plus après l'opération. Si la corbeille est désactivée pour le lecteur (réglage Windows
        // « Ne pas déplacer les fichiers vers la corbeille »), Windows supprime le fichier définitivement.
        public static bool MoveToRecycleBin(string path, out string error)
        {
            error = null;
            try
            {
                if (string.IsNullOrEmpty(path)) { error = "chemin vide"; return false; }

                string full = Path.GetFullPath(path);
                if (!File.Exists(full)) return true; // rien à faire

                // pFrom doit se terminer par DEUX caractères nuls : le marshaler en ajoute un.
                string from = full + "\0";
                ushort flags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT);

                int result;
                int aborted;
                if (IntPtr.Size == 8)
                {
                    var op = new SHFILEOPSTRUCT64 { wFunc = FO_DELETE, pFrom = from, fFlags = flags };
                    result = SHFileOperation64(ref op);
                    aborted = op.fAnyOperationsAborted;
                }
                else
                {
                    var op = new SHFILEOPSTRUCT32 { wFunc = FO_DELETE, pFrom = from, fFlags = flags };
                    result = SHFileOperation32(ref op);
                    aborted = op.fAnyOperationsAborted;
                }

                if (result != 0) { error = "code Windows 0x" + result.ToString("X"); return false; }
                if (aborted != 0) { error = "opération annulée"; return false; }
                if (File.Exists(full)) { error = "le fichier est toujours présent"; return false; }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        // La corbeille Windows n'existe que sur les disques locaux fixes : sur un lecteur réseau
        // ou amovible (clé USB), la suppression par le shell est définitive.
        public static bool IsRecycleBinAvailable(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return false;
                string root = Path.GetPathRoot(Path.GetFullPath(path));
                if (string.IsNullOrEmpty(root) || root.StartsWith("\\\\", StringComparison.Ordinal)) return false;
                return new DriveInfo(root).DriveType == DriveType.Fixed;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryOpenFolder(string folder, out string error)
        {
            error = null;
            try
            {
                Directory.CreateDirectory(folder);
                Process.Start("explorer.exe", "\"" + folder + "\"");
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static void RevealFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    Process.Start("explorer.exe", "/select,\"" + path + "\"");
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Ouverture dans l'Explorateur", ex);
            }
        }
    }
}
