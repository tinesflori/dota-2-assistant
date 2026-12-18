using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Окно «Голоса»: выбрать голос озвучки (Ирина, Денис, Дмитрий, Руслан, голоса Windows)
    /// и скачать недостающий голос Piper прямо из программы (бесплатно, ~13 МБ, работает офлайн).
    /// </summary>
    public class VoiceManagerForm : Form
    {
        private readonly AppSettings _settings;
        private ListView lvVoices;
        private Label lblStatus;
        private Label lblCurrent;
        private Button btnTest;
        private Button btnDownload;
        private Button btnClose;
        private bool _filling;
        private bool _busy;

        /// <summary>Выбор голоса изменён (чтобы настройки/главное окно обновили статус).</summary>
        public event Action VoiceChanged;

        public string SelectedVoiceId
        {
            get
            {
                VoiceOption o = SelectedOption;
                return o != null ? o.Id : "";
            }
        }

        private VoiceOption SelectedOption
        {
            get
            {
                if (lvVoices == null || lvVoices.SelectedItems.Count == 0) return null;
                return lvVoices.SelectedItems[0].Tag as VoiceOption;
            }
        }

        public VoiceManagerForm(AppSettings settings)
        {
            _settings = settings ?? new AppSettings();
            Text = "Голоса — Dota 2 Помощник";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(640, 500);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(245, 246, 250);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.Padding = new Padding(16, 12, 16, 12);
            t.ColumnCount = 1;
            t.RowCount = 6;
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

            Label title = new Label();
            title.Dock = DockStyle.Fill;
            title.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(24, 34, 64);
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.Text = "Голоса озвучки подсказок";

            Label info = new Label();
            info.Dock = DockStyle.Fill;
            info.ForeColor = Color.FromArgb(70, 80, 100);
            info.Font = new Font("Segoe UI", 9f);
            info.Text = "Выбери голос в списке. Недостающий голос Piper можно скачать прямо отсюда (бесплатно, ~13 МБ, один раз), он работает офлайн.";

            lblCurrent = new Label();
            lblCurrent.Dock = DockStyle.Fill;
            lblCurrent.ForeColor = Color.FromArgb(55, 65, 90);
            lblCurrent.Font = new Font("Segoe UI", 8.5f);
            lblCurrent.TextAlign = ContentAlignment.MiddleLeft;
            lblCurrent.Text = "Сейчас: " + VoiceService.StatusText;

            lvVoices = new ListView();
            lvVoices.Dock = DockStyle.Fill;
            lvVoices.View = View.Details;
            lvVoices.FullRowSelect = true;
            lvVoices.MultiSelect = false;
            lvVoices.HideSelection = false;
            lvVoices.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            lvVoices.Font = new Font("Segoe UI", 9.5f);
            lvVoices.BackColor = Color.White;
            lvVoices.Columns.Add("Голос", 215);
            lvVoices.Columns.Add("Статус", 375);
            lvVoices.SelectedIndexChanged += delegate { if (!_filling) UpdateSelectionUi(); };
            lvVoices.DoubleClick += delegate { OnTestClick(); };

            lblStatus = new Label();
            lblStatus.Dock = DockStyle.Fill;
            lblStatus.ForeColor = Color.FromArgb(55, 65, 90);
            lblStatus.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblStatus.AutoEllipsis = true;
            lblStatus.Text = "Выбери голос в списке.";

            FlowLayoutPanel flp = new FlowLayoutPanel();
            flp.Dock = DockStyle.Fill;
            flp.FlowDirection = FlowDirection.RightToLeft;
            flp.Padding = new Padding(0, 6, 0, 0);

            btnClose = new Button();
            btnClose.Text = "Закрыть";
            btnClose.Width = 90;
            btnClose.Height = 32;
            btnClose.Font = new Font("Segoe UI", 9f);
            btnClose.Click += delegate { Close(); };
            flp.Controls.Add(btnClose);

            btnDownload = new Button();
            btnDownload.Text = "⬇ Скачать выбранный голос";
            btnDownload.Width = 220;
            btnDownload.Height = 32;
            btnDownload.Font = new Font("Segoe UI", 9f);
            btnDownload.Click += delegate { OnDownloadClick(); };
            flp.Controls.Add(btnDownload);

            btnTest = new Button();
            btnTest.Text = "Выбрать и проверить";
            btnTest.Width = 190;
            btnTest.Height = 32;
            btnTest.BackColor = Color.FromArgb(46, 160, 67);
            btnTest.ForeColor = Color.White;
            btnTest.FlatStyle = FlatStyle.Flat;
            btnTest.FlatAppearance.BorderSize = 0;
            btnTest.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnTest.Click += delegate { OnTestClick(); };
            flp.Controls.Add(btnTest);

            t.Controls.Add(title, 0, 0);
            t.Controls.Add(info, 0, 1);
            t.Controls.Add(lblCurrent, 0, 2);
            t.Controls.Add(lvVoices, 0, 3);
            t.Controls.Add(lblStatus, 0, 4);
            t.Controls.Add(flp, 0, 5);
            Controls.Add(t);
            CancelButton = btnClose;

            Shown += delegate { RefreshVoices(_settings.VoiceName); };
        }

        /// <summary>Перечитать список голосов и их статусы (установлен / можно скачать).</summary>
        public void RefreshVoices(string selectId)
        {
            if (lvVoices == null) return;
            if (string.IsNullOrEmpty(selectId)) selectId = _settings.VoiceName;
            if (string.IsNullOrEmpty(selectId)) selectId = "auto";
            _filling = true;
            try
            {
                lvVoices.BeginUpdate();
                lvVoices.Items.Clear();
                ListViewItem selectItem = null;
                foreach (VoiceOption o in VoiceService.GetVoiceOptions())
                {
                    ListViewItem it = new ListViewItem(o.Title);
                    it.SubItems.Add(VoiceService.OptionStatusText(o));
                    it.Tag = o;
                    bool installed = VoiceService.IsOptionInstalled(o);
                    it.ForeColor = installed ? Color.FromArgb(25, 100, 50) : Color.FromArgb(150, 90, 20);
                    lvVoices.Items.Add(it);
                    if (string.Equals(o.Id, selectId, StringComparison.OrdinalIgnoreCase)) selectItem = it;
                }
                if (selectItem == null && lvVoices.Items.Count > 0) selectItem = lvVoices.Items[0];
                if (selectItem != null)
                {
                    selectItem.Selected = true;
                    selectItem.Focused = true;
                    lvVoices.FocusedItem = selectItem;
                    selectItem.EnsureVisible();
                }
                lvVoices.EndUpdate();
            }
            catch { try { lvVoices.EndUpdate(); } catch { } }
            _filling = false;
            try { lblCurrent.Text = "Сейчас: " + VoiceService.StatusText; } catch { }
            UpdateSelectionUi();
        }

        /// <summary>Выбрать строку голоса по id (auto / sapi:… / irina / denis / dmitri / ruslan).</summary>
        public void SelectVoice(string id)
        {
            if (lvVoices == null) return;
            RefreshVoices(id);
        }

        private void UpdateSelectionUi()
        {
            VoiceOption opt = SelectedOption;
            if (opt == null)
            {
                lblStatus.ForeColor = Color.FromArgb(55, 65, 90);
                lblStatus.Text = "Выбери голос в списке.";
                btnDownload.Enabled = false;
                btnTest.Enabled = !_busy;
                return;
            }
            bool installed = VoiceService.IsOptionInstalled(opt);
            lblStatus.ForeColor = installed ? Color.FromArgb(30, 110, 55) : Color.FromArgb(150, 90, 20);
            lblStatus.Text = "Выбрано: " + opt.Title + " — " + VoiceService.OptionStatusText(opt);
            btnDownload.Enabled = !_busy && opt.IsPiper && !VoiceService.HasPiperModel(opt.Id);
            btnTest.Enabled = !_busy;
            btnClose.Enabled = true;
        }

        private bool AskDownload(VoiceOption opt)
        {
            string msg;
            if (opt.Id == "auto")
                msg = "Русский голос ещё не установлен.\n\nСкачать бесплатный голосовой пак (Piper + Ирина, ~37 МБ, один раз, работает офлайн)?";
            else if (VoiceService.NormalizePiperId(opt.Id) == VoiceService.DefaultPiperId)
                msg = "Голос «Ирина» не установлен.\n\nСкачать бесплатный голосовой пак (Piper + Ирина, ~37 МБ, один раз, работает офлайн)?";
            else
                msg = "Голос «" + VoiceService.PiperDisplayName(opt.Id) + "» ещё не скачан (~13 МБ).\n\nСкачать бесплатно с GitHub прямо сейчас? Голос сохранится и будет работать офлайн.";
            return MessageBox.Show(this, msg, "Голоса", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        /// <summary>Скачивает голос при необходимости (с диалогом прогресса). true — голос готов к использованию.</summary>
        private bool EnsureVoiceReady(VoiceOption opt, bool ask)
        {
            if (opt == null) return false;
            if (opt.Id == "auto")
            {
                if (VoiceService.HasAnyVoice()) return true;
                if (!ask || !AskDownload(opt)) return false;
                return RunInstall("");
            }
            if (opt.IsPiper)
            {
                if (VoiceService.HasPiperModel(opt.Id)) return true;
                if (!ask || !AskDownload(opt)) return false;
                string id = VoiceService.NormalizePiperId(opt.Id);
                return RunInstall(id == VoiceService.DefaultPiperId ? "" : id);
            }
            // голос Windows SAPI — скачивать нечего
            if (VoiceService.IsOptionInstalled(opt)) return true;
            lblStatus.ForeColor = Color.FromArgb(170, 60, 30);
            lblStatus.Text = "Голос Windows не найден в системе — выбери голос Piper (Ирина, Денис, Дмитрий или Руслан).";
            return false;
        }

        private bool RunInstall(string voiceId)
        {
            _busy = true;
            UpdateSelectionUi();
            bool ok = false;
            string before = SelectedVoiceId;
            try
            {
                using (VoiceInstallForm vf = new VoiceInstallForm(voiceId))
                {
                    vf.ShowDialog(this);
                    ok = vf.Success;
                }
            }
            catch (Exception ex)
            {
                lblStatus.ForeColor = Color.FromArgb(170, 60, 30);
                lblStatus.Text = "Ошибка установки голоса: " + ex.Message;
                ok = false;
            }
            finally
            {
                _busy = false;
                try { VoiceService.Reset(); } catch { }
                RefreshVoices(string.IsNullOrEmpty(before) ? _settings.VoiceName : before);
            }
            return ok;
        }

        private void SaveAndApply(VoiceOption opt)
        {
            _settings.VoiceName = opt.Id;
            _settings.Save();
            VoiceService.SetVoice(opt.Id);
            VoiceService.Reset();
            RefreshVoices(opt.Id);
            if (VoiceChanged != null) { try { VoiceChanged(); } catch { } }
        }

        private void OnTestClick()
        {
            if (_busy) return;
            VoiceOption opt = SelectedOption;
            if (opt == null) return;
            if (!EnsureVoiceReady(opt, true)) return;
            SaveAndApply(opt);
            if (lblCurrent != null) lblCurrent.Text = "Сейчас: " + VoiceService.StatusText;
            if (!VoiceService.IsAvailable)
            {
                lblStatus.ForeColor = Color.FromArgb(170, 60, 30);
                lblStatus.Text = "Голос недоступен: " + VoiceService.StatusText;
                return;
            }
            try { VoiceService.Speak("Голосовые подсказки включены. Удачи в игре!"); } catch { }
            lblStatus.ForeColor = Color.FromArgb(30, 110, 55);
            lblStatus.Text = "🔊 Проверочная фраза произнесена · " + VoiceService.StatusText;
        }

        private void OnDownloadClick()
        {
            if (_busy) return;
            VoiceOption opt = SelectedOption;
            if (opt == null) return;
            if (!opt.IsPiper)
            {
                MessageBox.Show(this, "Этот голос не нужно скачивать: голос Windows уже в системе, а «Авто» выбирает доступный голос сам.\n\nВыбери Ирину, Дениса, Дмитрия или Руслана и нажми «Скачать выбранный голос».", "Голоса", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (VoiceService.HasPiperModel(opt.Id))
            {
                MessageBox.Show(this, "Голос «" + VoiceService.PiperDisplayName(opt.Id) + "» уже установлен — нажми «Выбрать и проверить».", "Голоса", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!EnsureVoiceReady(opt, true)) return;
            SaveAndApply(opt);
            lblCurrent.Text = "Сейчас: " + VoiceService.StatusText;
            if (VoiceService.IsAvailable)
            {
                try { VoiceService.Speak("Голосовые подсказки включены. Удачи в игре!"); } catch { }
                lblStatus.ForeColor = Color.FromArgb(30, 110, 55);
                lblStatus.Text = "✅ Голос установлен и выбран · " + VoiceService.StatusText;
            }
            else
            {
                lblStatus.ForeColor = Color.FromArgb(170, 60, 30);
                lblStatus.Text = "Голос установлен, но пока недоступен: " + VoiceService.StatusText;
            }
        }
    }
}
