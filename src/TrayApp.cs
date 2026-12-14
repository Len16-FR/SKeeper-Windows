using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SKeeper
{
    internal sealed class TrayApp : NativeWindow, IDisposable
    {
        private const int HOTKEY_CAPTURE = 1;
        private const int HOTKEY_REPEAT = 2;
        private const int HOTKEY_GALLERY = 3;

        private readonly Settings _settings;
        private readonly NotifyIcon _trayIcon;
        private readonly Icon _appIcon;
        private readonly SynchronizationContext _ui;
        private GalleryForm _gallery;
        private OverlayForm _activeOverlay;
        private bool _isCapturing;
        private bool _settingsOpen;
        private int _retentionRunning;
        private Action _balloonClickAction; // action liée à la notification actuellement affichée

        // Capture différée : simple minuterie de l'interface, aucune surveillance du clavier.
        private System.Windows.Forms.Timer _delayTimer;
        private int _delayRemaining;

        public TrayApp()
        {
            // Le contexte de synchronisation sert à renvoyer vers l'interface les résultats des tâches de fond.
            if (SynchronizationContext.Current == null)
            {
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            }
            _ui = SynchronizationContext.Current;

            _settings = Settings.Load();
            string folderError = EnsureSaveFolder();

            CreateHandle(new CreateParams());
            ScreenCapture.ClipboardOwner = Handle;

            _appIcon = AppIcon.ForTray();
            _trayIcon = new NotifyIcon
            {
                Icon = _appIcon,
                Text = "SKeeper",
                Visible = true,
                ContextMenuStrip = BuildContextMenu()
            };

            _trayIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    ToggleGallery();
                }
            };

            // Clic sur une notification : chaque notification porte sa propre action
            // (ouvrir l'éditeur après une capture, ouvrir les paramètres après un problème de raccourci...).
            _trayIcon.BalloonTipClicked += (s, e) =>
            {
                Action action = _balloonClickAction;
                _balloonClickAction = null;
                if (action != null)
                {
                    try { action(); }
                    catch (Exception ex) { ErrorLog.Write("Action de notification", ex); }
                }
            };

            // Nettoyage et rétention en arrière-plan : le démarrage ne dépend ni du nombre de captures
            // ni de la vitesse du disque.
            ThreadPool.QueueUserWorkItem(delegate { ScreenCapture.CleanupStaleTempFiles(_settings.SaveFolder); });
            RunRetentionAsync(true);

            List<string> hotkeyProblems = RegisterHotkeys();

            var notes = new List<string>();
            if (folderError != null) notes.Add("Dossier de captures inaccessible : " + folderError);
            notes.AddRange(hotkeyProblems);
            if (notes.Count > 0)
            {
                string text = string.Join("\n", notes.ToArray()) + "\nCliquez ici pour ouvrir les paramètres.";
                RunDeferred(delegate { ShowBalloon("SKeeper", text, ToolTipIcon.Warning, ShowSettingsDialog); }, 800);
            }

            if (_settings.UsePrintScreenForCapture)
            {
                RunDeferred(CheckPrintScreenConflictAtStartup, 300);
            }
        }

        // ------------------------------------------------------------------
        // Utilitaires interface
        // ------------------------------------------------------------------

        private void PostUi(Action action)
        {
            _ui.Post(delegate { try { action(); } catch (Exception ex) { ErrorLog.Write("Tâche interface", ex); } }, null);
        }

        private void RunDeferred(Action action, int delayMs)
        {
            if (action == null) return;
            try
            {
                var timer = new System.Windows.Forms.Timer { Interval = delayMs };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    timer.Dispose();
                    try { action(); }
                    catch (Exception ex) { ErrorLog.Write("Tâche différée", ex); }
                };
                timer.Start();
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Planification", ex);
            }
        }

        // Affiche une notification ; 'onClick' (facultatif) est exécutée si l'utilisateur clique dessus.
        private void ShowBalloon(string title, string text, ToolTipIcon icon, Action onClick)
        {
            if (_trayIcon == null) return;
            if (string.IsNullOrEmpty(text)) text = title;

            _balloonClickAction = onClick;
            try
            {
                // Limites Windows : 63 caractères pour le titre, 255 pour le texte.
                _trayIcon.ShowBalloonTip(4000, Shorten(title, 60), Shorten(text, 250), icon);
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Notification", ex);
            }
        }

        private static string Shorten(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }

        private string CaptureHotkeyLabel()
        {
            return _settings.UsePrintScreenForCapture
                ? "Impr. écran"
                : Settings.FormatHotkey(_settings.CaptureModifiers, _settings.CaptureKey);
        }

        // Crée le dossier de captures. Renvoie null si tout va bien, sinon le message d'erreur.
        private string EnsureSaveFolder()
        {
            try
            {
                Directory.CreateDirectory(_settings.SaveFolder);
                return null;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Création du dossier de captures", ex);
                return ex.Message;
            }
        }

        // ------------------------------------------------------------------
        // Rétention
        // ------------------------------------------------------------------

        private void RunRetentionAsync(bool announce)
        {
            if (_settings.MaxKeptFiles <= 0 && _settings.RetentionDays <= 0) return;
            if (Interlocked.CompareExchange(ref _retentionRunning, 1, 0) != 0) return;

            // Thread STA : les opérations de corbeille passent par le shell Windows.
            var worker = new Thread(delegate()
            {
                int removed = 0;
                try
                {
                    removed = _settings.EnforceRetention();
                }
                catch (Exception ex)
                {
                    ErrorLog.Write("Rétention (thread)", ex);
                }
                finally
                {
                    Interlocked.Exchange(ref _retentionRunning, 0);
                }

                if (removed > 0)
                {
                    PostUi(delegate
                    {
                        if (announce)
                        {
                            ShowBalloon(
                                "SKeeper",
                                removed + (removed > 1 ? " anciennes captures ont été envoyées" : " ancienne capture a été envoyée") + " à la corbeille.",
                                ToolTipIcon.Info,
                                null);
                        }
                        if (_gallery != null && !_gallery.IsDisposed && _gallery.Visible) _gallery.ReloadItems();
                    });
                }
            });
            worker.IsBackground = true;
            worker.Name = "SKeeper rétention";
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        // ------------------------------------------------------------------
        // Touche Impr. écran
        // ------------------------------------------------------------------

        private void CheckPrintScreenConflictAtStartup()
        {
            if (!_settings.UsePrintScreenForCapture) return;
            if (!Settings.IsWindowsPrintScreenSnippingEnabled()) return;

            DialogResult ans = MessageBox.Show(
                "L'option « Utiliser Impr. écran pour capturer » est active dans SKeeper, mais Windows a réactivé sa capture via Impr. écran (PrintScreenKeyForSnippingEnabled = 1).\n\n" +
                "Voulez-vous passer PrintScreenKeyForSnippingEnabled à 0 dans le registre pour laisser Impr. écran à SKeeper ?",
                "SKeeper — Touche Impr. écran",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (ans == DialogResult.Yes)
            {
                string regErr;
                if (Settings.DisableWindowsPrintScreenSnipping(out regErr))
                {
                    UnregisterHotkeys();
                    RegisterHotkeys();
                    ShowBalloon(
                        "SKeeper",
                        "Réglage appliqué. Si Impr. écran ouvre encore l'outil de capture de Windows, fermez puis rouvrez votre session.",
                        ToolTipIcon.Info,
                        null);
                }
                else
                {
                    MessageBox.Show(
                        "Impossible de modifier PrintScreenKeyForSnippingEnabled : " + regErr,
                        "SKeeper",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
            else
            {
                _settings.UsePrintScreenForCapture = false;
                _settings.Save();
                UnregisterHotkeys();
                RegisterHotkeys();
                RefreshContextMenu();
            }
        }

        // ------------------------------------------------------------------
        // Menu de la zone de notification
        // ------------------------------------------------------------------

        private void RefreshContextMenu()
        {
            ContextMenuStrip old = _trayIcon.ContextMenuStrip;
            _trayIcon.ContextMenuStrip = BuildContextMenu();

            // L'ancien menu peut être en train d'exécuter la commande qui nous a appelés :
            // on le libère un peu plus tard.
            if (old != null) PostUi(delegate { old.Dispose(); });
        }

        private ContextMenuStrip BuildContextMenu()
        {
            var menu = new ContextMenuStrip();

            menu.Items.Add(
                "Capturer (" + CaptureHotkeyLabel() + ")",
                null,
                (s, e) => OnCaptureHotkey());

            menu.Items.Add(
                "Refaire la dernière zone (" + Settings.FormatHotkey(_settings.RepeatModifiers, _settings.RepeatKey) + ")",
                null,
                (s, e) => RepeatLastCapture());

            var fullItem = new ToolStripMenuItem("Plein écran");
            fullItem.DropDownItems.Add("Tous les écrans", null, (s, e) => CaptureFullScreen(false));
            fullItem.DropDownItems.Add("Écran actif seul (sous la souris)", null, (s, e) => CaptureFullScreen(true));
            fullItem.DropDownItems.Add(new ToolStripSeparator());
            var activeDefaultItem = new ToolStripMenuItem("Par défaut : écran actif seul")
            {
                Checked = _settings.FullScreenActiveMonitorOnly,
                CheckOnClick = false,
                ToolTipText = "S'applique au bouton « Plein écran » de la galerie et au 2e appui sur le raccourci de capture."
            };
            activeDefaultItem.Click += (s, e) =>
            {
                _settings.FullScreenActiveMonitorOnly = !_settings.FullScreenActiveMonitorOnly;
                _settings.Save();
                activeDefaultItem.Checked = _settings.FullScreenActiveMonitorOnly;
            };
            fullItem.DropDownItems.Add(activeDefaultItem);
            menu.Items.Add(fullItem);

            var delayItem = new ToolStripMenuItem("Capture différée");
            foreach (int seconds in new[] { 3, 5, 10 })
            {
                int delay = seconds;
                delayItem.DropDownItems.Add("Dans " + delay + " secondes", null, (s, e) => StartDelayedCapture(delay));
            }
            delayItem.DropDownItems.Add(new ToolStripSeparator());
            var cancelDelayItem = new ToolStripMenuItem("Annuler le compte à rebours");
            cancelDelayItem.Click += (s, e) => CancelDelayedCapture();
            delayItem.DropDownItems.Add(cancelDelayItem);
            delayItem.DropDownOpening += (s, e) => { cancelDelayItem.Enabled = _delayTimer != null; };
            menu.Items.Add(delayItem);

            menu.Items.Add(
                "Ouvrir la galerie des captures (" + Settings.FormatHotkey(_settings.GalleryModifiers, _settings.GalleryKey) + ")",
                null,
                (s, e) => ToggleGallery());

            menu.Items.Add("Ouvrir le dossier des captures", null, (s, e) =>
            {
                string error;
                if (!FileOps.TryOpenFolder(_settings.SaveFolder, out error))
                {
                    ShowBalloon("SKeeper", "Impossible d'ouvrir le dossier : " + error, ToolTipIcon.Warning, null);
                }
            });

            menu.Items.Add(new ToolStripSeparator());

            var startupItem = new ToolStripMenuItem("Démarrer avec Windows")
            {
                Checked = _settings.StartWithWindows,
                CheckOnClick = false
            };
            startupItem.Click += (s, e) =>
            {
                bool nextState = !_settings.StartWithWindows;
                string err;
                if (Settings.SetStartupEnabled(nextState, out err))
                {
                    _settings.StartWithWindows = nextState;
                    _settings.Save();
                    startupItem.Checked = nextState;
                }
                else
                {
                    MessageBox.Show(
                        "Impossible de modifier le démarrage avec Windows : " + err,
                        "SKeeper",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            };
            menu.Items.Add(startupItem);

            menu.Items.Add("Paramètres…", null, (s, e) => ShowSettingsDialog());

            menu.Items.Add("À propos de SKeeper…", null, (s, e) =>
            {
                using (var about = new AboutForm())
                {
                    about.ShowDialog();
                }
            });

            menu.Items.Add("Quitter", null, (s, e) => Application.Exit());

            return menu;
        }

        private void ShowSettingsDialog()
        {
            if (_settingsOpen) return;
            _settingsOpen = true;
            try
            {
                using (var dlg = new SettingsForm(_settings))
                {
                    if (dlg.ShowDialog() == DialogResult.OK)
                    {
                        UnregisterHotkeys();
                        List<string> problems = RegisterHotkeys();
                        RefreshContextMenu();
                        EnsureSaveFolder();

                        if (_gallery != null && !_gallery.IsDisposed) _gallery.ReloadItems();

                        RunRetentionAsync(true);

                        if (problems.Count > 0)
                        {
                            ShowBalloon(
                                "Raccourcis indisponibles",
                                string.Join("\n", problems.ToArray()) + "\nCliquez ici pour les modifier.",
                                ToolTipIcon.Warning,
                                ShowSettingsDialog);
                        }
                    }
                }
            }
            finally
            {
                _settingsOpen = false;
            }
        }

        // ------------------------------------------------------------------
        // Raccourcis clavier globaux
        // ------------------------------------------------------------------

        // Enregistre les raccourcis. Renvoie la liste des raccourcis refusés par Windows
        // (le plus souvent : déjà utilisés par un autre programme).
        private List<string> RegisterHotkeys()
        {
            var failed = new List<string>();

            uint capMods = _settings.UsePrintScreenForCapture ? 0u : _settings.CaptureModifiers;
            Keys capKey = _settings.UsePrintScreenForCapture ? Keys.PrintScreen : _settings.CaptureKey;

            TryRegister(HOTKEY_CAPTURE, capMods, capKey, "Capturer", failed);
            TryRegister(HOTKEY_REPEAT, _settings.RepeatModifiers, _settings.RepeatKey, "Refaire la zone", failed);
            TryRegister(HOTKEY_GALLERY, _settings.GalleryModifiers, _settings.GalleryKey, "Galerie", failed);
            return failed;
        }

        private void TryRegister(int id, uint mods, Keys key, string what, List<string> failed)
        {
            // « Aucun » : pas de raccourci. Une touche seule (sans modificateur) n'est jamais enregistrée,
            // sauf Impr. écran : elle détournerait cette touche dans tous les programmes.
            if (!Settings.IsHotkeyDefined(mods, key)) return;

            // MOD_NOREPEAT : maintenir le raccourci enfoncé ne déclenche qu'une seule fois.
            if (Native.RegisterHotKey(Handle, id, mods | Native.MOD_NOREPEAT, (uint)key)) return;

            int err = Marshal.GetLastWin32Error();
            string reason = err == Native.ERROR_HOTKEY_ALREADY_REGISTERED
                ? "déjà utilisé par un autre programme"
                : "erreur Windows " + err;
            failed.Add(what + " (" + Settings.FormatHotkey(mods, key) + ") : " + reason);
        }

        private void UnregisterHotkeys()
        {
            Native.UnregisterHotKey(Handle, HOTKEY_CAPTURE);
            Native.UnregisterHotKey(Handle, HOTKEY_REPEAT);
            Native.UnregisterHotKey(Handle, HOTKEY_GALLERY);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HOTKEY_CAPTURE) OnCaptureHotkey();
                else if (id == HOTKEY_REPEAT) RepeatLastCapture();
                else if (id == HOTKEY_GALLERY) ToggleGallery();
            }
            base.WndProc(ref m);
        }

        private void OnCaptureHotkey()
        {
            // Raccourci pendant un compte à rebours : on n'attend pas la fin, on capture tout de suite.
            if (_delayTimer != null)
            {
                CancelDelayedCapture();
                StartRegionCapture();
                return;
            }

            if (_activeOverlay != null && !_activeOverlay.IsDisposed && _activeOverlay.Visible)
            {
                _activeOverlay.TriggerFullScreenFromHotkey();
                return;
            }

            StartRegionCapture();
        }

        // ------------------------------------------------------------------
        // Galerie
        // ------------------------------------------------------------------

        private void ToggleGallery()
        {
            try
            {
                if (_gallery == null || _gallery.IsDisposed)
                {
                    _gallery = new GalleryForm(
                        _settings,
                        StartRegionCapture,
                        RepeatLastCapture,
                        delegate { CaptureFullScreen(_settings.FullScreenActiveMonitorOnly); });
                }

                if (_gallery.Visible)
                {
                    _gallery.Hide();
                }
                else
                {
                    _gallery.ReloadItems();
                    _gallery.PositionNearTray();
                    _gallery.Show();
                    _gallery.Activate();
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Galerie", ex);
                ShowBalloon("SKeeper", "La galerie n'a pas pu s'ouvrir : " + Shorten(ex.Message, 150), ToolTipIcon.Warning, null);
            }
        }

        private void HideGallery()
        {
            if (_gallery != null && !_gallery.IsDisposed && _gallery.Visible)
            {
                _gallery.Hide();
            }
        }

        // ------------------------------------------------------------------
        // Captures
        // ------------------------------------------------------------------

        // Exécute une capture en garantissant qu'une seule est en cours et qu'une erreur
        // (écran verrouillé, bureau sécurisé UAC, mémoire...) se termine par un message, pas par un plantage.
        private void RunCapture(string what, Action body)
        {
            if (_isCapturing) return;
            _isCapturing = true;
            try
            {
                body();
            }
            catch (Exception ex)
            {
                ErrorLog.Write(what, ex);
                ShowBalloon("Capture impossible", Shorten(ex.Message, 180), ToolTipIcon.Warning, null);
            }
            finally
            {
                _activeOverlay = null;
                _isCapturing = false;
            }
        }

        private void StartRegionCapture()
        {
            RunCapture("Capture de zone", delegate
            {
                HideGallery();
                Thread.Sleep(60);

                Rectangle virtualBounds = ScreenCapture.GetVirtualScreenBounds();
                List<Native.WindowInfo> windows = Native.CollectWindows(_settings.IncludeChildControls);

                using (Bitmap frozen = ScreenCapture.CaptureVirtualScreen())
                using (var overlay = new OverlayForm(frozen, virtualBounds, windows, CaptureHotkeyLabel()))
                {
                    _activeOverlay = overlay;
                    DialogResult dr = overlay.ShowDialog();
                    _activeOverlay = null;

                    if (dr == DialogResult.OK &&
                        overlay.SelectedRegion.Width > 0 &&
                        overlay.SelectedRegion.Height > 0)
                    {
                        Rectangle region = overlay.SelectedRegion;
                        if (overlay.FullScreenRequested && _settings.FullScreenActiveMonitorOnly)
                        {
                            // 2e appui sur le raccourci : l'écran sous la souris, découpé dans l'image figée.
                            Rectangle monitor = Rectangle.Intersect(ScreenCapture.GetActiveMonitorBounds(), virtualBounds);
                            if (monitor.Width > 0 && monitor.Height > 0) region = monitor;
                        }
                        if (!overlay.FullScreenRequested)
                        {
                            _settings.LastRegion = region;
                            _settings.Save();
                        }

                        using (Bitmap shot = CropFromFrozen(frozen, virtualBounds, region))
                        {
                            HandleCapturedBitmap(shot);
                        }
                    }
                }
            });
        }

        private void RepeatLastCapture()
        {
            if (_isCapturing) return;

            // Dernière zone inconnue ou devenue hors écran (écran débranché...) : on repart d'une sélection.
            Rectangle region = Rectangle.Intersect(ScreenCapture.GetVirtualScreenBounds(), _settings.LastRegion);
            if (_settings.LastRegion.Width <= 0 || _settings.LastRegion.Height <= 0 ||
                region.Width <= 0 || region.Height <= 0)
            {
                StartRegionCapture();
                return;
            }

            RunCapture("Répétition de la dernière zone", delegate
            {
                HideGallery();
                Thread.Sleep(60);

                using (Bitmap shot = ScreenCapture.CaptureRegion(region))
                {
                    HandleCapturedBitmap(shot);
                }
            });
        }

        // activeMonitorOnly : uniquement l'écran sous la souris ; sinon tous les écrans.
        private void CaptureFullScreen(bool activeMonitorOnly)
        {
            RunCapture(activeMonitorOnly ? "Capture de l'écran actif" : "Capture plein écran", delegate
            {
                HideGallery();
                Thread.Sleep(60);

                Rectangle bounds = activeMonitorOnly
                    ? ScreenCapture.GetActiveMonitorBounds()
                    : ScreenCapture.GetVirtualScreenBounds();

                using (Bitmap shot = ScreenCapture.CaptureRegion(bounds))
                {
                    HandleCapturedBitmap(shot);
                }
            });
        }

        // ------------------------------------------------------------------
        // Capture différée
        // ------------------------------------------------------------------

        // Laisse le temps d'ouvrir un menu ou une infobulle, puis fige l'écran et ouvre la sélection de zone
        // (le 2e appui sur le raccourci y donne toujours le plein écran). Pas de notification pendant
        // le compte à rebours : elle apparaîtrait sur la capture ; il s'affiche dans l'infobulle de l'icône.
        private void StartDelayedCapture(int seconds)
        {
            if (_isCapturing) return;
            CancelDelayedCapture();

            _delayRemaining = seconds;
            UpdateDelayTrayText();

            _delayTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _delayTimer.Tick += (s, e) =>
            {
                _delayRemaining--;
                if (_delayRemaining > 0)
                {
                    UpdateDelayTrayText();
                    return;
                }

                CancelDelayedCapture();
                StartRegionCapture();
            };
            _delayTimer.Start();
        }

        private void CancelDelayedCapture()
        {
            if (_delayTimer != null)
            {
                _delayTimer.Stop();
                _delayTimer.Dispose();
                _delayTimer = null;
            }
            _delayRemaining = 0;
            if (_trayIcon != null) _trayIcon.Text = "SKeeper";
        }

        private void UpdateDelayTrayText()
        {
            if (_trayIcon != null) _trayIcon.Text = "SKeeper — capture dans " + _delayRemaining + " s";
        }

        private static Bitmap CropFromFrozen(Bitmap frozen, Rectangle virtualBounds, Rectangle screenRegion)
        {
            Rectangle local = new Rectangle(
                screenRegion.X - virtualBounds.X,
                screenRegion.Y - virtualBounds.Y,
                screenRegion.Width,
                screenRegion.Height);

            return frozen.Clone(local, frozen.PixelFormat);
        }

        private void HandleCapturedBitmap(Bitmap shot)
        {
            // 1) Enregistrement. S'il échoue (disque plein, dossier inaccessible), la capture
            //    n'est pas perdue pour autant : elle part quand même dans le presse-papiers.
            string savedPath = null;
            string saveError = null;
            try
            {
                savedPath = ScreenCapture.SavePng(shot, _settings.SaveFolder);
            }
            catch (Exception ex)
            {
                saveError = ex.Message;
                ErrorLog.Write("Enregistrement de la capture", ex);
            }

            if (savedPath != null)
            {
                RunRetentionAsync(false);
            }

            // 2) Presse-papiers : image + fichier, collable partout (y compris Explorateur et Bureau).
            string copyStatus = "";
            if (_settings.CopyToClipboard)
            {
                string clipFile = savedPath;
                if (clipFile == null)
                {
                    try { clipFile = ScreenCapture.SaveTempPng(shot); }
                    catch { clipFile = null; }
                }

                copyStatus = ScreenCapture.CopyImageToClipboard(shot, clipFile)
                    ? "copiée dans le presse-papiers"
                    : "ÉCHEC de la copie : " + Shorten(ScreenCapture.LastClipboardError, 120);
            }

            if (_gallery != null && !_gallery.IsDisposed && _gallery.Visible)
            {
                _gallery.ReloadItems();
            }

            // 3) Retour à l'utilisateur
            if (savedPath == null)
            {
                string msg = "Capture NON enregistrée : " + Shorten(saveError, 120);
                if (copyStatus.Length > 0) msg += "\n" + char.ToUpper(copyStatus[0]) + copyStatus.Substring(1);
                msg += "\nCliquez ici pour vérifier le dossier de captures.";
                ShowBalloon("SKeeper", msg, ToolTipIcon.Error, ShowSettingsDialog);
                return;
            }

            if (_settings.OpenEditorAfterCapture)
            {
                OpenEditor(savedPath);
                return;
            }

            string name = Path.GetFileName(savedPath);
            string text = name + (copyStatus.Length > 0 ? " (" + copyStatus + ")" : "") + "\nCliquez ici pour la modifier.";
            ShowBalloon("Capture enregistrée", text, ToolTipIcon.None, delegate { OpenEditor(savedPath); });
        }

        private void OpenEditor(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

            try
            {
                var editor = new EditorForm(path);
                editor.ImageSaved += p =>
                {
                    if (_gallery != null && !_gallery.IsDisposed) _gallery.ReloadItems();
                };
                editor.Show();
                editor.TopMost = true;   // amène la fenêtre au premier plan...
                editor.TopMost = false;  // ...sans la laisser épinglée
                editor.Activate();
            }
            catch (Exception ex)
            {
                ErrorLog.Write("Ouverture de l'éditeur", ex);
                ShowBalloon("SKeeper", "L'éditeur n'a pas pu s'ouvrir : " + Shorten(ex.Message, 150), ToolTipIcon.Warning, null);
            }
        }

        public void Dispose()
        {
            CancelDelayedCapture();
            UnregisterHotkeys();
            ScreenCapture.ClipboardOwner = IntPtr.Zero;
            if (_gallery != null && !_gallery.IsDisposed)
            {
                _gallery.Dispose();
            }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            if (_appIcon != null)
            {
                _appIcon.Dispose();
            }
            DestroyHandle();
        }
    }
}
