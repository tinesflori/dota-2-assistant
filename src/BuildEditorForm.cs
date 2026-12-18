using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>Редактор своей сборки героя на выбранную позицию (добавить/удалить/переставить предметы, экспорт/импорт).</summary>
    public class BuildEditorForm : Form
    {
        private readonly int _heroId;
        private readonly int _position;
        private readonly string _heroName;
        private readonly List<CustomBuildItem> _items = new List<CustomBuildItem>();
        private ListBox lstItems;
        private ComboBox cboPhase;
        private ComboBox cboItem;
        private Label lblHeader;
        private List<ItemInfo> _allItems;
        public CustomBuild Result = null;

        private class ItemChoice
        {
            public ItemInfo Info;
            public override string ToString()
            {
                if (Info == null) return "";
                return Info.Name + (Info.Cost > 0 ? "  (" + Info.Cost + ")" : "");
            }
        }

        public BuildEditorForm(int heroId, int position, string heroName, List<BuildItem> initial)
        {
            _heroId = heroId;
            _position = position;
            _heroName = heroName ?? OpenDota.HeroDisplayName(heroId);

            Text = "Своя сборка — " + _heroName;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(660, 560);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(245, 246, 250);

            lblHeader = new Label();
            lblHeader.Dock = DockStyle.Top;
            lblHeader.Height = 40;
            lblHeader.Padding = new Padding(12, 8, 8, 0);
            lblHeader.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
            lblHeader.ForeColor = Color.FromArgb(28, 38, 70);
            lblHeader.Text = _heroName + " · " + OpenDota.PositionName(position) + " — своя сборка";

            Panel pAdd = new Panel();
            pAdd.Dock = DockStyle.Top;
            pAdd.Height = 46;
            pAdd.Padding = new Padding(10, 8, 10, 4);

            Label lItem = new Label();
            lItem.Text = "Предмет:";
            lItem.AutoSize = true;
            lItem.Location = new Point(10, 12);
            cboItem = new ComboBox();
            cboItem.DropDownStyle = ComboBoxStyle.DropDown;
            cboItem.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            cboItem.AutoCompleteSource = AutoCompleteSource.ListItems;
            cboItem.Width = 250;
            cboItem.Location = new Point(72, 8);
            _allItems = OpenDota.GetAllItems();
            foreach (ItemInfo info in _allItems)
            {
                ItemChoice ch = new ItemChoice();
                ch.Info = info;
                cboItem.Items.Add(ch);
            }

            Label lPhase = new Label();
            lPhase.Text = "Фаза:";
            lPhase.AutoSize = true;
            lPhase.Location = new Point(334, 12);
            cboPhase = new ComboBox();
            cboPhase.DropDownStyle = ComboBoxStyle.DropDownList;
            cboPhase.Width = 150;
            cboPhase.Location = new Point(378, 8);
            cboPhase.Items.AddRange(new object[] { "Старт", "Ранняя игра", "Середина", "Поздняя игра" });
            cboPhase.SelectedIndex = 2;

            Button btnAdd = new Button();
            btnAdd.Text = "Добавить";
            btnAdd.Width = 96;
            btnAdd.Height = 28;
            btnAdd.Location = new Point(540, 7);
            btnAdd.Click += delegate { AddSelectedItem(); };

            pAdd.Controls.Add(lItem);
            pAdd.Controls.Add(cboItem);
            pAdd.Controls.Add(lPhase);
            pAdd.Controls.Add(cboPhase);
            pAdd.Controls.Add(btnAdd);

            Panel pList = new Panel();
            pList.Dock = DockStyle.Fill;
            pList.Padding = new Padding(10, 2, 10, 4);

            lstItems = new ListBox();
            lstItems.Dock = DockStyle.Fill;
            lstItems.IntegralHeight = false;
            lstItems.Font = new Font("Segoe UI", 10f);

            Panel pSide = new Panel();
            pSide.Dock = DockStyle.Right;
            pSide.Width = 150;
            pSide.Padding = new Padding(6, 0, 0, 0);
            Button btnUp = MakeBtn("▲ Выше", 0);
            Button btnDown = MakeBtn("▼ Ниже", 38);
            Button btnDel = MakeBtn("✖ Удалить", 76);
            btnUp.Click += delegate { MoveSelected(-1); };
            btnDown.Click += delegate { MoveSelected(1); };
            btnDel.Click += delegate { RemoveSelected(); };
            pSide.Controls.Add(btnUp);
            pSide.Controls.Add(btnDown);
            pSide.Controls.Add(btnDel);

            pList.Controls.Add(lstItems);
            pList.Controls.Add(pSide);

            Panel pBottom = new Panel();
            pBottom.Dock = DockStyle.Bottom;
            pBottom.Height = 54;
            pBottom.Padding = new Padding(10, 8, 10, 8);

            Button btnSave = new Button();
            btnSave.Text = "💾 Сохранить сборку";
            btnSave.Width = 165;
            btnSave.Height = 32;
            btnSave.BackColor = Color.FromArgb(46, 160, 67);
            btnSave.ForeColor = Color.White;
            btnSave.FlatStyle = FlatStyle.Flat;
            btnSave.FlatAppearance.BorderSize = 0;
            btnSave.Location = new Point(10, 10);
            btnSave.Click += delegate { SaveAndClose(); };

            Button btnReset = new Button();
            btnReset.Text = "Вернуть авто-сборку";
            btnReset.Width = 160;
            btnReset.Height = 32;
            btnReset.Location = new Point(182, 10);
            btnReset.Click += delegate
            {
                BuildStore.Delete(_heroId, _position);
                Result = null;
                DialogResult = DialogResult.OK;
            };

            Button btnExport = new Button();
            btnExport.Text = "📤 Экспорт";
            btnExport.Width = 100;
            btnExport.Height = 32;
            btnExport.Location = new Point(350, 10);
            btnExport.Click += delegate
            {
                try
                {
                    Clipboard.SetText(BuildStore.Export(CollectBuild()));
                    MessageBox.Show(this, "Код сборки скопирован в буфер обмена — отправь его другу. Он вставит код кнопкой «📥 Импорт».", "Экспорт сборки", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex) { MessageBox.Show(this, "Не удалось скопировать: " + ex.Message, "Экспорт", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };

            Button btnImport = new Button();
            btnImport.Text = "📥 Импорт";
            btnImport.Width = 100;
            btnImport.Height = 32;
            btnImport.Location = new Point(456, 10);
            btnImport.Click += delegate { ImportFromClipboard(); };

            Button btnCancel = new Button();
            btnCancel.Text = "Отмена";
            btnCancel.Width = 84;
            btnCancel.Height = 32;
            btnCancel.Location = new Point(562, 10);
            btnCancel.DialogResult = DialogResult.Cancel;

            pBottom.Controls.Add(btnSave);
            pBottom.Controls.Add(btnReset);
            pBottom.Controls.Add(btnExport);
            pBottom.Controls.Add(btnImport);
            pBottom.Controls.Add(btnCancel);

            Controls.Add(pList);
            Controls.Add(pBottom);
            Controls.Add(pAdd);
            Controls.Add(lblHeader);

            // начальное наполнение: своя сборка, если есть, иначе — текущая авто-сборка
            CustomBuild existing = BuildStore.Find(_heroId, _position);
            if (existing != null && existing.Items != null)
            {
                foreach (CustomBuildItem it in existing.Items) _items.Add(new CustomBuildItem { ItemId = it.ItemId, PhaseId = it.PhaseId });
                lblHeader.Text = _heroName + " · " + OpenDota.PositionName(position) + " — своя сборка (сохранена)";
            }
            else if (initial != null)
            {
                foreach (BuildItem b in initial) _items.Add(new CustomBuildItem { ItemId = b.ItemId, PhaseId = b.PhaseId });
            }
            RefreshList();
            AcceptButton = null;
            CancelButton = btnCancel;
        }

        private static Button MakeBtn(string text, int y)
        {
            Button b = new Button();
            b.Text = text;
            b.Width = 110;
            b.Height = 30;
            b.Location = new Point(6, y);
            return b;
        }

        private void AddSelectedItem()
        {
            ItemChoice ch = cboItem.SelectedItem as ItemChoice;
            if (ch == null)
            {
                // пользователь мог ввести имя вручную — ищем по имени
                string typed = (cboItem.Text ?? "").Trim().ToLowerInvariant();
                if (typed.Length > 0)
                {
                    foreach (ItemInfo info in _allItems)
                    {
                        if (info.Name != null && info.Name.ToLowerInvariant().StartsWith(typed)) { ch = new ItemChoice(); ch.Info = info; break; }
                    }
                }
            }
            if (ch == null || ch.Info == null)
            {
                MessageBox.Show(this, "Выбери предмет из списка (начни вводить название — сработает автодополнение).", "Своя сборка", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string[] ph = new string[] { "start", "early", "mid", "late" };
            int idx = Math.Max(0, Math.Min(3, cboPhase.SelectedIndex));
            CustomBuildItem it = new CustomBuildItem();
            it.ItemId = ch.Info.Id;
            it.PhaseId = ph[idx];
            // вставляем в конец выбранной фазы
            int insertAt = _items.Count;
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                if (BuildStore.PhaseOrder(_items[i].PhaseId) <= idx) { insertAt = i + 1; break; }
                insertAt = i;
            }
            _items.Insert(Math.Max(0, Math.Min(_items.Count, insertAt)), it);
            RefreshList();
            lstItems.SelectedIndex = Math.Max(0, Math.Min(_items.Count - 1, insertAt));
            cboItem.Text = "";
        }

        private void RemoveSelected()
        {
            if (lstItems.SelectedIndex < 0) return;
            _items.RemoveAt(lstItems.SelectedIndex);
            RefreshList();
        }

        private void MoveSelected(int delta)
        {
            int i = lstItems.SelectedIndex;
            int j = i + delta;
            if (i < 0 || j < 0 || j >= _items.Count) return;
            CustomBuildItem tmp = _items[i];
            _items[i] = _items[j];
            _items[j] = tmp;
            RefreshList();
            lstItems.SelectedIndex = j;
        }

        private void RefreshList()
        {
            lstItems.BeginUpdate();
            lstItems.Items.Clear();
            foreach (CustomBuildItem it in _items)
            {
                ItemInfo info = OpenDota.FindItem(it.ItemId);
                string name = info != null ? info.Name : "Предмет #" + it.ItemId;
                string cost = info != null && info.Cost > 0 ? "  ·  " + info.Cost + " зол." : "";
                lstItems.Items.Add(BuildStore.PhaseName(it.PhaseId) + "  |  " + name + cost);
            }
            lstItems.EndUpdate();
        }

        private CustomBuild CollectBuild()
        {
            CustomBuild b = new CustomBuild();
            b.HeroId = _heroId;
            b.Position = _position;
            b.HeroName = _heroName;
            foreach (CustomBuildItem it in _items) b.Items.Add(new CustomBuildItem { ItemId = it.ItemId, PhaseId = it.PhaseId });
            return b;
        }

        private void SaveAndClose()
        {
            if (_items.Count == 0)
            {
                MessageBox.Show(this, "Добавь хотя бы один предмет в сборку.", "Своя сборка", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Result = CollectBuild();
            BuildStore.Save(Result);
            DialogResult = DialogResult.OK;
        }

        private void ImportFromClipboard()
        {
            string code = "";
            try { code = Clipboard.GetText(); } catch { }
            if (string.IsNullOrEmpty(code))
            {
                MessageBox.Show(this, "Буфер обмена пуст. Скопируй код сборки (начинается с DAB1:) и нажми «Импорт» ещё раз.", "Импорт сборки", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string err;
            CustomBuild b = BuildStore.Import(code, out err);
            if (b == null)
            {
                MessageBox.Show(this, err, "Импорт сборки", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            BuildStore.Save(b);
            Result = b;
            MessageBox.Show(this, "Импортирована сборка: " + (b.HeroName ?? OpenDota.HeroDisplayName(b.HeroId)) + " · " + OpenDota.PositionName(b.Position) + ".", "Импорт сборки", MessageBoxButtons.OK, MessageBoxIcon.Information);
            DialogResult = DialogResult.OK;
        }
    }
}
