using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace SKeeper
{
    internal sealed class SettingsForm : Form
    {
        private sealed class HotkeyCaptureBox : TextBox
        {
            private uint _modifiers;
            private Keys _key;
            private bool _lwinDown;
            private bool _rwinDown;

            public HotkeyCaptureBox(uint modifiers, Keys key)
            {
                _modifiers = modifiers;
                _key = key;
                ReadOnly = true;
                BackColor = Color.White;
                Cursor = Cursors.IBeam;
                ShortcutsEnabled = false;
                RefreshDisplay();
            }

            public uint Modifiers { get { return _modifiers; } }
            public Keys Key { get { return _key; } }

            public void SetHotkey(uint mods, Keys k)
            {
                _modifiers = mods;
                _key = k;
                RefreshDisplay();
            }

            public void ClearHotkey()
            {
                _modifiers = 0;
                _key = Keys.None;
                RefreshDisplay();
            }

            private void RefreshDisplay()
            {
                Text = Settings.FormatHotkey(_modifiers, _key);
                SelectionStart = Text.Length;
                SelectionLength = 0;
            }

            protected override bool IsInputKey(Keys keyData)
            {
                Keys k = keyData & Keys.KeyCode;
                if (k == Keys.Back || k == Keys.Delete || k == Keys.Escape || k == Keys.Tab || k == Keys.Enter || k == Keys.Space)
                    return true;
                return base.IsInputKey(keyData);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;

                Keys rawKey = e.KeyCode;
                if (rawKey == Keys.Back || rawKey == Keys.Delete)
                {
                    ClearHotkey();
                    return;
                }

                // Ignore standalone modifier presses until a non-modifier key is pressed
                if (rawKey == Keys.ControlKey || rawKey == Keys.LControlKey || rawKey == Keys.RControlKey ||
                    rawKey == Keys.ShiftKey || rawKey == Keys.LShiftKey || rawKey == Keys.RShiftKey ||
                    rawKey == Keys.Menu || rawKey == Keys.LMenu || rawKey == Keys.RMenu ||
                    rawKey == Keys.LWin || rawKey == Keys.RWin)
                {
                    if (rawKey == Keys.LWin) _lwinDown = true;
                    if (rawKey == Keys.RWin) _rwinDown = true;
                    return;
                }

                uint mods = 0;
                if ((Control.ModifierKeys & Keys.Control) == Keys.Control) mods |= 2;
                if ((Control.ModifierKeys & Keys.Alt) == Keys.Alt) mods |= 1;
                if ((Control.ModifierKeys & Keys.Shift) == Keys.Shift) mods |= 4;

                // La touche Windows n'apparaît pas dans Control.ModifierKeys : on suit son état
                // via KeyDown/KeyUp plutôt que d'interroger le clavier globalement.
                if (_lwinDown || _rwinDown)
                    mods |= 8;

                _modifiers = mods;
                _key = rawKey;
                RefreshDisplay();
            }

            protected override void OnKeyUp(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.LWin) _lwinDown = false;
                if (e.KeyCode == Keys.RWin) _rwinDown = false;
                base.OnKeyUp(e);
            }

            protected override void OnLeave(EventArgs e)
            {
                // KeyUp peut être perdu si le focus change pendant l'appui : on repart d'un état propre.
                _lwinDown = false;
                _rwinDown = false;
                base.OnLeave(e);
            }

            protected override void OnKeyPress(KeyPressEventArgs e)
            {
                e.Handled = true;
            }
        }

        private readonly Settings _settings;
        private readonly TextBox _folderBox;
        private readonly CheckBox _chkClipboard;
        private readonly CheckBox _chkAutoEdit;
        private readonly CheckBox _chkChildControls;
        private readonly CheckBox _chkStartWithWindows;

        private readonly NumericUpDown _numMaxKept;
        private readonly NumericUpDown _numRetentionDays;
        private readonly NumericUpDown _numGalleryItems;

        private readonly CheckBox _chkPrintScreen;
        private readonly HotkeyCaptureBox _txtHkCapture;
        private readonly HotkeyCaptureBox _txtHkRepeat;
        private readonly HotkeyCaptureBox _txtHkGallery;

        public SettingsForm(Settings settings)
        {
            _settings = settings;

            Text = "SKeeper — Paramètres";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(512, 600);
            Font = new Font("Segoe UI", 9f);
            Icon = AppIcon.ForWindows();

            var lblFolder = new Label
            {
                Text = "Dossier d'enregistrement automatique des captures :",
                Left = 16,
                Top = 14,
                Width = 480
            };

            _folderBox = new TextBox
            {
                Left = 16,
                Top = 36,
                Width = 388,
                Text = _settings.SaveFolder
            };

            var btnBrowse = new Button
            {
                Text = "Parcourir…",
                Left = 412,
                Top = 34,
                Width = 84,
                Height = 25
            };
            btnBrowse.Click += (s, e) =>
            {
                using (var dlg = new FolderBrowserDialog())
                {
                    dlg.SelectedPath = _folderBox.Text;
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        _folderBox.Text = dlg.SelectedPath;
                    }
                }
            };

            _chkClipboard = new CheckBox
            {
                Text = "Copier immédiatement chaque capture dans le presse-papiers",
                Left = 16,
                Top = 70,
                Width = 480,
                Checked = _settings.CopyToClipboard
            };

            _chkAutoEdit = new CheckBox
            {
                Text = "Ouvrir automatiquement le mini-éditeur après chaque capture",
                Left = 16,
                Top = 94,
                Width = 480,
                Checked = _settings.OpenEditorAfterCapture
            };

            _chkChildControls = new CheckBox
            {
                Text = "Détecter les zones / contrôles internes au survol hors barre du haut",
                Left = 16,
                Top = 118,
                Width = 480,
                Checked = _settings.IncludeChildControls
            };

            _chkStartWithWindows = new CheckBox
            {
                Text = "Démarrer avec Windows (session utilisateur)",
                Left = 16,
                Top = 142,
                Width = 480,
                Checked = _settings.StartWithWindows
            };

            var grpRetention = new GroupBox
            {
                Text = "Conservation des captures",
                Left = 16,
                Top = 172,
                Width = 480,
                Height = 160
            };

            var lblMaxKept = new Label
            {
                Text = "Nombre max de captures gardées (0 = illimité) :",
                Left = 14,
                Top = 25,
                Width = 300
            };
            _numMaxKept = new NumericUpDown
            {
                Left = 370,
                Top = 22,
                Width = 86,
                Minimum = 0,
                Maximum = Settings.MaxKeptFilesLimit,
                Value = Math.Max(0, Math.Min(Settings.MaxKeptFilesLimit, _settings.MaxKeptFiles))
            };

            var lblDays = new Label
            {
                Text = "Durée de conservation en jours (0 = illimitée) :",
                Left = 14,
                Top = 52,
                Width = 300
            };
            _numRetentionDays = new NumericUpDown
            {
                Left = 370,
                Top = 49,
                Width = 86,
                Minimum = 0,
                Maximum = Settings.RetentionDaysLimit,
                Value = Math.Max(0, Math.Min(Settings.RetentionDaysLimit, _settings.RetentionDays))
            };

            var lblGallery = new Label
            {
                Text = "Captures affichées dans la galerie (1 à " + Settings.GalleryMaxItemsLimit + ") :",
                Left = 14,
                Top = 79,
                Width = 350
            };
            _numGalleryItems = new NumericUpDown
            {
                Left = 370,
                Top = 76,
                Width = 86,
                Minimum = 1,
                Maximum = Settings.GalleryMaxItemsLimit,
                Value = Math.Max(1, Math.Min(Settings.GalleryMaxItemsLimit, _settings.GalleryMaxItems))
            };

            var lblRetentionNote = new Label
            {
                Text = "Seuls les fichiers capture_*.png sont concernés ; ils partent à la corbeille " +
                       "(récupérables). Avec 0 et 0, rien n'est jamais supprimé. " +
                       "La galerie n'efface rien : elle limite seulement l'affichage.",
                Left = 14,
                Top = 106,
                Width = 456,
                Height = 48,
                ForeColor = Color.FromArgb(95, 100, 110)
            };

            grpRetention.Controls.AddRange(new Control[]
            {
                lblMaxKept, _numMaxKept, lblDays, _numRetentionDays, lblGallery, _numGalleryItems, lblRetentionNote
            });

            var grpHotkeys = new GroupBox
            {
                Text = "Déclenchement et raccourcis clavier globaux",
                Left = 16,
                Top = 340,
                Width = 480,
                Height = 208
            };

            _chkPrintScreen = new CheckBox
            {
                Text = "Utiliser Impr. écran pour capturer (désactive le raccourci ci-dessous)",
                Left = 14,
                Top = 22,
                Width = 456,
                Checked = _settings.UsePrintScreenForCapture
            };

            var lblCap = new Label { Text = "Capturer (raccourci) :", Left = 14, Top = 54, Width = 165 };
            _txtHkCapture = new HotkeyCaptureBox(_settings.CaptureModifiers, _settings.CaptureKey)
            {
                Left = 184,
                Top = 51,
                Width = 180
            };

            var lblRep = new Label { Text = "Refaire dernière zone :", Left = 14, Top = 86, Width = 165 };
            _txtHkRepeat = new HotkeyCaptureBox(_settings.RepeatModifiers, _settings.RepeatKey)
            {
                Left = 184,
                Top = 83,
                Width = 180
            };

            var lblGal = new Label { Text = "Ouvrir la galerie :", Left = 14, Top = 118, Width = 165 };
            _txtHkGallery = new HotkeyCaptureBox(_settings.GalleryModifiers, _settings.GalleryKey)
            {
                Left = 184,
                Top = 115,
                Width = 180
            };

            var lblHint = new Label
            {
                Text = "Cliquez dans un champ puis tapez la combinaison (Retour arrière : effacer).",
                Left = 14,
                Top = 146,
                Width = 456,
                Height = 18,
                ForeColor = Color.FromArgb(95, 100, 110)
            };

            var btnResetHotkeys = new Button
            {
                Text = "Réinitialiser raccourcis",
                Left = 14,
                Top = 174,
                Width = 152,
                Height = 26
            };
            btnResetHotkeys.Click += (s, e) =>
            {
                _chkPrintScreen.Checked = false;
                _txtHkCapture.SetHotkey(2 | 1, Keys.P);
                _txtHkRepeat.SetHotkey(2 | 4, Keys.R);
                _txtHkGallery.SetHotkey(2 | 4, Keys.G);
                SyncCaptureControlState();
            };

            // Le réglage Windows (registre) n'est modifié qu'à la validation par « OK » :
            // « Annuler » ne laisse aucune trace.
            _chkPrintScreen.CheckedChanged += (s, e) => SyncCaptureControlState();
            SyncCaptureControlState();

            grpHotkeys.Controls.AddRange(new Control[]
            {
                _chkPrintScreen,
                lblCap, _txtHkCapture,
                lblRep, _txtHkRepeat,
                lblGal, _txtHkGallery,
                lblHint, btnResetHotkeys
            });

            var btnAbout = new Button
            {
                Text = "À propos…",
                Left = 16,
                Top = 558,
                Width = 92,
                Height = 30
            };
            btnAbout.Click += (s, e) =>
            {
                using (var about = new AboutForm())
                {
                    about.ShowDialog(this);
                }
            };

            var btnOk = new Button
            {
                Text = "OK",
                Left = 324,
                Top = 558,
                Width = 82,
                Height = 30
            };
            btnOk.Click += (s, e) => ApplyAndClose();

            var btnCancel = new Button
            {
                Text = "Annuler",
                Left = 414,
                Top = 558,
                Width = 82,
                Height = 30,
                DialogResult = DialogResult.Cancel
            };

            Controls.AddRange(new Control[]
            {
                lblFolder, _folderBox, btnBrowse,
                _chkClipboard, _chkAutoEdit, _chkChildControls, _chkStartWithWindows,
                grpRetention, grpHotkeys,
                btnAbout, btnOk, btnCancel
            });

            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }

        private void SyncCaptureControlState()
        {
            bool usePs = _chkPrintScreen.Checked;
            _txtHkCapture.Enabled = !usePs;
            _txtHkCapture.BackColor = usePs ? SystemColors.Control : Color.White;
        }

        private void Warn(string message)
        {
            MessageBox.Show(this, message, "SKeeper", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void ApplyAndClose()
        {
            bool usePs = _chkPrintScreen.Checked;
            uint capMod = _txtHkCapture.Modifiers;
            Keys capKey = _txtHkCapture.Key;
            uint repMod = _txtHkRepeat.Modifiers;
            Keys repKey = _txtHkRepeat.Key;
            uint galMod = _txtHkGallery.Modifiers;
            Keys galKey = _txtHkGallery.Key;

            // ---- 1. Vérifications (rien n'est modifié tant qu'une vérification échoue) ----

            if (!usePs && (capKey == Keys.None || capMod == 0))
            {
                Warn("Le raccourci Capturer doit inclure un modificateur (Ctrl, Alt, Shift ou Win) et une touche, ou utilisez l'option Impr. écran dédiée.");
                return;
            }

            if (repKey == Keys.None || repMod == 0 || galKey == Keys.None || galMod == 0)
            {
                Warn("Chaque raccourci clavier doit inclure au moins un modificateur (Ctrl, Alt, Shift ou Win) et une touche.");
                return;
            }

            if (!usePs && ((capMod == repMod && capKey == repKey) || (capMod == galMod && capKey == galKey)))
            {
                Warn("Deux actions ne peuvent pas utiliser exactement le même raccourci.");
                return;
            }

            if (repMod == galMod && repKey == galKey)
            {
                Warn("Deux actions ne peuvent pas utiliser exactement le même raccourci.");
                return;
            }

            string folder = _folderBox.Text.Trim();
            if (folder.Length == 0 || !Path.IsPathRooted(folder))
            {
                Warn("Indiquez le chemin complet du dossier de captures (par exemple C:\\Users\\vous\\Pictures\\SKeeper).");
                return;
            }

            string folderError = CheckFolderWritable(folder);
            if (folderError != null)
            {
                Warn("Ce dossier ne peut pas être utilisé :\n\n" + folderError);
                return;
            }

            int newMaxKept = (int)_numMaxKept.Value;
            int newDays = (int)_numRetentionDays.Value;
            int newGallery = (int)_numGalleryItems.Value;

            // Une règle de conservation nouvelle ou plus stricte peut envoyer des captures à la corbeille :
            // on le dit avant, avec le nombre exact.
            bool retentionChanged = newMaxKept != _settings.MaxKeptFiles
                || newDays != _settings.RetentionDays
                || !string.Equals(folder, _settings.SaveFolder, StringComparison.OrdinalIgnoreCase);
            if (retentionChanged && (newMaxKept > 0 || newDays > 0))
            {
                int victims;
                Cursor previous = Cursor.Current;
                try
                {
                    Cursor.Current = Cursors.WaitCursor;
                    victims = Settings.CountRetentionVictims(folder, newMaxKept, newDays);
                }
                finally
                {
                    Cursor.Current = previous;
                }

                if (victims > 0)
                {
                    string fate = FileOps.IsRecycleBinAvailable(folder)
                        ? (victims > 1 ? "seront envoyées" : "sera envoyée") + " à la corbeille (récupérables depuis la corbeille Windows)"
                        : (victims > 1 ? "seront supprimées DÉFINITIVEMENT" : "sera supprimée DÉFINITIVEMENT") +
                          " (ce dossier est sur un lecteur réseau ou amovible, sans corbeille Windows)";

                    DialogResult confirm = MessageBox.Show(
                        this,
                        "Avec ces réglages, " + victims + (victims > 1 ? " captures" : " capture") +
                        " du dossier ci-dessous " + fate + " :\n\n" + folder +
                        "\n\nSeuls les fichiers capture_*.png sont concernés. Continuer ?",
                        "SKeeper — Conservation des captures",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button2);
                    if (confirm != DialogResult.Yes) return;
                }
            }

            // ---- 2. Réglages Windows (registre), seulement maintenant que tout est valide ----

            if (usePs && Settings.IsWindowsPrintScreenSnippingEnabled())
            {
                DialogResult ans = MessageBox.Show(
                    this,
                    "Windows capture déjà la touche Impr. écran (PrintScreenKeyForSnippingEnabled = 1).\n\n" +
                    "Voulez-vous le désactiver (valeur 0 dans le registre, pour votre compte uniquement) afin de laisser Impr. écran à SKeeper ?\n\n" +
                    "Si Impr. écran ouvre encore l'outil de capture de Windows ensuite, fermez puis rouvrez votre session.",
                    "SKeeper — Touche Impr. écran",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);

                if (ans != DialogResult.Yes)
                {
                    // Sans cela, Impr. écran ne peut pas servir à SKeeper : on revient au raccourci classique.
                    _chkPrintScreen.Checked = false;
                    Warn("L'option Impr. écran est décochée. Vérifiez le raccourci Capturer puis validez à nouveau.");
                    return;
                }

                string psError;
                if (!Settings.DisableWindowsPrintScreenSnipping(out psError))
                {
                    Warn("Impossible de modifier PrintScreenKeyForSnippingEnabled : " + psError);
                    return;
                }
            }

            bool wantStartup = _chkStartWithWindows.Checked;
            if (wantStartup != _settings.StartWithWindows)
            {
                string regErr;
                if (!Settings.SetStartupEnabled(wantStartup, out regErr))
                {
                    Warn("Impossible de mettre à jour le démarrage avec Windows : " + regErr);
                    return;
                }
            }

            // ---- 3. Application ----

            _settings.SaveFolder = folder;
            _settings.CopyToClipboard = _chkClipboard.Checked;
            _settings.OpenEditorAfterCapture = _chkAutoEdit.Checked;
            _settings.IncludeChildControls = _chkChildControls.Checked;
            _settings.StartWithWindows = wantStartup;
            _settings.MaxKeptFiles = newMaxKept;
            _settings.RetentionDays = newDays;
            _settings.GalleryMaxItems = newGallery;

            _settings.UsePrintScreenForCapture = usePs;
            _settings.CaptureModifiers = capMod;
            _settings.CaptureKey = capKey;
            _settings.RepeatModifiers = repMod;
            _settings.RepeatKey = repKey;
            _settings.GalleryModifiers = galMod;
            _settings.GalleryKey = galKey;

            if (!_settings.Save())
            {
                Warn("La configuration n'a pas pu être enregistrée sur le disque (elle reste active pour cette session).\n\nDétails dans :\n" + ErrorLog.FilePath);
            }

            // La rétention elle-même est lancée en arrière-plan par l'application une fois ce dialogue fermé.
            DialogResult = DialogResult.OK;
            Close();
        }

        // Crée le dossier si besoin et vérifie qu'on peut y écrire. Renvoie null si tout va bien.
        private static string CheckFolderWritable(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                string probe = Path.Combine(folder, ".skeeper-test-" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(probe, "test");
                File.Delete(probe);
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }
    }
}
