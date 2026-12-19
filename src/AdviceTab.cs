using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ ВКЛАДКА "ЧТО ДЕЛАТЬ?" (СИТУАТИВНЫЙ ПОМОЩНИК) ============================

        private TabPage _tabAdvice;
        private SplitContainer _splitAdvice;
        private TextBox txtSituation;
        private TextBox txtAdvice;
        private CheckBox chkAddContext;
        private CheckBox chkAddBuildInfo;
        private Button btnAdviceAsk;
        private Button btnAdviceQuick;
        private Button btnAdviceLocal;
        private Button btnAdviceCopyQ;
        private Button btnAdviceCopy;
        private Button btnAdviceClear;
        private Button btnAiRecheck;
        private Button btnInstallAi;
        private Label lblAiState;
        private Label lblAdviceTitle;
        private Label lblAdviceSource;
        private Label lblAdviceContext;
        private FlowLayoutPanel flpChips;
        private bool _adviceBusy = false;
        private bool _aiChecking = false;
        private DateTime _aiLastCheck = DateTime.MinValue;

        private TabPage BuildAdviceTab()
        {
            TabPage tab = new TabPage("🧠  Что делать?");
            tab.BackColor = Color.FromArgb(245, 246, 250);
            tab.Padding = new Padding(8);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.RowCount = 2;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            FlowLayoutPanel top = new FlowLayoutPanel();
            top.Dock = DockStyle.Fill;
            top.AutoSize = true;
            top.WrapContents = true;
            top.BackColor = Color.Transparent;

            btnAdviceQuick = MakeSmallButton("🎯 Что делать прямо сейчас?");
            btnAdviceQuick.BackColor = Color.FromArgb(46, 160, 67);
            btnAdviceQuick.ForeColor = Color.White;
            btnAdviceQuick.FlatAppearance.BorderColor = Color.FromArgb(46, 160, 67);
            btnAdviceQuick.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            btnAdviceQuick.Margin = new Padding(0, 4, 6, 0);
            btnAdviceQuick.Click += delegate { AskAdvice("Что мне делать прямо сейчас? Что купить дальше и на что обратить внимание в ближайшие 2–3 минуты?"); };

            btnAiRecheck = MakeSmallButton("🔄 Проверить ИИ");
            btnAiRecheck.Margin = new Padding(0, 4, 6, 0);
            btnAiRecheck.Click += delegate { CheckAiAsync(true); };

            btnOverlayAdvice = MakeSmallButton("🖥 Оверлей: выкл");
            btnOverlayAdvice.Margin = new Padding(0, 4, 6, 0);
            btnOverlayAdvice.Click += delegate { ToggleOverlay(); };

            Button btnVoicesAdvice = MakeSmallButton("Голоса");
            btnVoicesAdvice.Margin = new Padding(0, 4, 6, 0);
            btnVoicesAdvice.Click += delegate { OnVoicesClick(); };

            btnInstallAi = MakeSmallButton("⬇ Установить бесплатный ИИ");
            btnInstallAi.Margin = new Padding(0, 4, 6, 0);
            btnInstallAi.Click += delegate { OnInstallAiClick(); };

            lblAiState = new Label();
            lblAiState.AutoSize = true;
            lblAiState.MaximumSize = new Size(900, 0);
            lblAiState.Font = new Font("Segoe UI", 9f);
            lblAiState.ForeColor = UiTheme.AdaptTextColor(Color.FromArgb(50, 62, 90));
            lblAiState.Margin = new Padding(4, 9, 3, 0);
            lblAiState.Text = "ИИ: проверяю доступность...";

            top.Controls.Add(btnAdviceQuick);
            top.Controls.Add(btnAiRecheck);
            top.Controls.Add(btnOverlayAdvice);
            top.Controls.Add(btnVoicesAdvice);
            top.Controls.Add(btnInstallAi);
            top.Controls.Add(lblAiState);

            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Vertical;
            split.SplitterWidth = 5;
            split.BackColor = Color.FromArgb(215, 219, 230);
            _splitAdvice = split;

            // ----- левая карточка: вопрос и быстрые кнопки -----
            Panel pLeftInner = new Panel();
            pLeftInner.Dock = DockStyle.Fill;
            pLeftInner.BackColor = Color.White;
            pLeftInner.BorderStyle = BorderStyle.FixedSingle;
            pLeftInner.Padding = new Padding(10, 8, 10, 8);

            TableLayoutPanel tl = new TableLayoutPanel();
            tl.Dock = DockStyle.Fill;
            tl.ColumnCount = 1;
            tl.RowCount = 9;
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 92));
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 98));
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            tl.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            tl.BackColor = Color.White;

            Label lSit = new Label();
            lSit.Dock = DockStyle.Fill;
            lSit.Text = "Опиши ситуацию в игре:";
            lSit.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            lSit.ForeColor = Color.FromArgb(45, 55, 80);
            lSit.TextAlign = ContentAlignment.MiddleLeft;

            txtSituation = new TextBox();
            txtSituation.Multiline = true;
            txtSituation.ScrollBars = ScrollBars.Vertical;
            txtSituation.Dock = DockStyle.Fill;
            txtSituation.Font = new Font("Segoe UI", 9.5f);
            txtSituation.MaxLength = 4000;

            Label lHint = new Label();
            lHint.Dock = DockStyle.Fill;
            lHint.Text = "Пример: «У врагов Рики и Зевс, меня постоянно ганкают в лесу на 18 минуте, что купить и что делать?»";
            lHint.Font = new Font("Segoe UI", 8.5f);
            lHint.ForeColor = Color.DimGray;

            Label lChips = new Label();
            lChips.Dock = DockStyle.Fill;
            lChips.Text = "Быстрые вопросы (нажми — сразу спросить):";
            lChips.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            lChips.ForeColor = Color.FromArgb(45, 55, 80);
            lChips.TextAlign = ContentAlignment.MiddleLeft;

            flpChips = new FlowLayoutPanel();
            flpChips.Dock = DockStyle.Fill;
            flpChips.WrapContents = true;
            flpChips.AutoScroll = false;
            flpChips.BackColor = Color.White;
            flpChips.Padding = new Padding(0, 1, 0, 0);
            AddChip("Меня часто убивают", "Меня часто убивают в игре. Почему это происходит и что мне делать, чтобы умирать реже?");
            AddChip("Что купить дальше?", "Что мне купить дальше из предметов и почему? Учти мои текущие предметы, золото и врагов, если они указаны.");
            AddChip("Как больше фармить?", "Как мне фармить больше? Что я делаю не так с последними ударами и маршрутами по карте?");
            AddChip("Проигрываем по карте", "Мы проигрываем по карте. Как переломить игру и что делать команде?");
            AddChip("Что делать в драке?", "Как мне правильно играть в драках на моём герое: когда заходить, кого бить, какие предметы использовать?");
            AddChip("Поздняя игра", "Поздняя игра — что мне делать сейчас, чтобы выиграть?");

            chkAddContext = new CheckBox();
            chkAddContext.Text = "Учитывать данные из игры: герой, K/D/A, золото, предметы (GSI)";
            chkAddContext.Checked = true;
            chkAddContext.AutoSize = false;
            chkAddContext.Dock = DockStyle.Fill;
            chkAddContext.Font = new Font("Segoe UI", 8.5f);
            chkAddContext.CheckedChanged += delegate { UpdateAdviceContext(LiveState()); };

            chkAddBuildInfo = new CheckBox();
            chkAddBuildInfo.Text = "Добавить билд и тайминги предметов";
            chkAddBuildInfo.Checked = true;
            chkAddBuildInfo.AutoSize = false;
            chkAddBuildInfo.Dock = DockStyle.Fill;
            chkAddBuildInfo.Font = new Font("Segoe UI", 8.5f);
            chkAddBuildInfo.CheckedChanged += delegate { UpdateAdviceContext(LiveState()); };

            lblAdviceContext = new Label();
            lblAdviceContext.Dock = DockStyle.Fill;
            lblAdviceContext.AutoSize = false;
            lblAdviceContext.Font = new Font("Segoe UI", 8.5f);
            lblAdviceContext.ForeColor = Color.DimGray;
            lblAdviceContext.Text = "Контекст игры: данных нет (GSI не подключён или Dota 2 не запущена).";
            lblAdviceContext.Margin = new Padding(0, 3, 0, 3);

            FlowLayoutPanel flpAsk = new FlowLayoutPanel();
            flpAsk.Dock = DockStyle.Fill;
            flpAsk.WrapContents = false;
            flpAsk.AutoScroll = false;
            flpAsk.BackColor = Color.White;
            flpAsk.Padding = new Padding(0, 3, 0, 0);

            btnAdviceAsk = MakeSmallButton("🤖 Спросить ИИ");
            btnAdviceAsk.BackColor = Color.FromArgb(45, 110, 190);
            btnAdviceAsk.ForeColor = Color.White;
            btnAdviceAsk.FlatAppearance.BorderColor = Color.FromArgb(45, 110, 190);
            btnAdviceAsk.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnAdviceAsk.Click += delegate { AskAdvice(null); };

            btnAdviceLocal = MakeSmallButton("💡 Совет без ИИ");
            btnAdviceLocal.Click += delegate { ShowLocalAdvice(); };

            btnAdviceCopyQ = MakeSmallButton("📋 Копировать вопрос");
            btnAdviceCopyQ.Click += delegate { OnCopyAdviceQuestion(); };

            flpAsk.Controls.Add(btnAdviceAsk);
            flpAsk.Controls.Add(btnAdviceLocal);
            flpAsk.Controls.Add(btnAdviceCopyQ);

            tl.Controls.Add(lSit, 0, 0);
            tl.Controls.Add(txtSituation, 0, 1);
            tl.Controls.Add(lHint, 0, 2);
            tl.Controls.Add(lChips, 0, 3);
            tl.Controls.Add(flpChips, 0, 4);
            tl.Controls.Add(chkAddContext, 0, 5);
            tl.Controls.Add(chkAddBuildInfo, 0, 6);
            tl.Controls.Add(lblAdviceContext, 0, 7);
            tl.Controls.Add(flpAsk, 0, 8);
            pLeftInner.Controls.Add(tl);
            split.Panel1.Controls.Add(pLeftInner);

            // ----- правая карточка: ответ -----
            Panel pRightInner = new Panel();
            pRightInner.Dock = DockStyle.Fill;
            pRightInner.BackColor = Color.White;
            pRightInner.BorderStyle = BorderStyle.FixedSingle;
            pRightInner.Padding = new Padding(12, 8, 8, 6);

            TableLayoutPanel tr = new TableLayoutPanel();
            tr.Dock = DockStyle.Fill;
            tr.ColumnCount = 1;
            tr.RowCount = 4;
            tr.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            tr.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            tr.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            tr.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            tr.BackColor = Color.White;

            lblAdviceTitle = new Label();
            lblAdviceTitle.Dock = DockStyle.Fill;
            lblAdviceTitle.AutoSize = false;
            lblAdviceTitle.AutoEllipsis = true;
            lblAdviceTitle.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            lblAdviceTitle.ForeColor = Color.FromArgb(25, 32, 50);
            lblAdviceTitle.Text = "Ответ помощника";

            lblAdviceSource = new Label();
            lblAdviceSource.Dock = DockStyle.Fill;
            lblAdviceSource.AutoSize = false;
            lblAdviceSource.AutoEllipsis = true;
            lblAdviceSource.Font = new Font("Segoe UI", 8.5f);
            lblAdviceSource.ForeColor = Color.DimGray;
            lblAdviceSource.Text = "Нажми «🎯 Что делать прямо сейчас?», выбери быстрый вопрос или опиши ситуацию своими словами.";

            txtAdvice = new TextBox();
            txtAdvice.Multiline = true;
            txtAdvice.ReadOnly = true;
            txtAdvice.ScrollBars = ScrollBars.Vertical;
            txtAdvice.Dock = DockStyle.Fill;
            txtAdvice.BorderStyle = BorderStyle.None;
            txtAdvice.BackColor = Color.White;
            txtAdvice.Font = new Font("Segoe UI", 10f);
            txtAdvice.Text = "Здесь появится ответ: что делать в твоей ситуации, что купить и на что смотреть в ближайшие минуты.\r\n\r\n" +
                             "• «🎯 Что делать прямо сейчас?» — помощник сам подставит данные текущей игры (герой, предметы, золото, время, счёт) и спросит ИИ.\r\n" +
                             "• «💡 Совет без ИИ» — быстрые советы по правилам: работают всегда, даже без интернета и без ИИ.\r\n" +
                             "• «🖥 Оверлей» (или Ctrl+Shift+O) — полупрозрачная подсказка поверх игры: герой, счёт, следующая покупка, советы и ИИ-ответ (Ctrl+Shift+A — спросить ИИ прямо в игре).\r\n" +
                             "• В тексте вопроса можно перечислить врагов («у врагов Рики, Зевс, Снайпер») — помощник подскажет контр-предметы против них.";

            FlowLayoutPanel flpBtns = new FlowLayoutPanel();
            flpBtns.Dock = DockStyle.Fill;
            flpBtns.WrapContents = false;
            flpBtns.AutoScroll = false;
            flpBtns.BackColor = Color.White;
            flpBtns.Padding = new Padding(0, 4, 0, 0);

            btnAdviceCopy = MakeSmallButton("📋 Копировать ответ");
            btnAdviceCopy.Click += delegate { CopyToClipboard(txtAdvice.Text); SetFoot("Ответ помощника скопирован"); };
            btnAdviceClear = MakeSmallButton("Очистить");
            btnAdviceClear.Click += delegate { txtAdvice.Clear(); lblAdviceSource.Text = "Готов к новому вопросу."; };
            flpBtns.Controls.Add(btnAdviceCopy);
            flpBtns.Controls.Add(btnAdviceClear);

            tr.Controls.Add(lblAdviceTitle, 0, 0);
            tr.Controls.Add(lblAdviceSource, 0, 1);
            tr.Controls.Add(txtAdvice, 0, 2);
            tr.Controls.Add(flpBtns, 0, 3);
            pRightInner.Controls.Add(tr);
            split.Panel2.Controls.Add(pRightInner);

            t.Controls.Add(top, 0, 0);
            t.Controls.Add(split, 0, 1);
            tab.Controls.Add(t);
            return tab;
        }

        private void AddChip(string text, string question)
        {
            Button b = MakeSmallButton(text);
            b.Margin = new Padding(0, 2, 5, 2);
            b.Click += delegate { AskAdvice(question); };
            flpChips.Controls.Add(b);
        }

        // ----- проверка доступности ИИ -----

        private void CheckAiAsync(bool notify)
        {
            if (_aiChecking) return;
            _aiChecking = true;
            if (lblAiState != null)
            {
                lblAiState.ForeColor = UiTheme.AdaptTextColor(Color.FromArgb(50, 62, 90));
                lblAiState.Text = "ИИ: проверяю доступность (" + (_settings.AiModel ?? "") + ")...";
            }
            AppSettings snapshot = _settings;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string info;
                List<string> models;
                bool ok = AiClient.Ping(snapshot, out info, out models);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _aiChecking = false;
                        _aiLastCheck = DateTime.Now;
                        if (lblAiState != null)
                        {
                            lblAiState.ForeColor = UiTheme.AdaptTextColor(ok ? Color.FromArgb(30, 110, 50) : Color.FromArgb(160, 95, 20));
                            lblAiState.Text = (ok ? "● ИИ готов: " : "○ ИИ недоступен: ") + info;
                        }
                        if (notify)
                        {
                            string msg = (ok ? "✅ " : "⚠ ") + info + (ok
                                ? "\n\nИИ готов отвечать на вопросы и разбирать скриншоты."
                                : "\n\nСоветы без ИИ на вкладке «Что делать?» работают в любом случае.\n\nЧтобы включить бесплатный локальный ИИ: установи Ollama (ollama.com), выполни в терминале «ollama pull " + snapshot.AiModel + "» и оставь в настройках Base URL http://127.0.0.1:11434/v1 (ключ пустой).");
                            MessageBox.Show(this, msg, "Проверка ИИ", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                        }
                    });
                }
                catch { _aiChecking = false; }
            });
        }

        // ----- установка бесплатного ИИ и автонастройка GSI -----

        private void OnInstallAiClick()
        {
            string model = string.IsNullOrEmpty(_settings.AiModel) ? OllamaInstaller.DefaultModel : _settings.AiModel;
            if (OllamaInstaller.IsServerRunning() && OllamaInstaller.HasModel(model))
            {
                MessageBox.Show(this, "Бесплатный ИИ уже установлен и готов: локальный Ollama, модель " + model + ".\n\nМожно сразу спрашивать: «🎯 Что делать прямо сейчас?»", "Бесплатный ИИ", MessageBoxButtons.OK, MessageBoxIcon.Information);
                CheckAiAsync(false);
                return;
            }
            OpenAiInstallerDialog();
        }

        private void OpenAiInstallerDialog()
        {
            string model = string.IsNullOrEmpty(_settings.AiModel) ? OllamaInstaller.DefaultModel : _settings.AiModel;
            using (AiSetupForm f = new AiSetupForm(model))
            {
                f.ShowDialog(this);
            }
            CheckAiAsync(false);
        }

        private void PromptAiIfNeeded()
        {
            if (_demo) return;
            if (_settings.AiPromptShown) return;
            if (!AiClient.IsConfigured(_settings)) return;
            _settings.AiPromptShown = true;
            _settings.Save();
            AppSettings snapshot = _settings;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string info;
                List<string> models;
                bool ok = AiClient.Ping(snapshot, out info, out models);
                if (ok) return;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        DialogResult dr = MessageBox.Show(this,
                            "Бесплатный локальный ИИ ещё не установлен.\n\nУстановить его сейчас? Это бесплатно: Ollama + модель " + snapshot.AiModel +
                            " (~5.5 ГБ, нужен интернет, скачивается один раз).\n\nЕсли нажать «Нет», всё остальное работает и без ИИ (советы без ИИ, билд, тайминги, ошибки, диагностика, матчи). Установить ИИ можно позже кнопкой «⬇ Установить бесплатный ИИ» на вкладке «Что делать?».",
                            "Dota 2 Помощник — бесплатный ИИ", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                        if (dr == DialogResult.Yes) OpenAiInstallerDialog();
                    });
                }
                catch { }
            });
        }

        /// <summary>Создаёт конфиг GSI в папке Dota 2, если его нет, или обновляет устаревший (быстрый throttle/heartbeat).</summary>
        private bool EnsureGsiConfigInstalled()
        {
            try
            {
                string dota = SteamLocator.GetDotaPath();
                if (dota.Length == 0) return false;
                string dir = Path.Combine(dota, "game", "dota", "cfg", "gamestate_integration");
                string file = Path.Combine(dir, "gamestate_integration_dotaassistant.cfg");
                string desired = GsiServer.BuildConfig(GsiServer.DefaultPort);
                if (File.Exists(file))
                {
                    string cur = File.ReadAllText(file, Encoding.UTF8);
                    if (string.Equals(cur.Replace("\r\n", "\n").Trim(), desired.Replace("\r\n", "\n").Trim(), StringComparison.Ordinal)) return false;
                    File.WriteAllText(file, desired, new UTF8Encoding(false));
                    return true; // обновлён — нужен перезапуск Dota 2
                }
                Directory.CreateDirectory(dir);
                File.WriteAllText(file, desired, new UTF8Encoding(false));
                return true;
            }
            catch { return false; }
        }

        // ----- контекст из игры -----

        private void UpdateAdviceContext(GsiState st)
        {
            if (lblAdviceContext == null) return;
            try
            {
                if (chkAddContext != null && !chkAddContext.Checked)
                {
                    lblAdviceContext.Text = "Контекст игры отключён — вопрос будет без данных GSI.";
                    return;
                }
                bool includeBuild = chkAddBuildInfo != null && chkAddBuildInfo.Checked;
                string txt = BuildContextText(st, includeBuild);
                lblAdviceContext.Text = txt.Replace("\r\n", " · ");
            }
            catch { }
        }

        private string BuildContextText(GsiState st, bool includeBuild)
        {
            if (st == null || st.HeroId <= 0)
                return "Контекст игры: данных нет (GSI не подключён или Dota 2 не запущена).";
            StringBuilder sb = new StringBuilder();
            string hero = OpenDota.HeroDisplayName(st.HeroId);
            sb.Append("Герой: " + hero + (st.HeroLevel > 0 ? " (ур. " + st.HeroLevel + ")" : ""));
            if (st.IsPlaying && st.ClockTime >= 0)
            {
                string team = st.TeamName == "dire" ? "ты за Dire" : "ты за Radiant";
                int diff = st.TeamName == "dire" ? st.DireScore - st.RadiantScore : st.RadiantScore - st.DireScore;
                string scoreState = diff > 0 ? "ведёте +" + diff : (diff < 0 ? "отстаёте " + diff : "равный счёт");
                sb.Append(string.Format(CultureInfo.InvariantCulture, " · время {0} · счёт {1}:{2} ({3}, {4})", FmtClock(st.ClockTime), st.RadiantScore, st.DireScore, team, scoreState));
                sb.Append(string.Format(CultureInfo.InvariantCulture, "\r\nK/D/A {0}/{1}/{2} · LH/DN {3}/{4} · золото {5} · GPM {6} · XPM {7}", st.Kills, st.Deaths, st.Assists, st.LastHits, st.Denies, st.Gold, st.Gpm, st.Xpm));
                if (st.HeroMaxHealth > 0) sb.Append(string.Format(CultureInfo.InvariantCulture, " · HP {0}/{1}", st.HeroHealth, st.HeroMaxHealth));
                sb.Append("\r\nПредметы: ");
                List<string> names = new List<string>();
                HashSet<int> listed = new HashSet<int>();
                foreach (GsiItem it in st.Items)
                {
                    if (it.Id == 46) continue;
                    ItemInfo info = OpenDota.FindItem(it.Id);
                    names.Add(info != null && !string.IsNullOrEmpty(info.Name) ? info.Name : it.Key);
                    listed.Add(it.Id);
                }
                foreach (int mid in _manualOwned)
                {
                    if (listed.Contains(mid)) continue;
                    ItemInfo info = OpenDota.FindItem(mid);
                    names.Add((info != null && !string.IsNullOrEmpty(info.Name) ? info.Name : ("предмет #" + mid)) + " (отмечено купленным)");
                    listed.Add(mid);
                }
                sb.Append(names.Count > 0 ? string.Join(", ", names.ToArray()) : "(пока пусто)");
            }
            else if (st.IsMainMenu) sb.Append(" · матч не идёт (главное меню)");
            else sb.Append(" · " + (st.GameState.Length > 0 ? st.GameState.Replace("DOTA_GAMERULES_STATE_", "") : "не в игре"));

            if (includeBuild && st.HeroId == _buildHeroId && _buildItems.Count > 0)
            {
                List<BuildItem> cand = GetMissingBuildCandidates(st);
                List<string> next = new List<string>();
                foreach (BuildItem bi in cand)
                {
                    int lineCost = Math.Max(0, bi.Cost) * Math.Max(1, bi.Count);
                    string phaseText = bi.PhaseOrder == 0 ? "старт (0:00)" : bi.Phase + ", цель " + bi.TargetLabel;
                    next.Add(BuildItemLabel(bi) + " (" + lineCost + " зол., " + phaseText + ")");
                    if (next.Count >= 4) break;
                }
                if (next.Count > 0) sb.Append("\r\nСледующие предметы по билду: " + string.Join("; ", next.ToArray()));
                if (_buildSituational != null && _buildSituational.Count > 0)
                {
                    List<string> sit = new List<string>();
                    foreach (SituationalItem si in _buildSituational)
                    {
                        if (si == null || string.IsNullOrEmpty(si.Name)) continue;
                        sit.Add(si.Name + (string.IsNullOrEmpty(si.Frequency) ? "" : " (" + si.Frequency + ")"));
                        if (sit.Count >= 5) break;
                    }
                    if (sit.Count > 0) sb.Append("\r\nПо ситуации (герой иногда покупает): " + string.Join(", ", sit.ToArray()));
                }
            }
            try
            {
                string enemies = EnemiesLine(st.HeroId);
                if (enemies.Length > 0) sb.Append("\r\n" + enemies);
            }
            catch { }
            return sb.ToString();
        }

        // ----- вопрос к ИИ -----

        private void AskAdvice(string question)
        {
            if (_adviceBusy)
            {
                SetFoot("Подождите: помощник ещё думает...");
                return;
            }
            if (question != null) txtSituation.Text = question;
            string q = txtSituation.Text.Trim();
            if (q.Length == 0)
            {
                MessageBox.Show(this, "Опиши ситуацию в поле слева или нажми один из быстрых вопросов.", "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            GsiState st = LiveState();
            string local = BuildLocalAdvice(st, q);
            bool useCtx = chkAddContext.Checked;
            bool useBuild = chkAddBuildInfo.Checked;

            if (!AiClient.IsConfigured(_settings))
            {
                txtAdvice.Text = ToCrlf(local + "\r\n\r\n— ИИ не настроен, поэтому показаны быстрые советы без ИИ. Чтобы включить бесплатный ИИ, установи Ollama и выбери его в «Настройках → ИИ-анализ» (по умолчанию уже указан http://127.0.0.1:11434/v1).");
                lblAdviceSource.Text = "💡 Быстрые советы без ИИ (ИИ не настроен) · " + DateTime.Now.ToString("HH:mm:ss");
                return;
            }

            _adviceBusy = true;
            btnAdviceAsk.Enabled = false;
            btnAdviceQuick.Enabled = false;
            txtAdvice.Text = ToCrlf(local + "\r\n\r\n⏳ Спрашиваю ИИ (" + _settings.AiModel + "), подождите...");
            lblAdviceSource.Text = "ИИ думает...";
            SetStatus("🧠 Помощник думает...", "ИИ (" + _settings.AiModel + ") готовит ответ — обычно 5–20 секунд");
            string prompt = BuildAdvicePrompt(st, q, local, useCtx, useBuild);
            AppSettings snapshot = _settings;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string result = null;
                string error = null;
                try { result = AiClient.Chat(snapshot, prompt, null); }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _adviceBusy = false;
                        btnAdviceAsk.Enabled = true;
                        btnAdviceQuick.Enabled = true;
                        if (error != null)
                        {
                            txtAdvice.Text = ToCrlf(local + "\r\n\r\n⚠ ИИ не ответил: " + error + "\r\nБыстрые советы без ИИ выше. Проверь ИИ кнопкой «🔄 Проверить ИИ» или в настройках.");
                            lblAdviceSource.Text = "💡 Быстрые советы без ИИ (ИИ недоступен) · " + DateTime.Now.ToString("HH:mm:ss");
                            SetStatus("⚠ ИИ не ответил", AiClient.Truncate(error, 150));
                            lblAiState.ForeColor = UiTheme.AdaptTextColor(Color.FromArgb(160, 95, 20));
                            lblAiState.Text = "○ ИИ недоступен: " + AiClient.Truncate(error, 120);
                        }
                        else
                        {
                            txtAdvice.Text = ToCrlf("🤖 Ответ ИИ (" + snapshot.AiModel + "):\r\n\r\n" + CleanAiText(result) + "\r\n\r\n──────────────────────────────\r\n" + local);
                            lblAdviceSource.Text = "🤖 Ответ ИИ · " + snapshot.AiModel + " · " + DateTime.Now.ToString("HH:mm:ss");
                            SetStatus("✅ Помощник ответил", "Ответ — на вкладке «Что делать?»");
                            lblAiState.ForeColor = UiTheme.AdaptTextColor(Color.FromArgb(30, 110, 50));
                            lblAiState.Text = "● ИИ готов: " + (AiClient.IsLocalUrl(snapshot.AiBaseUrl) ? "локальный Ollama" : "API") + " · модель " + snapshot.AiModel;
                        }
                    });
                }
                catch { _adviceBusy = false; }
            });
        }

        private void ShowLocalAdvice()
        {
            string q = txtSituation.Text.Trim();
            GsiState st = LiveState();
            string local = BuildLocalAdvice(st, q);
            txtAdvice.Text = ToCrlf(local);
            lblAdviceSource.Text = "💡 Быстрые советы без ИИ · " + DateTime.Now.ToString("HH:mm:ss");
        }

        private void OnCopyAdviceQuestion()
        {
            GsiState st = LiveState();
            string q = txtSituation.Text.Trim();
            if (q.Length == 0) q = "Что мне делать прямо сейчас?";
            string prompt = BuildAdvicePrompt(st, q, null, chkAddContext.Checked, chkAddBuildInfo.Checked);
            CopyToClipboard(prompt);
            SetFoot("Вопрос с контекстом скопирован в буфер обмена");
        }

        private string BuildAdvicePrompt(GsiState st, string question, string localAdvice, bool useCtx, bool useBuild)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Ты — персональный тренер по Dota 2. Игрок спрашивает совет по конкретной ситуации. Отвечай по-русски, кратко и конкретно: только полезные действия, без общих слов.");
            sb.AppendLine();
            if (useCtx)
            {
                sb.AppendLine("=== Текущая игра (данные из Dota 2 через GSI) ===");
                sb.AppendLine(BuildContextText(st, useBuild));
                sb.AppendLine();
            }
            sb.AppendLine("=== Вопрос игрока ===");
            sb.AppendLine(question);
            sb.AppendLine();
            if (!string.IsNullOrEmpty(localAdvice))
            {
                sb.AppendLine("=== Автоматические подсказки программы (дополни их своим анализом) ===");
                sb.AppendLine(AiClient.Truncate(localAdvice, 1800));
                sb.AppendLine();
            }
            sb.AppendLine("Ответь в таком формате:");
            sb.AppendLine("1. Что делать прямо сейчас — 2–4 конкретных действия с учётом героя, времени игры, предметов и золота.");
            sb.AppendLine("2. Что купить и почему — 1–3 предмета (если в вопросе или контексте есть враги — контр-предметы против них).");
            sb.AppendLine("3. На что смотреть в ближайшие 2–3 минуты — тайминги, карта, варды, драки.");
            sb.AppendLine("Если данных мало — дай советы по сути вопроса и честно скажи, чего не хватает для точного ответа.");
            sb.AppendLine("ВАЖНО: не советуй покупать предметы, которые у игрока уже есть (в инвентаре, в составе собранных предметов или отмечены купленными) — предлагай только то, чего ещё нет.");
            sb.AppendLine("Не советуй вторые ботинки: если в инвентаре уже есть обувь (Boots of Speed, Power Treads, Phase Boots, Arcane Boots, Tranquil Boots, Boots of Travel и их улучшения), предлагай только улучшение той же линии (например, Guardian Greaves к Arcane Boots или Boots of Bearing к Tranquil Boots), но не другие ботинки.");
            return sb.ToString();
        }

        // ----- быстрые советы без ИИ -----

        private string BuildLocalAdvice(GsiState st, string question)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("💡 Быстрые советы (без ИИ)");
            string q = (question ?? "").ToLowerInvariant().Replace('ё', 'е');

            if (st == null || st.HeroId <= 0)
            {
                sb.AppendLine("Данных из игры нет (GSI не подключён или Dota 2 не запущена) — советы даны по описанию ситуации.");
            }
            else
            {
                sb.AppendLine(BuildContextText(st, false));
            }

            List<string> tips = new List<string>();
            if (st != null && st.IsPlaying && st.ClockTime >= 0 && st.HeroId > 0)
            {
                double min = Math.Max(0.5, st.ClockTime / 60.0);
                double lhmin = st.LastHits / min;

                // предметы по билду
                if (st.HeroId == _buildHeroId && _buildItems.Count > 0)
                {
                    List<BuildItem> cand = GetMissingBuildCandidates(st);
                    BuildItem next = cand.Count > 0 ? cand[0] : null;
                    if (next != null)
                    {
                        string nextLabel = BuildItemLabel(next);
                        int nextCost = Math.Max(0, next.Cost) * Math.Max(1, next.Count);
                        if (next.PhaseOrder == 0)
                        {
                            tips.Add("Стартовый закуп: купи «" + nextLabel + "» (" + nextCost + " зол.) — на старте это важнее, чем сразу копить на сапоги или крупные предметы.");
                        }
                        else if (st.Gold >= nextCost)
                        {
                            tips.Add("Золота (" + st.Gold + ") хватает на «" + nextLabel + "» (" + nextCost + " зол.) — купи его при первой возможности (через курьера или после смерти) и возвращайся на линию/в лес.");
                        }
                        else
                        {
                            int need = nextCost - st.Gold;
                            double gpm = Math.Max(150.0, st.Gpm);
                            tips.Add("Следующий предмет по билду — «" + nextLabel + "» (" + nextCost + " зол., цель " + next.TargetLabel + "). Не хватает " + need + " зол. — это примерно " + ((int)Math.Round(need / gpm)) + " мин при твоём GPM " + st.Gpm + ".");
                            if (next.TargetMin > 0 && min > next.TargetMin + 2)
                                tips.Add("Тайминг «" + nextLabel + "» уже уходит — не отвлекайся на драки без цели: добери золото на линии/в лесу и купи предмет.");
                        }
                    }
                }

                // фарм
                if (min >= 4 && lhmin < 3)
                    tips.Add(string.Format(CultureInfo.InvariantCulture, "Фарм очень низкий: {0:0.0} LH/мин ({1} LH за {2:0} мин). Каждая свободная минута — добивай волну и ближайший лагерь, не бегай по карте без цели. Цель для кора/мида — 6+ LH/мин.", lhmin, st.LastHits, min));
                else if (min >= 6 && lhmin < 4.5)
                    tips.Add(string.Format(CultureInfo.InvariantCulture, "Фарм ниже нормы: {0:0.0} LH/мин. После каждой драки или убийства забирай волну/лагерь, прежде чем идти дальше.", lhmin));
                if (st.Gpm > 0 && st.Gpm < 400)
                    tips.Add("GPM " + st.Gpm + " — низковато. Избегай пустых перемещений по карте: каждый маршрут должен заканчиваться фармом.");

                // смерти
                double d10 = st.Deaths / min * 10.0;
                if (d10 > 2.2)
                    tips.Add(string.Format(CultureInfo.InvariantCulture, "Смертей многовато: {0} за {1:0} мин ({2:0.0} на 10 мин). Не ходи в туман и за реку без вардов; в драке заходи не первым и отходи при низком HP.", st.Deaths, min, d10));

                // здоровье
                if (st.HeroMaxHealth > 0 && st.HeroHealth < st.HeroMaxHealth * 0.35)
                    tips.Add("HP ниже 35% — отойди на реген (фонтан/лагерь/расходники), не оставайся под ударом ради пары крипов.");

                // счёт
                int diff = st.TeamName == "dire" ? st.DireScore - st.RadiantScore : st.RadiantScore - st.DireScore;
                if (diff <= -6)
                    tips.Add("Вы отстаёте по счёту (" + st.RadiantScore + ":" + st.DireScore + "). Играйте от обороны: варды у своей части карты, фарм безопасных линий и леса, ловите врагов по одному; не принимайте драку в меньшинстве.");
                else if (diff >= 6)
                    tips.Add("Вы ведёте (" + st.RadiantScore + ":" + st.DireScore + "). Не расслабляйтесь: после выигранной драки сразу забирайте башни/Рошана, не давайте врагам бесплатно фармить.");

                // фаза игры
                if (st.ClockTime < 8 * 60)
                {
                    tips.Add("Ранняя игра: приоритет — последние удары, руны (0:00, 2:00, 4:00, 6:00), контроль линии и варды. Не лезь под чужую башню без крипов и информации о врагах.");
                    if (st.HeroId == _buildHeroId && _buildItems.Count > 0 && st.LastHits < 10)
                    {
                        List<string> start = new List<string>();
                        int startCost = 0;
                        foreach (BuildItem bi in _buildItems)
                        {
                            if (bi.PhaseOrder != 0) continue;
                            start.Add(BuildItemLabel(bi));
                            startCost += Math.Max(0, bi.Cost) * Math.Max(1, bi.Count);
                        }
                        if (start.Count > 0) tips.Add("Стартовый закуп по билду: " + string.Join(", ", start.ToArray()) + " (≈" + startCost + " зол.).");
                    }
                }
                else if (st.ClockTime < 22 * 60)
                {
                    tips.Add("Середина игры: фарми линию/лес между драками, участвуй в драках за башни и Рошана, не умирай по одному. Смотри на миникарту каждые 3–5 секунд.");
                }
                else
                {
                    tips.Add("Поздняя игра: не ходи один — держитесь группой, ставьте варды перед дракой, покупайте BKB/сейвы (Aeon Disk, Linken's Sphere, Glimmer Cape). После выигранной драки сразу забирайте объекты: башни, Рошан, бараки.");
                }
            }

            List<string> kw = GetKeywordTips(q);
            foreach (string k in kw) tips.Add(k);

            List<string> counters = GetCounterTips(q);
            try
            {
                if (_enemyHeroIds != null && _enemyHeroIds.Count > 0)
                {
                    foreach (string cat in GetEnemyCounterCategories())
                    {
                        string ctip;
                        if (CounterTips.TryGetValue(cat, out ctip) && !counters.Contains(ctip)) counters.Add(ctip);
                    }
                }
            }
            catch { }
            if (counters.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Против врагов:");
                foreach (string c in counters) sb.AppendLine("• " + c);
            }

            List<string> unique = new List<string>();
            foreach (string tip in tips)
                if (!string.IsNullOrEmpty(tip) && !unique.Contains(tip)) unique.Add(tip);

            sb.AppendLine();
            if (unique.Count == 0)
            {
                sb.AppendLine("Опиши ситуацию подробнее (герой, время игры, враги, что беспокоит) — и советов будет больше.");
            }
            else
            {
                sb.AppendLine("Что делать:");
                int n = 1;
                foreach (string tip in unique)
                {
                    sb.AppendLine(n + ". " + tip);
                    n++;
                }
            }
            return sb.ToString().TrimEnd();
        }

        private static List<string> GetKeywordTips(string q)
        {
            List<string> tips = new List<string>();
            if (string.IsNullOrEmpty(q)) return tips;

            if (Regex.IsMatch(q, "убива|умира|смерт|ганк|фид|слива|выжив"))
                tips.Add("Чтобы умирать реже: смотри на миникарту каждые 3–5 секунд; не ходи в туман без вардов и информации о врагах; держись ближе к союзникам; покупай защитные предметы (BKB, Force Staff, Glimmer Cape, Aeon Disk) и отходи при HP ниже 30–35%.");

            if (Regex.IsMatch(q, "фарм|крип|ластхит|last\\s*hit|\\bголд|деньг|доход|\\bgpm\\b|\\blh\\b"))
                tips.Add("Чтобы фармить больше: тренируй last hit в демо-режиме (цель 60–70 LH к 10-й минуте), не стой без дела — после каждой драки забирай волну или лагерь, используй способности для быстрого клира, не пропускай волны без причины.");

            if (Regex.IsMatch(q, "предмет|купить|закуп|билд|собрать|покуп"))
                tips.Add("По предметам: смотри таблицу билда на вкладке «Герой и билд» — там популярные предметы по фазам, цены и ориентиры по времени. Покупай компоненты заранее и не задерживай ключевой предмет; если враги мешают — бери контр-предметы (BKB против магии, Ghost Scepter/броня против физики, детект против инвиза).");

            if (Regex.IsMatch(q, "драк|файт|тима|команд|замес|бьемся|инициац"))
                tips.Add("В драках: заходи после инициации или контроля, а не первым; бей одну цель с союзниками; используй активные предметы (BKB, Blink, сейвы) по кулдауну; если драка проиграна — отступай, а не умирай по одному.");

            if (Regex.IsMatch(q, "карта|вард|вижн|туман|рун|позици|миникарт"))
                tips.Add("Карта и вижн: ставь Observer/Sentry перед драками и Рошаном; не ходи в туман без варда; следи за пропавшими врагами и пингуй союзникам; смотри на миникарту каждые 3–5 секунд.");

            if (Regex.IsMatch(q, "пуш|башн|хайграунд|толк|барак"))
                tips.Add("Пуш и хайграунд: не лезь на хайграунд без крипов и видения; сначала заберите Аегис/Рошана или выиграйте драку, затем башню; на хайграунде бейте башни с максимальной дистанции и не растягивайтесь.");

            if (Regex.IsMatch(q, "проигрыв|отстаем|отстаём|сливаем|переломить|камбек|comeback"))
                tips.Add("Как переломить игру: играйте от обороны, ставьте варды у своей части карты, фармите безопасные линии и лес, ловите врагов по одному на ошибках; не принимайте драку в меньшинстве и не выходите по одному за реку.");

            if (Regex.IsMatch(q, "лини|лейн|стою против|сложн.*лини"))
                tips.Add("Сложная линия: не умирай ради крипов — стой в опыте, добивай под башней, проси ганг/роум у саппорта, используй расходники и переключайся на лагеря/руны, если линия не идёт.");

            if (Regex.IsMatch(q, "поздн|лейт|\\b(4[0-9]|5[0-9]|6[0-9])\\s*мин"))
                tips.Add("Поздняя игра: держитесь группой, покупайте BKB/сейвы, ставьте варды перед драками, не разбредайтесь по карте и после выигранной драки сразу забирайте объекты (Рошан, башни, бараки).");

            if (Regex.IsMatch(q, "прямо сейчас|что делать сейчас|что делать дальше|что делать\\?"))
                tips.Add("Общий принцип: сначала реши, где безопаснее всего добыть золото/опыт (линия или лес под вардами), затем — какой предмет покупаешь и сколько до него не хватает, и только потом иди на драку или объект.");

            return tips;
        }

        private static readonly Dictionary<string, string> CounterTips = new Dictionary<string, string>
        {
            { "magic", "Против магии: Black King Bar (BKB) — обязательно к дракам; Pipe of Insight / Glimmer Cape / Cloak для команды; не стой под их заклинаниями без BKB." },
            { "invis", "Против невидимости: Sentry Wards / Dust of Appearance / Gem of True Sight; не ходи один без детекта, ставь сентри на линии и в лесу." },
            { "phys", "Против физического урона: броня и защита — Ghost Scepter, Heaven's Halberd, Blade Mail, Solar Crest, Assault Cuirass; не стой впереди без BKB/защиты." },
            { "heal", "Против сильного хила: Spirit Vessel, Eye of Skadi, Shiva's Guard — режьте лечение и фокусьте хилера первым." },
            { "illusions", "Против иллюзий: Mjollnir, Battle Fury, Gleipnir, Shiva's Guard; не тратьте способности на иллюзии — убивайте оригинал." },
            { "summons", "Против саммонов: Mjollnir, Crimson Guard, Battle Fury, Gleipnir — быстро чистите крипов и не давайте пушить." },
            { "evasion", "Против уклонения: Monkey King Bar (MKB), Bloodthorn; без них не фокусьте героя с уклонением." },
            { "mobility", "Против мобильных героев: Orchid/Bloodthorn, Abyssal Blade, Rod of Atos/Gleipnir, Hex — ловите после блинка/прыжка, когда способность на кулдауне." },
            { "burst", "Против бурстового урона: BKB, Aeon Disk, Linken's Sphere, Glimmer Cape; не стойте кучно и не подставляйтесь под инициацию." }
        };

        private static readonly string[][] HeroAliasGroups = new string[][]
        {
            new string[] { "magic", "zeus", "зевс", "lina", "лина", "invoker", "инвокер", "вокер", "leshrac", "лешрак", "леш", "skywrath", "скай", "скайрат", "storm", "шторм", "timbersaw", "тимбер", "тимберсо", "puck", "пак", "queen of pain", "квопа", "qop", "tinker", "тинкер", "necrophos", "некрофос", "некр", "pugna", "пугна", "lion", "лион", "jakiro", "джакиро", "warlock", "варлок", "death prophet", "дп", "muerta", "муэрта", "grimstroke", "гримстрок", "outworld", "аутворлд" },
            new string[] { "invis", "riki", "рики", "bounty hunter", "бх", "баунти", "clinkz", "клинкз", "slark", "сларк", "nyx", "никс", "weaver", "вивер" },
            new string[] { "phys", "phantom assassin", "мортра", "па", "ursa", "урса", "troll", "тролль", "troll warlord", "juggernaut", "джаггер", "jugg", "bloodseeker", "блудсикер", "сикер", "legion commander", "легион", "sven", "свен", "wraith king", "рейст", "drow", "дров", "drow ranger", "sniper", "снайпер", "templar assassin", "ланая", "faceless void", "войд", "luna", "луна", "terrorblade", "тб", "monkey king", "мк", "lifestealer", "нааикс", "лайфстил", "chaos knight", "цк" },
            new string[] { "heal", "huskar", "хускар", "oracle", "оракул", "dazzle", "дазл", "io", "ио", "висп", "omniknight", "омник", "enchantress", "энча" },
            new string[] { "illusions", "phantom lancer", "плансер", "пл", "naga", "нага", "naga siren", "arc warden", "арк", "meepo", "мипо", "terrorblade", "тб", "chaos knight", "цк" },
            new string[] { "summons", "nature's prophet", "фурион", "пророк", "beastmaster", "бист", "enigma", "энигма", "broodmother", "бруда", "брудка", "lycan", "ликан", "visage", "визаж", "lone druid", "друид" },
            new string[] { "evasion", "phantom assassin", "мортра", "па", "windranger", "виндра", "brewmaster", "брюмастер" },
            new string[] { "mobility", "anti-mage", "антимаг", "ам", "ember", "эмбер", "void spirit", "войд спирит", "morphling", "морф", "weaver", "вивер", "storm", "шторм", "slark", "сларк", "queen of pain", "квопа" },
            new string[] { "burst", "tiny", "тини", "night stalker", "найт", "spirit breaker", "барафи", "clinkz", "клинкз", "lion", "лион", "lina", "лина" }
        };

        private static List<string> GetCounterTips(string q)
        {
            List<string> res = new List<string>();
            if (string.IsNullOrEmpty(q)) return res;
            HashSet<string> cats = new HashSet<string>();
            foreach (string[] group in HeroAliasGroups)
            {
                string cat = group[0];
                for (int i = 1; i < group.Length; i++)
                {
                    string pattern = "(?<![\\p{L}])" + Regex.Escape(group[i]) + "(?![\\p{L}])";
                    if (Regex.IsMatch(q, pattern, RegexOptions.IgnoreCase))
                    {
                        if (cats.Add(cat))
                        {
                            string tip;
                            if (CounterTips.TryGetValue(cat, out tip)) res.Add(tip);
                        }
                        break;
                    }
                }
            }
            return res;
        }
    }
}
