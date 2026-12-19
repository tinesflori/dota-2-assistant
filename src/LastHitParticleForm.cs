using System;
using System.Drawing;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>Окно настройки партиклов на последний удар / денай крипа.</summary>
    public class LastHitParticleForm : Form
    {
        private CheckBox chkEnabled;
        private ComboBox cboStyle;
        private ComboBox cboHitColor;
        private ComboBox cboDenyColor;
        private NumericUpDown nudSize;
        private NumericUpDown nudCount;
        private readonly AppSettings _settings;
        private readonly Action<AppSettings> _preview;

        public LastHitParticleForm(AppSettings s, Action<AppSettings> preview)
        {
            _settings = s;
            _preview = preview;
            Text = "Партиклы ластхита — Dota 2 Помощник";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(470, 390);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(245, 246, 250);

            Label title = new Label();
            title.Text = "Партиклы на ластхит и денай";
            title.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(24, 34, 64);
            title.AutoSize = true;
            title.Location = new Point(16, 12);

            Label sub = new Label();
            sub.Text = "Вспышка частиц появляется над крипом, когда засчитан твой ластхит или денай.";
            sub.ForeColor = Color.FromArgb(75, 85, 105);
            sub.Font = new Font("Segoe UI", 8.5f);
            sub.AutoSize = true;
            sub.Location = new Point(18, 42);

            chkEnabled = new CheckBox();
            chkEnabled.Text = "Показывать партиклы на ластхите и денае";
            chkEnabled.Checked = s.LastHitParticlesEnabled;
            chkEnabled.AutoSize = true;
            chkEnabled.Location = new Point(18, 70);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Location = new Point(14, 104);
            t.Size = new Size(442, 190);
            t.ColumnCount = 2;
            t.RowCount = 5;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 5; i++) t.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));

            cboStyle = new ComboBox();
            cboStyle.DropDownStyle = ComboBoxStyle.DropDownList;
            cboStyle.Items.AddRange(LastHitParticles.StyleChoices);
            cboStyle.SelectedIndex = LastHitParticles.StyleIndex(s.LastHitParticleStyle);
            cboStyle.Width = 200;

            cboHitColor = new ComboBox();
            cboHitColor.DropDownStyle = ComboBoxStyle.DropDownList;
            cboHitColor.Items.AddRange(LastHitParticles.ColorChoices);
            cboHitColor.SelectedIndex = LastHitParticles.ColorIndex(s.LastHitParticleColorHit);
            cboHitColor.Width = 200;

            cboDenyColor = new ComboBox();
            cboDenyColor.DropDownStyle = ComboBoxStyle.DropDownList;
            cboDenyColor.Items.AddRange(LastHitParticles.ColorChoices);
            cboDenyColor.SelectedIndex = LastHitParticles.ColorIndex(s.LastHitParticleColorDeny);
            cboDenyColor.Width = 200;

            nudSize = new NumericUpDown();
            nudSize.Minimum = 50;
            nudSize.Maximum = 160;
            nudSize.Increment = 10;
            nudSize.Value = Math.Max(50, Math.Min(160, s.LastHitParticleSize));
            nudSize.Width = 80;

            nudCount = new NumericUpDown();
            nudCount.Minimum = 4;
            nudCount.Maximum = 24;
            nudCount.Increment = 2;
            nudCount.Value = Math.Max(4, Math.Min(24, s.LastHitParticleCount));
            nudCount.Width = 80;

            AddRow(t, 0, "Стиль частиц:", cboStyle);
            AddRow(t, 1, "Цвет ластхита:", cboHitColor);
            AddRow(t, 2, "Цвет деная:", cboDenyColor);
            AddRow(t, 3, "Размер (%):", nudSize);
            AddRow(t, 4, "Количество частиц:", nudCount);

            Button btnPreview = new Button();
            btnPreview.Text = "✨ Проверить эффект";
            btnPreview.Width = 180;
            btnPreview.Height = 32;
            btnPreview.Location = new Point(18, 308);
            btnPreview.Click += delegate
            {
                try
                {
                    if (_preview == null) return;
                    AppSettings tmp = new AppSettings();
                    ApplyTo(tmp);
                    tmp.LastHitParticlesEnabled = true;
                    _preview(tmp);
                }
                catch { }
            };

            Button btnCancel = new Button();
            btnCancel.Text = "Отмена";
            btnCancel.Width = 100;
            btnCancel.Height = 32;
            btnCancel.DialogResult = DialogResult.Cancel;
            btnCancel.Location = new Point(240, 344);

            Button btnOk = new Button();
            btnOk.Text = "Сохранить";
            btnOk.Width = 120;
            btnOk.Height = 32;
            btnOk.BackColor = Color.FromArgb(46, 160, 67);
            btnOk.ForeColor = Color.White;
            btnOk.FlatStyle = FlatStyle.Flat;
            btnOk.FlatAppearance.BorderSize = 0;
            btnOk.Location = new Point(346, 344);
            btnOk.Click += delegate
            {
                ApplyTo(_settings);
                DialogResult = DialogResult.OK;
                Close();
            };

            Controls.Add(title);
            Controls.Add(sub);
            Controls.Add(chkEnabled);
            Controls.Add(t);
            Controls.Add(btnPreview);
            Controls.Add(btnCancel);
            Controls.Add(btnOk);
            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }

        private static void AddRow(TableLayoutPanel t, int row, string label, Control c)
        {
            Label l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(0, 6, 6, 0);
            t.Controls.Add(l, 0, row);
            c.Anchor = AnchorStyles.Left;
            c.Margin = new Padding(0, 3, 0, 0);
            t.Controls.Add(c, 1, row);
        }

        private void ApplyTo(AppSettings s)
        {
            ParticleStyleChoice st = cboStyle.SelectedItem as ParticleStyleChoice;
            ParticleColorChoice hc = cboHitColor.SelectedItem as ParticleColorChoice;
            ParticleColorChoice dc = cboDenyColor.SelectedItem as ParticleColorChoice;
            s.LastHitParticlesEnabled = chkEnabled.Checked;
            s.LastHitParticleStyle = LastHitParticles.NormalizeStyle(st != null ? st.Key : "sparks");
            s.LastHitParticleColorHit = LastHitParticles.NormalizeColorKey(hc != null ? hc.Key : "green", "green");
            s.LastHitParticleColorDeny = LastHitParticles.NormalizeColorKey(dc != null ? dc.Key : "red", "red");
            s.LastHitParticleSize = (int)nudSize.Value;
            s.LastHitParticleCount = (int)nudCount.Value;
        }
    }
}
