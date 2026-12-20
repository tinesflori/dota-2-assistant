using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    public class Finding
    {
        public DateTime Time;
        public RuleMatch Match;
        public string ScreenshotFile;
    }

    public partial class MainForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        private const int HOTKEY_ID = 0x1447;
        private const int HOTKEY_ID_OVERLAY = 0x1448;
        private const int HOTKEY_ID_ASK = 0x1449;
        private const int HOTKEY_ID_SCREEN = 0x144A;
        private const int HOTKEY_ID_EDIT = 0x144B;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_SHIFT = 0x0004;
        private const int WM_HOTKEY = 0x0312;

        private AppSettings _settings;
        private RuleEngine _rules;
        private string _rulesError = "";
        private System.Windows.Forms.Timer _timer;
        private bool _monitoring = false;
        private volatile bool _busy = false;
        private DateTime _lastAutoCheckStartedAt = DateTime.MinValue;
        private DateTime _lastAutoCheckDoneAt = DateTime.MinValue;
        // Минимальный интервал фонового OCR-мониторинга: даже если в настройках стоит меньше,
        // чаще 6 секунд экран не сканируется (защита от непрерывной нагрузки на ПК).
        private const int MinAutoCheckSeconds = 6;
        // Отпечаток последнего успешно распознанного экрана (авто-режим): если картинка не изменилась,
        // повторный запуск Tesseract не нужен.
        private long _lastAutoFp = 0;
        private int _lastAutoFpValid = 0;
        private byte[] _lastJpeg = null;
        private DateTime _lastShotTime = DateTime.MinValue;
        private string _lastOcrText = "";
        private Dictionary<string, DateTime> _lastNotified = new Dictionary<string, DateTime>();
        private List<Finding> _findings = new List<Finding>();
        private NotifyIcon _tray;
        private ToolStripMenuItem _trayEnemyCooldownItem;
        private Icon _appIcon;
        private string _lastDiag = "";
        private List<MatchInfo> _matches = new List<MatchInfo>();
        private bool _hotkeyOk = false;

        // верхняя панель
        private Label lblStatus;
        private Label lblSub;
        private Button btnToggle;
        private Button btnCheck;
        private Button btnSettings;
        private Button btnUpdate;
        private volatile bool _updateBusy = false;

        // нижняя строка
        private ToolStripStatusLabel lblFoot;
        private ToolStripStatusLabel lblDotaState;

        // вкладки
        private TabControl tabs;
        private TabPage _tabScreen;
        private TabPage _tabBuild;
        private TabPage _tabDiag;
        private TabPage _tabMatch;
        private SplitContainer _split1;
        private SplitContainer _split3;
        private SplitContainer _splitLive;

        // вкладка "Герой и билд" (связь с Dota 2 через GSI)
        private GsiServer _gsi;
        private GsiState _lastGsi = null;
        private GsiState _demoState = null;
        private System.Windows.Forms.Timer _liveTimer;
        private System.Windows.Forms.Timer _minimapTimer;
        private Button btnGsiInstall;
        private Button btnShowBuild;
        private Button btnRefreshBuild;
        private ComboBox cboHero;
        private Label lblGsiStatus;
        private Label lblLiveHero;
        private Label lblLiveMatch;
        private Label lblLiveStats;
        private Label lblLiveTiming;
        private Label lblInvTitle;
        private Label lblFarmAdvice;
        private ListView lvInventory;
        private Label lblBuildTitle;
        private Label lblBuildHero;
        private ListView lvBuild;
        private TextBox txtBuildAdvice;
        private int _heroComboFilling = 0;
        private int _lastGsiHeroId = 0;
        private string _sessionKey = "";
        private int _lastClockSeen = -9999;
        private int _buildHeroId = 0;
        private int _buildLoadSeq = 0;
        private int _buildPosition = 0;
        private string _buildHeroName = "";
        private List<BuildItem> _buildItems = new List<BuildItem>();
        private HeroBuildExtras _buildExtras = new HeroBuildExtras();
        private List<SituationalItem> _buildSituational = new List<SituationalItem>();
        private List<HeroArtifactPick> _buildArtifacts = new List<HeroArtifactPick>();
        private string _buildSourceUsed = "";
        private string _buildNote = "";
        private ComboBox cboPosition;
        private ComboBox cboBuildSource;
        private int _sourceChanging = 0;
        private Button btnCustomBuild;
        private int _posChanging = 0;
        private List<int> _enemyHeroIds = new List<int>();
        private List<int> _savedDraftTeam2 = new List<int>();
        private List<int> _savedDraftTeam3 = new List<int>();
        private string _savedDraftMatchId = "";
        private DateTime _savedDraftAtUtc = DateTime.MinValue;
        private List<string> _enemyPanelNames = new List<string>();
        private bool _enemyPanelInMatch = false;
        private Dictionary<int, double> _matchups = new Dictionary<int, double>();
        private int _matchupsHeroId = 0;
        private string _screenAiText = "";
        private bool _screenAiBusy = false;
        private DateTime _screenAiAskedAt = DateTime.MinValue;
        private int _lastNextItemId = -1;
        private DateTime _overlayAiRefreshDue = DateTime.MinValue;
        private HashSet<int> _manualOwned = new HashSet<int>();
        private ImageList _invIcons;
        private ImageList _buildIcons;
        private Dictionary<string, int> _invIconMap = new Dictionary<string, int>();
        private Dictionary<string, int> _buildIconMap = new Dictionary<string, int>();
        private Dictionary<int, double> _itemTimes = new Dictionary<int, double>();
        private HashSet<int> _knownItems = new HashSet<int>();
        private bool _baselinePending = true;

        // вкладка "Экран и ошибки"
        private ListView lvFindings;
        private Label lblTitle;
        private Label lblMeta;
        private RichTextBox rtbDetails;
        private FlowLayoutPanel flpActions;
        private TextBox txtOcr;
        private TextBox txtAi;
        private Button btnAiShot;
        private Button btnCopyOcr;

        // вкладка "Диагностика"
        private TextBox txtDiag;
        private Button btnDiagCollect;
        private Button btnDiagAi;
        private Button btnDiagCopy;
        private Button btnDiagSave;

        // вкладка "Разбор матчей"
        private TextBox txtAccount;
        private Button btnLoadMatches;
        private Button btnAiMatches;
        private Label lblMatchesSummary;
        private ListView lvMatches;
        private Label lblMatchTitle;
        private TextBox txtMatchAnalysis;
        private Button btnAiMatch;
        private Button btnCopyMatch;

        // оверлей поверх игры
        private OverlayForm _overlay = null;
        private OverlayBarForm _overlayBar = null;
        private string _overlayAiText = "";
        private bool _overlayAiBusy = false;
        private DateTime _overlayAiAskedAt = DateTime.MinValue;
        private Button btnOverlayBuild;
        private Button btnOverlayAdvice;

        private bool _demo = false;
        private bool _demoAiAsked = false;

        public MainForm() : this(false) { }

        public MainForm(bool demo)
        {
            _demo = demo;
            AppPaths.EnsureDirs();
            _settings = AppSettings.Load();
            if (!_demo) CheckSessionSafety();
            try { VoiceService.SetVoice(_settings.VoiceName); } catch { }
            try { HeroPortraits.EnsureAllAsync(); } catch { }
            try { MinimapAssets.EnsureAllAsync(); } catch { }
            _rules = RuleEngine.Load(AppPaths.RulesFile, out _rulesError);

            BuildUi();
            InitTray();
            InitTimer();
            StartGsi();
            InitLastHitHelper();
            InitLotusShrineTracker();

            Load += delegate
            {
                ConfigureSplits();
                string ocrErr;
                bool ocrOk = OcrService.IsAvailable(out ocrErr);
                lblDotaState.Text = SteamLocator.IsDotaRunning() ? "Dota 2: запущена" : "Dota 2: не запущена";
                if (!ocrOk)
                {
                    SetStatus("⚠ OCR недоступен", ocrErr);
                }
                if (_rulesError.Length > 0)
                {
                    ShowErrorDetails("Ошибка загрузки базы правил", _rulesError);
                }
                else
                {
                    ShowDefaultDetails();
                }
                if (_safeModeNotice.Length > 0)
                {
                    SetStatus("⚠ Безопасный режим после сбоя", "Авто-ИИ и частое сканирование отключены; включить можно в «Настройках»");
                    SetFoot(_safeModeNotice);
                    try { if (_tray != null) _tray.ShowBalloonTip(7000, "Dota 2 Помощник — безопасный режим", _safeModeNotice, ToolTipIcon.Warning); } catch { }
                }
                if (_settings.SteamAccount.Length == 0)
                {
                    long acc = OpenDota.DetectAccountId();
                    if (acc > 0) txtAccount.Text = acc.ToString();
                }
                else txtAccount.Text = _settings.SteamAccount;

                bool cachesReady = File.Exists(AppPaths.HeroesMetaFile) && File.Exists(AppPaths.ItemsCacheFile);
                if (cachesReady)
                {
                    PopulateHeroCombo();
                    if (_demo)
                    {
                        ShowDemoFinding();
                        SelectHeroInCombo(8);
                        LoadBuild(8, false);
                        ShowDemoGsiState();
                        txtSituation.Text = "У врагов Рики и Зевс, меня постоянно ганкают на 18 минуте. Что купить и что делать?";
                        ShowLocalAdvice();
                    }
                    else
                    {
                        GsiState cur = LiveState();
                        if (cur != null && cur.HeroId > 0)
                        {
                            SelectHeroInCombo(cur.HeroId);
                            if (_buildHeroId == 0) LoadBuild(cur.HeroId, false);
                        }
                    }
                }
                else
                {
                    if (_demo) { ShowDemoFinding(); ShowDemoGsiState(); }
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        OpenDota.WarmupCaches();
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                PopulateHeroCombo();
                                GsiState cur = LiveState();
                                if (cur != null && cur.HeroId > 0)
                                {
                                    SelectHeroInCombo(cur.HeroId);
                                    if (_buildHeroId == 0) LoadBuild(cur.HeroId, false);
                                }
                            });
                        }
                        catch { }
                    });
                }
                CheckAiAsync(false);
                if (EnsureGsiConfigInstalled() && _tray != null)
                {
                    try { _tray.ShowBalloonTip(8000, "Dota 2 Помощник", "Связь с Dota 2 настроена или обновлена. Если игра уже запущена — перезапустите её, чтобы герой, предметы и покупки обновлялись мгновенно.", ToolTipIcon.Info); } catch { }
                }
                PromptAiIfNeeded();
                if (_settings.OverlayEnabled) ShowOverlay();
                UpdateOverlayButtons();
                // фоновая проверка обновлений на GitHub (не мешает работе; при наличии новой версии — кнопка и уведомление)
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { Thread.Sleep(2500); } catch { }
                    try { BeginInvoke((MethodInvoker)delegate { CheckUpdatesAsync(false); }); } catch { }
                });
            };
        }

        private string _sessionLockFile = "";
        private string _safeModeNotice = "";

        /// <summary>
        /// Если прошлый запуск не завершился штатно (зависание/перезагрузка ПК), при следующем старте
        /// включаем безопасный режим: отключаем тяжёлые авто-функции ИИ и частый OCR, чтобы дать ПК стабильность.
        /// </summary>
        private void CheckSessionSafety()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.ReportsDir);
                _sessionLockFile = Path.Combine(AppPaths.ReportsDir, ".session.lock");
                if (File.Exists(_sessionLockFile))
                {
                    bool changed = false;
                    if (_settings.ScreenAutoAi) { _settings.ScreenAutoAi = false; changed = true; }
                    if (_settings.EnemyAiScanEnabled) { _settings.EnemyAiScanEnabled = false; changed = true; }
                    if (_settings.OverlayAutoAi) { _settings.OverlayAutoAi = false; changed = true; }
                    if (_settings.IntervalSeconds < MinAutoCheckSeconds) { _settings.IntervalSeconds = MinAutoCheckSeconds; changed = true; }
                    if (changed) _settings.Save();
                    _safeModeNotice = "⚠ Прошлый запуск завершился аварийно (зависание/перезагрузка ПК). Авто-ИИ и частое сканирование отключены до включения в «Настройках». Если ПК снова зависает — проверь питание и охлаждение.";
                    try
                    {
                        File.AppendAllText(Path.Combine(AppPaths.ReportsDir, "safety.log"),
                            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " обнаружено аварийное завершение прошлого запуска — включён безопасный режим (авто-ИИ выключен, OCR не чаще " + MinAutoCheckSeconds + " с)" + Environment.NewLine,
                            new UTF8Encoding(false));
                    }
                    catch { }
                }
                File.WriteAllText(_sessionLockFile, DateTime.Now.ToString("o"));
                FormClosed += delegate
                {
                    try { if (_sessionLockFile.Length > 0 && File.Exists(_sessionLockFile)) File.Delete(_sessionLockFile); } catch { }
                };
            }
            catch { }
        }

        /// <summary>Демонстрационный режим (запуск с ключом --demo): показывает пример найденной ошибки без скриншота.</summary>
        private void ShowDemoFinding()
        {
            Rule r = null;
            foreach (Rule rr in _rules.Rules) if (rr.Id == "dota_crash") { r = rr; break; }
            if (r == null) return;
            RuleMatch rm = new RuleMatch();
            rm.Rule = r;
            rm.Evidence = "Dota 2 has crashed";
            Finding f = new Finding();
            f.Time = DateTime.Now;
            f.Match = rm;
            _findings.Add(f);
            ListViewItem item = new ListViewItem(f.Time.ToString("HH:mm:ss"));
            item.SubItems.Add(r.SeverityRu);
            item.SubItems.Add(r.Title);
            item.Tag = f;
            item.ForeColor = UiTheme.AdaptTextColor(Color.FromArgb(170, 30, 30));
            lvFindings.Items.Insert(0, item);
            SelectFinding(f);
            txtOcr.Text = "Dota 2 has crashed\r\nК сожалению, Dota 2 аварийно завершилась.\r\nНажмите «Закрыть» для выхода.";
            SetStatus("⚠ Найдено проблем: 1", "Проверено в " + DateTime.Now.ToString("HH:mm:ss") + " · OCR 1.4 с · новых: 1");
        }

        // ============================ ПОСТРОЕНИЕ ИНТЕРФЕЙСА ============================

        private void BuildUi()
        {
            Text = "Dota 2 Помощник — наблюдение за экраном и разбор ошибок";
            Font = new Font("Segoe UI", 9.5f);
            ClientSize = new Size(1240, 790);
            MinimumSize = new Size(1020, 690);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(245, 246, 250);
            try
            {
                if (File.Exists(AppPaths.IconFile)) _appIcon = new Icon(AppPaths.IconFile);
            }
            catch { }
            if (_appIcon == null) _appIcon = SystemIcons.Application;
            Icon = _appIcon;

            // --- верхняя панель ---
            Panel pnlTop = new Panel();
            pnlTop.Dock = DockStyle.Top;
            pnlTop.Height = 64;
            pnlTop.BackColor = Color.FromArgb(28, 32, 44);
            pnlTop.ForeColor = Color.White;

            lblStatus = new Label();
            lblStatus.AutoSize = true;
            lblStatus.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            lblStatus.Location = new Point(14, 9);
            lblStatus.Text = "○ Мониторинг выключен";

            lblSub = new Label();
            lblSub.AutoSize = false;
            lblSub.Width = 640;
            lblSub.Height = 20;
            lblSub.AutoEllipsis = true;
            lblSub.Font = new Font("Segoe UI", 9f);
            lblSub.ForeColor = Color.FromArgb(170, 178, 200);
            lblSub.Location = new Point(16, 38);
            lblSub.Text = "Нажмите «Включить мониторинг» или Ctrl+Shift+D для разовой проверки";

            FlowLayoutPanel topButtons = new FlowLayoutPanel();
            topButtons.Dock = DockStyle.Right;
            topButtons.Width = 695;
            topButtons.FlowDirection = FlowDirection.RightToLeft;
            topButtons.Padding = new Padding(0, 15, 10, 0);
            topButtons.BackColor = Color.Transparent;

            btnSettings = MakeTopButton("⚙ Настройки", 110, Color.FromArgb(72, 80, 104));
            btnCheck = MakeTopButton("📸 Проверить сейчас", 165, Color.FromArgb(45, 110, 190));
            btnToggle = MakeTopButton("▶ Включить мониторинг", 200, Color.FromArgb(46, 160, 67));
            btnUpdate = MakeTopButton("↻ Обновления", 160, Color.FromArgb(48, 58, 84));
            btnUpdate.Click += delegate { OnUpdateClick(); };
            btnSettings.Click += delegate { OnSettingsClick(); };
            btnCheck.Click += delegate { RunCheck(true); };
            btnToggle.Click += delegate { ToggleMonitoring(); };
            topButtons.Controls.Add(btnToggle);
            topButtons.Controls.Add(btnCheck);
            topButtons.Controls.Add(btnSettings);
            topButtons.Controls.Add(btnUpdate);
            pnlTop.Resize += delegate
            {
                try { lblSub.Width = Math.Max(180, pnlTop.ClientSize.Width - topButtons.Width - 24); } catch { }
            };

            pnlTop.Controls.Add(lblSub);
            pnlTop.Controls.Add(lblStatus);
            pnlTop.Controls.Add(topButtons);

            // --- нижняя строка ---
            StatusStrip strip = new StatusStrip();
            strip.BackColor = Color.FromArgb(232, 235, 242);
            strip.SizingGrip = true;
            lblFoot = new ToolStripStatusLabel();
            lblFoot.Spring = true;
            lblFoot.TextAlign = ContentAlignment.MiddleLeft;
            lblFoot.Text = "Готов к работе";
            lblDotaState = new ToolStripStatusLabel();
            lblDotaState.Text = "Dota 2: проверка...";
            strip.Items.Add(lblFoot);
            strip.Items.Add(lblDotaState);

            // --- вкладки (современные скруглённые «пилюли») ---
            tabs = new ModernTabControl();
            tabs.Dock = DockStyle.Fill;
            tabs.Font = new Font("Segoe UI", 9.25f, FontStyle.Bold);
            tabs.Padding = new Point(0, 0);

            _tabScreen = BuildScreenTab();
            _tabBuild = BuildBuildTab();
            _tabAdvice = BuildAdviceTab();
            _tabDiag = BuildDiagTab();
            _tabMatch = BuildMatchTab();
            tabs.TabPages.Add(_tabScreen);
            tabs.TabPages.Add(_tabBuild);
            tabs.TabPages.Add(_tabAdvice);
            tabs.TabPages.Add(_tabDiag);
            tabs.TabPages.Add(_tabMatch);

            Controls.Add(tabs);
            Controls.Add(pnlTop);
            Controls.Add(strip);

            // --- современная тема: мягкий фон, белые карточки, индиго-акценты, скруглённые кнопки ---
            UiTheme.ApplyForm(this);

            // --- «шапка»: тёмный градиент с акцентной линией и скруглённые кнопки ---
            pnlTop.Tag = "ui-header";
            pnlTop.BackColor = UiTheme.Header1;
            pnlTop.Paint += delegate(object s, PaintEventArgs e)
            {
                try
                {
                    int w = Math.Max(1, pnlTop.Width), h = Math.Max(1, pnlTop.Height);
                    using (LinearGradientBrush bg = new LinearGradientBrush(new Rectangle(0, 0, w, h), UiTheme.Header1, UiTheme.Header2, 18f))
                        e.Graphics.FillRectangle(bg, pnlTop.ClientRectangle);
                    int lh = 4;
                    using (LinearGradientBrush line = new LinearGradientBrush(new Rectangle(0, h - lh, w, lh), UiTheme.Accent, Color.FromArgb(56, 189, 248), 0f))
                        e.Graphics.FillRectangle(line, 0, h - lh, w, lh);
                }
                catch { }
            };
            lblStatus.ForeColor = Color.White;
            lblStatus.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
            lblStatus.Location = new Point(18, 8);
            lblSub.ForeColor = UiTheme.HeaderMuted;
            lblSub.Font = new Font("Segoe UI", 9.25f);
            lblSub.Location = new Point(20, 41);
            topButtons.Padding = new Padding(0, 19, 12, 0);
            topButtons.Width = 700;
            btnSettings.BackColor = Color.FromArgb(43, 54, 88);
            btnCheck.BackColor = UiTheme.Info;
            btnToggle.BackColor = UiTheme.Success;
            btnUpdate.BackColor = Color.FromArgb(43, 54, 88);
            foreach (Button hb in new Button[] { btnSettings, btnCheck, btnToggle, btnUpdate })
            {
                hb.ForeColor = Color.White;
                hb.FlatStyle = FlatStyle.Flat;
                hb.FlatAppearance.BorderSize = 0;
                UiTheme.RoundControl(hb, 9);
            }
        }

        private static Button MakeTopButton(string text, int width, Color back)
        {
            Button b = new Button();
            b.Text = text;
            b.Width = width;
            b.Height = 34;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = back;
            b.ForeColor = Color.White;
            b.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            b.Cursor = Cursors.Hand;
            b.Margin = new Padding(6, 0, 0, 0);
            b.TabStop = false;
            return b;
        }

        private static Button MakeSmallButton(string text)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.Height = 30;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Color.FromArgb(190, 197, 214);
            b.BackColor = Color.White;
            b.ForeColor = Color.FromArgb(35, 45, 70);
            b.Font = new Font("Segoe UI", 9f);
            b.Cursor = Cursors.Hand;
            b.Margin = new Padding(0, 3, 6, 3);
            b.Padding = new Padding(6, 2, 6, 2);
            b.TabStop = false;
            UiTheme.StyleControl(b);
            return b;
        }

        private TabPage BuildScreenTab()
        {
            TabPage tab = new TabPage("🖥  Экран и ошибки");
            tab.BackColor = Color.FromArgb(245, 246, 250);
            tab.Padding = new Padding(6);

            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Vertical;
            split.SplitterWidth = 5;
            split.BackColor = Color.FromArgb(215, 219, 230);
            _split1 = split;

            // ----- левая часть: список + детали -----
            TableLayoutPanel tl = new TableLayoutPanel();
            tl.Dock = DockStyle.Fill;
            tl.ColumnCount = 1;
            tl.RowCount = 2;
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 168));
            tl.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            tl.Margin = new Padding(0);
            tl.Padding = new Padding(0);

            Panel pFind = new Panel();
            pFind.Dock = DockStyle.Fill;
            pFind.Padding = new Padding(6, 6, 6, 4);
            pFind.BackColor = Color.FromArgb(245, 246, 250);

            Label lFind = new Label();
            lFind.Text = "Найденные проблемы (нажмите на строку — откроется инструкция):";
            lFind.Dock = DockStyle.Top;
            lFind.Height = 22;
            lFind.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lFind.ForeColor = Color.FromArgb(45, 55, 80);

            lvFindings = new ListView();
            lvFindings.Dock = DockStyle.Fill;
            lvFindings.View = View.Details;
            lvFindings.FullRowSelect = true;
            lvFindings.HideSelection = false;
            lvFindings.MultiSelect = false;
            lvFindings.BorderStyle = BorderStyle.FixedSingle;
            lvFindings.BackColor = Color.White;
            lvFindings.Columns.Add("Время", 66);
            lvFindings.Columns.Add("Важность", 82);
            lvFindings.Columns.Add("Проблема", 520);
            lvFindings.SelectedIndexChanged += delegate { OnFindingSelected(); };

            pFind.Controls.Add(lvFindings);
            pFind.Controls.Add(lFind);

            Panel pDet = new Panel();
            pDet.Dock = DockStyle.Fill;
            pDet.Padding = new Padding(8, 4, 8, 8);
            pDet.BackColor = Color.FromArgb(245, 246, 250);

            Panel pDetInner = new Panel();
            pDetInner.Dock = DockStyle.Fill;
            pDetInner.BackColor = Color.White;
            pDetInner.Padding = new Padding(12, 8, 10, 6);
            pDetInner.BorderStyle = BorderStyle.FixedSingle;

            TableLayoutPanel tDet = new TableLayoutPanel();
            tDet.Dock = DockStyle.Fill;
            tDet.ColumnCount = 1;
            tDet.RowCount = 4;
            tDet.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            tDet.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            tDet.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            tDet.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            tDet.BackColor = Color.White;

            lblTitle = new Label();
            lblTitle.Dock = DockStyle.Fill;
            lblTitle.AutoSize = false;
            lblTitle.AutoEllipsis = true;
            lblTitle.Font = new Font("Segoe UI", 12.5f, FontStyle.Bold);
            lblTitle.ForeColor = Color.FromArgb(25, 32, 50);
            lblTitle.Text = "Ошибок пока не найдено";

            lblMeta = new Label();
            lblMeta.Dock = DockStyle.Fill;
            lblMeta.AutoSize = false;
            lblMeta.AutoEllipsis = true;
            lblMeta.ForeColor = Color.DimGray;
            lblMeta.Font = new Font("Segoe UI", 8.5f);

            rtbDetails = new RichTextBox();
            rtbDetails.Dock = DockStyle.Fill;
            rtbDetails.ReadOnly = true;
            rtbDetails.BorderStyle = BorderStyle.None;
            rtbDetails.BackColor = Color.White;
            rtbDetails.Font = new Font("Segoe UI", 10f);
            rtbDetails.DetectUrls = false;
            rtbDetails.Margin = new Padding(0, 2, 0, 2);

            flpActions = new FlowLayoutPanel();
            flpActions.Dock = DockStyle.Fill;
            flpActions.AutoScroll = false;
            flpActions.WrapContents = true;
            flpActions.BackColor = Color.White;
            flpActions.Padding = new Padding(0, 4, 0, 0);

            tDet.Controls.Add(lblTitle, 0, 0);
            tDet.Controls.Add(lblMeta, 0, 1);
            tDet.Controls.Add(rtbDetails, 0, 2);
            tDet.Controls.Add(flpActions, 0, 3);
            pDetInner.Controls.Add(tDet);
            pDet.Controls.Add(pDetInner);

            tl.Controls.Add(pFind, 0, 0);
            tl.Controls.Add(pDet, 0, 1);
            split.Panel1.Controls.Add(tl);

            // ----- правая часть: OCR и ИИ -----
            Panel pRight = new Panel();
            pRight.Dock = DockStyle.Fill;
            pRight.Padding = new Padding(8, 6, 2, 8);
            pRight.BackColor = Color.FromArgb(245, 246, 250);

            TableLayoutPanel tRight = new TableLayoutPanel();
            tRight.Dock = DockStyle.Fill;
            tRight.ColumnCount = 1;
            tRight.RowCount = 6;
            tRight.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tRight.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
            tRight.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tRight.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tRight.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
            tRight.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lOcr = new Label();
            lOcr.Text = "Текст, распознанный с экрана (OCR):";
            lOcr.AutoSize = true;
            lOcr.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            lOcr.ForeColor = Color.FromArgb(45, 55, 80);

            txtOcr = new TextBox();
            txtOcr.Multiline = true;
            txtOcr.ReadOnly = true;
            txtOcr.ScrollBars = ScrollBars.Vertical;
            txtOcr.Dock = DockStyle.Fill;
            txtOcr.BackColor = Color.White;
            txtOcr.Font = new Font("Segoe UI", 8.5f);

            FlowLayoutPanel flpAiBtns = new FlowLayoutPanel();
            flpAiBtns.Dock = DockStyle.Fill;
            flpAiBtns.AutoSize = true;
            flpAiBtns.WrapContents = false;
            flpAiBtns.BackColor = Color.Transparent;

            btnAiShot = MakeSmallButton("🤖 ИИ-анализ скриншота");
            btnAiShot.Click += delegate { OnAiScreenshotClick(); };
            btnCopyOcr = MakeSmallButton("📋 Копировать текст");
            btnCopyOcr.Click += delegate { CopyToClipboard(txtOcr.Text); SetFoot("Распознанный текст скопирован"); };
            flpAiBtns.Controls.Add(btnAiShot);
            flpAiBtns.Controls.Add(btnCopyOcr);

            Label lAi = new Label();
            lAi.Text = "Ответ ИИ:";
            lAi.AutoSize = true;
            lAi.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            lAi.ForeColor = Color.FromArgb(45, 55, 80);
            lAi.Margin = new Padding(3, 6, 3, 3);

            txtAi = new TextBox();
            txtAi.Multiline = true;
            txtAi.ReadOnly = true;
            txtAi.ScrollBars = ScrollBars.Vertical;
            txtAi.Dock = DockStyle.Fill;
            txtAi.BackColor = Color.White;
            txtAi.Font = new Font("Segoe UI", 9f);

            Label lAiHint = new Label();
            lAiHint.Text = "ИИ разберёт ошибку со скриншота или подскажет игровые ошибки по кадру. API настраивается в «Настройках».";
            lAiHint.AutoSize = false;
            lAiHint.Dock = DockStyle.Fill;
            lAiHint.Height = 36;
            lAiHint.ForeColor = Color.DimGray;
            lAiHint.Font = new Font("Segoe UI", 8.5f);
            lAiHint.Margin = new Padding(3, 4, 3, 0);

            tRight.Controls.Add(lOcr, 0, 0);
            tRight.Controls.Add(txtOcr, 0, 1);
            tRight.Controls.Add(flpAiBtns, 0, 2);
            tRight.Controls.Add(lAi, 0, 3);
            tRight.Controls.Add(txtAi, 0, 4);
            tRight.Controls.Add(lAiHint, 0, 5);
            pRight.Controls.Add(tRight);
            split.Panel2.Controls.Add(pRight);

            tab.Controls.Add(split);
            return tab;
        }

        private TabPage BuildBuildTab()
        {
            TabPage tab = new TabPage("🎯  Герой и билд");
            tab.BackColor = Color.FromArgb(245, 246, 250);
            tab.Padding = new Padding(8);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.RowCount = 3;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            FlowLayoutPanel flp = new FlowLayoutPanel();
            flp.Dock = DockStyle.Fill;
            flp.AutoSize = true;
            flp.WrapContents = true;
            flp.BackColor = Color.Transparent;

            btnGsiInstall = MakeSmallButton("🔗 Подключить Dota 2 (GSI)");
            btnGsiInstall.Margin = new Padding(0, 4, 8, 0);
            btnGsiInstall.Click += delegate { OnGsiInstallClick(); };

            Label lHero = new Label();
            lHero.Text = "Герой (вручную):";
            lHero.AutoSize = true;
            lHero.Margin = new Padding(4, 9, 4, 0);

            cboHero = new ComboBox();
            cboHero.DropDownStyle = ComboBoxStyle.DropDownList;
            cboHero.Width = 210;
            cboHero.Margin = new Padding(0, 5, 6, 0);
            cboHero.Font = new Font("Segoe UI", 9.5f);
            cboHero.MaxDropDownItems = 16;

            Label lPos = new Label();
            lPos.Text = "Позиция:";
            lPos.AutoSize = true;
            lPos.Margin = new Padding(2, 9, 4, 0);

            cboPosition = new ComboBox();
            cboPosition.DropDownStyle = ComboBoxStyle.DropDownList;
            cboPosition.Width = 175;
            cboPosition.Margin = new Padding(0, 5, 6, 0);
            cboPosition.Font = new Font("Segoe UI", 9f);
            cboPosition.Items.AddRange(new object[] { "Авто (по роли героя)", "1 — Керри (сэйфлейн)", "2 — Мидер", "3 — Оффлейн", "4 — Софт саппорт", "5 — Хард саппорт" });
            _posChanging++;
            cboPosition.SelectedIndex = Math.Max(0, Math.Min(5, _settings.PreferredPosition));
            _posChanging--;
            cboPosition.SelectedIndexChanged += delegate { OnPositionChanged(); };

            Label lSource = new Label();
            lSource.Text = "Источник:";
            lSource.AutoSize = true;
            lSource.Margin = new Padding(2, 9, 4, 0);

            cboBuildSource = new ComboBox();
            cboBuildSource.DropDownStyle = ComboBoxStyle.DropDownList;
            cboBuildSource.Width = 150;
            cboBuildSource.Margin = new Padding(0, 5, 6, 0);
            cboBuildSource.Font = new Font("Segoe UI", 9f);
            cboBuildSource.Items.AddRange(new object[] { "OpenDota", "Dotabuff" });
            _sourceChanging++;
            cboBuildSource.SelectedIndex = _settings.BuildSource == "dotabuff" ? 1 : 0;
            _sourceChanging--;
            cboBuildSource.SelectedIndexChanged += delegate { OnBuildSourceChanged(); };

            btnCustomBuild = MakeSmallButton("✏ Своя сборка");
            btnCustomBuild.Margin = new Padding(0, 4, 6, 0);
            btnCustomBuild.Click += delegate { OnCustomBuildClick(); };

            btnShowBuild = MakeSmallButton("Показать билд");
            btnShowBuild.Margin = new Padding(0, 4, 6, 0);
            btnShowBuild.Click += delegate { OnShowBuildClick(); };
            btnRefreshBuild = MakeSmallButton("🔄 Обновить");
            btnRefreshBuild.Margin = new Padding(0, 4, 6, 0);
            btnRefreshBuild.Click += delegate { RefreshCurrentBuild(); };
            btnOverlayBuild = MakeSmallButton("🖥 Оверлей: выкл");
            btnOverlayBuild.Margin = new Padding(0, 4, 6, 0);
            btnOverlayBuild.Click += delegate { ToggleOverlay(); };

            flp.Controls.Add(btnGsiInstall);
            flp.Controls.Add(lHero);
            flp.Controls.Add(cboHero);
            flp.Controls.Add(lPos);
            flp.Controls.Add(cboPosition);
            flp.Controls.Add(lSource);
            flp.Controls.Add(cboBuildSource);
            flp.Controls.Add(btnShowBuild);
            flp.Controls.Add(btnCustomBuild);
            flp.Controls.Add(btnRefreshBuild);
            flp.Controls.Add(btnOverlayBuild);

            lblGsiStatus = new Label();
            lblGsiStatus.AutoSize = true;
            lblGsiStatus.MaximumSize = new Size(1180, 0);
            lblGsiStatus.ForeColor = Color.FromArgb(50, 62, 90);
            lblGsiStatus.Font = new Font("Segoe UI", 9f);
            lblGsiStatus.Margin = new Padding(3, 5, 3, 5);
            lblGsiStatus.Text = "○ Связь с Dota 2: данных пока нет. Нажмите «Подключить Dota 2 (GSI)» и перезапустите игру.";

            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Vertical;
            split.SplitterWidth = 5;
            split.BackColor = Color.FromArgb(215, 219, 230);
            _splitLive = split;

            // ----- левая карточка: что происходит в игре сейчас -----
            Panel pLeft = new Panel();
            pLeft.Dock = DockStyle.Fill;
            pLeft.BackColor = Color.FromArgb(245, 246, 250);

            Panel pLeftInner = new Panel();
            pLeftInner.Dock = DockStyle.Fill;
            pLeftInner.BackColor = Color.White;
            pLeftInner.BorderStyle = BorderStyle.FixedSingle;
            pLeftInner.Padding = new Padding(12, 10, 10, 8);

            TableLayoutPanel tl = new TableLayoutPanel();
            tl.Dock = DockStyle.Fill;
            tl.ColumnCount = 1;
            tl.RowCount = 7;
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            tl.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 92));
            tl.BackColor = Color.White;

            lblLiveHero = new Label();
            lblLiveHero.Dock = DockStyle.Fill;
            lblLiveHero.AutoSize = false;
            lblLiveHero.AutoEllipsis = true;
            lblLiveHero.Font = new Font("Segoe UI", 15f, FontStyle.Bold);
            lblLiveHero.ForeColor = Color.FromArgb(25, 32, 50);
            lblLiveHero.Text = "Герой не определён";

            lblLiveMatch = new Label();
            lblLiveMatch.Dock = DockStyle.Fill;
            lblLiveMatch.AutoSize = false;
            lblLiveMatch.AutoEllipsis = true;
            lblLiveMatch.Font = new Font("Segoe UI", 9f);
            lblLiveMatch.ForeColor = Color.DimGray;
            lblLiveMatch.Text = "Запустите матч в Dota 2 с включённой связью GSI — герой определится автоматически.";

            lblLiveStats = new Label();
            lblLiveStats.Dock = DockStyle.Fill;
            lblLiveStats.AutoSize = false;
            lblLiveStats.AutoEllipsis = true;
            lblLiveStats.Font = new Font("Segoe UI", 9.5f);
            lblLiveStats.Text = "K/D/A: — · LH/DN: — · Золото: — · GPM: — · XPM: —";

            lblLiveTiming = new Label();
            lblLiveTiming.Dock = DockStyle.Fill;
            lblLiveTiming.AutoSize = false;
            lblLiveTiming.AutoEllipsis = true;
            lblLiveTiming.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            lblLiveTiming.ForeColor = Color.FromArgb(35, 50, 90);
            lblLiveTiming.Text = "Время игры: —";

            lblInvTitle = new Label();
            lblInvTitle.Dock = DockStyle.Fill;
            lblInvTitle.AutoSize = false;
            lblInvTitle.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            lblInvTitle.ForeColor = Color.FromArgb(45, 55, 80);
            lblInvTitle.Text = "Инвентарь (по данным Dota 2):";

            lvInventory = new ListView();
            lvInventory.Dock = DockStyle.Fill;
            lvInventory.View = View.Details;
            lvInventory.FullRowSelect = true;
            lvInventory.HideSelection = false;
            lvInventory.MultiSelect = false;
            lvInventory.BorderStyle = BorderStyle.FixedSingle;
            lvInventory.BackColor = Color.White;
            lvInventory.Columns.Add("Слот", 92);
            lvInventory.Columns.Add("Предмет", 190);
            lvInventory.Columns.Add("Цена", 55);

            lblFarmAdvice = new Label();
            lblFarmAdvice.Dock = DockStyle.Fill;
            lblFarmAdvice.AutoSize = false;
            lblFarmAdvice.Font = new Font("Segoe UI", 9f);
            lblFarmAdvice.ForeColor = Color.FromArgb(45, 55, 80);
            lblFarmAdvice.Text = "Фарм: статистика появится, когда начнётся матч (нужна связь GSI).";

            tl.Controls.Add(lblLiveHero, 0, 0);
            tl.Controls.Add(lblLiveMatch, 0, 1);
            tl.Controls.Add(lblLiveStats, 0, 2);
            tl.Controls.Add(lblLiveTiming, 0, 3);
            tl.Controls.Add(lblInvTitle, 0, 4);
            tl.Controls.Add(lvInventory, 0, 5);
            tl.Controls.Add(lblFarmAdvice, 0, 6);
            pLeftInner.Controls.Add(tl);
            pLeft.Controls.Add(pLeftInner);
            split.Panel1.Controls.Add(pLeft);

            // ----- правая часть: билд и тайминги -----
            Panel pRight = new Panel();
            pRight.Dock = DockStyle.Fill;
            pRight.BackColor = Color.FromArgb(245, 246, 250);

            Panel pRightInner = new Panel();
            pRightInner.Dock = DockStyle.Fill;
            pRightInner.BackColor = Color.White;
            pRightInner.BorderStyle = BorderStyle.FixedSingle;
            pRightInner.Padding = new Padding(10, 8, 8, 6);

            TableLayoutPanel tr = new TableLayoutPanel();
            tr.Dock = DockStyle.Fill;
            tr.ColumnCount = 1;
            tr.RowCount = 5;
            tr.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            tr.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            tr.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            tr.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            tr.RowStyles.Add(new RowStyle(SizeType.Absolute, 204));
            tr.BackColor = Color.White;

            lblBuildTitle = new Label();
            lblBuildTitle.Dock = DockStyle.Fill;
            lblBuildTitle.AutoSize = false;
            lblBuildTitle.AutoEllipsis = true;
            lblBuildTitle.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            lblBuildTitle.ForeColor = Color.FromArgb(25, 32, 50);
            lblBuildTitle.Text = "Билд и тайминги предметов";

            lblBuildHero = new Label();
            lblBuildHero.Dock = DockStyle.Fill;
            lblBuildHero.AutoSize = false;
            lblBuildHero.AutoEllipsis = true;
            lblBuildHero.Font = new Font("Segoe UI", 8.5f);
            lblBuildHero.ForeColor = Color.DimGray;
            lblBuildHero.Text = "Выберите героя в списке выше или зайдите в игру — билд загрузится автоматически.";

            lvBuild = new ListView();
            lvBuild.Dock = DockStyle.Fill;
            lvBuild.View = View.Details;
            lvBuild.FullRowSelect = true;
            lvBuild.HideSelection = false;
            lvBuild.MultiSelect = false;
            lvBuild.BorderStyle = BorderStyle.FixedSingle;
            lvBuild.BackColor = Color.White;
            lvBuild.Columns.Add("Фаза", 98);
            lvBuild.Columns.Add("Предмет", 156);
            lvBuild.Columns.Add("Цена", 48);
            lvBuild.Columns.Add("Ориентир", 78);
            lvBuild.Columns.Add("Частота", 138);
            lvBuild.Columns.Add("У тебя", 156);

            txtBuildAdvice = new TextBox();
            txtBuildAdvice.Multiline = true;
            txtBuildAdvice.ReadOnly = true;
            txtBuildAdvice.ScrollBars = ScrollBars.Vertical;
            txtBuildAdvice.Dock = DockStyle.Fill;
            txtBuildAdvice.BorderStyle = BorderStyle.None;
            txtBuildAdvice.BackColor = Color.White;
            txtBuildAdvice.Font = new Font("Segoe UI", 9.5f);
            txtBuildAdvice.Text = "Здесь появится план покупок: что купить дальше, сколько не хватает золота, скилл-билд и таланты, а также контр-предметы против врагов.";

            FlowLayoutPanel flpBuildTools = new FlowLayoutPanel();
            flpBuildTools.Dock = DockStyle.Fill;
            flpBuildTools.WrapContents = false;
            flpBuildTools.AutoScroll = false;
            flpBuildTools.BackColor = Color.White;
            flpBuildTools.Padding = new Padding(0, 2, 0, 0);
            Button btnMarkBought = MakeSmallButton("✅ Я купил предмет");
            btnMarkBought.Margin = new Padding(0, 1, 5, 1);
            btnMarkBought.Click += delegate { OnMarkBoughtClick(); };
            Button btnUnmarkBought = MakeSmallButton("↩ Снять отметку");
            btnUnmarkBought.Margin = new Padding(0, 1, 6, 1);
            btnUnmarkBought.Click += delegate { OnUnmarkBoughtClick(); };
            Label lMarkHint = new Label();
            lMarkHint.Text = "← выбери предмет в списке";
            lMarkHint.AutoSize = true;
            lMarkHint.ForeColor = Color.DimGray;
            lMarkHint.Font = new Font("Segoe UI", 8f);
            lMarkHint.Margin = new Padding(0, 7, 0, 0);
            flpBuildTools.Controls.Add(btnMarkBought);
            flpBuildTools.Controls.Add(btnUnmarkBought);
            flpBuildTools.Controls.Add(lMarkHint);

            tr.Controls.Add(lblBuildTitle, 0, 0);
            tr.Controls.Add(lblBuildHero, 0, 1);
            tr.Controls.Add(flpBuildTools, 0, 2);
            tr.Controls.Add(lvBuild, 0, 3);
            tr.Controls.Add(txtBuildAdvice, 0, 4);
            pRightInner.Controls.Add(tr);
            pRight.Controls.Add(pRightInner);
            split.Panel2.Controls.Add(pRight);

            t.Controls.Add(flp, 0, 0);
            t.Controls.Add(lblGsiStatus, 0, 1);
            t.Controls.Add(split, 0, 2);
            tab.Controls.Add(t);
            return tab;
        }

        private TabPage BuildDiagTab()
        {
            TabPage tab = new TabPage("🩺  Диагностика");
            tab.BackColor = Color.FromArgb(245, 246, 250);
            tab.Padding = new Padding(8);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.RowCount = 2;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            FlowLayoutPanel flp = new FlowLayoutPanel();
            flp.Dock = DockStyle.Fill;
            flp.AutoSize = true;
            flp.WrapContents = true;
            flp.BackColor = Color.Transparent;

            btnDiagCollect = MakeSmallButton("🩺 Собрать диагностику");
            btnDiagCollect.Click += delegate { CollectDiagnostics(); };
            btnDiagAi = MakeSmallButton("🤖 ИИ: разобрать отчёт");
            btnDiagAi.Click += delegate { OnDiagAiClick(); };
            btnDiagCopy = MakeSmallButton("📋 Копировать");
            btnDiagCopy.Click += delegate { CopyToClipboard(txtDiag.Text); SetFoot("Отчёт скопирован в буфер обмена"); };
            btnDiagSave = MakeSmallButton("💾 Сохранить в файл");
            btnDiagSave.Click += delegate { SaveDiagToFile(); };

            Label hint = new Label();
            hint.Text = "Отчёт автоматически сохраняется в папку reports\\";
            hint.AutoSize = true;
            hint.ForeColor = Color.DimGray;
            hint.Font = new Font("Segoe UI", 8.5f);
            hint.Margin = new Padding(6, 9, 0, 0);

            flp.Controls.Add(btnDiagCollect);
            flp.Controls.Add(btnDiagAi);
            flp.Controls.Add(btnDiagCopy);
            flp.Controls.Add(btnDiagSave);
            flp.Controls.Add(hint);

            txtDiag = new TextBox();
            txtDiag.Multiline = true;
            txtDiag.ReadOnly = true;
            txtDiag.ScrollBars = ScrollBars.Both;
            txtDiag.WordWrap = false;
            txtDiag.Dock = DockStyle.Fill;
            txtDiag.BackColor = Color.White;
            txtDiag.Font = new Font("Consolas", 9.5f);
            txtDiag.Text = "Нажмите «Собрать диагностику»: программа проверит систему, драйверы, диск, сеть, Steam и Dota 2, а также последние ошибки в логах.";

            t.Controls.Add(flp, 0, 0);
            t.Controls.Add(txtDiag, 0, 1);
            tab.Controls.Add(t);
            return tab;
        }

        private TabPage BuildMatchTab()
        {
            TabPage tab = new TabPage("📊  Разбор матчей");
            tab.BackColor = Color.FromArgb(245, 246, 250);
            tab.Padding = new Padding(8);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.RowCount = 3;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            FlowLayoutPanel flp = new FlowLayoutPanel();
            flp.Dock = DockStyle.Fill;
            flp.AutoSize = true;
            flp.WrapContents = true;
            flp.BackColor = Color.Transparent;

            Label lAcc = new Label();
            lAcc.Text = "Steam ID (64) или Account ID:";
            lAcc.AutoSize = true;
            lAcc.Margin = new Padding(0, 9, 4, 0);

            txtAccount = new TextBox();
            txtAccount.Width = 190;
            txtAccount.Margin = new Padding(0, 5, 8, 0);
            txtAccount.Font = new Font("Segoe UI", 9.5f);

            btnLoadMatches = MakeSmallButton("🔄 Загрузить матчи");
            btnLoadMatches.Margin = new Padding(0, 4, 6, 0);
            btnLoadMatches.Click += delegate { OnLoadMatchesClick(); };
            btnAiMatches = MakeSmallButton("🤖 ИИ: разбор последних матчей");
            btnAiMatches.Margin = new Padding(0, 4, 6, 0);
            btnAiMatches.Click += delegate { OnAiMatchesClick(); };

            flp.Controls.Add(lAcc);
            flp.Controls.Add(txtAccount);
            flp.Controls.Add(btnLoadMatches);
            flp.Controls.Add(btnAiMatches);

            lblMatchesSummary = new Label();
            lblMatchesSummary.AutoSize = true;
            lblMatchesSummary.MaximumSize = new Size(1180, 0);
            lblMatchesSummary.ForeColor = Color.FromArgb(50, 62, 90);
            lblMatchesSummary.Font = new Font("Segoe UI", 9f);
            lblMatchesSummary.Margin = new Padding(3, 5, 3, 5);
            lblMatchesSummary.Text = "Укажите Steam ID и нажмите «Загрузить матчи» — статистика придёт с OpenDota (бесплатно, без ключа).";

            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Vertical;
            split.SplitterWidth = 5;
            split.BackColor = Color.FromArgb(215, 219, 230);
            _split3 = split;

            lvMatches = new ListView();
            lvMatches.Dock = DockStyle.Fill;
            lvMatches.View = View.Details;
            lvMatches.FullRowSelect = true;
            lvMatches.HideSelection = false;
            lvMatches.MultiSelect = false;
            lvMatches.BorderStyle = BorderStyle.FixedSingle;
            lvMatches.BackColor = Color.White;
            lvMatches.Columns.Add("Дата", 92);
            lvMatches.Columns.Add("Герой", 130);
            lvMatches.Columns.Add("Результат", 82);
            lvMatches.Columns.Add("K/D/A", 82);
            lvMatches.Columns.Add("GPM", 50);
            lvMatches.Columns.Add("XPM", 50);
            lvMatches.Columns.Add("LH/DN", 74);
            lvMatches.Columns.Add("Мин", 42);
            lvMatches.SelectedIndexChanged += delegate { OnMatchSelected(); };
            split.Panel1.Controls.Add(lvMatches);

            Panel pRight = new Panel();
            pRight.Dock = DockStyle.Fill;
            pRight.Padding = new Padding(8, 6, 2, 8);
            pRight.BackColor = Color.FromArgb(245, 246, 250);

            Panel pInner = new Panel();
            pInner.Dock = DockStyle.Fill;
            pInner.BackColor = Color.White;
            pInner.Padding = new Padding(10, 8, 8, 6);
            pInner.BorderStyle = BorderStyle.FixedSingle;

            TableLayoutPanel tr = new TableLayoutPanel();
            tr.Dock = DockStyle.Fill;
            tr.ColumnCount = 1;
            tr.RowCount = 3;
            tr.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            tr.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            tr.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            tr.BackColor = Color.White;

            lblMatchTitle = new Label();
            lblMatchTitle.Dock = DockStyle.Fill;
            lblMatchTitle.AutoSize = false;
            lblMatchTitle.AutoEllipsis = true;
            lblMatchTitle.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
            lblMatchTitle.ForeColor = Color.FromArgb(25, 32, 50);
            lblMatchTitle.Text = "Матч не выбран";

            txtMatchAnalysis = new TextBox();
            txtMatchAnalysis.Multiline = true;
            txtMatchAnalysis.ReadOnly = true;
            txtMatchAnalysis.ScrollBars = ScrollBars.Vertical;
            txtMatchAnalysis.Dock = DockStyle.Fill;
            txtMatchAnalysis.BorderStyle = BorderStyle.None;
            txtMatchAnalysis.BackColor = Color.White;
            txtMatchAnalysis.Font = new Font("Segoe UI", 9.5f);

            FlowLayoutPanel flpB = new FlowLayoutPanel();
            flpB.Dock = DockStyle.Fill;
            flpB.AutoScroll = true;
            flpB.WrapContents = false;
            flpB.BackColor = Color.White;
            flpB.Padding = new Padding(0, 4, 0, 0);
            btnAiMatch = MakeSmallButton("🤖 ИИ: разобрать матч");
            btnAiMatch.Click += delegate { OnAiMatchClick(); };
            btnCopyMatch = MakeSmallButton("📋 Копировать разбор");
            btnCopyMatch.Click += delegate { CopyToClipboard(txtMatchAnalysis.Text); SetFoot("Разбор матча скопирован"); };
            flpB.Controls.Add(btnAiMatch);
            flpB.Controls.Add(btnCopyMatch);

            tr.Controls.Add(lblMatchTitle, 0, 0);
            tr.Controls.Add(txtMatchAnalysis, 0, 1);
            tr.Controls.Add(flpB, 0, 2);
            pInner.Controls.Add(tr);
            pRight.Controls.Add(pInner);
            split.Panel2.Controls.Add(pRight);

            t.Controls.Add(flp, 0, 0);
            t.Controls.Add(lblMatchesSummary, 0, 1);
            t.Controls.Add(split, 0, 2);
            tab.Controls.Add(t);
            return tab;
        }

        private void ConfigureSplits()
        {
            try
            {
                if (_split1 != null)
                {
                    _split1.Panel1MinSize = 480;
                    _split1.Panel2MinSize = 320;
                    int w = _split1.Width - _split1.SplitterWidth;
                    int target = (int)(w * 0.60);
                    if (target < 480) target = 480;
                    if (target > w - 320) target = w - 320;
                    if (target >= 480) _split1.SplitterDistance = target;
                }
            }
            catch { }
            try
            {
                if (_splitLive != null)
                {
                    _splitLive.Panel1MinSize = 360;
                    _splitLive.Panel2MinSize = 420;
                    int w = _splitLive.Width - _splitLive.SplitterWidth;
                    int target = (int)(w * 0.40);
                    if (target < 360) target = 360;
                    if (target > w - 420) target = w - 420;
                    if (target >= 360) _splitLive.SplitterDistance = target;
                }
            }
            catch { }
            try
            {
                if (_splitAdvice != null)
                {
                    _splitAdvice.Panel1MinSize = 400;
                    _splitAdvice.Panel2MinSize = 380;
                    int w = _splitAdvice.Width - _splitAdvice.SplitterWidth;
                    int target = (int)(w * 0.43);
                    if (target < 400) target = 400;
                    if (target > w - 380) target = w - 380;
                    if (target >= 400) _splitAdvice.SplitterDistance = target;
                }
            }
            catch { }
            try
            {
                if (_split3 != null)
                {
                    _split3.Panel1MinSize = 420;
                    _split3.Panel2MinSize = 300;
                    int w = _split3.Width - _split3.SplitterWidth;
                    int target = (int)(w * 0.54);
                    if (target < 420) target = 420;
                    if (target > w - 300) target = w - 300;
                    if (target >= 420) _split3.SplitterDistance = target;
                }
            }
            catch { }
        }

        // ============================ ТРЕЙ, ТАЙМЕР, ГОРЯЧАЯ КЛАВИША ============================

        private void InitTray()
        {
            _tray = new NotifyIcon();
            _tray.Icon = _appIcon;
            _tray.Text = "Dota 2 Помощник";
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Открыть", null, delegate { ShowFromTray(); });
            menu.Items.Add("Проверить экран сейчас", null, delegate { ShowFromTray(); RunCheck(true); });
            menu.Items.Add("Голоса: выбрать / скачать", null, delegate { ShowFromTray(); OnVoicesClick(); });
            _trayEnemyCooldownItem = new ToolStripMenuItem("Окно КД врагов: вкл");
            _trayEnemyCooldownItem.Click += delegate { ToggleEnemyCooldownPanel(); };
            menu.Items.Add(_trayEnemyCooldownItem);
            menu.Items.Add("Враги для окна КД: выбрать вручную…", null, delegate { ShowFromTray(); OnPickEnemyHeroes(); });
            _trayInvokerCooldownItem = new ToolStripMenuItem("Панель скиллов Invoker: вкл");
            _trayInvokerCooldownItem.Click += delegate { ToggleInvokerCooldownPanel(); };
            menu.Items.Add(_trayInvokerCooldownItem);
            _trayInvokerSettingsItem = new ToolStripMenuItem("Настройки комбо-панели Invoker…");
            _trayInvokerSettingsItem.Click += delegate { OnInvokerComboSettingsClick(); };
            menu.Items.Add(_trayInvokerSettingsItem);
            _trayLotusItem = new ToolStripMenuItem("Контроллер лотосов: вкл");
            _trayLotusItem.Click += delegate { ToggleLotusController(); };
            menu.Items.Add(_trayLotusItem);
            _trayLotusTurboItem = new ToolStripMenuItem("Лотосы: обычный матч (такт 3:00, Great 30:00, Greater 50:00)");
            _trayLotusTurboItem.Click += delegate { ToggleLotusTurboMode(); };
            menu.Items.Add(_trayLotusTurboItem);
            _trayRunesItem = new ToolStripMenuItem("Трекер рун и Рошана: вкл");
            _trayRunesItem.Click += delegate { ToggleRuneTracker(); };
            menu.Items.Add(_trayRunesItem);
            _trayLastHitItem = new ToolStripMenuItem("Помощник ластхита: вкл");
            _trayLastHitItem.Click += delegate { ToggleLastHitHelper(); };
            menu.Items.Add(_trayLastHitItem);
            menu.Items.Add("Партиклы ластхита: настроить…", null, delegate { ShowFromTray(); OnLastHitParticlesClick(); });
            _trayTrainingItem = new ToolStripMenuItem("Тренировка ластхита: выкл");
            _trayTrainingItem.Click += delegate { ToggleLastHitTraining(); };
            menu.Items.Add(_trayTrainingItem);
            _trayMinimapItem = new ToolStripMenuItem("Метки врагов на мини-карте: вкл");
            _trayMinimapItem.Click += delegate { ToggleMinimapOverlay(); };
            menu.Items.Add(_trayMinimapItem);
            menu.Items.Add("↻ Проверить обновления", null, delegate { ShowFromTray(); OnUpdateClick(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Выход", null, delegate { Close(); });
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += delegate { ShowFromTray(); };
            _tray.Visible = true;
            UpdateEnemyCooldownTrayText();
            UpdateInvokerCooldownTrayText();
            UpdateLotusTrayText();
            UpdateLotusTurboTrayText();
            UpdateRuneTrayText();
            UpdateLastHitTrayText();
            UpdateTrainingTrayText();
            UpdateMinimapTrayText();
        }

        private int EffectiveCheckSeconds()
        {
            int v = _settings != null ? _settings.IntervalSeconds : 8;
            if (v < MinAutoCheckSeconds) v = MinAutoCheckSeconds;
            if (v > 600) v = 600;
            return v;
        }

        private void InitTimer()
        {
            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = EffectiveCheckSeconds() * 1000;
            _timer.Tick += OnTimerTick;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { _hotkeyOk = RegisterHotKey(Handle, HOTKEY_ID, MOD_CONTROL | MOD_SHIFT, (uint)Keys.D); }
            catch { _hotkeyOk = false; }
            try { RegisterHotKey(Handle, HOTKEY_ID_OVERLAY, MOD_CONTROL | MOD_SHIFT, (uint)Keys.O); } catch { }
            try { RegisterHotKey(Handle, HOTKEY_ID_ASK, MOD_CONTROL | MOD_SHIFT, (uint)Keys.A); } catch { }
            try { RegisterHotKey(Handle, HOTKEY_ID_SCREEN, MOD_CONTROL | MOD_SHIFT, (uint)Keys.Q); } catch { }
            try { RegisterHotKey(Handle, HOTKEY_ID_EDIT, MOD_CONTROL | MOD_SHIFT, (uint)Keys.E); } catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HOTKEY_ID)
                {
                    if (!_busy) RunCheck(true);
                    return;
                }
                if (id == HOTKEY_ID_OVERLAY)
                {
                    ToggleOverlay();
                    return;
                }
                if (id == HOTKEY_ID_ASK)
                {
                    OnOverlayAskHotkey();
                    return;
                }
                if (id == HOTKEY_ID_SCREEN)
                {
                    OnScreenAiHotkey();
                    return;
                }
                if (id == HOTKEY_ID_EDIT)
                {
                    ToggleOverlayInteractive();
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { _timer.Stop(); _timer.Dispose(); } catch { }
            try { if (_liveTimer != null) { _liveTimer.Stop(); _liveTimer.Dispose(); } } catch { }
            try { if (_minimapTimer != null) { _minimapTimer.Stop(); _minimapTimer.Dispose(); } } catch { }
            try { if (_gsi != null) _gsi.Stop(); } catch { }
            try { if (_minimapOverlay != null) { _minimapOverlay.Close(); _minimapOverlay.Dispose(); _minimapOverlay = null; } } catch { }
            try { if (_cooldownForm != null) { _cooldownForm.Close(); _cooldownForm.Dispose(); _cooldownForm = null; } } catch { }
            try { if (_invokerForm != null) { _invokerForm.Close(); _invokerForm.Dispose(); _invokerForm = null; } } catch { }
            try { if (_lotusForm != null) { _lotusForm.Close(); _lotusForm.Dispose(); _lotusForm = null; } } catch { }
            try { if (_runesForm != null) { _runesForm.Close(); _runesForm.Dispose(); _runesForm = null; } } catch { }
            try { if (_trainingForm != null) { _trainingForm.Close(); _trainingForm.Dispose(); _trainingForm = null; } } catch { }
            try { DisposeLotusShrineTracker(); } catch { }
            try { DisposeLastHitHelper(); } catch { }
            try { if (_overlayBar != null) { _overlayBar.Close(); _overlayBar.Dispose(); _overlayBar = null; } } catch { }
            try { if (_overlay != null) { _overlay.Close(); _overlay.Dispose(); _overlay = null; } } catch { }
            try { if (_hotkeyOk) UnregisterHotKey(Handle, HOTKEY_ID); } catch { }
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
            base.OnFormClosed(e);
        }

        private void ShowFromTray()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Show();
            Activate();
        }

        private void ToggleMonitoring()
        {
            _monitoring = !_monitoring;
            if (_monitoring)
            {
                int sec = EffectiveCheckSeconds();
                _timer.Interval = sec * 1000;
                _timer.Start();
                btnToggle.Text = "■ Остановить мониторинг";
                btnToggle.BackColor = Color.FromArgb(205, 72, 84);
                SetStatus("● Мониторинг включён", string.Format("Проверка каждые {0} с · Ctrl+Shift+D — проверить сразу", sec));
                OnTimerTick(null, EventArgs.Empty);
            }
            else
            {
                _timer.Stop();
                btnToggle.Text = "▶ Включить мониторинг";
                btnToggle.BackColor = UiTheme.Success;
                SetStatus("○ Мониторинг выключен", "Нажмите «Включить мониторинг» или Ctrl+Shift+D для разовой проверки");
            }
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            bool running = SteamLocator.IsDotaRunning();
            lblDotaState.Text = running ? "Dota 2: запущена" : "Dota 2: не запущена";
            if (!_monitoring || _busy) return;
            if (_settings.OnlyWhenDota && !running)
            {
                SetStatus("○ Жду запуск Dota 2", "Dota 2 не запущена — проверки возобновятся автоматически");
                return;
            }
            RunCheck(false);
        }

        // ============================ ПРОВЕРКА ЭКРАНА ============================

        private void RunCheck(bool manual)
        {
            if (_busy)
            {
                if (manual) SetStatus("⏳ Подождите", "Предыдущая операция ещё выполняется");
                return;
            }
            string ocrErr;
            if (!OcrService.IsAvailable(out ocrErr))
            {
                SetStatus("⚠ OCR недоступен", ocrErr);
                if (manual) MessageBox.Show(this, ocrErr, "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!manual && _settings.OnlyWhenDota && !SteamLocator.IsDotaRunning())
            {
                SetStatus("○ Жду запуск Dota 2", "Dota 2 не запущена — проверки возобновятся автоматически");
                return;
            }
            if (!manual)
            {
                string cooling;
                if (OcrService.IsCoolingDown(out cooling)) return;
                if (AiClient.IsBusy || _screenAiBusy || _overlayAiBusy || _enemyScanBusy) return;
                DateTime now = DateTime.Now;
                int minSec = EffectiveCheckSeconds();
                if (_lastAutoCheckStartedAt != DateTime.MinValue && (now - _lastAutoCheckStartedAt).TotalSeconds < minSec - 0.2) return;
                // Даём ПК передышку после каждого автоматического OCR (не запускаем проверки впритык).
                if (_lastAutoCheckDoneAt != DateTime.MinValue && (now - _lastAutoCheckDoneAt).TotalSeconds < 3.0) return;
                if (SystemGuard.AutoPaused("OCR")) return;
            }
            _busy = true;
            if (!manual) _lastAutoCheckStartedAt = DateTime.Now;
            btnCheck.Enabled = false;
            SetStatus("⏳ Проверяю экран...", manual ? "Делаю скриншот и распознаю текст" : "Идёт плановая проверка экрана");
            ThreadPool.QueueUserWorkItem(delegate { CheckWorker(manual); });
        }

        private void CheckWorker(bool manual)
        {
            Bitmap bmp = null;
            byte[] jpeg = null;
            OcrResult ocr = null;
            string error = null;
            double capSec = 0;
            List<RuleMatch> matches = null;
            ulong fingerprint = 0;
            bool unchanged = false;
            try
            {
                try
                {
                    Stopwatch sw = Stopwatch.StartNew();
                    bmp = ScreenCapture.CaptureAll();
                    if (!manual)
                    {
                        fingerprint = ScreenCapture.Fingerprint(bmp);
                        long last = Interlocked.Read(ref _lastAutoFp);
                        if (Thread.VolatileRead(ref _lastAutoFpValid) != 0 && unchecked((long)fingerprint) == last)
                            unchanged = true;
                    }
                    sw.Stop();
                    capSec = sw.Elapsed.TotalSeconds;
                }
                catch (Exception ex)
                {
                    error = "Не удалось сделать скриншот: " + ex.Message;
                }

                if (error == null && !unchanged)
                {
                    try
                    {
                        // BMP-файл напрямую из Bitmap: без дорогого PNG-сжатия полного экрана на каждой проверке.
                        ocr = OcrService.Recognize(bmp, "rus+eng", !manual);
                        if (ocr.Error.Length > 0) error = "Ошибка OCR: " + ocr.Error;
                        else matches = _rules.Match(ocr.Text);
                    }
                    catch (Exception ex)
                    {
                        error = "Ошибка распознавания: " + ex.Message;
                    }
                }

                // JPEG для сохранения найденной ошибки делаем только когда проблема реально найдена,
                // а не на каждой плановой проверке (экономит заметную часть CPU).
                if (error == null && !unchanged && matches != null && matches.Count > 0 && bmp != null)
                {
                    try { jpeg = ScreenCapture.ToJpeg(bmp, 1600, 80); } catch { }
                }
            }
            finally
            {
                if (bmp != null) bmp.Dispose();
            }

            try
            {
                if (unchanged)
                    BeginInvoke((MethodInvoker)delegate { HandleUnchangedCheck(); });
                else
                    BeginInvoke((MethodInvoker)delegate { HandleCheckResult(manual, jpeg, ocr, matches, error, capSec, fingerprint); });
            }
            catch
            {
                _busy = false;
            }
        }

        /// <summary>Автопроверка пропустила OCR: экран пиксельно совпал с прошлым успешным распознаванием.</summary>
        private void HandleUnchangedCheck()
        {
            _busy = false;
            _lastAutoCheckDoneAt = DateTime.Now;
            btnCheck.Enabled = true;
            SetStatus("✅ Экран без изменений", "OCR пропущен: изображение совпадает с прошлой проверкой");
        }

        private void HandleCheckResult(bool manual, byte[] jpeg, OcrResult ocr, List<RuleMatch> matches, string error, double capSec, ulong fingerprint)
        {
            _busy = false;
            if (!manual)
            {
                _lastAutoCheckDoneAt = DateTime.Now;
                if (error == null)
                {
                    Interlocked.Exchange(ref _lastAutoFp, unchecked((long)fingerprint));
                    Thread.VolatileWrite(ref _lastAutoFpValid, 1);
                }
                else
                {
                    Thread.VolatileWrite(ref _lastAutoFpValid, 0);
                }
            }
            btnCheck.Enabled = true;
            string timeStr = DateTime.Now.ToString("HH:mm:ss");
            if (error != null && error.Length > 0)
            {
                SetStatus("⚠ Ошибка проверки", error);
                if (manual) MessageBox.Show(this, "Ошибка проверки экрана:\n" + error, "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _lastJpeg = jpeg;
            _lastShotTime = DateTime.Now;
            _lastOcrText = ocr != null ? ocr.Text : "";
            txtOcr.Text = ToCrlf(AiClient.Truncate(_lastOcrText, 30000));

            int matchCount = matches != null ? matches.Count : 0;
            if (matchCount == 0)
            {
                SetStatus("✅ Ошибок не найдено", string.Format("Проверено в {0} · OCR {1:0.0} с · символов: {2}",
                    timeStr, ocr != null ? ocr.Seconds : 0, _lastOcrText.Length));
                if (manual) ShowNoMatchDetails();
                return;
            }

            DateTime now = DateTime.Now;
            List<RuleMatch> fresh = new List<RuleMatch>();
            Finding lastAdded = null;
            foreach (RuleMatch rm in matches)
            {
                DateTime last;
                bool onCooldown = _lastNotified.TryGetValue(rm.Rule.Id, out last) && (now - last).TotalSeconds < _settings.CooldownSeconds;
                if (onCooldown)
                {
                    if (manual)
                    {
                        Finding existing = FindLatestFinding(rm.Rule.Id);
                        if (existing != null) { lastAdded = existing; }
                        else { lastAdded = AddFinding(rm, jpeg, now); }
                    }
                    continue;
                }
                Finding nf = AddFinding(rm, jpeg, now);
                _lastNotified[rm.Rule.Id] = now;
                fresh.Add(rm);
                lastAdded = nf;
            }

            if (lastAdded != null) SelectFinding(lastAdded);
            SetStatus(string.Format("⚠ Найдено проблем: {0}", fresh.Count > 0 ? fresh.Count : matchCount),
                string.Format("Проверено в {0} · OCR {1:0.0} с · новых: {2}", timeStr, ocr != null ? ocr.Seconds : 0, fresh.Count));

            if (fresh.Count > 0)
            {
                if (_settings.SoundEnabled)
                {
                    try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
                }
                if (_settings.TrayNotifications && _tray != null)
                {
                    string t = fresh[0].Rule.Title;
                    if (fresh.Count > 1) t += " (+ ещё " + (fresh.Count - 1) + ")";
                    try { _tray.ShowBalloonTip(6000, "Dota 2 Помощник: найдена проблема", t + "\nОткройте окно программы, чтобы увидеть инструкцию.", ToolTipIcon.Warning); } catch { }
                }
            }
        }

        private Finding FindLatestFinding(string ruleId)
        {
            foreach (ListViewItem it in lvFindings.Items)
            {
                Finding f = it.Tag as Finding;
                if (f != null && f.Match.Rule.Id == ruleId) return f;
            }
            return null;
        }

        private Finding AddFinding(RuleMatch rm, byte[] jpeg, DateTime now)
        {
            Finding f = new Finding();
            f.Time = now;
            f.Match = rm;
            try
            {
                string file = Path.Combine(AppPaths.ScreensDir, now.ToString("yyyyMMdd_HHmmss") + "_" + rm.Rule.Id + ".jpg");
                if (jpeg != null) File.WriteAllBytes(file, jpeg);
                f.ScreenshotFile = file;
            }
            catch { }
            _findings.Add(f);
            try
            {
                string log = Path.Combine(AppPaths.HistoryDir, "history.log");
                string line = string.Format("{0:yyyy-MM-dd HH:mm:ss} | {1} | {2} | {3} | {4}",
                    now, rm.Rule.SeverityRu, rm.Rule.Id, rm.Rule.Title, (rm.Evidence ?? "").Replace("\r", " ").Replace("\n", " "));
                File.AppendAllText(log, line + Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }

            ListViewItem item = new ListViewItem(now.ToString("HH:mm:ss"));
            item.SubItems.Add(rm.Rule.SeverityRu);
            item.SubItems.Add(rm.Rule.Title);
            item.Tag = f;
            if (rm.Rule.SeverityRank == 3) item.ForeColor = UiTheme.AdaptTextColor(Color.FromArgb(170, 30, 30));
            else if (rm.Rule.SeverityRank == 2) item.ForeColor = UiTheme.AdaptTextColor(Color.FromArgb(165, 95, 0));
            lvFindings.Items.Insert(0, item);
            while (lvFindings.Items.Count > 500) lvFindings.Items.RemoveAt(lvFindings.Items.Count - 1);
            return f;
        }

        private void SelectFinding(Finding f)
        {
            foreach (ListViewItem it in lvFindings.Items)
            {
                if (object.ReferenceEquals(it.Tag, f))
                {
                    it.Selected = true;
                    it.EnsureVisible();
                    ShowFinding(f);
                    return;
                }
            }
            ShowFinding(f);
        }

        private void OnFindingSelected()
        {
            if (lvFindings.SelectedItems.Count == 0) return;
            Finding f = lvFindings.SelectedItems[0].Tag as Finding;
            if (f != null) ShowFinding(f);
        }

        // ============================ ОТОБРАЖЕНИЕ ДЕТАЛЕЙ ============================

        private void SetDetails(string text)
        {
            rtbDetails.Clear();
            rtbDetails.SelectionFont = new Font("Segoe UI", 10f);
            rtbDetails.SelectionColor = UiTheme.TextCol;
            rtbDetails.Text = ToCrlf(text);
        }

        private void AppendDetails(string text, bool bold, float size, Color color)
        {
            rtbDetails.SelectionStart = rtbDetails.TextLength;
            rtbDetails.SelectionLength = 0;
            rtbDetails.SelectionFont = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
            rtbDetails.SelectionColor = UiTheme.AdaptTextColor(color);
            rtbDetails.AppendText(text);
        }

        private void ShowDefaultDetails()
        {
            flpActions.Controls.Clear();
            lblTitle.Text = "Ошибок пока не найдено";
            lblMeta.Text = string.Format("Правил в базе: {0} · OCR: {1}", _rules.Rules.Count, File.Exists(AppPaths.TesseractExe) ? "готов" : "не найден");
            SetDetails(
                "Как пользоваться:\n\n" +
                "1. Запустите Dota 2 и нажмите «Включить мониторинг» — программа раз в несколько секунд делает скриншот экрана и ищет на нём сообщения об ошибках Dota 2, Steam и Windows.\n\n" +
                "2. Если ошибка найдена — она появится в списке слева, прозвучит сигнал, а здесь появятся объяснение, шаги исправления и кнопки быстрых действий.\n\n" +
                "3. «Проверить сейчас» или Ctrl+Shift+D — разовая проверка экрана в любой момент (работает и во время игры в оконном/безрамочном режиме).\n\n" +
                "4. Справа — распознанный текст и кнопка «ИИ-анализ скриншота»: ИИ разберёт ошибку или подскажет игровые ошибки по кадру (нужен API-ключ в «Настройках»).\n\n" +
                "5. Вкладка «Диагностика» собирает отчёт о ПК, Steam и Dota 2, вкладка «Разбор матчей» анализирует последние матчи с OpenDota.");
        }

        private void ShowErrorDetails(string title, string text)
        {
            flpActions.Controls.Clear();
            lblTitle.Text = title;
            lblMeta.Text = "";
            SetDetails(text);
        }

        private void ShowNoMatchDetails()
        {
            if (lvFindings.SelectedItems.Count > 0) lvFindings.SelectedItems.Clear();
            flpActions.Controls.Clear();
            lblTitle.Text = "Совпадений с базой ошибок нет";
            lblMeta.Text = "Проверено в " + DateTime.Now.ToString("HH:mm:ss");
            SetDetails(
                "Текст с экрана распознан, но известных ошибок Dota 2, Steam или Windows в нём не найдено.\n\n" +
                "• Посмотрите распознанный текст справа: если там есть сообщение об ошибке, которой нет в базе — нажмите «ИИ-анализ скриншота» (нужен API-ключ в настройках) или добавьте своё правило в rules.json.\n\n" +
                "• Если на скриншоте игровой момент — ИИ также разберёт ошибки по кадру.\n\n" +
                "• Для технической проверки ПК откройте вкладку «Диагностика».");
        }

        private void ShowFinding(Finding f)
        {
            Rule r = f.Match.Rule;
            lblTitle.Text = r.Title;
            lblMeta.Text = string.Format("Важность: {0} · Категория: {1} · Найдено: {2}",
                r.SeverityRu, r.Category ?? "—", f.Time.ToString("HH:mm:ss"));

            Color head = Color.FromArgb(40, 50, 75);
            Color sev = r.SeverityRank == 3 ? Color.FromArgb(180, 35, 35) : (r.SeverityRank == 2 ? Color.FromArgb(180, 100, 0) : Color.FromArgb(50, 100, 160));

            rtbDetails.Clear();
            AppendDetails("Что случилось\n", true, 10.5f, head);
            AppendDetails((r.Explanation ?? "") + "\n\n", false, 10f, Color.Black);
            AppendDetails("Как исправить\n", true, 10.5f, head);
            if (r.Fixes != null)
            {
                for (int i = 0; i < r.Fixes.Length; i++)
                    AppendDetails((i + 1) + ". " + r.Fixes[i] + "\n", false, 10f, Color.Black);
            }
            if (!string.IsNullOrEmpty(f.Match.Evidence))
            {
                AppendDetails("\nФрагмент с экрана: «" + f.Match.Evidence + "»", false, 9f, Color.Gray);
            }

            flpActions.Controls.Clear();
            if (r.Actions != null)
            {
                foreach (RuleAction a in r.Actions)
                {
                    RuleAction act = a;
                    Button b = MakeSmallButton(a.Label);
                    b.Click += delegate { OnActionClick(act); };
                    flpActions.Controls.Add(b);
                }
            }
            Button copy = MakeSmallButton("📋 Скопировать инструкцию");
            copy.Click += delegate { CopyToClipboard(RuleToText(r)); SetFoot("Инструкция скопирована в буфер обмена"); };
            flpActions.Controls.Add(copy);
        }

        private static string RuleToText(Rule r)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(r.Title + (string.IsNullOrEmpty(r.Category) ? "" : " (" + r.Category + ")"));
            sb.AppendLine(r.SeverityRu + " важность");
            sb.AppendLine();
            sb.AppendLine(r.Explanation ?? "");
            sb.AppendLine();
            sb.AppendLine("Как исправить:");
            if (r.Fixes != null)
                for (int i = 0; i < r.Fixes.Length; i++) sb.AppendLine((i + 1) + ". " + r.Fixes[i]);
            return sb.ToString();
        }

        private void OnActionClick(RuleAction a)
        {
            string val = AppPaths.ExpandTokens(a.Value ?? "");
            string type = (a.Type ?? "").ToLowerInvariant();
            try
            {
                if (type == "url")
                {
                    if (val.Length == 0) { SetFoot("Ссылка не задана"); return; }
                    Process.Start(val);
                }
                else if (type == "tab")
                {
                    if (val == "diag") tabs.SelectedTab = _tabDiag;
                    else if (val == "match") tabs.SelectedTab = _tabMatch;
                    else if (val == "build") tabs.SelectedTab = _tabBuild;
                    else if (val == "advice") tabs.SelectedTab = _tabAdvice;
                    else tabs.SelectedTab = _tabScreen;
                }
                else if (type == "folder")
                {
                    if (val.Length == 0)
                    {
                        MessageBox.Show(this, "Папка не найдена (возможно, Steam или Dota 2 установлены в нестандартное место).", "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    if (!Directory.Exists(val))
                    {
                        try { Directory.CreateDirectory(val); }
                        catch
                        {
                            MessageBox.Show(this, "Папка не найдена:\n" + val, "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            return;
                        }
                    }
                    Process.Start("explorer.exe", "\"" + val + "\"");
                }
                else if (type == "copy")
                {
                    CopyToClipboard(val);
                    SetFoot("Скопировано в буфер обмена");
                }
                else if (type == "run")
                {
                    if (val.Length == 0) return;
                    if (MessageBox.Show(this, "Выполнить команду?\n\n" + val, "Подтверждение действия", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c " + val);
                        psi.UseShellExecute = true;
                        psi.WindowStyle = ProcessWindowStyle.Normal;
                        Process.Start(psi);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось выполнить действие: " + ex.Message, "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ============================ ИИ ============================

        private void ShowAiNotConfigured()
        {
            MessageBox.Show(this,
                "ИИ сейчас недоступен — но это необязательная функция: вся остальная программа (база ошибок, OCR, диагностика, герой/билд/тайминги, советы без ИИ, разбор матчей) бесплатна и работает без него.\n\n" +
                "Бесплатный локальный ИИ (без ключа и оплаты):\n" +
                "1) Установи Ollama с ollama.com (если ещё не установлен).\n" +
                "2) Выполни в терминале: ollama pull " + _settings.AiModel + "\n" +
                "3) В «Настройках → ИИ-анализ» уже указано: Base URL http://127.0.0.1:11434/v1, модель " + _settings.AiModel + ", API-ключ пустой.\n\n" +
                "Также можно использовать любой бесплатный тариф облачного OpenAI-совместимого API (например, OpenRouter с моделями :free) — впиши его Base URL, модель и ключ в настройках.",
                "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private static string BuildAiShotPrompt(string ocrText)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Проанализируй скриншот моего экрана (сделан только что).");
            if (!string.IsNullOrEmpty(ocrText) && ocrText.Trim().Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Текст, распознанный с экрана (OCR, может содержать ошибки распознавания):");
                sb.AppendLine(AiClient.Truncate(ocrText, 3500));
            }
            sb.AppendLine();
            sb.AppendLine("Если на скриншоте ошибка, диалог, консоль или сообщение Steam / Windows / Dota 2 — объясни простыми словами, в чём причина, и дай пошаговый план исправления (с конкретными командами, путями и настройками).");
            sb.AppendLine("Если на скриншоте игровой процесс Dota 2 — разбери мои ошибки по этому кадру: позиционирование, работа с картой и вардами, фарм (LH/DN, GPM/XPM), участие в драках, закуп и тайминги; дай 3–7 конкретных советов, что исправить в следующей игре. Если на кадре мало данных для выводов — скажи об этом честно.");
            sb.AppendLine("Пиши по-русски, структурированно и без воды.");
            return sb.ToString();
        }

        private void OnAiScreenshotClick()
        {
            if (!AiClient.IsConfigured(_settings)) { ShowAiNotConfigured(); return; }
            if (_busy)
            {
                SetStatus("⏳ Подождите", "Предыдущая операция ещё выполняется");
                return;
            }
            _busy = true;
            btnAiShot.Enabled = false;
            txtAi.Text = "Делаю скриншот и отправляю в ИИ, подождите...";
            SetStatus("🤖 ИИ анализирует скриншот...", "Обычно это занимает 5–30 секунд");
            string ocrForPrompt = (DateTime.Now - _lastShotTime).TotalSeconds < 90 ? _lastOcrText : "";
            AppSettings snapshot = _settings;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string result = null;
                string error = null;
                try
                {
                    Bitmap bmp = ScreenCapture.CaptureAll();
                    byte[] jpeg;
                    try { jpeg = ScreenCapture.ToJpeg(bmp, 1600, 80); }
                    finally { bmp.Dispose(); }
                    result = AiClient.Chat(snapshot, BuildAiShotPrompt(ocrForPrompt), jpeg);
                    try { File.WriteAllBytes(Path.Combine(AppPaths.ReportsDir, "ai_shot_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".jpg"), jpeg); } catch { }
                }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _busy = false;
                        btnAiShot.Enabled = true;
                        if (error != null)
                        {
                            txtAi.Text = "Ошибка ИИ: " + error;
                            SetStatus("⚠ Ошибка ИИ", AiClient.Truncate(error, 150));
                        }
                        else
                        {
                            txtAi.Text = ToCrlf(CleanAiText(result));
                            SetStatus("✅ Ответ ИИ получен", "Текст ответа — в поле «Ответ ИИ» справа");
                        }
                    });
                }
                catch { _busy = false; }
            });
        }

        private void AskAiText(Button btn, string busyText, string prompt, Action<string, string> callback)
        {
            if (!AiClient.IsConfigured(_settings)) { ShowAiNotConfigured(); return; }
            btn.Enabled = false;
            SetStatus("🤖 ИИ думает...", busyText);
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
                        btn.Enabled = true;
                        callback(error == null ? CleanAiText(result) : result, error);
                        if (error != null) SetStatus("⚠ Ошибка ИИ", AiClient.Truncate(error, 160));
                        else SetStatus("✅ Ответ ИИ получен", "Готово");
                    });
                }
                catch { try { btn.Enabled = true; } catch { } }
            });
        }

        // ============================ ДИАГНОСТИКА ============================

        private void CollectDiagnostics()
        {
            if (_busy) { SetStatus("⏳ Подождите", "Предыдущая операция ещё выполняется"); return; }
            btnDiagCollect.Enabled = false;
            txtDiag.Text = "Собираю диагностику, подождите (обычно 5–10 секунд)...";
            SetStatus("🩺 Собираю диагностику...", "Опрос системы, Steam, Dota 2 и сети");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string text = "";
                string error = null;
                try { text = Diagnostics.Collect(); }
                catch (Exception ex) { error = ex.Message; }
                string saved = "";
                try
                {
                    saved = Path.Combine(AppPaths.ReportsDir, "diagnostic_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
                    File.WriteAllText(saved, text, new UTF8Encoding(false));
                }
                catch { }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        btnDiagCollect.Enabled = true;
                        _lastDiag = text;
                        txtDiag.Text = ToCrlf(text);
                        if (error != null) SetStatus("⚠ Ошибка диагностики", error);
                        else SetStatus("✅ Диагностика собрана", "Сохранено: " + saved);
                    });
                }
                catch { }
            });
        }

        private void OnDiagAiClick()
        {
            string diag = _lastDiag.Length > 0 ? _lastDiag : txtDiag.Text;
            if (diag.Trim().Length == 0 || diag.StartsWith("Нажмите «Собрать"))
            {
                MessageBox.Show(this, "Сначала нажмите «Собрать диагностику».", "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string prompt = "Вот диагностика моего компьютера, Steam и Dota 2:\n\n" + AiClient.Truncate(diag, 9000) +
                "\n\nНайди вероятные причины проблем с Dota 2 / Steam на этом ПК, оцени рискованные места (драйверы, диск, сеть, параметры запуска) и дай конкретный пошаговый план исправления. Если всё выглядит нормально — так и скажи. Пиши по-русски, структурированно и без воды.";
            AskAiText(btnDiagAi, "ИИ разбирает отчёт диагностики", prompt, delegate(string result, string error)
            {
                if (error != null)
                    txtDiag.AppendText("\r\n\r\n================ ОШИБКА ИИ ================\r\n" + ToCrlf(error) + "\r\n");
                else
                    txtDiag.AppendText("\r\n\r\n================ ОТВЕТ ИИ ================\r\n" + ToCrlf(result) + "\r\n");
            });
        }

        private void SaveDiagToFile()
        {
            string text = txtDiag.Text;
            if (text.Trim().Length == 0 || text.StartsWith("Нажмите «Собрать"))
            {
                MessageBox.Show(this, "Сначала соберите диагностику.", "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                string saved = Path.Combine(AppPaths.ReportsDir, "diagnostic_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
                File.WriteAllText(saved, text, new UTF8Encoding(false));
                SetFoot("Отчёт сохранён: " + saved);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось сохранить отчёт: " + ex.Message, "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ============================ РАЗБОР МАТЧЕЙ ============================

        private void OnLoadMatchesClick()
        {
            string input = txtAccount.Text.Trim();
            long acc;
            string err;
            if (input.Length == 0)
            {
                acc = OpenDota.DetectAccountId();
                if (acc <= 0)
                {
                    MessageBox.Show(this, "Не удалось автоматически определить Steam-аккаунт.\nВведите SteamID64 (17 цифр, начинается с 7656119…) или Account ID (до 10 цифр).", "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                txtAccount.Text = acc.ToString();
            }
            else
            {
                if (!OpenDota.TryParseAccountId(input, out acc, out err))
                {
                    MessageBox.Show(this, err, "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            btnLoadMatches.Enabled = false;
            lblMatchesSummary.Text = "Загружаю последние матчи с OpenDota...";
            SetStatus("⏳ Загружаю матчи...", "Запрос к api.opendota.com");
            long accountId = acc;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string error;
                List<MatchInfo> list = OpenDota.GetRecentMatches(accountId, out error);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        btnLoadMatches.Enabled = true;
                        if (error.Length > 0)
                        {
                            lblMatchesSummary.Text = "Не удалось загрузить матчи: " + error;
                            SetStatus("⚠ OpenDota", error);
                            return;
                        }
                        ApplyMatchesToUi(list, accountId, 0);
                        if (list.Count > 0) SetStatus("✅ Матчи загружены", "Найдено матчей: " + list.Count + " · аккаунт " + accountId);
                        else SetStatus("Матчи не найдены", "OpenDota не вернул матчей для аккаунта " + accountId);
                    });
                }
                catch { }
            });
        }

        /// <summary>Заполняет вкладку «Разбор матчей» (вызывать из UI-потока).</summary>
        private void ApplyMatchesToUi(List<MatchInfo> list, long accountId, long selectMatchId)
        {
            _matches = list;
            lvMatches.BeginUpdate();
            lvMatches.Items.Clear();
            foreach (MatchInfo m in list)
            {
                ListViewItem it = new ListViewItem(m.StartLocal.ToString("dd.MM HH:mm"));
                it.SubItems.Add(m.HeroName);
                it.SubItems.Add(m.Win ? "Победа" : "Поражение");
                it.SubItems.Add(m.Kills + "/" + m.Deaths + "/" + m.Assists);
                it.SubItems.Add(m.Gpm.ToString());
                it.SubItems.Add(m.Xpm.ToString());
                it.SubItems.Add(m.LastHits + "/" + m.Denies);
                it.SubItems.Add(Math.Round(m.Minutes).ToString());
                if (!m.Win) it.ForeColor = UiTheme.AdaptTextColor(Color.FromArgb(165, 35, 35));
                it.Tag = m;
                lvMatches.Items.Add(it);
            }
            lvMatches.EndUpdate();
            if (list.Count == 0)
            {
                lblMatchesSummary.Text = "Матчей не найдено (аккаунт скрыт или не играл в Dota 2).";
                lblMatchTitle.Text = "Нет данных";
                txtMatchAnalysis.Text = "";
                return;
            }
            lblMatchesSummary.Text = ToCrlf(OpenDota.AnalyzeSummary(list));
            int selectIndex = 0;
            if (selectMatchId > 0)
            {
                for (int i = 0; i < lvMatches.Items.Count; i++)
                {
                    MatchInfo m = lvMatches.Items[i].Tag as MatchInfo;
                    if (m != null && m.MatchId == selectMatchId) { selectIndex = i; break; }
                }
            }
            lvMatches.Items[selectIndex].Selected = true;
            lvMatches.Select();
            MatchInfo sel = lvMatches.Items[selectIndex].Tag as MatchInfo;
            if (sel != null)
            {
                lblMatchTitle.Text = sel.HeroName + " · " + sel.StartLocal.ToString("dd.MM.yyyy HH:mm");
                txtMatchAnalysis.Text = ToCrlf(OpenDota.AnalyzeMatch(sel));
            }
        }

        private MatchInfo SelectedMatch()
        {
            if (lvMatches.SelectedItems.Count == 0) return null;
            return lvMatches.SelectedItems[0].Tag as MatchInfo;
        }

        private void OnMatchSelected()
        {
            MatchInfo m = SelectedMatch();
            if (m == null) return;
            lblMatchTitle.Text = m.HeroName + " · " + m.StartLocal.ToString("dd.MM.yyyy HH:mm");
            txtMatchAnalysis.Text = ToCrlf(OpenDota.AnalyzeMatch(m));
        }

        private void OnAiMatchClick()
        {
            MatchInfo m = SelectedMatch();
            if (m == null)
            {
                MessageBox.Show(this, "Сначала загрузите матчи и выберите матч в списке.", "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            List<MatchInfo> one = new List<MatchInfo>();
            one.Add(m);
            string prompt = OpenDota.BuildMatchesPrompt(one, 1) + "\n\nЛокальный разбор статистики этого матча:\n" + OpenDota.AnalyzeMatch(m);
            AskAiText(btnAiMatch, "ИИ разбирает матч", prompt, delegate(string result, string error)
            {
                if (error != null) txtMatchAnalysis.AppendText("\r\n\r\n================ ОШИБКА ИИ ================\r\n" + ToCrlf(error) + "\r\n");
                else txtMatchAnalysis.AppendText("\r\n\r\n================ ОТВЕТ ИИ ================\r\n" + ToCrlf(result) + "\r\n");
            });
        }

        private void OnAiMatchesClick()
        {
            if (_matches == null || _matches.Count == 0)
            {
                MessageBox.Show(this, "Сначала загрузите матчи кнопкой «Загрузить матчи».", "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            List<MatchInfo> list = _matches;
            string prompt = OpenDota.BuildMatchesPrompt(list, Math.Min(10, list.Count));
            if (txtMatchAnalysis.Text.Trim().Length == 0) lblMatchTitle.Text = "Разбор последних матчей";
            AskAiText(btnAiMatches, "ИИ разбирает последние матчи", prompt, delegate(string result, string error)
            {
                if (error != null) txtMatchAnalysis.AppendText("\r\n\r\n================ ОШИБКА ИИ ================\r\n" + ToCrlf(error) + "\r\n");
                else txtMatchAnalysis.AppendText("\r\n\r\n================ ОТВЕТ ИИ (последние матчи) ================\r\n" + ToCrlf(result) + "\r\n");
            });
        }

        // ============================ ГЕРОЙ, БИЛД И СВЯЗЬ С DOTA 2 (GSI) ============================

        private void StartGsi()
        {
            try
            {
                _gsi = new GsiServer(GsiServer.DefaultPort);
                _gsi.Start();
                if (_gsi.StartError.Length > 0)
                    lblGsiStatus.Text = "⚠ Не удалось запустить приём данных GSI (порт " + GsiServer.DefaultPort + "): " + _gsi.StartError;
            }
            catch (Exception ex)
            {
                lblGsiStatus.Text = "⚠ Ошибка запуска GSI: " + ex.Message;
            }
            _liveTimer = new System.Windows.Forms.Timer();
            _liveTimer.Interval = 1000;
            _liveTimer.Tick += OnLiveTick;
            _liveTimer.Start();
            // Метки врагов на мини-карте: отдельный быстрый таймер (300 мс), чтобы ловить кратковременное
            // появление врага на мини-карте и рисовать метку последнего места ~3 секунды после пропажи.
            _minimapTimer = new System.Windows.Forms.Timer();
            _minimapTimer.Interval = 300;
            _minimapTimer.Tick += delegate { try { MinimapTrackTick(LiveState()); } catch { } };
            _minimapTimer.Start();
        }

        private GsiState LiveState()
        {
            if (_gsi != null && _gsi.Current != null) return _gsi.Current;
            return _demoState;
        }

        private void OnLiveTick(object sender, EventArgs e)
        {
            GsiState st = LiveState();
            try { DraftScreenTick(st); } catch { }
            // Мини-карта обновляется своим таймером 300 мс; дублировать её здесь каждый секундный тик не нужно.
            try { UpdateCooldownPanel(st); } catch { }
            try { UpdateInvokerCooldownPanel(st); } catch { }
            try { UpdateLotusControllerPanel(st); } catch { }
            try { UpdateRuneTrackerPanel(st); } catch { }
            try { UpdateLastHitTrainingPanel(st); } catch { }
            try { EnemyScanTick(st); } catch { }
            if (st == null)
            {
                if (_lastGsi != null)
                {
                    _lastGsi = null;
                    ResetLiveLabels();
                }
                if (_overlay != null && _overlay.Visible) TryUpdateOverlay(null);
                return;
            }
            // отслеживание «в матче / матч закончился» для авторазбора после игры
            bool inMatch = st.IsPlaying && st.ClockTime >= 0 && st.HeroId > 0 && !st.IsMenuState;
            if (inMatch)
            {
                _wasInMatch = true;
                if (!string.IsNullOrEmpty(st.MatchId) && st.MatchId != "0") _pendingMatchId = st.MatchId;
                if (!string.IsNullOrEmpty(st.AccountId)) _pendingAccountId = st.AccountId;
            }
            else if (_wasInMatch)
            {
                _wasInMatch = false;
                OnMatchEnded(st);
            }

            if (object.ReferenceEquals(st, _lastGsi))
            {
                if (inMatch)
                {
                    try { EvaluateCoachEvents(st); } catch { }
                }
                if (_tabAdvice != null && tabs.SelectedTab == _tabAdvice && !_aiChecking && (DateTime.Now - _aiLastCheck).TotalSeconds > 25)
                    CheckAiAsync(false);
                if (_overlay != null && _overlay.Visible)
                {
                    TryUpdateOverlay(st);
                    OverlayAutoAiTick(st);
                    ScreenAutoAiTick(st);
                }
                CheckPendingPostMatch();
                return;
            }
            _lastGsi = st;
            try { ProcessGsiState(st); }
            catch { }
            if (inMatch)
            {
                try { EvaluateCoachEvents(st); } catch { }
            }
            if (_overlay != null && _overlay.Visible)
            {
                TryUpdateOverlay(st);
                OverlayAutoAiTick(st);
                ScreenAutoAiTick(st);
            }
            CheckPendingPostMatch();
        }

        private void ResetLiveLabels()
        {
            lblLiveHero.Text = "Герой не определён";
            lblLiveMatch.Text = "Запустите матч в Dota 2 с включённой связью GSI — герой определится автоматически.";
            lblLiveStats.Text = "K/D/A: — · LH/DN: — · Золото: — · GPM: — · XPM: —";
            lblLiveTiming.Text = "Время игры: —";
            lvInventory.Items.Clear();
            lblFarmAdvice.Text = "Фарм: статистика появится, когда начнётся матч (нужна связь GSI).";
            lblGsiStatus.Text = "○ Связь с Dota 2: данных пока нет. Нажмите «Подключить Dota 2 (GSI)» и перезапустите игру.";
        }

        private void ProcessGsiState(GsiState st)
        {
            if (st == null) return;
            bool heroChanged = st.HeroId > 0 && st.HeroId != _lastGsiHeroId;
            string sess = (st.MatchId ?? "") + "|" + st.HeroId.ToString();
            bool clockRestart = st.InGame && _lastClockSeen > 120 && st.ClockTime < _lastClockSeen - 120;
            bool newMatch = st.InGame && sess != _sessionKey && !string.IsNullOrEmpty(st.MatchId) && st.MatchId != "0";

            if (heroChanged || newMatch)
            {
                // Новый матч (другой matchid или старый драфт) — забываем старый пик; смена героя в том же матче его сохраняет.
                if (newMatch)
                {
                    bool staleDraft = _savedDraftAtUtc != DateTime.MinValue && (DateTime.UtcNow - _savedDraftAtUtc).TotalSeconds > 180;
                    bool otherMatch = _savedDraftMatchId.Length > 0 && !string.IsNullOrEmpty(st.MatchId) && st.MatchId != "0" && st.MatchId != _savedDraftMatchId;
                    if (staleDraft || otherMatch)
                    {
                        _savedDraftTeam2.Clear();
                        _savedDraftTeam3.Clear();
                        _savedDraftMatchId = "";
                        ResetScreenDraftState();
                    }
                }
                if (st.HeroId > 0) _lastGsiHeroId = st.HeroId;
                _sessionKey = sess;
                ResetItemTracking();
                ResetCoachForNewMatch();
                _overlayAiText = "";
                _overlayAiAskedAt = DateTime.MinValue;
                if (st.HeroId > 0)
                {
                    SelectHeroInCombo(st.HeroId);
                    if (st.HeroId != _buildHeroId || _buildItems.Count == 0) LoadBuild(st.HeroId, false);
                }
            }
            else if (st.InGame && (clockRestart || _sessionKey.Length == 0))
            {
                if (clockRestart)
                {
                    _savedDraftTeam2.Clear();
                    _savedDraftTeam3.Clear();
                    _savedDraftMatchId = "";
                    ResetScreenDraftState();
                }
                _sessionKey = sess;
                ResetItemTracking();
                ResetCoachForNewMatch();
            }

            if (st.InGame)
            {
                TrackItems(st);
                _lastClockSeen = st.ClockTime;
            }
            else if (st.IsMainMenu)
            {
                _lastClockSeen = -9999;
            }

            UpdateLiveLabels(st);
            UpdateBuildOwnership(st);
            UpdateFarmAdvice(st);
            UpdateAdviceContext(st);
            try { UpdateEnemiesFromGsi(st); } catch { }
        }

        private void ResetItemTracking()
        {
            _itemTimes.Clear();
            _knownItems.Clear();
            _baselinePending = true;
        }

        private void TrackItems(GsiState st)
        {
            if (_baselinePending)
            {
                // Первый снимок в матче: то, что уже в инвентаре, считаем «было при подключении»,
                // а всё, что появится потом, — покупками с фактическим временем игры.
                _knownItems.Clear();
                foreach (GsiItem it in st.Items) _knownItems.Add(it.Id);
                _baselinePending = false;
                return;
            }
            foreach (GsiItem it in st.Items)
            {
                if (it.Id == 46) continue; // Town Portal Scroll — расходник
                if (!_knownItems.Contains(it.Id))
                {
                    _knownItems.Add(it.Id);
                    _itemTimes[it.Id] = st.ClockTime;
                    try { CoachOnItemPurchased(it.Id, st.ClockTime); } catch { }
                    // купил предмет — сразу обновляем оверлей и совет ИИ, не дожидаясь таймера
                    ScheduleOverlayAiRefresh(2);
                    if (_overlay != null && _overlay.Visible) TryUpdateOverlay(st);
                }
            }
        }

        private static string FmtClock(int seconds)
        {
            bool neg = seconds < 0;
            int s = Math.Abs(seconds);
            return (neg ? "-" : "") + (s / 60).ToString("00") + ":" + (s % 60).ToString("00");
        }

        private void UpdateLiveLabels(GsiState st)
        {
            if (st == null) return;
            lblGsiStatus.Text = "● Dota 2 на связи · сообщений: " + (_gsi != null ? _gsi.MessageCount : 0) + " · последнее обновление " + st.ReceivedAt.ToString("HH:mm:ss");

            if (st.HeroId > 0)
            {
                string lvl = st.HeroLevel > 0 ? " · ур. " + st.HeroLevel : "";
                lblLiveHero.Text = OpenDota.HeroDisplayName(st.HeroId) + lvl;
            }
            else if (st.IsMainMenu) lblLiveHero.Text = "Главное меню Dota 2";
            else if (st.Activity == "spectating") lblLiveHero.Text = "Наблюдение за матчем";
            else lblLiveHero.Text = "Герой не определён";

            if (st.IsPlaying && st.ClockTime >= 0 && st.HeroId > 0)
            {
                string team = st.TeamName == "dire" ? "Dire" : (st.TeamName == "radiant" ? "Radiant" : "");
                lblLiveMatch.Text = "Матч идёт" + (team.Length > 0 ? " · " + team : "") + " · счёт " + st.RadiantScore + " : " + st.DireScore + (st.Paused ? " · ПАУЗА" : "");
                lblLiveStats.Text = string.Format("K/D/A: {0}/{1}/{2} · LH/DN: {3}/{4} · Золото: {5} · GPM: {6} · XPM: {7}",
                    st.Kills, st.Deaths, st.Assists, st.LastHits, st.Denies, st.Gold, st.Gpm, st.Xpm);
                lblLiveTiming.Text = "Время игры: " + FmtClock(st.ClockTime) + (st.HeroMaxHealth > 0 ? " · HP " + st.HeroHealth + "/" + st.HeroMaxHealth : "");
            }
            else if (st.IsMainMenu)
            {
                lblLiveMatch.Text = "Dota 2 запущена, но матч не идёт. Зайдите в игру — данные появятся здесь автоматически.";
                lblLiveStats.Text = "K/D/A: — · LH/DN: — · Золото: — · GPM: — · XPM: —";
                lblLiveTiming.Text = "Время игры: —";
            }
            else if (st.Activity == "spectating")
            {
                lblLiveMatch.Text = "Режим наблюдателя — статистика игрока недоступна.";
                lblLiveStats.Text = "";
                lblLiveTiming.Text = "";
            }
            else
            {
                string s = "Игра ещё не началась";
                if (st.GameState == "DOTA_GAMERULES_STATE_STRATEGY_TIME") s = "Стадия стратегии — можно планировать стартовый закуп";
                else if (st.GameState == "DOTA_GAMERULES_STATE_HERO_SELECTION") s = "Выбор героя...";
                else if (st.GameState == "DOTA_GAMERULES_STATE_WAIT_FOR_PLAYERS_TO_LOAD") s = "Загрузка игроков...";
                lblLiveMatch.Text = s;
                lblLiveStats.Text = "K/D/A: — · LH/DN: — · Золото: — · GPM: — · XPM: —";
                lblLiveTiming.Text = "Время игры: " + FmtClock(st.ClockTime);
            }

            lvInventory.BeginUpdate();
            lvInventory.Items.Clear();
            foreach (GsiItem it in st.Items)
            {
                ItemInfo info = OpenDota.FindItem(it.Id);
                string name = info != null && !string.IsNullOrEmpty(info.Name) ? info.Name : (!string.IsNullOrEmpty(it.Key) ? it.Key : "Предмет #" + it.Id);
                string qty = "";
                if (it.Charges > 1) qty = " ×" + it.Charges;
                else if (it.Count > 1) qty = " ×" + it.Count;
                ListViewItem li = new ListViewItem(it.Slot);
                li.SubItems.Add(name + qty);
                li.SubItems.Add(info != null && info.Cost > 0 ? info.Cost.ToString() : "—");
                string iconKey = info != null && !string.IsNullOrEmpty(info.Key) ? info.Key : it.Key;
                li.Tag = iconKey;
                lvInventory.Items.Add(li);
            }
            lvInventory.EndUpdate();
            ApplyInventoryIcons();
        }

        private void UpdateBuildOwnership(GsiState st)
        {
            if (st != null && _buildHeroId > 0 && st.HeroId != _buildHeroId) st = null;
            HashSet<int> owned = CurrentOwnedSet(st);
            foreach (ListViewItem li in lvBuild.Items)
            {
                BuildItem bi = li.Tag as BuildItem;
                if (bi == null || li.SubItems.Count < 6) continue;
                string bootConflict = GetConflictingBootName(owned, bi.ItemId);
                if (bootConflict != null)
                {
                    string shortName = bootConflict.Length > 13 ? bootConflict.Substring(0, 13) + "…" : bootConflict;
                    li.SubItems[5].Text = "↷ уже: " + shortName;
                    continue;
                }
                bool manual = _manualOwned.Contains(bi.ItemId);
                bool has = IsItemOwnedEx(owned, bi.ItemId);
                if (bi.PhaseOrder == 0)
                {
                    li.SubItems[5].Text = has ? "✅ есть" : "—";
                    continue;
                }
                if (!has) { li.SubItems[5].Text = "—"; continue; }
                if (manual) { li.SubItems[5].Text = "✅ куплено"; continue; }
                double t;
                if (_itemTimes.TryGetValue(bi.ItemId, out t))
                {
                    string txt = "✅ куплен " + FmtClock((int)t);
                    if (bi.TargetMin > 0)
                    {
                        double diff = t / 60.0 - bi.TargetMin;
                        if (diff >= 1.5) txt += " (+" + ((int)Math.Round(diff)) + " мин)";
                        else if (diff <= -1.5) txt += " (-" + ((int)Math.Round(-diff)) + " мин)";
                    }
                    li.SubItems[5].Text = txt;
                }
                else li.SubItems[5].Text = "✅ есть";
            }
        }

        private BuildItem FindBuildItem(int itemId)
        {
            foreach (BuildItem bi in _buildItems) if (bi.ItemId == itemId) return bi;
            return null;
        }

        private void AppendPhaseLine(StringBuilder sb, string phase, int order)
        {
            List<string> parts = new List<string>();
            foreach (BuildItem bi in _buildItems)
            {
                if (bi.PhaseOrder != order) continue;
                parts.Add(bi.Name + (order == 0 ? "" : " (" + bi.TargetLabel + ")"));
            }
            if (parts.Count > 0) sb.AppendLine("• " + phase + ": " + string.Join(", ", parts.ToArray()));
        }

        private void UpdateFarmAdvice(GsiState st)
        {
            if (st != null && _buildHeroId > 0 && st.HeroId != _buildHeroId) st = null;
            if (_buildItems == null || _buildItems.Count == 0)
            {
                if (txtBuildAdvice.Text.Length == 0) txtBuildAdvice.Text = "Билд не загружен. Выберите героя в списке выше и нажмите «Показать билд».";
                return;
            }
            StringBuilder sb = new StringBuilder();
            HashSet<int> owned = CurrentOwnedSet(st);
            bool inGame = st != null && st.IsPlaying && st.ClockTime >= 0 && st.HeroId > 0;

            if (!inGame)
            {
                sb.AppendLine("План покупок (ориентировочные тайминги):");
                AppendPhaseLine(sb, "Старт", 0);
                AppendPhaseLine(sb, "Ранняя игра", 1);
                AppendPhaseLine(sb, "Середина", 2);
                AppendPhaseLine(sb, "Поздняя игра", 3);
                sb.AppendLine();
                sb.AppendLine("Подключите связь с Dota 2 (GSI) и зайдите в матч — программа покажет твой инвентарь, фактические тайминги покупок и что покупать дальше. Тайминги — ориентир по цене предмета и фазе игры.");
                AppendSkillBuildInfo(sb);
                AppendCounterItemsInfo(sb);
                AppendArtifactsInfo(sb);
                txtBuildAdvice.Text = ToCrlf(sb.ToString());
                lblFarmAdvice.Text = "Фарм: статистика появится, когда начнётся матч (нужна связь GSI).";
                return;
            }

            double min = Math.Max(0.5, st.ClockTime / 60.0);
            double lhmin = st.LastHits / min;
            string lhAssess = lhmin >= 6 ? "отлично" : (lhmin >= 4 ? "нормально" : (lhmin >= 2.5 ? "слабовато" : "очень мало"));
            string gpmAssess = st.Gpm >= 550 ? "отлично" : (st.Gpm >= 400 ? "нормально" : "низковато");
            lblFarmAdvice.Text = string.Format(CultureInfo.InvariantCulture,
                "Фарм на {0:0} мин: {1} LH = {2:0.0} LH/мин ({3}) · GPM {4} ({5}).\r\nОриентир для кора/мида: 6+ LH/мин и 500+ GPM; для саппорта фарм менее важен.",
                min, st.LastHits, lhmin, lhAssess, st.Gpm, gpmAssess);

            string curPhase = st.ClockTime < 8 * 60 ? "ранняя игра" : (st.ClockTime < 22 * 60 ? "середина игры" : "поздняя игра");
            int curOrder = st.ClockTime < 8 * 60 ? 1 : (st.ClockTime < 22 * 60 ? 2 : 3);
            sb.AppendLine("Сейчас: " + FmtClock(st.ClockTime) + " (" + curPhase + ") · золото " + st.Gold + " · GPM " + st.Gpm);

            // Недостающие предметы: в начале матча это стартовый закуп (с количеством), затем — обычная сборка.
            List<BuildItem> candidates = GetMissingBuildCandidates(st);

            sb.AppendLine();
            sb.AppendLine(candidates.Count > 0 && candidates[0].PhaseOrder == 0 ? "Стартовый закуп — что купить:" : "Что купить дальше:");
            int shown = 0;
            double gpm = Math.Max(150.0, st.Gpm);
            foreach (BuildItem bi in candidates)
            {
                if (shown >= (candidates[0].PhaseOrder == 0 ? 6 : 3)) break;
                int lineCost = Math.Max(0, bi.Cost) * Math.Max(1, bi.Count);
                int need = Math.Max(0, lineCost - st.Gold);
                string eta;
                if (need == 0) eta = "золота хватает — можно покупать";
                else eta = string.Format(CultureInfo.InvariantCulture, "не хватает {0} зол. (≈ {1:0} мин при твоём GPM)", need, need / Math.Max(150.0, st.Gpm));
                string phaseText = bi.PhaseOrder == 0 ? "старт (0:00)" : bi.Phase + (bi.TargetMin > 0 && st.ClockTime / 60.0 > bi.TargetMin + 2 ? " · цель " + bi.TargetLabel + " уже прошла" : " · цель " + bi.TargetLabel);
                sb.AppendLine("• " + BuildItemLabel(bi) + " (" + lineCost + " зол., " + phaseText + ") — " + eta);
                shown++;
            }
            if (shown == 0) sb.AppendLine("• Все ключевые предметы из билда уже куплены — добирай по ситуации (саппорт-предметы, сейвы, сентинели).");
            if (candidates.Count > 0)
            {
                List<ItemInfo> missLeaves;
                string compLine = BuildComponentsText(st, candidates[0], out missLeaves);
                if (compLine.Length > 0) sb.AppendLine("   " + compLine);
            }

            List<string> timingNotes = new List<string>();
            foreach (KeyValuePair<int, double> kv in _itemTimes)
            {
                BuildItem bi = FindBuildItem(kv.Key);
                if (bi == null || bi.PhaseOrder == 0 || bi.TargetMin <= 0) continue;
                double actualMin = kv.Value / 60.0;
                double diff = actualMin - bi.TargetMin;
                if (diff >= 1.5) timingNotes.Add("⚠ " + bi.Name + " — куплен на " + FmtClock((int)kv.Value) + ", позже ориентира (" + bi.TargetLabel + ") на " + ((int)Math.Round(diff)) + " мин.");
                else if (diff <= -1.5) timingNotes.Add("✅ " + bi.Name + " — куплен на " + FmtClock((int)kv.Value) + ", раньше ориентира (" + bi.TargetLabel + ").");
            }
            if (timingNotes.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Твои тайминги покупок:");
                int c = 0;
                foreach (string s in timingNotes)
                {
                    if (c >= 4) break;
                    sb.AppendLine(s);
                    c++;
                }
            }
            AppendSkillBuildInfo(sb);
            AppendCounterItemsInfo(sb);
            AppendArtifactsInfo(sb);
            txtBuildAdvice.Text = ToCrlf(sb.ToString());
        }

        private void FillBuildList()
        {
            lvBuild.BeginUpdate();
            lvBuild.Items.Clear();
            foreach (BuildItem bi in _buildItems)
            {
                ListViewItem li = new ListViewItem(bi.Phase);
                li.SubItems.Add(BuildItemLabel(bi));
                li.SubItems.Add(bi.Cost > 0 ? (bi.PhaseOrder == 0 && bi.Count > 1 ? (bi.Cost * bi.Count).ToString() : bi.Cost.ToString()) : "—");
                li.SubItems.Add(bi.TargetLabel);
                li.SubItems.Add(bi.Frequency);
                li.SubItems.Add("—");
                li.Tag = bi;
                if (bi.PhaseOrder == 0) li.ForeColor = UiTheme.Muted;
                lvBuild.Items.Add(li);
            }
            lvBuild.EndUpdate();
            ApplyBuildIcons();
        }

        private void LoadBuild(int heroId, bool forceRefresh)
        {
            if (heroId <= 0) return;
            _buildHeroId = heroId;
            string disp = OpenDota.HeroDisplayName(heroId);
            lblBuildTitle.Text = "Билд и тайминги: " + disp;
            lblBuildHero.Text = "Загружаю билд и тайминги...";
            _buildItems = new List<BuildItem>();
            _buildExtras = new HeroBuildExtras();
            _buildSituational = new List<SituationalItem>();
            _buildArtifacts = new List<HeroArtifactPick>();
            _buildSourceUsed = "";
            _buildNote = "";
            lvBuild.Items.Clear();
            txtBuildAdvice.Text = "⏳ Загружаю билд, скилл-билд и таланты...";
            int reqHero = heroId;
            int prefPos = _settings.PreferredPosition;
            string src = _settings.BuildSource ?? "opendota";
            int seq = ++_buildLoadSeq;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = "";
                HeroInfo hero = null;
                HeroBuildData data = null;
                try { data = HeroBuildService.Load(reqHero, prefPos, src, forceRefresh, out hero, out err); }
                catch (Exception ex) { err = ex.Message; data = null; }
                if (data == null) { data = new HeroBuildData(); data.Source = src; data.Error = err; }
                List<BuildItem> plan = data.Items ?? new List<BuildItem>();
                HeroBuildExtras extras = data.Extras ?? new HeroBuildExtras();
                List<SituationalItem> situational = data.Situational ?? new List<SituationalItem>();
                List<HeroArtifactPick> artifacts = data.Artifacts ?? new List<HeroArtifactPick>();
                int resolvedPos = data.ResolvedPosition > 0 ? data.ResolvedPosition : 1;
                bool isCustom = data.IsCustom;
                string usedSrc = data.Source ?? "";
                string note = data.Note ?? "";
                string derr = (err ?? "").Length > 0 ? err : (data.Error ?? "");
                try { OpenDota.DeduplicateBootLines(plan); } catch { }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (_buildHeroId != reqHero || _buildLoadSeq != seq) return;
                        _buildItems = plan;
                        _buildPosition = resolvedPos;
                        _buildExtras = extras;
                        _buildSituational = situational;
                        _buildArtifacts = artifacts;
                        _buildSourceUsed = usedSrc;
                        _buildNote = note;
                        _buildHeroName = hero != null && !string.IsNullOrEmpty(hero.Name) ? hero.Name : OpenDota.HeroDisplayName(reqHero);
                        string srcLabel = usedSrc == "dotabuff" ? "Dotabuff" : (usedSrc == "custom" ? "своя сборка" : "OpenDota");
                        lblBuildTitle.Text = "Билд и тайминги: " + _buildHeroName + " · " + OpenDota.PositionName(resolvedPos) + " · " + srcLabel;
                        if (derr.Length > 0 && plan.Count == 0)
                        {
                            lblBuildHero.Text = "Не удалось загрузить билд: " + derr;
                        }
                        else if (isCustom)
                        {
                            lblBuildHero.Text = "✏ Своя сборка (сохранена) · тайминги — ориентир по цене предмета · позиция: " + OpenDota.PositionName(resolvedPos) + (note.Length > 0 ? " · " + note : "");
                        }
                        else if (usedSrc == "dotabuff")
                        {
                            string extrasSrc = extras != null && !string.IsNullOrEmpty(extras.Source) ? extras.Source : "OpenDota";
                            lblBuildHero.Text = "Сборка Dotabuff (топ предметов за месяц, патч 7.42) · позиция: " + OpenDota.PositionName(resolvedPos) + " · старт-бай OpenDota · прокачка: " + extrasSrc + " · тайминги — ориентир";
                        }
                        else
                        {
                            string roles = hero != null && hero.Roles != null && hero.Roles.Length > 0 ? " · " + string.Join(", ", hero.Roles) : "";
                            lblBuildHero.Text = "Сборка под позицию " + OpenDota.PositionName(resolvedPos) + " (популярные предметы OpenDota; тайминги — ориентир)" + roles + (note.Length > 0 ? " · " + note : "");
                        }
                        FillBuildList();
                        GsiState st = LiveState();
                        UpdateBuildOwnership(st);
                        UpdateFarmAdvice(st);
                        UpdateAdviceContext(st);
                        if (_overlay != null && _overlay.Visible) TryUpdateOverlay(st);
                        if (_demo)
                        {
                            ShowLocalAdvice();
                            if (!_demoAiAsked && Environment.GetEnvironmentVariable("DOTAASSISTANT_DEMO_AI") == "1" && AiClient.IsConfigured(_settings) && !_adviceBusy)
                            {
                                _demoAiAsked = true;
                                AskAdvice(null);
                            }
                        }
                    });
                }
                catch { }
            });
        }

        private void OnBuildSourceChanged()
        {
            if (_sourceChanging > 0 || cboBuildSource == null) return;
            string src = cboBuildSource.SelectedIndex == 1 ? "dotabuff" : "opendota";
            if (string.Equals(_settings.BuildSource, src, StringComparison.OrdinalIgnoreCase)) return;
            _settings.BuildSource = src;
            _settings.Save();
            int heroId = _buildHeroId;
            if (heroId <= 0)
            {
                HeroComboItem it = cboHero.SelectedItem as HeroComboItem;
                if (it != null) heroId = it.Id;
            }
            if (heroId > 0) LoadBuild(heroId, false);
            SetFoot("Источник билда: " + (src == "dotabuff" ? "Dotabuff (топ предметов за месяц + скилл-билд)" : "OpenDota (популярные предметы по позиции)"));
        }

        private void SetBuildSourceCombo()
        {
            if (cboBuildSource == null) return;
            _sourceChanging++;
            try { cboBuildSource.SelectedIndex = _settings.BuildSource == "dotabuff" ? 1 : 0; }
            finally { _sourceChanging--; }
        }

        /// <summary>Совместимость: перерисовывает единый текст плана (включая скилл-билд, таланты и контр-предметы).</summary>
        private void UpdateSkillBuildText()
        {
            try { UpdateFarmAdvice(LiveState()); } catch { }
        }

        /// <summary>Враги/покупки изменились — перерисовывает единый текст плана с контр-предметами.</summary>
        private void UpdateCounterItemsText()
        {
            try { UpdateFarmAdvice(LiveState()); } catch { }
        }

        private static string FormatTalent(string name, TalentOption opt, bool withWin, bool picked)
        {
            if (string.IsNullOrEmpty(name)) return "—";
            StringBuilder sb = new StringBuilder();
            sb.Append(picked ? "✔ " : "▫ ").Append(name);
            if (opt != null)
            {
                if (opt.PickRate > 0) sb.Append(" (").Append(opt.PickRate.ToString("0.#", CultureInfo.InvariantCulture)).Append("%");
                else sb.Append(" (—");
                if (withWin && opt.WinRate > 0) sb.Append(", вин ").Append(opt.WinRate.ToString("0.#", CultureInfo.InvariantCulture)).Append("%");
                sb.Append(")");
            }
            return sb.ToString();
        }

        /// <summary>Дописывает в общий текст вкладки билда скилл-билд и дерево талантов (без отдельных под-вкладок).</summary>
        private void AppendSkillBuildInfo(StringBuilder sb)
        {
            HeroBuildExtras ex = _buildExtras;
            string src = ex != null && !string.IsNullOrEmpty(ex.Source) ? ex.Source : (_buildSourceUsed == "dotabuff" ? "Dotabuff" : "OpenDota");
            sb.AppendLine();
            sb.AppendLine("━━━ ✨ Скилл-билд и таланты · " + src + " ━━━");
            if (ex == null || !ex.HasSkills)
            {
                sb.AppendLine("Нет данных о прокачке способностей и талантах — нажми «🔄 Обновить» или смени источник билда.");
                if (ex != null && !string.IsNullOrEmpty(ex.Note)) sb.AppendLine(ex.Note);
                return;
            }
            if (ex.Steps != null && ex.Steps.Count > 0)
            {
                sb.AppendLine("Прокачка по уровням (1–18):");
                for (int i = 0; i < ex.Steps.Count; i++)
                {
                    SkillBuildStep s = ex.Steps[i];
                    if (s == null) continue;
                    string key = s.Key ?? "";
                    sb.Append(s.Level.ToString(CultureInfo.InvariantCulture)).Append(". ");
                    if (key.Length > 0) sb.Append(key).Append(' ');
                    sb.Append(s.Name ?? "");
                    bool last = i == ex.Steps.Count - 1;
                    if ((i + 1) % 2 == 0 || last) sb.AppendLine(); else sb.Append("   ·   ");
                }
            }
            if (ex.Talents != null && ex.Talents.Count > 0)
            {
                bool withWin = string.Equals(src, "Dotabuff", StringComparison.OrdinalIgnoreCase);
                sb.AppendLine("Таланты (✔ — популярный выбор, % — частота выбора" + (withWin ? " и винрейт" : "") + "):");
                foreach (TalentTier t in ex.Talents)
                {
                    if (t == null) continue;
                    if (t.Picked < 0 && !(t.Left != null && t.Left.PickRate > 0) && !(t.Right != null && t.Right.PickRate > 0))
                    {
                        sb.AppendLine("  Ур. " + t.Level + ":  " + (t.Left != null ? t.Left.Name : "—") + "   |   " + (t.Right != null ? t.Right.Name : "—") + "  (популярность: —)");
                        continue;
                    }
                    string ltxt = FormatTalent(t.Left != null ? t.Left.Name : "", t.Left, withWin, t.Picked == 0);
                    string rtxt = FormatTalent(t.Right != null ? t.Right.Name : "", t.Right, withWin, t.Picked == 1);
                    sb.AppendLine("  Ур. " + t.Level + ":  " + ltxt + "   |   " + rtxt);
                }
                List<string> picked = new List<string>();
                foreach (TalentTier t in ex.Talents)
                {
                    if (t == null) continue;
                    if (t.Picked == 0 && t.Left != null && !string.IsNullOrEmpty(t.Left.Name)) picked.Add("ур. " + t.Level + " — " + t.Left.Name);
                    else if (t.Picked == 1 && t.Right != null && !string.IsNullOrEmpty(t.Right.Name)) picked.Add("ур. " + t.Level + " — " + t.Right.Name);
                }
                if (picked.Count > 0) sb.AppendLine("  Рекомендуемый выбор: " + string.Join("; ", picked.ToArray()));
            }
            if (!string.IsNullOrEmpty(ex.Note)) sb.AppendLine("ℹ " + ex.Note);
        }

        /// <summary>Дописывает в общий текст вкладки билда контр-предметы против вражеских пиков (патч 7.42).</summary>
        private void AppendCounterItemsInfo(StringBuilder sb)
        {
            sb.AppendLine();
            sb.AppendLine("━━━ 🎒 По ситуации (патч 7.42) ━━━");
            List<int> enemies = _enemyHeroIds != null ? new List<int>(_enemyHeroIds) : new List<int>();
            int pos = _buildPosition > 0 ? _buildPosition : _settings.PreferredPosition;
            if (enemies.Count == 0)
            {
                sb.AppendLine("🛡 Против врагов: вражеские пики ещё не определены — появятся из драфта GSI или авто-распознавания пиков; также врагов можно выбрать вручную в окне «КД врагов».");
            }
            else
            {
                List<string> names = new List<string>();
                foreach (int id in enemies)
                {
                    string n = OpenDota.HeroDisplayName(id);
                    if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
                }
                sb.AppendLine("🛡 Против врагов (" + string.Join(", ", names.ToArray()) + ", уже купленное скрыто):");
                HashSet<int> owned = CurrentOwnedSet(LiveState());
                List<CounterSuggestion> sug = null;
                try { sug = CounterItems.Suggest(enemies, pos, delegate(int id) { return IsItemOwnedEx(owned, id); }); }
                catch { sug = null; }
                if (sug == null || sug.Count == 0)
                {
                    sb.AppendLine("• Подходящих контр-предметов не найдено (враги не распознаны по категориям или всё уже есть в инвентаре).");
                }
                else
                {
                    int n2 = 0;
                    foreach (CounterSuggestion s in sug)
                    {
                        if (n2 >= 8) break;
                        sb.AppendLine("• " + s.ShortLine);
                        n2++;
                    }
                }
            }
            if (_buildSituational != null && _buildSituational.Count > 0)
            {
                sb.AppendLine("🎒 Герой иногда собирает (по ситуации):");
                foreach (SituationalItem s in _buildSituational)
                {
                    if (s == null) continue;
                    sb.AppendLine("• " + s.Line);
                }
            }
            else
            {
                sb.AppendLine("🎒 Герой иногда собирает: нет данных (нажми «🔄 Обновить» или смени источник билда).");
            }
        }

        private void AppendArtifactsInfo(StringBuilder sb)
        {
            sb.AppendLine();
            sb.AppendLine("━━━ 🧿 Артефакты и чары (нейтральный слот · 7.42) ━━━");
            if (_buildArtifacts == null || _buildArtifacts.Count == 0)
            {
                sb.AppendLine("Нет данных по артефактам — нажми «🔄 Обновить».");
                return;
            }
            foreach (HeroArtifactPick p in _buildArtifacts)
            {
                if (p == null) continue;
                sb.AppendLine("• " + p.TierLabel + ": " + HeroArtifacts.PickLine(p));
            }
            sb.AppendLine("В каждом разряде 4 пула по 3 артефакта — набор на матч фиксируется на 0:00; бери лучший из выпавших. Чары зависят от основного атрибута героя.");
        }

        private void OnPositionChanged()
        {
            if (_posChanging > 0) return;
            _settings.PreferredPosition = cboPosition.SelectedIndex;
            _settings.Save();
            int heroId = _buildHeroId;
            if (heroId <= 0)
            {
                HeroComboItem it = cboHero.SelectedItem as HeroComboItem;
                if (it != null) heroId = it.Id;
            }
            if (heroId > 0) LoadBuild(heroId, false);
            SetFoot("Позиция: " + OpenDota.PositionName(_settings.PreferredPosition));
        }

        private void OnCustomBuildClick()
        {
            int heroId = _buildHeroId;
            if (heroId <= 0)
            {
                HeroComboItem it = cboHero.SelectedItem as HeroComboItem;
                if (it != null) heroId = it.Id;
            }
            if (heroId <= 0)
            {
                MessageBox.Show(this, "Сначала выбери героя в списке и нажми «Показать билд» (или зайди в матч — герой определится сам).", "Своя сборка", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            HeroInfo meta = null;
            try { OpenDota.GetHeroesMeta().TryGetValue(heroId, out meta); } catch { }
            int pos = _buildPosition > 0 ? _buildPosition : OpenDota.ResolvePosition(_settings.PreferredPosition, meta);
            using (BuildEditorForm f = new BuildEditorForm(heroId, pos, OpenDota.HeroDisplayName(heroId), _buildItems))
            {
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    int loadHero = heroId;
                    if (f.Result != null && f.Result.HeroId != heroId) { loadHero = f.Result.HeroId; SelectHeroInCombo(loadHero); }
                    LoadBuild(loadHero, false);
                }
            }
        }

        private void RefreshCurrentBuild()
        {
            if (_buildHeroId <= 0)
            {
                MessageBox.Show(this, "Сначала выберите героя и нажмите «Показать билд».", "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            LoadBuild(_buildHeroId, true);
        }

        private void OnShowBuildClick()
        {
            HeroComboItem it = cboHero.SelectedItem as HeroComboItem;
            if (it == null)
            {
                MessageBox.Show(this, "Список героев ещё не загружен (при первом запуске нужен интернет). Попробуйте через пару секунд.", "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            LoadBuild(it.Id, false);
        }

        private class HeroComboItem
        {
            public int Id;
            public string Name;
            public HeroComboItem(int id, string name) { Id = id; Name = name; }
            public override string ToString() { return Name; }
        }

        private void PopulateHeroCombo()
        {
            try
            {
                Dictionary<int, HeroInfo> meta = OpenDota.GetHeroesMeta();
                if (meta.Count == 0) return;
                List<HeroInfo> list = new List<HeroInfo>(meta.Values);
                list.Sort(delegate(HeroInfo a, HeroInfo b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
                _heroComboFilling++;
                int keepHero = _buildHeroId;
                cboHero.Items.Clear();
                int sel = 0, idx = 0;
                foreach (HeroInfo h in list)
                {
                    cboHero.Items.Add(new HeroComboItem(h.Id, h.Name));
                    if (h.Id == keepHero) sel = idx;
                    idx++;
                }
                if (cboHero.Items.Count > 0) cboHero.SelectedIndex = sel;
                _heroComboFilling--;
            }
            catch { _heroComboFilling = 0; }
        }

        private void SelectHeroInCombo(int heroId)
        {
            if (cboHero == null) return;
            _heroComboFilling++;
            try
            {
                for (int i = 0; i < cboHero.Items.Count; i++)
                {
                    HeroComboItem it = cboHero.Items[i] as HeroComboItem;
                    if (it != null && it.Id == heroId) { cboHero.SelectedIndex = i; break; }
                }
            }
            finally { _heroComboFilling--; }
        }

        private void OnGsiInstallClick()
        {
            string dota = SteamLocator.GetDotaPath();
            if (dota.Length == 0)
            {
                MessageBox.Show(this, "Не удалось найти папку Dota 2. Запустите игру хотя бы раз или проверьте установку Steam.", "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string dir = Path.Combine(dota, "game", "dota", "cfg", "gamestate_integration");
            string file = Path.Combine(dir, "gamestate_integration_dotaassistant.cfg");
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(file, GsiServer.BuildConfig(GsiServer.DefaultPort), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось записать файл настроек:\n" + file + "\n\n" + ex.Message, "Dota 2 Помощник", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            MessageBox.Show(this,
                "Файл связи с Dota 2 установлен:\n" + file + "\n\n" +
                "Что дальше:\n" +
                "1. Если Dota 2 уже запущена — полностью закройте её и запустите снова (игра читает этот файл только при старте).\n" +
                "2. Зайдите в матч, демо-режим или лобби — программа сама определит героя, покажет инвентарь, билд и тайминги покупок.\n" +
                "3. Связь работает только локально (127.0.0.1:" + GsiServer.DefaultPort + "), ничего никуда не отправляется.\n\n" +
                "Это официальный механизм Game State Integration от Valve: Dota 2 сама отправляет статистику игры, программа не читает память и не вмешивается в игру. Всё бесплатно.",
                "Подключение Dota 2 (GSI)", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ----- демонстрационный режим (--demo): пример данных GSI без запущенной игры -----

        private void ShowDemoGsiState()
        {
            GsiState st = new GsiState();
            st.AppId = 570;
            st.Activity = "playing";
            st.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS";
            st.HeroId = 8;
            st.HeroLevel = 9;
            st.ClockTime = 754;
            st.MatchId = "demo";
            st.Kills = 3; st.Deaths = 1; st.Assists = 2;
            st.LastHits = 56; st.Denies = 4; st.Gold = 620; st.Gpm = 480; st.Xpm = 520;
            st.TeamName = "radiant"; st.RadiantScore = 12; st.DireScore = 9;
            st.HeroHealth = 900; st.HeroMaxHealth = 1100;
            AddDemoItem(st, 63, "item_power_treads", "Слот 1", 0, 0, 0);
            AddDemoItem(st, 29, "item_boots", "Слот 2", 1, 0, 0);
            AddDemoItem(st, 36, "item_magic_wand", "Слот 3", 2, 0, 4);
            AddDemoItem(st, 42, "item_ward_observer", "Слот 4", 3, 1, 0);
            AddDemoItem(st, 46, "item_tpscroll", "Телепорт", 20, 1, 1);
            st.Items.Sort(delegate(GsiItem a, GsiItem b) { return a.Order.CompareTo(b.Order); });
            _demoState = st;
            _lastGsi = st;
            _lastGsiHeroId = st.HeroId;
            _sessionKey = "demo|8";
            ResetItemTracking();
            TrackItems(st);
            _itemTimes[63] = 540;
            _lastClockSeen = st.ClockTime;
            UpdateLiveLabels(st);
            UpdateBuildOwnership(st);
            UpdateFarmAdvice(st);
            UpdateAdviceContext(st);
        }

        private static void AddDemoItem(GsiState st, int id, string rawName, string slot, int order, int count, int charges)
        {
            GsiItem it = new GsiItem();
            it.Id = id;
            it.RawName = rawName;
            it.Key = rawName.StartsWith("item_") ? rawName.Substring(5) : rawName;
            it.Slot = slot;
            it.Order = order;
            it.Count = count;
            it.Charges = charges;
            st.Items.Add(it);
        }

        // ============================ ОВЕРЛЕЙ ПОВЕРХ ИГРЫ ============================

        private void ToggleOverlay()
        {
            bool show = _overlay == null || !_overlay.Visible;
            if (show) ShowOverlay();
            else
            {
                _settings.OverlayEnabled = false;
                _settings.Save();
                HideOverlay();
            }
        }

        private void ShowOverlay()
        {
            try
            {
                if (_overlay == null)
                {
                    _overlay = new OverlayForm();
                    _overlay.BuyClicked += delegate { OnOverlayBuyNext(); };
                    _overlay.DoneClicked += delegate { OnOverlayDone(); };
                    _overlay.MovedByUser += delegate { SaveOverlayCustomPosition(); };
                }
                if (_overlayBar == null)
                {
                    _overlayBar = new OverlayBarForm();
                    _overlayBar.BuyClicked += delegate { OnOverlayBuyNext(); };
                    _overlayBar.ScaleStep += delegate(int delta) { OnBarScaleStep(delta); };
                    _overlayBar.DragBy += delegate(int dx, int dy) { OnBarDragBy(dx, dy); };
                    _overlayBar.DragEnd += delegate { OnBarDragEnd(); };
                }
                _settings.OverlayEnabled = true;
                ApplyOverlaySettings();
                if (!_overlay.Visible) _overlay.Show();
                ApplyOverlaySettings();
                _overlay.KeepOnTop();
                if (_overlayBar != null && _overlayBar.Visible) _overlayBar.KeepOnTop();
                UpdateOverlayButtons();
                SetFoot("Оверлей включён · Ctrl+Shift+O — вкл/выкл · Ctrl+Shift+E — настройка · Ctrl+Shift+A — спросить ИИ");
            }
            catch (Exception ex)
            {
                SetFoot("Не удалось показать оверлей: " + ex.Message);
            }
        }

        /// <summary>Применить настройки оверлея: масштаб, прозрачность, видимые блоки, вид и позицию (угол или своё место).</summary>
        private void ApplyOverlaySettings()
        {
            if (_overlay == null) return;
            try
            {
                _overlay.ApplySettings(_settings.OverlayScale / 100f, _settings.OverlayOpacity,
                    _settings.OverlayShowTips, _settings.OverlayShowAi, _settings.OverlayShowScreenAi,
                    _settings.OverlayMode == "build", _settings.OverlayShowCounters);
                Rectangle scr = Screen.PrimaryScreen.Bounds;
                if (_settings.OverlayUseCustomPos)
                {
                    int x = _settings.OverlayLeft;
                    int y = _settings.OverlayTop;
                    if (x < scr.Left - _overlay.Width + 80) x = scr.Left - _overlay.Width + 80;
                    if (x > scr.Right - 80) x = scr.Right - 80;
                    if (y < scr.Top) y = scr.Top;
                    if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                    _overlay.Location = new Point(x, y);
                }
                else
                {
                    _overlay.SetCorner(_settings.OverlayPosition, scr);
                }
                if (_overlay.Visible) UpdateOverlayContent(LiveState());
                UpdateOverlayBarLayout();
            }
            catch { }
        }

        /// <summary>Панель кнопок под оверлеем: показывается во время матча, следует за окном оверлея и его масштабом.</summary>
        private void UpdateOverlayBarLayout()
        {
            try
            {
                if (_overlayBar == null || _overlay == null) return;
                bool show = _overlay.Visible && _settings.OverlayShowBar && !_overlay.IsInteractive;
                if (!show)
                {
                    if (_overlayBar.Visible) _overlayBar.Hide();
                    return;
                }
                _overlayBar.Width = _overlay.Width;
                _overlayBar.ApplyLook(_settings.OverlayScale / 100f, _settings.OverlayOpacity);
                _overlayBar.Location = new Point(_overlay.Left, _overlay.Top + _overlay.Height);
                if (!_overlayBar.Visible) _overlayBar.Show();
                _overlayBar.KeepOnTop();
            }
            catch { }
        }

        private void OnBarScaleStep(int delta)
        {
            int nv = Math.Max(75, Math.Min(150, _settings.OverlayScale + delta));
            if (nv == _settings.OverlayScale) return;
            _settings.OverlayScale = nv;
            _settings.Save();
            ApplyOverlaySettings();
            SetFoot("Масштаб оверлея: " + nv + "%");
        }

        private void OnBarDragBy(int dx, int dy)
        {
            try
            {
                if (_overlay == null) return;
                Point np = new Point(_overlay.Left + dx, _overlay.Top + dy);
                _overlay.Location = np;
                if (_overlayBar != null && _overlayBar.Visible)
                    _overlayBar.Location = new Point(np.X, np.Y + _overlay.Height);
            }
            catch { }
        }

        private void OnBarDragEnd()
        {
            try
            {
                if (_overlay == null) return;
                _settings.OverlayUseCustomPos = true;
                _settings.OverlayLeft = _overlay.Location.X;
                _settings.OverlayTop = _overlay.Location.Y;
                _settings.Save();
                ApplyOverlaySettings();
                if (_overlay != null) { _overlay.KeepOnTop(); }
                if (_overlayBar != null && _overlayBar.Visible) _overlayBar.KeepOnTop();
                SetFoot("Оверлей перемещён · позиция сохранена");
            }
            catch { }
        }

        /// <summary>Режим настройки оверлея (Ctrl+Shift+E): окно кликабельно, перетаскивается мышью, видна кнопка «✅ Я купил».</summary>
        private void ToggleOverlayInteractive()
        {
            if (_overlay != null && _overlay.Visible)
            {
                bool on = !_overlay.IsInteractive;
                _overlay.SetInteractive(on);
                SetCooldownPanelInteractive(on);
                UpdateOverlayBarLayout();
                if (on)
                {
                    _overlay.KeepOnTop();
                    SetFoot("Настройка: перетаскивай мышью оверлей, кнопка «✅ Я купил» активна. Окно «КД врагов» двигается за заголовок всегда. Ctrl+Shift+E или «✓ Готово» — выйти");
                    if (_tray != null && _settings.TrayNotifications)
                    {
                        try { _tray.ShowBalloonTip(5000, "Настройка оверлея", "Перетаскивай оверлей мышью. Окно «КД врагов» двигается за заголовок в любой момент, клик по строке отмечает каст врага. Кнопка «✅ Я купил» отмечает следующий предмет.", ToolTipIcon.Info); } catch { }
                    }
                }
                else
                {
                    SaveOverlayCustomPosition();
                    _overlay.KeepOnTop();
                    SetFoot("Оверлей снова прозрачен для кликов · Ctrl+Shift+E — настройка");
                }
                return;
            }
            // Старый оверлей выключен. Окно «КД врагов» всегда можно двигать за заголовок и нажимать строки.
            if (_cooldownForm == null) UpdateCooldownPanel(LiveState());
            if (_cooldownForm != null) _cooldownForm.KeepOnTop();
            SetFoot("Окно «КД врагов»: двигай за заголовок мышью, клик по строке — враг применил способность (оверлей выключен)");
        }

        private void SaveOverlayCustomPosition()
        {
            try
            {
                if (_overlay == null) return;
                _settings.OverlayUseCustomPos = true;
                _settings.OverlayLeft = _overlay.Location.X;
                _settings.OverlayTop = _overlay.Location.Y;
                _settings.Save();
            }
            catch { }
        }

        private void OnOverlayDone()
        {
            if (_overlay == null) return;
            if (_overlay.IsInteractive)
            {
                _overlay.SetInteractive(false);
                SetCooldownPanelInteractive(false);
                SaveOverlayCustomPosition();
                UpdateOverlayBarLayout();
                _overlay.KeepOnTop();
                SetFoot("Оверлей снова прозрачен для кликов · панель кнопок под оверлеем активна");
            }
        }

        /// <summary>Кнопка «✅ Я купил: …» в оверлее — отметить текущий следующий предмет купленным.</summary>
        private void OnOverlayBuyNext()
        {
            GsiState st = LiveState();
            BuildItem ni = FindNextBuildItem(st);
            if (ni == null)
            {
                SetFoot("Все предметы билда уже куплены или отмечены");
                return;
            }
            _manualOwned.Add(ni.ItemId);
            RefreshAfterOwnershipChange("Отмечено: " + ni.Name + " куплен — цель и совет ИИ обновлены");
        }

        private void HideOverlay()
        {
            try { if (_overlay != null) _overlay.Hide(); } catch { }
            try { if (_overlayBar != null && _overlayBar.Visible) _overlayBar.Hide(); } catch { }
            _settings.OverlayEnabled = false;
            UpdateOverlayButtons();
            SetFoot("Оверлей выключен · Ctrl+Shift+O — включить");
        }

        private void UpdateOverlayButtons()
        {
            bool on = _overlay != null && _overlay.Visible;
            string txt = on ? "🖥 Оверлей: вкл" : "🖥 Оверлей: выкл";
            Color back = on ? UiTheme.Success : UiTheme.ButtonBg;
            Color fore = on ? Color.White : UiTheme.TextCol;
            Color border = on ? UiTheme.Success : UiTheme.SoftBorder;
            if (btnOverlayBuild != null)
            {
                btnOverlayBuild.Text = txt;
                btnOverlayBuild.BackColor = back;
                btnOverlayBuild.ForeColor = fore;
                btnOverlayBuild.FlatAppearance.BorderColor = border;
            }
            if (btnOverlayAdvice != null)
            {
                btnOverlayAdvice.Text = txt;
                btnOverlayAdvice.BackColor = back;
                btnOverlayAdvice.ForeColor = fore;
                btnOverlayAdvice.FlatAppearance.BorderColor = border;
            }
        }

        private void OnOverlayAskHotkey()
        {
            if (_overlay == null || !_overlay.Visible) ShowOverlay();
            AskOverlayAi();
        }

        private void ScheduleOverlayAiRefresh(int seconds)
        {
            _overlayAiRefreshDue = DateTime.Now.AddSeconds(seconds);
        }

        private void OverlayAutoAiTick(GsiState st)
        {
            if (st == null || !st.InGame) return;
            if (!SteamLocator.IsDotaForeground()) return;
            if (_overlayAiBusy || _screenAiBusy || _enemyScanBusy || _busy || AiClient.IsBusy) return;
            if (!AiClient.AutoGapElapsed()) return;
            // событие (куплен предмет / сменилась цель) — обновляем совет ИИ сразу, не дожидаясь таймера
            if (_overlayAiRefreshDue != DateTime.MinValue)
            {
                if (DateTime.Now < _overlayAiRefreshDue) return;
                _overlayAiRefreshDue = DateTime.MinValue;
                if (AiClient.IsConfigured(_settings))
                {
                    if (SystemGuard.AutoPaused("ИИ оверлея")) return;
                    _overlayAiAskedAt = DateTime.Now;
                    AskOverlayAi();
                    return;
                }
            }
            if (!_settings.OverlayAutoAi || !AiClient.IsConfigured(_settings)) return;
            if ((DateTime.Now - _overlayAiAskedAt).TotalSeconds < 45) return;
            if (SystemGuard.AutoPaused("ИИ оверлея")) return;
            AskOverlayAi();
        }

        private void TryUpdateOverlay(GsiState st)
        {
            try
            {
                UpdateOverlayContent(st);
                if (_overlay != null) _overlay.KeepOnTop();
                if (_overlayBar != null && _overlayBar.Visible && _overlay != null)
                {
                    Point want = new Point(_overlay.Left, _overlay.Top + _overlay.Height);
                    if (_overlayBar.Location != want) _overlayBar.Location = want;
                    if (_overlayBar.Width != _overlay.Width) _overlayBar.Width = _overlay.Width;
                    _overlayBar.KeepOnTop();
                }
                // если следующая цель по сборке изменилась (купил предмет) — сразу обновляем ИИ-совет
                if (st != null && st.IsPlaying && st.ClockTime >= 0 && st.HeroId > 0)
                {
                    BuildItem ni = FindNextBuildItem(st);
                    int nid = ni != null ? ni.ItemId : 0;
                    if (nid != _lastNextItemId)
                    {
                        _lastNextItemId = nid;
                        ScheduleOverlayAiRefresh(2);
                    }
                }
            }
            catch { }
        }

        // ----- иконки предметов в списках и оверлее -----

        private static void EnsureImageList(ref ImageList il, int w, int h)
        {
            if (il == null)
            {
                il = new ImageList();
                il.ImageSize = new Size(w, h);
                il.ColorDepth = ColorDepth.Depth32Bit;
            }
        }

        private int GetOrAddIcon(ImageList il, Dictionary<string, int> map, string key)
        {
            if (string.IsNullOrEmpty(key)) return -1;
            int idx;
            if (map.TryGetValue(key, out idx)) return idx;
            Image img = ItemImages.GetCached(key);
            if (img == null)
            {
                ItemImages.EnsureAsync(key, OnItemIconReady);
                return -1;
            }
            try
            {
                using (Bitmap copy = new Bitmap(img))
                {
                    il.Images.Add(key, copy);
                }
                idx = il.Images.Count - 1;
                map[key] = idx;
            }
            catch { idx = -1; }
            finally { try { img.Dispose(); } catch { } }
            return idx;
        }

        private void OnItemIconReady(string key)
        {
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    try { ApplyBuildIcons(); } catch { }
                    try { ApplyInventoryIcons(); } catch { }
                    if (_overlay != null && _overlay.Visible) TryUpdateOverlay(LiveState());
                });
            }
            catch { }
        }

        private void ApplyBuildIcons()
        {
            try
            {
                EnsureImageList(ref _buildIcons, 26, 20);
                if (lvBuild.SmallImageList != _buildIcons) lvBuild.SmallImageList = _buildIcons;
                foreach (ListViewItem it in lvBuild.Items)
                {
                    BuildItem bi = it.Tag as BuildItem;
                    if (bi == null) continue;
                    string key = bi.Key;
                    if (string.IsNullOrEmpty(key))
                    {
                        ItemInfo info = OpenDota.FindItem(bi.ItemId);
                        if (info != null) key = info.Key;
                    }
                    int idx = GetOrAddIcon(_buildIcons, _buildIconMap, key);
                    if (idx >= 0 && it.ImageIndex != idx) it.ImageIndex = idx;
                }
            }
            catch { }
        }

        private void ApplyInventoryIcons()
        {
            try
            {
                EnsureImageList(ref _invIcons, 26, 20);
                if (lvInventory.SmallImageList != _invIcons) lvInventory.SmallImageList = _invIcons;
                foreach (ListViewItem it in lvInventory.Items)
                {
                    string key = it.Tag as string;
                    if (string.IsNullOrEmpty(key)) continue;
                    int idx = GetOrAddIcon(_invIcons, _invIconMap, key);
                    if (idx >= 0 && it.ImageIndex != idx) it.ImageIndex = idx;
                }
            }
            catch { }
        }

        private void AskOverlayAi()
        {
            if (_overlayAiBusy) return;
            if (!AiClient.IsConfigured(_settings))
            {
                _overlayAiText = "ИИ не настроен — работают быстрые советы выше. Бесплатный ИИ: Ollama + gemma3:4b (см. настройки).";
                TryUpdateOverlay(LiveState());
                return;
            }
            _overlayAiBusy = true;
            _overlayAiAskedAt = DateTime.Now;
            _overlayAiText = "⏳ ИИ думает...";
            TryUpdateOverlay(LiveState());
            GsiState st = LiveState();
            string question = "Что мне делать прямо сейчас? Что купить дальше и на что смотреть в ближайшие 2–3 минуты?";
            string local = "";
            try { local = BuildLocalAdvice(st, question); } catch { }
            string prompt = BuildAdvicePrompt(st, question, local, true, true) +
                "\r\nВАЖНО: ответ должен быть очень коротким — максимум 3 пункта и не длиннее 280 символов, без markdown-разметки, чтобы поместиться в маленьком оверлее.";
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
                        _overlayAiBusy = false;
                        if (error != null)
                        {
                            _overlayAiText = "⚠ ИИ не ответил: " + AiClient.Truncate(error, 100);
                        }
                        else
                        {
                            string clean = CleanAiText(result).Trim();
                            _overlayAiText = AiClient.Truncate(clean, 320);
                        }
                        TryUpdateOverlay(LiveState());
                    });
                }
                catch { _overlayAiBusy = false; }
            });
        }

        private void UpdateOverlayContent(GsiState st)
        {
            if (_overlay == null || !_overlay.Visible) return;
            string title = "Dota 2 Помощник";
            string stats = "Ожидание данных из игры... Подключи GSI и зайди в матч.";
            string next = "";
            string componentsText = "";
            string countersTitle = "";
            string countersText = "";
            string nextIconKey = "";
            string nextItemName = "";
            string tips = "• Смотри на миникарту каждые 3–5 секунд\r\n• Не ходи в туман без вардов\r\n• После драки забирай волну или лагерь";
            Color accent = Color.FromArgb(90, 110, 150);

            if (st != null && st.HeroId > 0)
            {
                title = OpenDota.HeroDisplayName(st.HeroId) + (st.HeroLevel > 0 ? " · ур. " + st.HeroLevel : "");
                if (st.IsPlaying && st.ClockTime >= 0)
                {
                    double min = Math.Max(0.5, st.ClockTime / 60.0);
                    double lhmin = st.LastHits / min;
                    double d10 = st.Deaths / min * 10.0;
                    int diff = st.TeamName == "dire" ? st.DireScore - st.RadiantScore : st.RadiantScore - st.DireScore;
                    string diffStr = diff > 0 ? " (+" + diff + ")" : (diff < 0 ? " (" + diff + ")" : "");
                    accent = diff >= 0 ? Color.FromArgb(46, 160, 67) : Color.FromArgb(192, 57, 43);
                    stats = string.Format(CultureInfo.InvariantCulture,
                        "{0}{1}  ·  K/D/A {2}/{3}/{4}  ·  LH {5} ({6:0.0}/мин)  ·  золото {7}  ·  GPM {8}\r\nСчёт {9}:{10}{11}  ·  XPM {12}  ·  GPM-оценка: {13}",
                        FmtClock(st.ClockTime), st.Paused ? " (пауза)" : "", st.Kills, st.Deaths, st.Assists, st.LastHits, lhmin, st.Gold, st.Gpm,
                        st.RadiantScore, st.DireScore, diffStr, st.Xpm,
                        st.Gpm >= 550 ? "отлично" : (st.Gpm >= 400 ? "нормально" : "низковато"));

                    List<BuildItem> upcoming = GetMissingBuildCandidates(st);
                    BuildItem nextItem = upcoming.Count > 0 ? upcoming[0] : null;

                    if (nextItem != null && nextItem.PhaseOrder == 0 && TryBuildStartBuyOverlay(upcoming, out next, out componentsText, out nextItemName, out nextIconKey))
                    {
                        // Стартовый закуп (начало матча): весь набор на старт + что осталось докупить.
                        if (!string.IsNullOrEmpty(nextIconKey)) ItemImages.EnsureAsync(nextIconKey, OnItemIconReady);
                        foreach (BuildItem bi in upcoming)
                            if (bi != null && bi.PhaseOrder == 0 && !string.IsNullOrEmpty(bi.Key)) ItemImages.EnsureAsync(bi.Key, OnItemIconReady);
                    }
                    else
                    {
                        if (nextItem != null)
                        {
                            int need = Math.Max(0, nextItem.Cost - st.Gold);
                            string nextLabel = BuildItemLabel(nextItem);
                            if (need == 0) next = "Цель: " + nextLabel + " (" + nextItem.Cost + " зол.) — хватает, покупай!  ·  ориентир " + nextItem.TargetLabel;
                            else next = string.Format(CultureInfo.InvariantCulture, "Цель: {0} ({1} зол.) — не хватает {2} ≈ {3:0} мин  ·  ориентир {4}",
                                nextLabel, nextItem.Cost, need, need / Math.Max(150.0, st.Gpm), nextItem.TargetLabel);
                            if (upcoming.Count > 1)
                            {
                                string later = "";
                                for (int k = 1; k < upcoming.Count && k <= 2; k++)
                                {
                                    if (later.Length > 0) later += " → ";
                                    later += BuildItemLabel(upcoming[k]);
                                }
                                if (later.Length > 0) next += "\r\nДалее: " + later;
                            }
                        }
                        else if (st.HeroId == _buildHeroId && _buildItems.Count > 0)
                        {
                            next = "Все ключевые предметы билда собраны — ситуативные контр-предметы против врагов — в блоке «🛡 Контр-предметы» ниже";
                        }
                        if (nextItem != null)
                        {
                            nextItemName = BuildItemLabel(nextItem);
                            nextIconKey = nextItem.Key;
                            ItemImages.EnsureAsync(nextItem.Key, OnItemIconReady);
                            List<ItemInfo> missLeaves;
                            componentsText = BuildComponentsText(st, nextItem, out missLeaves);
                            foreach (ItemInfo ci in missLeaves)
                                if (ci != null && !string.IsNullOrEmpty(ci.Key)) ItemImages.EnsureAsync(ci.Key, OnItemIconReady);
                        }
                    }

                    List<string> t = new List<string>();
                    if (NeedsTpScroll(st)) t.Add("Нет ТП — купи Town Portal Scroll (50 зол.) или докупи, если кончился.");
                    string enemyCdTip = GetEnemyCooldownTip();
                    if (enemyCdTip.Length > 0) t.Add(enemyCdTip);
                    t.Add(BuildFarmZoneAdvice(st));
                    if (d10 > 2.2 || diff <= -6) t.Add("Ты один — не выходи за реку и в туман без варда и ТП, фарми ближе к своей вышке.");
                    if (st.HeroMaxHealth > 0 && st.HeroHealth < st.HeroMaxHealth * 0.35) t.Add("HP ниже 35% — отойди на реген, не лезь в драку.");
                    if (min >= 4 && lhmin < 3.5) t.Add(string.Format(CultureInfo.InvariantCulture, "Фарм низкий ({0:0.0} LH/мин) — добивай волну/лес между событиями.", lhmin));
                    if (nextItem != null && nextItem.TargetMin > 0 && min > nextItem.TargetMin + 2) t.Add("Тайминг «" + nextItem.Name + "» уже прошёл — добери золото и купи предмет.");
                    if (diff <= -6) t.Add("Вы отстаёте: играйте от обороны, ловите врагов по одному, фармите безопасные линии.");
                    else if (diff >= 6) t.Add("Вы ведёте: после выигранной драки сразу забирайте башни/Рошана.");
                    string enemyShort = EnemyCountersShort();
                    if (enemyShort.Length > 0) t.Add("Против врагов из драфта: " + enemyShort + ".");
                    if (st.ClockTime >= 22 * 60) t.Add("Поздняя игра: держитесь группой, варды перед дракой, BKB/сейвы, после драки — объекты.");

                    string joined = "";
                    for (int i = 0; i < t.Count && i < 4; i++)
                    {
                        if (i > 0) joined += "\r\n";
                        joined += "• " + t[i];
                    }
                    tips = joined;
                }
                else if (st.IsMainMenu)
                {
                    stats = "Dota 2 запущена, матч не идёт — оверлей ждёт начала игры.";
                    tips = "• Билд и тайминги героя — на вкладке «Герой и билд»\r\n• Вопросы по игре — на вкладке «Что делать?»";
                }
                else
                {
                    stats = "Игра ещё не началась (" + (st.GameState.Length > 0 ? st.GameState.Replace("DOTA_GAMERULES_STATE_", "") : "ожидание") + ")";
                    tips = "• Можно заранее посмотреть билд и стартовый закуп на вкладке «Герой и билд»";
                }
            }
            // Отдельная ветка оверлея: «По ситуации» — контр-предметы против врагов + предметы, которые герой иногда собирает
            if (_settings.OverlayShowCounters)
            {
                string cLine = "";
                string titlePart = "";
                string sitLine = "";
                if (_enemyHeroIds != null && _enemyHeroIds.Count > 0)
                {
                    try
                    {
                        List<CounterSuggestion> cs = CounterItems.Suggest(new List<int>(_enemyHeroIds),
                            _buildPosition > 0 ? _buildPosition : _settings.PreferredPosition,
                            delegate(int id) { return IsItemOwnedEx(CurrentOwnedSet(st), id); });
                        if (cs != null && cs.Count > 0)
                        {
                            titlePart = CounterItems.OverlayTitle(_enemyHeroIds);
                            cLine = CounterItems.OverlayText(cs, 3);
                        }
                    }
                    catch { }
                }
                if (_buildSituational != null && _buildSituational.Count > 0)
                    sitLine = SituationalItems.OverlayLine(_buildSituational, 3);
                if (cLine.Length > 0)
                {
                    countersTitle = titlePart;
                    countersText = cLine + (sitLine.Length > 0 ? "\r\n🎒 Иногда берут: " + sitLine : "");
                }
                else if (sitLine.Length > 0)
                {
                    countersTitle = "🎒 По ситуации (герой иногда собирает):";
                    countersText = sitLine;
                }
            }
            string evText = (DateTime.Now - _lastEventAt).TotalSeconds <= 10 ? _lastEventText : "";
            _overlay.SetContent(title, evText, stats, next, componentsText, tips, accent, _overlayAiText, _screenAiText);
            _overlay.SetCounters(countersTitle, countersText);
            _overlay.SetNextIcon(nextIconKey);
            _overlay.SetBuyText(nextItemName);
            if (_overlayBar != null) _overlayBar.SetBuyText(nextItemName);
        }

        // ============================ НАСТРОЙКИ И СЕРВИС ============================

        // ============================ ГОЛОСА ОЗВУЧКИ ============================

        private void OnVoicesClick()
        {
            try
            {
                using (VoiceManagerForm vf = new VoiceManagerForm(_settings))
                {
                    vf.ShowDialog(this);
                }
                try { VoiceService.SetVoice(_settings.VoiceName); VoiceService.Reset(); } catch { }
                SetFoot("Голос: " + VoiceService.StatusText);
                if (_overlay != null && _overlay.Visible) TryUpdateOverlay(LiveState());
            }
            catch (Exception ex)
            {
                SetFoot("Не удалось открыть окно голосов: " + ex.Message);
            }
        }

        // ============================ ОБНОВЛЕНИЯ С GITHUB ============================

        private void OnUpdateClick()
        {
            try
            {
                using (UpdateForm uf = new UpdateForm(true))
                {
                    uf.CheckCompleted += delegate(UpdateCheckResult res)
                    {
                        try { if (res != null && res.Ok) ApplyUpdateCheckResult(res, false); } catch { }
                    };
                    uf.ShowDialog(this);
                }
            }
            catch (Exception ex)
            {
                SetFoot("Не удалось открыть окно обновлений: " + ex.Message);
            }
            CheckUpdatesAsync(false);
        }

        private void CheckUpdatesAsync(bool manual)
        {
            if (_updateBusy) return;
            _updateBusy = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                UpdateCheckResult res = UpdateService.CheckLatest(AppInfo.Version, 12000);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _updateBusy = false;
                        ApplyUpdateCheckResult(res, manual);
                    });
                }
                catch { _updateBusy = false; }
            });
        }

        private void ApplyUpdateCheckResult(UpdateCheckResult res, bool manual)
        {
            try
            {
                if (btnUpdate == null) return;
                if (res == null || !res.Ok)
                {
                    btnUpdate.Text = "↻ Обновления";
                    btnUpdate.BackColor = Color.FromArgb(48, 58, 84);
                    if (manual) SetFoot("Не удалось проверить обновления (нужен интернет)");
                    return;
                }
                if (res.UpdateAvailable && res.Latest != null)
                {
                    string tag = res.Latest.Tag;
                    btnUpdate.Text = "⬆ Обновить " + tag;
                    btnUpdate.BackColor = Color.FromArgb(230, 126, 34);
                    SetFoot("Доступно обновление " + tag + " (у тебя " + AppInfo.VersionLabel + ") — нажми «⬆ Обновить " + tag + "»");
                    if (!manual && _settings != null && _settings.LastUpdateNotified != tag)
                    {
                        _settings.LastUpdateNotified = tag;
                        _settings.Save();
                        if (_settings.TrayNotifications && _tray != null)
                        {
                            try
                            {
                                _tray.ShowBalloonTip(8000, "Доступно обновление Dota 2 Помощник " + tag,
                                    "Нажми «⬆ Обновить " + tag + "» в окне программы или «↻ Проверить обновления» в трее — обновление установится само.",
                                    ToolTipIcon.Info);
                            }
                            catch { }
                        }
                    }
                }
                else
                {
                    btnUpdate.Text = "↻ Обновления";
                    btnUpdate.BackColor = Color.FromArgb(48, 58, 84);
                    if (manual) SetFoot("Установлена последняя версия: " + AppInfo.VersionLabel);
                }
            }
            catch { }
        }

        private void OnSettingsClick()
        {
            string oldCorner = _settings.OverlayPosition;
            string oldSource = _settings.BuildSource ?? "opendota";
            using (SettingsForm sf = new SettingsForm(_settings))
            {
                if (sf.ShowDialog(this) == DialogResult.OK)
                {
                    if (oldCorner != _settings.OverlayPosition) _settings.OverlayUseCustomPos = false;
                    _settings.Save();
                    if (_monitoring)
                    {
                        int sec = EffectiveCheckSeconds();
                        _timer.Interval = sec * 1000;
                        SetStatus("● Мониторинг включён", string.Format("Проверка каждые {0} с · Ctrl+Shift+D — проверить сразу", sec));
                    }
                    SetFoot("Настройки сохранены");
                    CheckAiAsync(false);
                    if (!string.Equals(oldSource, _settings.BuildSource, StringComparison.OrdinalIgnoreCase))
                    {
                        SetBuildSourceCombo();
                        int heroId = _buildHeroId;
                        if (heroId <= 0)
                        {
                            HeroComboItem it = cboHero.SelectedItem as HeroComboItem;
                            if (it != null) heroId = it.Id;
                        }
                        if (heroId > 0) LoadBuild(heroId, false);
                    }
                    try { UpdateCounterItemsText(); } catch { }
                    if (_overlay != null && _overlay.Visible)
                    {
                        ApplyOverlaySettings();
                        TryUpdateOverlay(LiveState());
                    }
                    ApplyCooldownPanelLookAndPosition();
                    try { UpdateInvokerCooldownTrayText(); } catch { }
                    try { UpdateCooldownPanel(LiveState()); } catch { }
                    try { UpdateInvokerCooldownPanel(LiveState()); } catch { }
                    try { UpdateLotusControllerPanel(LiveState()); } catch { }
                    try { UpdateRuneTrackerPanel(LiveState()); } catch { }
                    try { UpdateLastHitTrainingPanel(LiveState()); } catch { }
                }
            }
        }

        private void SetStatus(string title, string sub)
        {
            lblStatus.Text = title;
            lblSub.Text = sub ?? "";
        }

        private void SetFoot(string text)
        {
            lblFoot.Text = text;
        }

        private void CopyToClipboard(string text)
        {
            if (text == null) text = "";
            for (int i = 0; i < 3; i++)
            {
                try { Clipboard.SetText(text); return; }
                catch { Thread.Sleep(80); }
            }
            SetFoot("Не удалось скопировать в буфер обмена");
        }

        private static string ToCrlf(string s)
        {
            if (s == null) return "";
            return s.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
        }

        /// <summary>Убирает markdown-разметку из ответа ИИ, чтобы текст аккуратно выглядел в обычном поле.</summary>
        private static string CleanAiText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.Replace("\r\n", "\n");
            t = Regex.Replace(t, "^\\s{0,3}#{1,6}\\s*", "", RegexOptions.Multiline);
            t = t.Replace("**", "");
            t = t.Replace("__", "");
            t = t.Replace("`", "");
            return t;
        }
    }
}
