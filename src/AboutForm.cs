using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace SKeeper
{
    internal sealed class AboutForm : Form
    {
        public AboutForm()
        {
            Text = "À propos de SKeeper";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(430, 232);
            Font = new Font("Segoe UI", 9f);
            Icon = AppIcon.ForWindows();
            BackColor = Color.White;

            var pic = new PictureBox
            {
                Left = 20,
                Top = 20,
                Width = 48,
                Height = 48,
                SizeMode = PictureBoxSizeMode.Zoom
            };

            // Image 48 px choisie directement dans le .ico (pas de 32 px agrandi : l'icône reste nette).
            try
            {
                using (Icon ico48 = AppIcon.Sized(48))
                {
                    if (ico48 != null)
                    {
                        using (Bitmap bmp = ico48.ToBitmap())
                        {
                            pic.Image = new Bitmap(bmp);
                        }
                    }
                }
            }
            catch { }

            var lblTitle = new Label
            {
                Text = "SKeeper",
                Left = 82,
                Top = 18,
                Width = 320,
                Height = 26,
                Font = new Font("Segoe UI", 14f, FontStyle.Bold),
                ForeColor = Color.FromArgb(20, 24, 30)
            };

            var lblVersion = new Label
            {
                Text = "Version " + GetVersionText(),
                Left = 82,
                Top = 44,
                Width = 320,
                Height = 20,
                ForeColor = Color.FromArgb(70, 75, 85)
            };

            var lblDesc = new Label
            {
                Text = "Outil de capture d'écran léger, rapide et local pour Windows.",
                Left = 82,
                Top = 74,
                Width = 328,
                Height = 22,
                ForeColor = Color.FromArgb(30, 35, 42)
            };

            var lblEnv = new Label
            {
                Text = "CLR " + Environment.Version + "  ·  Windows " + Environment.OSVersion.Version,
                Left = 82,
                Top = 102,
                Width = 330,
                Height = 20,
                ForeColor = Color.FromArgb(100, 105, 115)
            };

            var lblDirPrefix = new Label
            {
                Text = "Dossier de config :",
                Left = 82,
                Top = 128,
                Width = 108,
                Height = 20,
                ForeColor = Color.FromArgb(100, 105, 115)
            };

            var linkDir = new LinkLabel
            {
                Text = Settings.ConfigDir,
                Left = 188,
                Top = 128,
                Width = 225,
                Height = 20
            };
            linkDir.Click += (s, e) =>
            {
                string error;
                FileOps.TryOpenFolder(Settings.ConfigDir, out error);
            };

            var lblCopy = new Label
            {
                Text = "Outil local Windows · Licence MIT",
                Left = 82,
                Top = 156,
                Width = 330,
                Height = 20,
                ForeColor = Color.FromArgb(120, 125, 135)
            };

            var btnOk = new Button
            {
                Text = "OK",
                Left = 328,
                Top = 188,
                Width = 82,
                Height = 28,
                DialogResult = DialogResult.OK
            };

            Controls.AddRange(new Control[]
            {
                pic, lblTitle, lblVersion, lblDesc, lblEnv, lblDirPrefix, linkDir, lblCopy, btnOk
            });

            AcceptButton = btnOk;
            CancelButton = btnOk;
        }

        // Version lue dans l'assemblage (AssemblyInfo.cs) : un seul endroit à modifier à chaque version.
        private static string GetVersionText()
        {
            Version v = typeof(AboutForm).Assembly.GetName().Version;
            return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build);
        }
    }
}
