using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Ручной выбор врагов для окна «КД врагов» (если драфт GSI не пришёл или нужно переопределить).
    /// Показывает героев, у которых есть вижн-способности, с ориентировочным кулдауном.
    /// </summary>
    public class EnemyPickerForm : Form
    {
        private CheckedListBox clb;
        private readonly List<string> _heroes = new List<string>();

        public EnemyPickerForm(string selectedCsv)
        {
            Text = "Враги для окна «КД врагов» — Dota 2 Помощник";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(400, 480);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(245, 246, 250);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.Padding = new Padding(14);
            t.ColumnCount = 1;
            t.RowCount = 5;
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

            Label title = new Label();
            title.Dock = DockStyle.Fill;
            title.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(24, 34, 64);
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.Text = "Враги с вижн-способностями";

            Label info = new Label();
            info.Dock = DockStyle.Fill;
            info.ForeColor = Color.FromArgb(70, 80, 100);
            info.Font = new Font("Segoe UI", 8.5f);
            info.Text = "Отметь до 5 врагов в этом матче — они появятся в окне «КД врагов» (клик по строке = враг применил способность). Если оставить пустым — враги определяются автоматически по экрану/драфту GSI.";

            clb = new CheckedListBox();
            clb.Dock = DockStyle.Fill;
            clb.CheckOnClick = true;
            clb.Font = new Font("Segoe UI", 9.5f);
            clb.BackColor = Color.White;
            clb.IntegralHeight = false;
            clb.ItemCheck += delegate(object sender, ItemCheckEventArgs e)
            {
                if (e.NewValue != CheckState.Checked) return;
                int cnt = 0;
                for (int i = 0; i < clb.Items.Count; i++)
                    if (i != e.Index && clb.GetItemChecked(i)) cnt++;
                if (cnt >= 5) e.NewValue = CheckState.Unchecked;
            };

            HashSet<string> selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(selectedCsv))
            {
                foreach (string p in selectedCsv.Split(','))
                {
                    string s = p.Trim();
                    if (s.Length > 0) selected.Add(s);
                }
            }
            HashSet<string> added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int idx = 0;
            foreach (EnemyVisionAbility ab in EnemyVisionCatalog.All)
            {
                if (string.IsNullOrEmpty(ab.OwnerHero) || !added.Add(ab.OwnerHero)) continue;
                EnemyVisionAbility prim = EnemyVisionCatalog.PrimaryForHero(ab.OwnerHero);
                if (prim == null) continue;
                string text = ab.OwnerHero + " — " + prim.Display + " (≈" + prim.Cooldown + "с)";
                _heroes.Add(ab.OwnerHero);
                clb.Items.Add(text);
                if (selected.Contains(ab.OwnerHero)) clb.SetItemChecked(idx, true);
                idx++;
            }

            Label hint = new Label();
            hint.Dock = DockStyle.Fill;
            hint.ForeColor = Color.DimGray;
            hint.Font = new Font("Segoe UI", 8.5f);
            hint.TextAlign = ContentAlignment.MiddleLeft;
            hint.Text = "Можно выбрать и после драфта — окно сразу покажет этих врагов.";

            FlowLayoutPanel flp = new FlowLayoutPanel();
            flp.Dock = DockStyle.Fill;
            flp.FlowDirection = FlowDirection.RightToLeft;
            flp.Padding = new Padding(0, 6, 0, 0);

            Button btnCancel = new Button();
            btnCancel.Text = "Отмена";
            btnCancel.Width = 90;
            btnCancel.Height = 30;
            btnCancel.DialogResult = DialogResult.Cancel;
            flp.Controls.Add(btnCancel);

            Button btnOk = new Button();
            btnOk.Text = "Сохранить";
            btnOk.Width = 110;
            btnOk.Height = 30;
            btnOk.BackColor = Color.FromArgb(46, 160, 67);
            btnOk.ForeColor = Color.White;
            btnOk.FlatStyle = FlatStyle.Flat;
            btnOk.FlatAppearance.BorderSize = 0;
            btnOk.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            flp.Controls.Add(btnOk);

            Button btnClear = new Button();
            btnClear.Text = "Снять все (брать из драфта)";
            btnClear.Width = 200;
            btnClear.Height = 30;
            btnClear.Click += delegate
            {
                for (int i = 0; i < clb.Items.Count; i++) clb.SetItemChecked(i, false);
            };
            flp.Controls.Add(btnClear);

            t.Controls.Add(title, 0, 0);
            t.Controls.Add(info, 0, 1);
            t.Controls.Add(clb, 0, 2);
            t.Controls.Add(hint, 0, 3);
            t.Controls.Add(flp, 0, 4);
            Controls.Add(t);
            CancelButton = btnCancel;
        }

        /// <summary>Выбранные враги через запятую (имена героев как в OpenDota, например «Bounty Hunter,Spectre»).</summary>
        public string SelectedCsv
        {
            get
            {
                List<string> sel = new List<string>();
                for (int i = 0; i < clb.Items.Count && i < _heroes.Count; i++)
                    if (clb.GetItemChecked(i) && !sel.Contains(_heroes[i])) sel.Add(_heroes[i]);
                return string.Join(",", sel.ToArray());
            }
        }

        /// <summary>Для тестов: отметить/снять героя по имени.</summary>
        public void SetHeroChecked(string heroName, bool on)
        {
            for (int i = 0; i < _heroes.Count && i < clb.Items.Count; i++)
                if (string.Equals(_heroes[i], heroName, StringComparison.OrdinalIgnoreCase)) clb.SetItemChecked(i, on);
        }
    }
}
