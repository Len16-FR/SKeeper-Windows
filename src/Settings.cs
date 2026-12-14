using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SKeeper
{
    // Une capture présente dans le dossier (informations lues une seule fois sur le disque).
    internal sealed class CaptureEntry
    {
        public string FullPath { get; set; }
        public string Name { get; set; }
        public DateTime LastWriteUtc { get; set; }
        public long Length { get; set; }
    }

    internal sealed class Settings
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "SKeeper";

        public const int GalleryMaxItemsLimit = 5000;
        public const int MaxKeptFilesLimit = 100000;
        public const int RetentionDaysLimit = 3650;

        // Seuls les fichiers créés par SKeeper (capture_AAAA-MM-JJ_HH-MM-SS[_n].png) sont concernés
        // par la rétention et la galerie. Tout le reste du dossier est ignoré, jamais touché.
        private static readonly Regex CaptureNameRegex = new Regex(
            @"^capture_[0-9]{4}-[0-9]{2}-[0-9]{2}_[0-9]{2}-[0-9]{2}-[0-9]{2}(_[0-9]+)?\.png\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex CaptureTimeRegex = new Regex(
            @"^capture_([0-9]{4})-([0-9]{2})-([0-9]{2})_([0-9]{2})-([0-9]{2})-([0-9]{2})(?:_([0-9]+))?\.png\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public string SaveFolder { get; set; }
        public bool CopyToClipboard { get; set; }
        public bool OpenEditorAfterCapture { get; set; }
        public bool IncludeChildControls { get; set; }
        public bool StartWithWindows { get; set; }
        // Plein écran : uniquement l'écran sous la souris (sinon tous les écrans).
        public bool FullScreenActiveMonitorOnly { get; set; }
        // Nombre maximal de captures conservées sur le disque (0 = illimité).
        public int MaxKeptFiles { get; set; }
        // Durée de conservation en jours (0 = illimitée).
        public int RetentionDays { get; set; }
        // Nombre maximal de captures affichées dans la galerie (ne supprime rien).
        public int GalleryMaxItems { get; set; }
        public Rectangle LastRegion { get; set; }

        public bool UsePrintScreenForCapture { get; set; }

        public uint CaptureModifiers { get; set; }
        public Keys CaptureKey { get; set; }

        public uint RepeatModifiers { get; set; }
        public Keys RepeatKey { get; set; }

        public uint GalleryModifiers { get; set; }
        public Keys GalleryKey { get; set; }

        public static string ConfigDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SKeeper");
            }
        }

        public static string ConfigFilePath
        {
            get { return Path.Combine(ConfigDir, "SKeeper.ini"); }
        }

        public Settings()
        {
            string pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            SaveFolder = Path.Combine(pics, "SKeeper");
            CopyToClipboard = true;
            OpenEditorAfterCapture = false;
            IncludeChildControls = true;
            StartWithWindows = false;
            FullScreenActiveMonitorOnly = false;
            MaxKeptFiles = 0;      // 0 = illimité : rien n'est supprimé tant que l'utilisateur ne le demande pas
            RetentionDays = 0;     // 0 = aucune expiration par durée
            GalleryMaxItems = 5000;
            LastRegion = Rectangle.Empty;

            UsePrintScreenForCapture = false;

            CaptureModifiers = 2 | 1; // Ctrl + Alt
            CaptureKey = Keys.P;

            RepeatModifiers = 2 | 4; // Ctrl + Shift
            RepeatKey = Keys.R;

            GalleryModifiers = 2 | 4; // Ctrl + Shift
            GalleryKey = Keys.G;
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (File.Exists(ConfigFilePath))
                {
                    foreach (string rawLine in File.ReadAllLines(ConfigFilePath, Encoding.UTF8))
                    {
                        string line = rawLine.Trim();
                        if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = line.Substring(0, eq).Trim();
                        string v = line.Substring(eq + 1).Trim();

                        switch (k)
                        {
                            case "SaveFolder":
                                if (!string.IsNullOrEmpty(v) && Path.IsPathRooted(v)) s.SaveFolder = v;
                                break;
                            case "CopyToClipboard":
                                s.CopyToClipboard = ParseBool(v, s.CopyToClipboard);
                                break;
                            case "OpenEditorAfterCapture":
                                s.OpenEditorAfterCapture = ParseBool(v, s.OpenEditorAfterCapture);
                                break;
                            case "IncludeChildControls":
                                s.IncludeChildControls = ParseBool(v, s.IncludeChildControls);
                                break;
                            case "FullScreenActiveMonitorOnly":
                                s.FullScreenActiveMonitorOnly = ParseBool(v, s.FullScreenActiveMonitorOnly);
                                break;
                            case "StartWithWindows":
                                s.StartWithWindows = ParseBool(v, s.StartWithWindows);
                                break;
                            // L'ancienne clé "MaxGalleryItems" (valeur 60 par défaut, qui servait à la fois
                            // à la galerie et à la purge) est volontairement ignorée : la reprendre
                            // supprimerait des captures d'utilisateurs qui n'ont jamais demandé de purge.
                            case "MaxKeptFiles":
                                int kept;
                                if (int.TryParse(v, out kept) && kept >= 0 && kept <= MaxKeptFilesLimit) s.MaxKeptFiles = kept;
                                break;
                            case "RetentionDays":
                                int days;
                                if (int.TryParse(v, out days) && days >= 0 && days <= RetentionDaysLimit) s.RetentionDays = days;
                                break;
                            case "GalleryMaxItems":
                                int gal;
                                if (int.TryParse(v, out gal) && gal >= 1 && gal <= GalleryMaxItemsLimit) s.GalleryMaxItems = gal;
                                break;
                            case "LastRegion":
                                s.LastRegion = ParseRect(v);
                                break;
                            case "UsePrintScreenForCapture":
                                s.UsePrintScreenForCapture = ParseBool(v, s.UsePrintScreenForCapture);
                                break;
                            case "CaptureModifiers":
                                uint cm; if (uint.TryParse(v, out cm)) s.CaptureModifiers = cm;
                                break;
                            case "CaptureKey":
                                Keys ck; if (Enum.TryParse(v, true, out ck)) s.CaptureKey = ck;
                                break;
                            case "RepeatModifiers":
                                uint rpm; if (uint.TryParse(v, out rpm)) s.RepeatModifiers = rpm;
                                break;
                            case "RepeatKey":
                                Keys rpk; if (Enum.TryParse(v, true, out rpk)) s.RepeatKey = rpk;
                                break;
                            case "GalleryModifiers":
                                uint gm; if (uint.TryParse(v, out gm)) s.GalleryModifiers = gm;
                                break;
                            case "GalleryKey":
                                Keys gk; if (Enum.TryParse(v, true, out gk)) s.GalleryKey = gk;
                                break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Lecture de la configuration", ex);
            }

            // La clé de démarrage Windows fait foi : elle peut avoir été modifiée en dehors de SKeeper.
            s.StartWithWindows = IsStartupRegistered();
            return s;
        }

        public static bool IsStartupRegistered()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(RunValueName);
                    return val != null && !string.IsNullOrWhiteSpace(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        // Modifie la clé Run utilisateur uniquement lors d'une action explicite (case cochée/décochée).
        public static bool SetStartupEnabled(bool enable, out string errorMessage)
        {
            errorMessage = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true))
                {
                    if (key == null)
                    {
                        errorMessage = "Impossible d'ouvrir la clé de démarrage utilisateur.";
                        return false;
                    }

                    if (enable)
                    {
                        string exePath = Application.ExecutablePath;
                        key.SetValue(RunValueName, "\"" + exePath + "\"");
                    }
                    else
                    {
                        if (key.GetValue(RunValueName) != null)
                        {
                            key.DeleteValue(RunValueName, false);
                        }
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        public bool Save()
        {
            try
            {
                Directory.CreateDirectory(ConfigDir);
                var sb = new StringBuilder();
                sb.AppendLine("# Configuration SKeeper");
                sb.AppendLine("SaveFolder=" + SaveFolder);
                sb.AppendLine("CopyToClipboard=" + (CopyToClipboard ? "1" : "0"));
                sb.AppendLine("OpenEditorAfterCapture=" + (OpenEditorAfterCapture ? "1" : "0"));
                sb.AppendLine("IncludeChildControls=" + (IncludeChildControls ? "1" : "0"));
                sb.AppendLine("StartWithWindows=" + (StartWithWindows ? "1" : "0"));
                sb.AppendLine("FullScreenActiveMonitorOnly=" + (FullScreenActiveMonitorOnly ? "1" : "0"));
                sb.AppendLine("# 0 = illimité");
                sb.AppendLine("MaxKeptFiles=" + MaxKeptFiles);
                sb.AppendLine("RetentionDays=" + RetentionDays);
                sb.AppendLine("GalleryMaxItems=" + GalleryMaxItems);
                sb.AppendLine("LastRegion=" + FormatRect(LastRegion));
                sb.AppendLine("UsePrintScreenForCapture=" + (UsePrintScreenForCapture ? "1" : "0"));
                sb.AppendLine("CaptureModifiers=" + CaptureModifiers);
                sb.AppendLine("CaptureKey=" + CaptureKey);
                sb.AppendLine("RepeatModifiers=" + RepeatModifiers);
                sb.AppendLine("RepeatKey=" + RepeatKey);
                sb.AppendLine("GalleryModifiers=" + GalleryModifiers);
                sb.AppendLine("GalleryKey=" + GalleryKey);

                // Écriture dans un fichier temporaire puis remplacement : si l'écriture échoue
                // (disque plein...), l'ancienne configuration reste intacte.
                string tmp = ConfigFilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(ConfigFilePath))
                {
                    File.Replace(tmp, ConfigFilePath, null);
                }
                else
                {
                    File.Move(tmp, ConfigFilePath);
                }
                return true;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Enregistrement de la configuration", ex);
                return false;
            }
        }

        // ------------------------------------------------------------------
        // Captures du dossier et rétention
        // ------------------------------------------------------------------

        public static bool IsCaptureFileName(string fileName)
        {
            return !string.IsNullOrEmpty(fileName) && CaptureNameRegex.IsMatch(fileName);
        }

        // Libellé affiché sous une miniature : la date et l'heure de la capture, lues dans son nom
        // (la date de modification change quand on retouche l'image dans l'éditeur).
        // Si plusieurs captures ont été faites dans la même seconde, le numéro est ajouté : "(2)".
        // Si le nom n'a pas la forme attendue, on se rabat sur la date de modification du fichier.
        public static string FormatCaptureLabel(string fileName, DateTime lastWriteUtc)
        {
            DateTime t = DateTime.MinValue;
            string suffix = "";
            bool parsed = false;

            Match m = string.IsNullOrEmpty(fileName) ? null : CaptureTimeRegex.Match(fileName);
            if (m != null && m.Success)
            {
                try
                {
                    CultureInfo inv = CultureInfo.InvariantCulture;
                    t = new DateTime(
                        int.Parse(m.Groups[1].Value, inv), int.Parse(m.Groups[2].Value, inv), int.Parse(m.Groups[3].Value, inv),
                        int.Parse(m.Groups[4].Value, inv), int.Parse(m.Groups[5].Value, inv), int.Parse(m.Groups[6].Value, inv));
                    parsed = true;
                    if (m.Groups[7].Success) suffix = " (" + m.Groups[7].Value + ")";
                }
                catch (ArgumentOutOfRangeException) { }  // ex. mois 13 : nom bizarre, on se rabat sur le fichier
                catch (OverflowException) { }
            }

            if (!parsed)
            {
                t = lastWriteUtc.ToLocalTime();
                suffix = "";
            }

            CultureInfo ci = CultureInfo.CurrentCulture;
            return t.ToString("d", ci) + " " + t.ToString("T", ci) + suffix;
        }

        // Liste les captures SKeeper du dossier (hors sous-dossiers, hors fichiers temporaires),
        // de la plus récente à la plus ancienne.
        public static List<CaptureEntry> ListCaptureFiles(string folder)
        {
            var list = new List<CaptureEntry>();
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return list;

                foreach (FileInfo fi in new DirectoryInfo(folder).GetFiles("capture_*.png"))
                {
                    if (!IsCaptureFileName(fi.Name)) continue;
                    list.Add(new CaptureEntry
                    {
                        FullPath = fi.FullName,
                        Name = fi.Name,
                        LastWriteUtc = fi.LastWriteTimeUtc,
                        Length = fi.Length
                    });
                }
                list.Sort(CompareNewestFirst);
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Lecture du dossier de captures", ex);
            }
            return list;
        }

        private static int CompareNewestFirst(CaptureEntry a, CaptureEntry b)
        {
            int c = b.LastWriteUtc.CompareTo(a.LastWriteUtc);
            if (c != 0) return c;
            return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase);
        }

        // Calcule (sans rien supprimer) les captures à retirer : d'abord celles plus vieilles que
        // 'days' jours, puis, parmi les restantes, celles au-delà des 'maxFiles' plus récentes.
        // 0 = illimité pour chacun des deux critères.
        public static List<CaptureEntry> PlanRetention(IList<CaptureEntry> entries, int maxFiles, int days, DateTime nowUtc)
        {
            var victims = new List<CaptureEntry>();
            if (entries == null || entries.Count == 0) return victims;
            if (maxFiles <= 0 && days <= 0) return victims;

            var sorted = new List<CaptureEntry>(entries);
            sorted.Sort(CompareNewestFirst);

            DateTime cutoff = days > 0 ? nowUtc.AddDays(-days) : DateTime.MinValue;
            int kept = 0;
            foreach (CaptureEntry e in sorted)
            {
                if (days > 0 && e.LastWriteUtc < cutoff)
                {
                    victims.Add(e);
                    continue;
                }

                kept++;
                if (maxFiles > 0 && kept > maxFiles) victims.Add(e);
            }
            return victims;
        }

        // Nombre de captures que ces réglages enverraient à la corbeille (pour prévenir l'utilisateur).
        public static int CountRetentionVictims(string folder, int maxFiles, int days)
        {
            return PlanRetention(ListCaptureFiles(folder), maxFiles, days, DateTime.UtcNow).Count;
        }

        // Applique la rétention : les captures concernées partent à la corbeille (récupérables).
        // Renvoie le nombre de captures retirées.
        public int EnforceRetention()
        {
            if (MaxKeptFiles <= 0 && RetentionDays <= 0) return 0;

            int removed = 0;
            try
            {
                List<CaptureEntry> victims = PlanRetention(ListCaptureFiles(SaveFolder), MaxKeptFiles, RetentionDays, DateTime.UtcNow);
                foreach (CaptureEntry v in victims)
                {
                    string error;
                    if (FileOps.MoveToRecycleBin(v.FullPath, out error))
                    {
                        removed++;
                        ThumbnailCache.RemoveFor(SaveFolder, v.Name);
                    }
                    else
                    {
                        ErrorLog.Write("Rétention : impossible de retirer " + v.FullPath + " (" + error + ")", null);
                    }
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Rétention", ex);
            }
            return removed;
        }

        private static bool ParseBool(string v, bool fallback)
        {
            if (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        private static string FormatRect(Rectangle r)
        {
            return r.X + "," + r.Y + "," + r.Width + "," + r.Height;
        }

        private static Rectangle ParseRect(string v)
        {
            try
            {
                string[] parts = v.Split(',');
                if (parts.Length == 4)
                {
                    int x = int.Parse(parts[0]);
                    int y = int.Parse(parts[1]);
                    int w = int.Parse(parts[2]);
                    int h = int.Parse(parts[3]);
                    if (w > 0 && h > 0) return new Rectangle(x, y, w, h);
                }
            }
            catch { }
            return Rectangle.Empty;
        }

        private static readonly string[] PrintScreenRegValueNames = new string[]
        {
            "PrintScreenKeyForSnippingEnabled",
            "PrintScreenKeyForSnipping"
        };

        private static bool IsNonZeroRegValue(object val)
        {
            if (val == null) return false;
            if (val is int) return ((int)val) != 0;
            if (val is long) return ((long)val) != 0;
            int n;
            if (int.TryParse(val.ToString(), out n)) return n != 0;
            return false;
        }

        public static bool DisableWindowsPrintScreenSnipping(out string errorMessage)
        {
            errorMessage = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Control Panel\Keyboard", true))
                {
                    if (key == null)
                    {
                        errorMessage = "Impossible d'ouvrir la clé registre HKCU\\Control Panel\\Keyboard.";
                        return false;
                    }
                    bool foundAny = false;
                    foreach (string name in PrintScreenRegValueNames)
                    {
                        if (key.GetValue(name) != null)
                        {
                            key.SetValue(name, 0, RegistryValueKind.DWord);
                            foundAny = true;
                        }
                    }
                    if (!foundAny)
                    {
                        key.SetValue("PrintScreenKeyForSnippingEnabled", 0, RegistryValueKind.DWord);
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        // Vérifie en lecture seule dans HKCU\Control Panel\Keyboard si Windows intercepte Impr. écran
        // (PrintScreenKeyForSnippingEnabled ou PrintScreenKeyForSnipping à 1).
        public static bool IsWindowsPrintScreenSnippingEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard", false))
                {
                    if (key == null) return false;
                    foreach (string name in PrintScreenRegValueNames)
                    {
                        if (IsNonZeroRegValue(key.GetValue(name))) return true;
                    }
                    return false;
                }
            }
            catch
            {
                return false;
            }
        }

        // Un raccourci existe s'il a une touche et au moins un modificateur (sauf Impr. écran, seule autorisée sans).
        public static bool IsHotkeyDefined(uint mods, Keys key)
        {
            if (key == Keys.None) return false;
            bool isPrintScreen = (key == Keys.PrintScreen || key == Keys.Snapshot);
            return mods != 0 || isPrintScreen;
        }

        public static string FormatHotkey(uint mods, Keys key)
        {
            if (!IsHotkeyDefined(mods, key)) return "Aucun";
            var sb = new StringBuilder();
            if ((mods & 2) != 0) sb.Append("Ctrl+");
            if ((mods & 1) != 0) sb.Append("Alt+");
            if ((mods & 4) != 0) sb.Append("Shift+");
            if ((mods & 8) != 0) sb.Append("Win+");
            sb.Append(FormatKeyName(key));
            return sb.ToString();
        }

        public static string FormatKeyName(Keys key)
        {
            if (key == Keys.None) return "";
            if (key == Keys.PrintScreen || key == Keys.Snapshot) return "Impr. écran";
            if (key >= Keys.D0 && key <= Keys.D9) return ((int)(key - Keys.D0)).ToString();
            if (key >= Keys.NumPad0 && key <= Keys.NumPad9) return "Num" + ((int)(key - Keys.NumPad0));
            return key.ToString();
        }
    }
}
