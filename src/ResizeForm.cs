using System;
using System.Drawing;
using System.Windows.Forms;

namespace SKeeper
{
    // Fenêtre « Redimensionner l'image » : en pourcentage ou en pixels, proportions conservées par défaut.
    internal sealed class ResizeForm : Form
    {
        public const int MaxSide = 16384;
        public const long MaxPixels = 64L * 1000 * 1000;   // ~256 Mo en mémoire : au-delà, on refuse

        private readonly int _origW;
        private readonly int _origH;

        private readonly RadioButton _rbPercent;
        private readonly RadioButton _rbPixels;
        private readonly NumericUpDown _nudPercent;
        private readonly NumericUpDown _nudWidth;
        private readonly NumericUpDown _nudHeight;
        private readonly CheckBox _chkRatio;
        private readonly Label _lblResult;
        private readonly Button _btnOk;
        private bool _updating;

        public int NewWidth { get; private set; }
        public int NewHeight { get; private set; }

        public ResizeForm(int width, int height)
        {
            _origW = Math.Max(1, width);
            _origH = Math.Max(1, height);
            NewWidth = _origW;
            NewHeight = _origH;

            Text = "Redimensionner l'image";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(380, 228);
            Font = new Font("Segoe UI", 9f);
            Icon = AppIcon.ForWindows();

            var lblCurrent = new Label
            {
                Text = "Taille actuelle : " + _origW + " × " + _origH + " px",
                Left = 16,
                Top = 14,
                Width = 348,
                Height = 20
            };

            _rbPercent = new RadioButton
            {
                Text = "En pourcentage",
                Left = 16,
                Top = 44,
                Width = 140,
                Height = 22,
                Checked = true
            };

            _nudPercent = new NumericUpDown
            {
                Left = 170,
                Top = 43,
                Width = 70,
                Minimum = 1,
                Maximum = 500,
                Value = 50
            };

            var lblPercent = new Label { Text = "%", Left = 246, Top = 47, Width = 20, Height = 20 };

            _rbPixels = new RadioButton
            {
                Text = "En pixels",
                Left = 16,
                Top = 76,
                Width = 140,
                Height = 22
            };

            _nudWidth = new NumericUpDown
            {
                Left = 170,
                Top = 75,
                Width = 70,
                Minimum = 1,
                Maximum = MaxSide,
                Value = Math.Min(MaxSide, _origW)
            };

            var lblTimes = new Label { Text = "×", Left = 246, Top = 78, Width = 14, Height = 20 };

            _nudHeight = new NumericUpDown
            {
                Left = 264,
                Top = 75,
                Width = 70,
                Minimum = 1,
                Maximum = MaxSide,
                Value = Math.Min(MaxSide, _origH)
            };

            var lblPx = new Label { Text = "px", Left = 340, Top = 78, Width = 26, Height = 20 };

            _chkRatio = new CheckBox
            {
                Text = "Conserver les proportions",
                Left = 32,
                Top = 108,
                Width = 300,
                Height = 22,
                Checked = true
            };

            _lblResult = new Label
            {
                Left = 16,
                Top = 142,
                Width = 348,
                Height = 40,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold)
            };

            _btnOk = new Button
            {
                Text = "OK",
                Left = 192,
                Top = 188,
                Width = 82,
                Height = 30,
                DialogResult = DialogResult.OK
            };

            var btnCancel = new Button
            {
                Text = "Annuler",
                Left = 282,
                Top = 188,
                Width = 82,
                Height = 30,
                DialogResult = DialogResult.Cancel
            };

            Controls.AddRange(new Control[]
            {
                lblCurrent, _rbPercent, _nudPercent, lblPercent,
                _rbPixels, _nudWidth, lblTimes, _nudHeight, lblPx,
                _chkRatio, _lblResult, _btnOk, btnCancel
            });

            AcceptButton = _btnOk;
            CancelButton = btnCancel;

            _rbPercent.CheckedChanged += (s, e) => ModeChanged();
            _rbPixels.CheckedChanged += (s, e) => ModeChanged();
            _nudPercent.ValueChanged += (s, e) => Recompute();
            _nudWidth.ValueChanged += (s, e) => WidthChanged();
            _nudHeight.ValueChanged += (s, e) => HeightChanged();
            _chkRatio.CheckedChanged += (s, e) => RatioChanged();

            ModeChanged();
        }

        private void ModeChanged()
        {
            bool pixels = _rbPixels.Checked;
            _nudPercent.Enabled = !pixels;
            _nudWidth.Enabled = pixels;
            _nudHeight.Enabled = pixels;
            _chkRatio.Enabled = pixels;
            Recompute();
        }

        private void RatioChanged()
        {
            if (_chkRatio.Checked) WidthChanged();
            else Recompute();
        }

        // Proportions conservées : modifier la largeur recalcule la hauteur, et inversement.
        private void WidthChanged()
        {
            if (!_updating && _chkRatio.Checked)
            {
                _updating = true;
                try { SetValue(_nudHeight, RoundToInt((double)_nudWidth.Value * _origH / _origW)); }
                finally { _updating = false; }
            }
            Recompute();
        }

        private void HeightChanged()
        {
            if (!_updating && _chkRatio.Checked)
            {
                _updating = true;
                try { SetValue(_nudWidth, RoundToInt((double)_nudHeight.Value * _origW / _origH)); }
                finally { _updating = false; }
            }
            Recompute();
        }

        private static int RoundToInt(double v)
        {
            return (int)Math.Round(v, MidpointRounding.AwayFromZero);
        }

        private static void SetValue(NumericUpDown nud, int value)
        {
            decimal v = value;
            if (v < nud.Minimum) v = nud.Minimum;
            if (v > nud.Maximum) v = nud.Maximum;
            nud.Value = v;
        }

        // Calcule la taille demandée et met à jour le message et le bouton OK.
        private void Recompute()
        {
            int w;
            int h;
            if (_rbPercent.Checked)
            {
                double f = (double)_nudPercent.Value / 100.0;
                w = Math.Max(1, RoundToInt(_origW * f));
                h = Math.Max(1, RoundToInt(_origH * f));
            }
            else
            {
                w = (int)_nudWidth.Value;
                h = (int)_nudHeight.Value;
            }

            NewWidth = w;
            NewHeight = h;

            if (w > MaxSide || h > MaxSide || (long)w * h > MaxPixels)
            {
                _lblResult.Text = "Trop grand : " + w + " × " + h + " px (maximum 16384 px de côté et 64 millions de pixels).";
                _lblResult.ForeColor = Color.Firebrick;
                _btnOk.Enabled = false;
            }
            else if (w == _origW && h == _origH)
            {
                _lblResult.Text = "Nouvelle taille : " + w + " × " + h + " px (aucun changement)";
                _lblResult.ForeColor = SystemColors.GrayText;
                _btnOk.Enabled = false;
            }
            else
            {
                _lblResult.Text = "Nouvelle taille : " + w + " × " + h + " px";
                _lblResult.ForeColor = SystemColors.ControlText;
                _btnOk.Enabled = true;
            }
        }
    }
}
