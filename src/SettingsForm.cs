using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    public class SettingsForm : Form
    {
        private NumericUpDown nudInterval;
        private NumericUpDown nudCooldown;
        private CheckBox chkOnlyDota;
        private CheckBox chkSound;
        private CheckBox chkTray;
        private TextBox txtBaseUrl;
        private TextBox txtModel;
        private TextBox txtKey;
        private CheckBox chkShowKey;
        private CheckBox chkOverlayAutoAi;
        private ComboBox cboOverlayPos;
        private ComboBox cboOverlayMode;
        private CheckBox chkScreenAutoAi;
        private NumericUpDown nudOverlayOpacity;
        private NumericUpDown nudOverlayScale;
        private CheckBox chkOverlayTips;
        private CheckBox chkOverlayAiBlock;
        private CheckBox chkOverlayScrBlock;
        private CheckBox chkOverlayBar;
        private CheckBox chkCooldownPanel;
        private CheckBox chkInvokerPanel;
        private CheckBox chkEnemyAiScan;
        private CheckBox chkVoice;
        private ComboBox cboBuildSource;
        private CheckBox chkOverlayCounters;
        private Label lblVoiceStatus;
        private AppSettings _settings;

        public SettingsForm(AppSettings s)
        {
            _settings = s;
            Text = "Настройки — Dota 2 Помощник";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(620, 1056);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(245, 246, 250);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.Padding = new Padding(14);
            t.ColumnCount = 2;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            AddHeader(t, "Наблюдение за экраном");
            nudInterval = AddNumeric(t, "Интервал проверки экрана (сек):", 6, 600, s.IntervalSeconds);
            nudCooldown = AddNumeric(t, "Пауза между повторами одной ошибки (сек):", 10, 3600, s.CooldownSeconds);
            chkOnlyDota = AddCheck(t, "Проверять только когда запущена Dota 2", s.OnlyWhenDota);
            chkSound = AddCheck(t, "Звуковой сигнал при найденной ошибке", s.SoundEnabled);
            chkTray = AddCheck(t, "Всплывающее уведомление в трее", s.TrayNotifications);

            AddHeader(t, "Оверлей поверх игры");
            t.Controls.Add(MakeLabel("Источник билда героя:"), 0, t.RowCount);
            cboBuildSource = new ComboBox();
            cboBuildSource.DropDownStyle = ComboBoxStyle.DropDownList;
            cboBuildSource.Items.AddRange(new object[] { "OpenDota — популярные предметы", "Dotabuff — топ предметов + скиллы" });
            cboBuildSource.SelectedIndex = s.BuildSource == "dotabuff" ? 1 : 0;
            cboBuildSource.Width = 330;
            cboBuildSource.Anchor = AnchorStyles.Left;
            t.Controls.Add(cboBuildSource, 1, t.RowCount);
            t.RowCount++;
            chkOverlayCounters = AddCheck(t, "Ветка «Контр-предметы против врагов» в оверлее и на вкладке билда", s.OverlayShowCounters);
            chkOverlayAutoAi = AddCheck(t, "Автосоветы ИИ в оверлее (примерно каждые 45 секунд в матче)", s.OverlayAutoAi);
            chkScreenAutoAi = AddCheck(t, "Авто-взгляд ИИ на экран (каждые ~30 секунд в матче, Ctrl+Shift+Q — сейчас)", s.ScreenAutoAi);
            t.Controls.Add(MakeLabel("Вид оверлея:"), 0, t.RowCount);
            cboOverlayMode = new ComboBox();
            cboOverlayMode.DropDownStyle = ComboBoxStyle.DropDownList;
            cboOverlayMode.Items.AddRange(new object[] { "Полный (герой, статистика, сборка, советы, ИИ)", "Только сборка (компактный)" });
            cboOverlayMode.SelectedIndex = s.OverlayMode == "build" ? 1 : 0;
            cboOverlayMode.Width = 280;
            cboOverlayMode.Anchor = AnchorStyles.Left;
            t.Controls.Add(cboOverlayMode, 1, t.RowCount);
            t.RowCount++;
            t.Controls.Add(MakeLabel("Прозрачность и масштаб:"), 0, t.RowCount);
            FlowLayoutPanel flpOvNum = new FlowLayoutPanel();
            flpOvNum.Dock = DockStyle.Fill;
            flpOvNum.AutoSize = true;
            flpOvNum.WrapContents = false;
            flpOvNum.Margin = new Padding(0);
            Label lOp = new Label();
            lOp.Text = "Прозрачность, %:";
            lOp.AutoSize = true;
            lOp.Margin = new Padding(0, 6, 3, 0);
            lOp.Font = new Font("Segoe UI", 8.5f);
            nudOverlayOpacity = new NumericUpDown();
            nudOverlayOpacity.Minimum = 40;
            nudOverlayOpacity.Maximum = 100;
            nudOverlayOpacity.Value = Math.Max(40, Math.Min(100, s.OverlayOpacity));
            nudOverlayOpacity.Width = 52;
            nudOverlayOpacity.Margin = new Padding(0, 3, 8, 0);
            Label lSc = new Label();
            lSc.Text = "Масштаб, %:";
            lSc.AutoSize = true;
            lSc.Margin = new Padding(0, 6, 3, 0);
            lSc.Font = new Font("Segoe UI", 8.5f);
            nudOverlayScale = new NumericUpDown();
            nudOverlayScale.Minimum = 75;
            nudOverlayScale.Maximum = 150;
            nudOverlayScale.Increment = 5;
            nudOverlayScale.Value = Math.Max(75, Math.Min(150, s.OverlayScale));
            nudOverlayScale.Width = 52;
            nudOverlayScale.Margin = new Padding(0, 3, 0, 0);
            flpOvNum.Controls.Add(lOp);
            flpOvNum.Controls.Add(nudOverlayOpacity);
            flpOvNum.Controls.Add(lSc);
            flpOvNum.Controls.Add(nudOverlayScale);
            t.Controls.Add(flpOvNum, 1, t.RowCount);
            t.RowCount++;
            FlowLayoutPanel flpOvBlocks = new FlowLayoutPanel();
            flpOvBlocks.Dock = DockStyle.Fill;
            flpOvBlocks.AutoSize = true;
            flpOvBlocks.WrapContents = true;
            flpOvBlocks.Margin = new Padding(0, 2, 0, 0);
            Label lBlk = new Label();
            lBlk.Text = "Показывать в полном виде:";
            lBlk.AutoSize = true;
            lBlk.ForeColor = Color.FromArgb(70, 80, 100);
            lBlk.Font = new Font("Segoe UI", 8.5f);
            lBlk.Margin = new Padding(0, 5, 6, 0);
            chkOverlayTips = new CheckBox(); chkOverlayTips.Text = "советы"; chkOverlayTips.Checked = s.OverlayShowTips; chkOverlayTips.AutoSize = true; chkOverlayTips.Font = new Font("Segoe UI", 8.5f); chkOverlayTips.Margin = new Padding(0, 3, 6, 0);
            chkOverlayAiBlock = new CheckBox(); chkOverlayAiBlock.Text = "совет ИИ"; chkOverlayAiBlock.Checked = s.OverlayShowAi; chkOverlayAiBlock.AutoSize = true; chkOverlayAiBlock.Font = new Font("Segoe UI", 8.5f); chkOverlayAiBlock.Margin = new Padding(0, 3, 6, 0);
            chkOverlayScrBlock = new CheckBox(); chkOverlayScrBlock.Text = "ИИ-взгляд на экран"; chkOverlayScrBlock.Checked = s.OverlayShowScreenAi; chkOverlayScrBlock.AutoSize = true; chkOverlayScrBlock.Font = new Font("Segoe UI", 8.5f); chkOverlayScrBlock.Margin = new Padding(0, 3, 6, 0);
            flpOvBlocks.Controls.Add(lBlk);
            flpOvBlocks.Controls.Add(chkOverlayTips);
            flpOvBlocks.Controls.Add(chkOverlayAiBlock);
            flpOvBlocks.Controls.Add(chkOverlayScrBlock);
            t.Controls.Add(flpOvBlocks, 0, t.RowCount);
            t.SetColumnSpan(flpOvBlocks, 2);
            t.RowCount++;
            chkOverlayBar = AddCheck(t, "Панель кнопок под оверлеем во время матча (✅ Я купил, ↔ Двигать, − / + масштаб)", s.OverlayShowBar);
            chkOverlayBar.Font = new Font("Segoe UI", 8.5f);
            chkCooldownPanel = AddCheck(t, "Отдельное окно «КД врагов» поверх игры — не зависит от оверлея, двигать за заголовок", s.EnemyCooldownPanelEnabled);
            chkCooldownPanel.Font = new Font("Segoe UI", 8.5f);
            chkInvokerPanel = AddCheck(t, "Комбо-панель скиллов Invoker (конструктор комбо + кулдауны) — видна в матче за Invoker", s.InvokerCooldownPanelEnabled);
            chkInvokerPanel.Font = new Font("Segoe UI", 8.5f);
            chkEnemyAiScan = AddCheck(t, "Автоопределение вражеских кастов ИИ по экрану (медленно, может ошибаться; выкл)", s.EnemyAiScanEnabled);
            chkEnemyAiScan.Font = new Font("Segoe UI", 8.5f);
            t.Controls.Add(MakeLabel("Положение оверлея на экране:"), 0, t.RowCount);
            cboOverlayPos = new ComboBox();
            cboOverlayPos.DropDownStyle = ComboBoxStyle.DropDownList;
            cboOverlayPos.Items.AddRange(new object[] { "Справа сверху", "Слева сверху", "Справа снизу", "Слева снизу" });
            cboOverlayPos.SelectedIndex = PosToIndex(s.OverlayPosition);
            cboOverlayPos.Width = 170;
            cboOverlayPos.Anchor = AnchorStyles.Left;
            t.Controls.Add(cboOverlayPos, 1, t.RowCount);
            t.RowCount++;
            Label ovHint = new Label();
            ovHint.AutoSize = true;
            ovHint.MaximumSize = new Size(580, 0);
            ovHint.ForeColor = Color.DimGray;
            ovHint.Text = "Ctrl+Shift+O — оверлей. Ctrl+Shift+E — двигать оверлей; окно «КД врагов» двигай за заголовок, клик по строке — каст врага. Ctrl+Shift+A — ИИ, Ctrl+Shift+Q — взгляд на экран.";
            t.Controls.Add(ovHint, 0, t.RowCount);
            t.SetColumnSpan(ovHint, 2);
            t.RowCount++;

            AddHeader(t, "Голосовые подсказки (бесплатно, офлайн)");
            chkVoice = AddCheck(t, "Озвучивать: руны, золото, тайминги, смерть, «где фармить», «ты один», ТП", s.VoiceEnabled);
            t.Controls.Add(MakeLabel("Голос:"), 0, t.RowCount);
            FlowLayoutPanel flpVoice = new FlowLayoutPanel();
            flpVoice.Dock = DockStyle.Fill;
            flpVoice.AutoSize = true;
            flpVoice.WrapContents = false;
            Button btnVoiceTest = new Button();
            btnVoiceTest.Text = "Проверить голос";
            btnVoiceTest.Width = 148;
            btnVoiceTest.Height = 28;
            btnVoiceTest.Font = new Font("Segoe UI", 9f);
            btnVoiceTest.Click += delegate { OnVoiceTestClick(); };
            flpVoice.Controls.Add(btnVoiceTest);
            Button btnVoiceAll = new Button();
            btnVoiceAll.Text = "Все голоса";
            btnVoiceAll.Width = 135;
            btnVoiceAll.Height = 28;
            btnVoiceAll.Font = new Font("Segoe UI", 9f);
            btnVoiceAll.Click += delegate { OnVoiceManagerClick(); };
            flpVoice.Controls.Add(btnVoiceAll);
            t.Controls.Add(flpVoice, 1, t.RowCount);
            t.RowCount++;
            lblVoiceStatus = new Label();
            lblVoiceStatus.AutoSize = true;
            lblVoiceStatus.MaximumSize = new Size(580, 0);
            lblVoiceStatus.ForeColor = Color.DimGray;
            lblVoiceStatus.Font = new Font("Segoe UI", 8.5f);
            lblVoiceStatus.Text = "Сейчас: " + VoiceService.StatusText;
            t.Controls.Add(lblVoiceStatus, 0, t.RowCount);
            t.SetColumnSpan(lblVoiceStatus, 2);
            t.RowCount++;

            AddHeader(t, "ИИ-анализ (необязательно, можно бесплатно)");
            txtBaseUrl = AddText(t, "Base URL (OpenAI-совместимый API):", s.AiBaseUrl);
            txtModel = AddText(t, "Модель:", s.AiModel);
            txtKey = AddText(t, "API-ключ:", s.AiApiKey);
            txtKey.UseSystemPasswordChar = true;
            chkShowKey = AddCheck(t, "Показать API-ключ", false);
            chkShowKey.CheckedChanged += delegate { txtKey.UseSystemPasswordChar = !chkShowKey.Checked; };

            Label hint = new Label();
            hint.AutoSize = true;
            hint.MaximumSize = new Size(570, 0);
            hint.ForeColor = Color.DimGray;
            hint.Text = "Программа полностью бесплатна. По умолчанию ИИ работает локально и бесплатно через Ollama " +
                        "(Base URL http://127.0.0.1:11434/v1, модель gemma3:4b, API-ключ пустой — нужен только установленный Ollama с этой моделью). " +
                        "Можно указать и любой другой OpenAI-совместимый сервер/бесплатный тариф — тогда впиши его Base URL, модель и ключ. " +
                        "Без ИИ работают база ошибок, OCR, диагностика, билд героя, советы помощника и разбор матчей.";
            t.Controls.Add(hint, 0, t.RowCount);
            t.SetColumnSpan(hint, 2);
            t.RowCount++;

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.Dock = DockStyle.Fill;
            buttons.Height = 44;
            Button btnCancel = new Button();
            btnCancel.Text = "Отмена";
            btnCancel.Width = 100;
            btnCancel.Height = 32;
            btnCancel.DialogResult = DialogResult.Cancel;
            Button btnOk = new Button();
            btnOk.Text = "Сохранить";
            btnOk.Width = 120;
            btnOk.Height = 32;
            btnOk.BackColor = Color.FromArgb(46, 160, 67);
            btnOk.ForeColor = Color.White;
            btnOk.FlatStyle = FlatStyle.Flat;
            btnOk.FlatAppearance.BorderSize = 0;
            btnOk.Click += delegate { ApplyTo(s); DialogResult = DialogResult.OK; };
            Button btnTest = new Button();
            btnTest.Text = "Проверить ИИ";
            btnTest.Width = 120;
            btnTest.Height = 32;
            btnTest.Click += delegate
            {
                AppSettings tmp = new AppSettings();
                tmp.AiBaseUrl = txtBaseUrl.Text.Trim();
                tmp.AiModel = txtModel.Text.Trim();
                tmp.AiApiKey = txtKey.Text.Trim();
                btnTest.Enabled = false;
                btnTest.Text = "Проверяю...";
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string info;
                    List<string> models;
                    bool ok = AiClient.Ping(tmp, out info, out models);
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (IsDisposed) return;
                            btnTest.Enabled = true;
                            btnTest.Text = "Проверить ИИ";
                            string msg = (ok ? "✅ " : "⚠ ") + info + (ok
                                ? "\n\nИИ готов отвечать."
                                : "\n\nБез ИИ все остальные функции программы работают. Для бесплатного локального ИИ установи Ollama (ollama.com) и загрузи модель: ollama pull gemma3:4b");
                            MessageBox.Show(this, msg, "Проверка ИИ", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                        });
                    }
                    catch { }
                });
            };
            buttons.Controls.Add(btnCancel);
            buttons.Controls.Add(btnOk);
            buttons.Controls.Add(btnTest);
            t.Controls.Add(buttons, 0, t.RowCount);
            t.SetColumnSpan(buttons, 2);
            t.RowCount++;

            Controls.Add(t);
            UiTheme.ApplyForm(this);
            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }

        private static void AddHeader(TableLayoutPanel t, string text)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            l.ForeColor = Color.FromArgb(40, 60, 110);
            l.Margin = new Padding(0, t.RowCount == 0 ? 0 : 12, 0, 4);
            t.Controls.Add(l, 0, t.RowCount);
            t.SetColumnSpan(l, 2);
            t.RowCount++;
        }

        private static NumericUpDown AddNumeric(TableLayoutPanel t, string label, int min, int max, int value)
        {
            t.Controls.Add(MakeLabel(label), 0, t.RowCount);
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.Value = Math.Max(min, Math.Min(max, value));
            n.Width = 100;
            n.Anchor = AnchorStyles.Left;
            t.Controls.Add(n, 1, t.RowCount);
            t.RowCount++;
            return n;
        }

        private static CheckBox AddCheck(TableLayoutPanel t, string text, bool value)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.Checked = value;
            c.AutoSize = true;
            c.Anchor = AnchorStyles.Left;
            t.Controls.Add(c, 0, t.RowCount);
            t.SetColumnSpan(c, 2);
            t.RowCount++;
            return c;
        }

        private static TextBox AddText(TableLayoutPanel t, string label, string value)
        {
            t.Controls.Add(MakeLabel(label), 0, t.RowCount);
            TextBox tb = new TextBox();
            tb.Text = value ?? "";
            tb.Dock = DockStyle.Fill;
            t.Controls.Add(tb, 1, t.RowCount);
            t.RowCount++;
            return tb;
        }

        private static Label MakeLabel(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(0, 5, 6, 3);
            return l;
        }

        private void OnVoiceManagerClick()
        {
            try
            {
                using (VoiceManagerForm vm = new VoiceManagerForm(_settings)) { vm.ShowDialog(this); }
                try { VoiceService.SetVoice(_settings.VoiceName); VoiceService.Reset(); } catch { }
                lblVoiceStatus.Text = "Сейчас: " + VoiceService.StatusText;
            }
            catch (Exception ex)
            {
                lblVoiceStatus.Text = "Не удалось открыть окно голосов: " + ex.Message;
            }
        }

        private void OnVoiceTestClick()
        {
            try { VoiceService.SetVoice(_settings != null ? _settings.VoiceName : "auto"); } catch { }
            VoiceService.Reset();
            if (!VoiceService.IsAvailable)
            {
                string sel = _settings != null ? (_settings.VoiceName ?? "auto") : "auto";
                string vid = VoiceService.IsPiperVoiceId(sel) ? VoiceService.NormalizePiperId(sel) : "";
                bool extraPiper = vid.Length > 0 && vid != VoiceService.DefaultPiperId;
                string msg = extraPiper
                    ? "Голос «" + VoiceService.PiperDisplayName(vid) + "» ещё не скачан (~13 МБ, а если движок Piper не установлен — сначала базовый пак ~37 МБ).\n\nСкачать бесплатно с GitHub прямо сейчас? Голос сохранится и будет работать офлайн."
                    : "Русский голос для озвучки не найден (в Windows нет русского голоса SAPI, а голосовой пак Piper ещё не скачан).\n\nСкачать бесплатный голосовой пак (Piper + русская модель Ирина, ~37 МБ, один раз, работает офлайн)?";
                DialogResult dr = MessageBox.Show(this, msg, "Голосовые подсказки", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (dr != DialogResult.Yes) return;
                using (VoiceInstallForm vf = new VoiceInstallForm(extraPiper ? vid : "")) { vf.ShowDialog(this); }
                VoiceService.Reset();
                if (!VoiceService.IsAvailable)
                {
                    lblVoiceStatus.Text = "Сейчас: " + VoiceService.StatusText;
                    return;
                }
            }
            lblVoiceStatus.Text = "Сейчас: " + VoiceService.StatusText;
            try { VoiceService.Speak("Голосовые подсказки включены. Удачи в игре!"); } catch { }
            MessageBox.Show(this,
                "Голос подключён: " + VoiceService.StatusText + "\n\nПроверочная фраза произнесена. Голос будет озвучивать события в игре (руны, золото на предмет, тайминги, смерть, советы тренера).",
                "Голосовые подсказки", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void ApplyTo(AppSettings s)
        {
            s.VoiceEnabled = chkVoice.Checked;
            if (_settings != null) s.VoiceName = _settings.VoiceName;
            s.IntervalSeconds = (int)nudInterval.Value;
            s.CooldownSeconds = (int)nudCooldown.Value;
            s.OnlyWhenDota = chkOnlyDota.Checked;
            s.SoundEnabled = chkSound.Checked;
            s.TrayNotifications = chkTray.Checked;
            s.AiBaseUrl = txtBaseUrl.Text.Trim();
            s.AiModel = txtModel.Text.Trim();
            s.AiApiKey = txtKey.Text.Trim();
            s.OverlayAutoAi = chkOverlayAutoAi.Checked;
            s.ScreenAutoAi = chkScreenAutoAi.Checked;
            s.BuildSource = cboBuildSource.SelectedIndex == 1 ? "dotabuff" : "opendota";
            s.OverlayShowCounters = chkOverlayCounters.Checked;
            s.OverlayMode = cboOverlayMode.SelectedIndex == 1 ? "build" : "full";
            s.OverlayPosition = IndexToPos(cboOverlayPos.SelectedIndex);
            s.OverlayOpacity = (int)nudOverlayOpacity.Value;
            s.OverlayScale = (int)nudOverlayScale.Value;
            s.OverlayShowTips = chkOverlayTips.Checked;
            s.OverlayShowAi = chkOverlayAiBlock.Checked;
            s.OverlayShowScreenAi = chkOverlayScrBlock.Checked;
            s.OverlayShowBar = chkOverlayBar.Checked;
            s.EnemyCooldownPanelEnabled = chkCooldownPanel.Checked;
            s.InvokerCooldownPanelEnabled = chkInvokerPanel.Checked;
            s.EnemyAiScanEnabled = chkEnemyAiScan.Checked;
        }

        private static int PosToIndex(string pos)
        {
            if (pos == "top-left") return 1;
            if (pos == "bottom-right") return 2;
            if (pos == "bottom-left") return 3;
            return 0;
        }

        private static string IndexToPos(int idx)
        {
            if (idx == 1) return "top-left";
            if (idx == 2) return "bottom-right";
            if (idx == 3) return "bottom-left";
            return "top-right";
        }
    }
}
