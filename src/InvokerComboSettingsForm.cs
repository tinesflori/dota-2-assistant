using System;
using System.Drawing;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>Компактное окно настроек комбо-панели Invoker: показ, АВТО, размер, прозрачность, положение, сброс комбо.</summary>
    public class InvokerComboSettingsForm : Form
    {
        private readonly AppSettings _settings;
        private CheckBox chkShow;
        private CheckBox chkAuto;
        private NumericUpDown nudScale;
        private NumericUpDown nudOpacity;
        private ComboBox cboPos;
        private ComboBox cboStyle;
        private CheckBox chkReset;
        private Button btnOk;
        private Button btnCancel;

        public bool ResetCombosRequested { get; private set; }

        private static readonly string[] PosKeys = { "top-center", "top-left", "top-right", "bottom-center", "custom" };
        private static readonly string[] PosLabels = { "Сверху по центру", "Сверху слева", "Сверху справа", "Снизу по центру", "Своё (перетаскивание)" };

        public static int PosToIndex(string pos)
        {
            for (int i = 0; i < PosKeys.Length; i++) if (string.Equals(PosKeys[i], pos, StringComparison.OrdinalIgnoreCase)) return i;
            return 0;
        }

        public static string IndexToPos(int idx)
        {
            if (idx < 0 || idx >= PosKeys.Length) return "top-center";
            return PosKeys[idx];
        }

        public InvokerComboSettingsForm(AppSettings s)
        {
            _settings = s ?? new AppSettings();
            Text = "Настройки панели Invoker — Dota 2 Помощник";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(392, 346);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(245, 246, 250);

            Label title = new Label();
            title.Text = "Комбо-панель скиллов Invoker";
            title.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(32, 38, 54);
            title.AutoSize = true;
            title.Location = new Point(16, 12);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "Компактная панель · настройки применяются после «Сохранить»";
            sub.Font = new Font("Segoe UI", 8.2f);
            sub.ForeColor = Color.FromArgb(110, 120, 140);
            sub.AutoSize = true;
            sub.Location = new Point(18, 36);
            Controls.Add(sub);

            chkShow = new CheckBox();
            chkShow.Text = "Показывать панель в матче за Invoker";
            chkShow.Checked = _settings.InvokerCooldownPanelEnabled;
            chkShow.AutoSize = true;
            chkShow.Location = new Point(18, 64);
            Controls.Add(chkShow);

            chkAuto = new CheckBox();
            chkAuto.Text = "Автопереключение шагов по кастам (АВТО)";
            chkAuto.Checked = _settings.InvokerComboAutoSwitcher;
            chkAuto.AutoSize = true;
            chkAuto.Location = new Point(18, 88);
            Controls.Add(chkAuto);

            Label lScale = new Label();
            lScale.Text = "Размер панели:";
            lScale.AutoSize = true;
            lScale.Location = new Point(18, 122);
            Controls.Add(lScale);
            nudScale = new NumericUpDown();
            nudScale.Minimum = 60;
            nudScale.Maximum = 160;
            nudScale.Increment = 5;
            int scale = _settings.InvokerComboScale;
            if (scale < 60 || scale > 160) scale = 100;
            nudScale.Value = scale;
            nudScale.Location = new Point(178, 119);
            nudScale.Width = 66;
            Controls.Add(nudScale);
            Label lScalePct = new Label();
            lScalePct.Text = "%  (60–160)";
            lScalePct.AutoSize = true;
            lScalePct.Font = new Font("Segoe UI", 8.2f);
            lScalePct.ForeColor = Color.FromArgb(110, 120, 140);
            lScalePct.Location = new Point(248, 122);
            Controls.Add(lScalePct);

            Label lOp = new Label();
            lOp.Text = "Прозрачность панели:";
            lOp.AutoSize = true;
            lOp.Location = new Point(18, 150);
            Controls.Add(lOp);
            nudOpacity = new NumericUpDown();
            nudOpacity.Minimum = 30;
            nudOpacity.Maximum = 100;
            nudOpacity.Increment = 5;
            int op = _settings.InvokerComboOpacity;
            if (op < 30 || op > 100) op = 90;
            nudOpacity.Value = op;
            nudOpacity.Location = new Point(178, 147);
            nudOpacity.Width = 66;
            Controls.Add(nudOpacity);
            Label lOpPct = new Label();
            lOpPct.Text = "%  (30–100)";
            lOpPct.AutoSize = true;
            lOpPct.Font = new Font("Segoe UI", 8.2f);
            lOpPct.ForeColor = Color.FromArgb(110, 120, 140);
            lOpPct.Location = new Point(248, 150);
            Controls.Add(lOpPct);

            Label lPos = new Label();
            lPos.Text = "Положение на экране:";
            lPos.AutoSize = true;
            lPos.Location = new Point(18, 178);
            Controls.Add(lPos);
            cboPos = new ComboBox();
            cboPos.DropDownStyle = ComboBoxStyle.DropDownList;
            cboPos.Items.AddRange(PosLabels);
            string curPos = _settings.InvokerCooldownUseCustomPos ? "custom" : (_settings.InvokerComboPosition ?? "top-center");
            cboPos.SelectedIndex = PosToIndex(curPos);
            cboPos.Location = new Point(178, 175);
            cboPos.Width = 190;
            Controls.Add(cboPos);

            Label lStyle = new Label();
            lStyle.Text = "Вид панели:";
            lStyle.AutoSize = true;
            lStyle.Location = new Point(18, 206);
            Controls.Add(lStyle);
            cboStyle = new ComboBox();
            cboStyle.DropDownStyle = ComboBoxStyle.DropDownList;
            cboStyle.Items.AddRange(new string[] { "Старая (только КД способностей)", "Новая (комбо-конструктор)" });
            cboStyle.SelectedIndex = string.Equals(_settings.InvokerPanelStyle, "combo", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            cboStyle.Location = new Point(178, 203);
            cboStyle.Width = 190;
            Controls.Add(cboStyle);

            chkReset = new CheckBox();
            chkReset.Text = "Сбросить все 6 комбо к стандартным";
            chkReset.Checked = false;
            chkReset.AutoSize = true;
            chkReset.Location = new Point(18, 236);
            Controls.Add(chkReset);

            Label note = new Label();
            note.Text = "Старая панель — простой список КД скиллов Invoker (как в ранних версиях). Новая — компактный комбо-конструктор с шагами и АВТО.\nПанель перетаскивается мышью за заголовок; ПКМ по заголовку комбо-панели открывает эти настройки.";
            note.Font = new Font("Segoe UI", 8.2f);
            note.ForeColor = Color.FromArgb(110, 120, 140);
            note.Location = new Point(18, 262);
            note.Size = new Size(360, 38);
            Controls.Add(note);

            btnOk = new Button();
            btnOk.Text = "Сохранить";
            btnOk.Width = 92;
            btnOk.Height = 30;
            btnOk.Location = new Point(196, 308);
            btnOk.BackColor = Color.FromArgb(46, 160, 67);
            btnOk.ForeColor = Color.White;
            btnOk.FlatStyle = FlatStyle.Flat;
            btnOk.FlatAppearance.BorderSize = 0;
            btnOk.Click += delegate
            {
                ApplyTo(_settings);
                DialogResult = DialogResult.OK;
            };
            Controls.Add(btnOk);

            btnCancel = new Button();
            btnCancel.Text = "Отмена";
            btnCancel.Width = 92;
            btnCancel.Height = 30;
            btnCancel.Location = new Point(294, 308);
            btnCancel.DialogResult = DialogResult.Cancel;
            Controls.Add(btnCancel);

            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }

        private void ApplyTo(AppSettings s)
        {
            ResetCombosRequested = chkReset.Checked;
            s.InvokerCooldownPanelEnabled = chkShow.Checked;
            s.InvokerComboAutoSwitcher = chkAuto.Checked;
            s.InvokerComboScale = (int)nudScale.Value;
            s.InvokerComboOpacity = (int)nudOpacity.Value;
            s.InvokerPanelStyle = cboStyle.SelectedIndex == 1 ? "combo" : "classic";
            string pos = IndexToPos(cboPos.SelectedIndex);
            if (pos != "custom")
            {
                s.InvokerComboPosition = pos;
                s.InvokerCooldownUseCustomPos = false;
            }
            else if (!s.InvokerCooldownUseCustomPos)
            {
                s.InvokerComboPosition = "custom";
            }
            if (chkReset.Checked)
            {
                s.InvokerComboData = "";
                s.InvokerComboSelected = 0;
            }
        }
    }
}
