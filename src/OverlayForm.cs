using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Полупрозрачное окно-оверлей поверх игры.
    /// Обычный режим: не забирает фокус (WS_EX_NOACTIVATE) и пропускает клики мыши (WS_EX_TRANSPARENT).
    /// Режим настройки (SetInteractive(true)): клики проходят, окно можно перетаскивать мышью,
    /// появляется панель с кнопками «✅ Я купил: …» и «✓ Готово».
    /// Поддерживает масштаб, прозрачность, выбор отображаемых блоков и два вида (полный / только сборка).
    /// </summary>
    public class OverlayForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private const float BASE_WIDTH = 452f;
        private const float BASE_TIPS = 120f;
        private const float BASE_PAD_BOTTOM = 8f;

        // 0 title, 1 event, 2 stats, 3 next, 4 components, 5 countersTitle, 6 counters, 7 tips (percent), 8 aiTitle, 9 ai, 10 scrTitle, 11 scr, 12 toolbar
        private static readonly float[] RowBase = new float[] { 26f, 22f, 38f, 60f, 40f, 20f, 78f, 0f, 20f, 72f, 20f, 54f, 44f };

        private float _scale = 1f;
        private bool _buildOnly = false;
        private bool _interactive = false;
        private bool _showTips = true;
        private bool _showAi = true;
        private bool _showScreenAi = true;
        private bool _showCounters = true;
        private bool _hasCounters = false;

        private Panel root;
        private Panel pnlAccent;
        private TableLayoutPanel table;
        private TableLayoutPanel pNextRow;
        private Label lblTitle;
        private Label lblEvent;
        private Label lblStats;
        private Label lblNext;
        private Label lblComponents;
        private Label lblCountersTitle;
        private Label lblCounters;
        private Label lblTips;
        private Label lblAiTitle;
        private Label lblAi;
        private Label lblScreenAiTitle;
        private Label lblScreenAi;
        private PictureBox picNext;
        private FlowLayoutPanel flpInteractive;
        private Button btnBuy;
        private Button btnDone;
        private Label lblDragHint;
        private Image _nextImg = null;
        private string _nextIconKey = null;
        private string _cTitle = null, _cEvent = null, _cStats = null, _cNext = null, _cComponents = null, _cTips = null, _cAi = null, _cScreenAi = null;
        private Color _cAccent = Color.Empty;
        private string _lastCountersTitle = null, _lastCountersText = null;

        private readonly List<Control> _fontControls = new List<Control>();
        private readonly List<float> _fontSizes = new List<float>();
        private readonly List<FontStyle> _fontStyles = new List<FontStyle>();
        private readonly List<Font> _currentFonts = new List<Font>();
        private float _fontsAppliedScale = 1f;

        /// <summary>Нажата кнопка «✅ Я купил: …» (отметить текущий следующий предмет купленным).</summary>
        public event Action BuyClicked;
        /// <summary>Нажата кнопка «✓ Готово» — выйти из режима настройки оверлея.</summary>
        public event Action DoneClicked;
        /// <summary>Пользователь перетащил оверлей мышью (нужно сохранить новую позицию).</summary>
        public event Action MovedByUser;

        public bool IsInteractive { get { return _interactive; } }

        public OverlayForm()
        {
            Text = "Dota 2 Помощник — оверлей";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(16, 20, 30);
            Opacity = 0.86;
            Size = new Size(452, 468);
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.None;

            root = new Panel();
            root.Dock = DockStyle.Fill;
            root.BackColor = Color.FromArgb(16, 20, 30);
            root.Padding = new Padding(12, 0, 12, 8);

            pnlAccent = new Panel();
            pnlAccent.Dock = DockStyle.Top;
            pnlAccent.Height = 4;
            pnlAccent.BackColor = Color.FromArgb(90, 110, 150);

            table = new TableLayoutPanel();
            table.Dock = DockStyle.Fill;
            table.ColumnCount = 1;
            table.RowCount = 13;
            table.BackColor = Color.FromArgb(16, 20, 30);
            for (int i = 0; i < 13; i++) table.RowStyles.Add(new RowStyle(SizeType.Absolute, RowBase[i]));
            table.RowStyles[7] = new RowStyle(SizeType.Percent, 100);

            lblTitle = MakeLabel(12.5f, FontStyle.Bold, Color.White, ContentAlignment.MiddleLeft, true);
            lblTitle.AutoEllipsis = true;
            lblTitle.Margin = new Padding(0, 3, 0, 0);
            lblTitle.Text = "Dota 2 Помощник";

            lblEvent = MakeLabel(9.5f, FontStyle.Bold, Color.FromArgb(255, 196, 84), ContentAlignment.MiddleLeft, true);
            lblEvent.AutoEllipsis = true;

            lblStats = MakeLabel(9f, FontStyle.Regular, Color.FromArgb(202, 210, 228), ContentAlignment.TopLeft, true);
            lblStats.Text = "Ожидание данных из игры...";

            lblNext = MakeLabel(9.5f, FontStyle.Bold, Color.FromArgb(255, 214, 102), ContentAlignment.TopLeft, true);
            lblNext.Text = "";

            lblComponents = MakeLabel(9f, FontStyle.Regular, Color.FromArgb(190, 230, 200), ContentAlignment.TopLeft, true);
            lblComponents.Text = "";

            lblCountersTitle = MakeLabel(8.5f, FontStyle.Bold, Color.FromArgb(255, 190, 120), ContentAlignment.BottomLeft, true);
            lblCountersTitle.Text = "";
            lblCountersTitle.Visible = false;

            lblCounters = MakeLabel(9f, FontStyle.Regular, Color.FromArgb(255, 232, 200), ContentAlignment.TopLeft, true);
            lblCounters.Text = "";
            lblCounters.Visible = false;

            lblTips = MakeLabel(9.5f, FontStyle.Regular, Color.FromArgb(240, 243, 250), ContentAlignment.TopLeft, true);
            lblTips.Margin = new Padding(0, 2, 0, 2);
            lblTips.Text = "";

            lblAiTitle = MakeLabel(8.5f, FontStyle.Bold, Color.FromArgb(140, 195, 255), ContentAlignment.MiddleLeft, true);
            lblAiTitle.Text = "Совет ИИ (Ctrl+Shift+A — спросить сейчас):";

            lblAi = MakeLabel(9f, FontStyle.Regular, Color.FromArgb(225, 232, 245), ContentAlignment.TopLeft, true);
            lblAi.Text = "";

            lblScreenAiTitle = MakeLabel(8.5f, FontStyle.Bold, Color.FromArgb(150, 230, 200), ContentAlignment.MiddleLeft, true);
            lblScreenAiTitle.Text = "ИИ-взгляд на экран (Ctrl+Shift+Q — посмотреть сейчас):";

            lblScreenAi = MakeLabel(9f, FontStyle.Regular, Color.FromArgb(225, 232, 245), ContentAlignment.TopLeft, true);
            lblScreenAi.Text = "";

            // строка цели покупки: иконка предмета + текст
            pNextRow = new TableLayoutPanel();
            pNextRow.Dock = DockStyle.Fill;
            pNextRow.ColumnCount = 2;
            pNextRow.RowCount = 1;
            pNextRow.BackColor = Color.Transparent;
            pNextRow.Margin = new Padding(0);
            pNextRow.Padding = new Padding(0);
            pNextRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
            pNextRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pNextRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            picNext = new PictureBox();
            picNext.Dock = DockStyle.Fill;
            picNext.SizeMode = PictureBoxSizeMode.Zoom;
            picNext.BackColor = Color.Transparent;
            picNext.Margin = new Padding(0, 3, 8, 3);
            picNext.Visible = false;
            pNextRow.Controls.Add(picNext, 0, 0);
            pNextRow.Controls.Add(lblNext, 1, 0);

            // интерактивная панель (видна только в режиме настройки оверлея)
            flpInteractive = new FlowLayoutPanel();
            flpInteractive.Dock = DockStyle.Fill;
            flpInteractive.WrapContents = false;
            flpInteractive.AutoScroll = false;
            flpInteractive.BackColor = Color.FromArgb(24, 30, 44);
            flpInteractive.Padding = new Padding(4, 4, 4, 2);
            flpInteractive.Margin = new Padding(0, 4, 0, 0);
            flpInteractive.Visible = false;

            btnBuy = new Button();
            btnBuy.Text = "✅ Я купил: —";
            btnBuy.AutoSize = true;
            btnBuy.Height = 30;
            btnBuy.FlatStyle = FlatStyle.Flat;
            btnBuy.FlatAppearance.BorderColor = Color.FromArgb(46, 160, 67);
            btnBuy.BackColor = Color.FromArgb(46, 130, 66);
            btnBuy.ForeColor = Color.White;
            btnBuy.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnBuy.Cursor = Cursors.Hand;
            btnBuy.Margin = new Padding(0, 0, 6, 0);
            btnBuy.Padding = new Padding(4, 1, 4, 1);
            btnBuy.Click += delegate { if (BuyClicked != null) { try { BuyClicked(); } catch { } } };

            btnDone = new Button();
            btnDone.Text = "✓ Готово";
            btnDone.AutoSize = true;
            btnDone.Height = 30;
            btnDone.FlatStyle = FlatStyle.Flat;
            btnDone.FlatAppearance.BorderColor = Color.FromArgb(110, 130, 170);
            btnDone.BackColor = Color.FromArgb(55, 66, 92);
            btnDone.ForeColor = Color.White;
            btnDone.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnDone.Cursor = Cursors.Hand;
            btnDone.Margin = new Padding(0, 0, 6, 0);
            btnDone.Padding = new Padding(4, 1, 4, 1);
            btnDone.Click += delegate { if (DoneClicked != null) { try { DoneClicked(); } catch { } } };

            lblDragHint = new Label();
            lblDragHint.Text = "↔ Перетащи мышью";
            lblDragHint.AutoSize = true;
            lblDragHint.ForeColor = Color.FromArgb(170, 182, 205);
            lblDragHint.Margin = new Padding(2, 7, 0, 0);
            RegisterFont(lblDragHint, 8.5f, FontStyle.Regular);

            flpInteractive.Controls.Add(btnBuy);
            flpInteractive.Controls.Add(btnDone);
            flpInteractive.Controls.Add(lblDragHint);

            table.Controls.Add(lblTitle, 0, 0);
            table.Controls.Add(lblEvent, 0, 1);
            table.Controls.Add(lblStats, 0, 2);
            table.Controls.Add(pNextRow, 0, 3);
            table.Controls.Add(lblComponents, 0, 4);
            table.Controls.Add(lblCountersTitle, 0, 5);
            table.Controls.Add(lblCounters, 0, 6);
            table.Controls.Add(lblTips, 0, 7);
            table.Controls.Add(lblAiTitle, 0, 8);
            table.Controls.Add(lblAi, 0, 9);
            table.Controls.Add(lblScreenAiTitle, 0, 10);
            table.Controls.Add(lblScreenAi, 0, 11);
            table.Controls.Add(flpInteractive, 0, 12);

            root.Controls.Add(table);
            root.Controls.Add(pnlAccent);
            Controls.Add(root);
            LayoutRows();
        }

        private Label MakeLabel(float size, FontStyle style, Color color, ContentAlignment align, bool fill)
        {
            Label l = new Label();
            if (fill) l.Dock = DockStyle.Fill;
            l.AutoSize = false;
            l.AutoEllipsis = false;
            l.ForeColor = color;
            l.TextAlign = align;
            l.Margin = new Padding(0);
            RegisterFont(l, size, style);
            return l;
        }

        private void RegisterFont(Control c, float size, FontStyle style)
        {
            _fontControls.Add(c);
            _fontSizes.Add(size);
            _fontStyles.Add(style);
            Font f = new Font("Segoe UI", Math.Max(6f, size), style);
            c.Font = f;
            _currentFonts.Add(f);
        }

        private void ApplyFonts()
        {
            // Пересоздаём шрифты только при реальном изменении масштаба: LayoutRows() вызывается
            // часто (смена блоков/настроек), и без этой проверки шрифты пересоздавались бы вхолостую.
            if (Math.Abs(_fontsAppliedScale - _scale) < 0.0005f && _currentFonts.Count == _fontControls.Count) return;
            for (int i = 0; i < _fontControls.Count; i++)
            {
                try
                {
                    Font old = i < _currentFonts.Count ? _currentFonts[i] : null;
                    Font nf = new Font("Segoe UI", Math.Max(6f, _fontSizes[i] * _scale), _fontStyles[i]);
                    _fontControls[i].Font = nf;
                    if (i < _currentFonts.Count) _currentFonts[i] = nf; else _currentFonts.Add(nf);
                    // Старый шрифт больше не используется контролом — освобождаем GDI+-объект сразу,
                    // не дожидаясь финализатора GC.
                    if (old != null) { try { old.Dispose(); } catch { } }
                }
                catch { }
            }
            _fontsAppliedScale = _scale;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                for (int i = 0; i < _currentFonts.Count; i++)
                {
                    try { if (_currentFonts[i] != null) _currentFonts[i].Dispose(); } catch { }
                }
                _currentFonts.Clear();
                if (_nextImg != null)
                {
                    try { if (picNext != null) picNext.Image = null; } catch { }
                    try { _nextImg.Dispose(); } catch { }
                    _nextImg = null;
                }
            }
            base.Dispose(disposing);
        }

        /// <summary>Пересчитать высоты строк, видимость блоков и размеры окна под текущие настройки.</summary>
        private void LayoutRows()
        {
            float s = _scale;
            bool full = !_buildOnly;
            bool visStats = full;
            bool visTips = full && _showTips;
            bool visAi = full && _showAi;
            bool visScr = full && _showScreenAi;
            bool visTools = _interactive;
            bool visCounters = _showCounters && _hasCounters;

            lblStats.Visible = visStats;
            lblCountersTitle.Visible = visCounters;
            lblCounters.Visible = visCounters;
            lblTips.Visible = visTips;
            lblAiTitle.Visible = visAi;
            lblAi.Visible = visAi;
            lblScreenAiTitle.Visible = visScr;
            lblScreenAi.Visible = visScr;
            flpInteractive.Visible = visTools;

            table.SuspendLayout();
            table.RowStyles.Clear();
            float fixedSum = 0;
            for (int i = 0; i < 13; i++)
            {
                if (i == 7)
                {
                    table.RowStyles.Add(visTips ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, 0));
                    continue;
                }
                bool vis = true;
                switch (i)
                {
                    case 2: vis = visStats; break;
                    case 5: case 6: vis = visCounters; break;
                    case 8: case 9: vis = visAi; break;
                    case 10: case 11: vis = visScr; break;
                    case 12: vis = visTools; break;
                }
                float h = vis ? RowBase[i] * s : 0;
                table.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
                fixedSum += h;
            }
            float tipsH = visTips ? BASE_TIPS * s : 0;
            float padBottom = BASE_PAD_BOTTOM * s;
            root.Padding = new Padding((int)Math.Round(12 * s), 0, (int)Math.Round(12 * s), (int)Math.Round(padBottom));
            int newW = (int)Math.Round(BASE_WIDTH * s);
            int newH = (int)Math.Round(4 + padBottom + fixedSum + tipsH);
            if (newW < 200) newW = 200;
            if (newH < 60) newH = 60;
            Size = new Size(newW, newH);
            try
            {
                pNextRow.ColumnStyles[0].Width = (float)Math.Round(56 * s);
                picNext.Margin = new Padding(0, (int)Math.Round(3 * s), (int)Math.Round(8 * s), (int)Math.Round(3 * s));
                lblTitle.Margin = new Padding(0, (int)Math.Round(3 * s), 0, 0);
                lblTips.Margin = new Padding(0, (int)Math.Round(2 * s), 0, (int)Math.Round(2 * s));
                flpInteractive.Margin = new Padding(0, (int)Math.Round(4 * s), 0, 0);
                flpInteractive.Padding = new Padding((int)Math.Round(4 * s), (int)Math.Round(4 * s), (int)Math.Round(4 * s), (int)Math.Round(2 * s));
                btnBuy.Margin = new Padding(0, 0, (int)Math.Round(6 * s), 0);
                btnDone.Margin = new Padding(0, 0, (int)Math.Round(6 * s), 0);
            }
            catch { }
            ApplyFonts();
            table.ResumeLayout(true);
        }

        /// <summary>Применить пользовательские настройки оверлея (масштаб, прозрачность, блоки, режим).</summary>
        public void ApplySettings(float scale, int opacityPercent, bool showTips, bool showAi, bool showScreenAi, bool buildOnly, bool showCounters = true)
        {
            if (scale < 0.5f) scale = 0.5f;
            if (scale > 2.0f) scale = 2.0f;
            if (opacityPercent < 20) opacityPercent = 20;
            if (opacityPercent > 100) opacityPercent = 100;
            _scale = scale;
            try { Opacity = opacityPercent / 100.0; } catch { }
            _showTips = showTips;
            _showAi = showAi;
            _showScreenAi = showScreenAi;
            _buildOnly = buildOnly;
            _showCounters = showCounters;
            LayoutRows();
        }

        /// <summary>
        /// Отдельная ветка оверлея: контр- и ситуативные предметы против вражеских пиков.
        /// Пустой text скрывает блок; при появлении/исчезновении блок пересчитывает высоту окна.
        /// </summary>
        public void SetCounters(string title, string text)
        {
            string t = title ?? "";
            string x = text ?? "";
            bool has = !string.IsNullOrEmpty(x);
            bool changed = has != _hasCounters;
            if (!changed && _lastCountersTitle == t && _lastCountersText == x) return;
            _lastCountersTitle = t;
            _lastCountersText = x;
            _hasCounters = has;
            lblCountersTitle.Text = t;
            lblCounters.Text = x;
            if (changed) LayoutRows();
            else
            {
                bool vis = _showCounters && _hasCounters;
                lblCountersTitle.Visible = vis;
                lblCounters.Visible = vis;
            }
        }

        public bool HasCounters { get { return _hasCounters; } }
        public string CountersText { get { return lblCounters != null ? lblCounters.Text : ""; } }

        /// <summary>Совместимость: компактный режим «только сборка».</summary>
        public void SetBuildOnly(bool buildOnly)
        {
            if (_buildOnly == buildOnly) return;
            _buildOnly = buildOnly;
            LayoutRows();
        }

        protected override bool ShowWithoutActivation { get { return !_interactive; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyExStyle();
        }

        private void ApplyExStyle()
        {
            try
            {
                if (!IsHandleCreated) return;
                int ex = GetWindowLong(Handle, GWL_EXSTYLE);
                if (_interactive)
                {
                    ex &= ~WS_EX_NOACTIVATE;
                    ex &= ~WS_EX_TRANSPARENT;
                }
                else
                {
                    ex |= WS_EX_NOACTIVATE;
                    ex |= WS_EX_TRANSPARENT;
                }
                SetWindowLong(Handle, GWL_EXSTYLE, ex);
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            }
            catch { }
        }

        /// <summary>Включить/выключить режим настройки: окно становится кликабельным и перетаскиваемым мышью.</summary>
        public void SetInteractive(bool on)
        {
            if (_interactive == on) return;
            _interactive = on;
            ApplyExStyle();
            LayoutRows();
            if (on)
            {
                try { Activate(); } catch { }
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (_interactive)
            {
                if (m.Msg == 0x0084 /* WM_NCHITTEST */)
                {
                    base.WndProc(ref m);
                    if (m.Result.ToInt32() == 1 /* HTCLIENT */) m.Result = (IntPtr)2 /* HTCAPTION: перетаскивание за любую свободную область */;
                    return;
                }
                if (m.Msg == 0x0232 /* WM_EXITSIZEMOVE */)
                {
                    if (MovedByUser != null) { try { MovedByUser(); } catch { } }
                }
            }
            base.WndProc(ref m);
        }

        public void SetContent(string title, string eventText, string stats, string next, string components, string tips, Color accent, string aiText, string screenAiText)
        {
            string t = title ?? "";
            string ev = eventText ?? "";
            string st = stats ?? "";
            string nx = next ?? "";
            string co = components ?? "";
            string tp = tips ?? "";
            string ai = !string.IsNullOrEmpty(aiText) ? aiText : "Пока нет совета ИИ. Нажми Ctrl+Shift+A во время игры — ИИ подскажет, что делать прямо сейчас.";
            string scr = !string.IsNullOrEmpty(screenAiText) ? screenAiText : "Нажми Ctrl+Shift+Q — ИИ посмотрит на экран игры и подскажет, что происходит и что делать.";
            // UpdateOverlayContent вызывается раз в секунду: не трогаем 9 меток и не перерисовываем оверлей, если текст тот же.
            if (_cTitle == t && _cEvent == ev && _cStats == st && _cNext == nx && _cComponents == co &&
                _cTips == tp && _cAi == ai && _cScreenAi == scr && _cAccent == accent) return;
            _cTitle = t; _cEvent = ev; _cStats = st; _cNext = nx; _cComponents = co;
            _cTips = tp; _cAi = ai; _cScreenAi = scr; _cAccent = accent;
            lblTitle.Text = t;
            lblEvent.Text = ev;
            lblStats.Text = st;
            lblNext.Text = nx;
            lblComponents.Text = co;
            lblTips.Text = tp;
            lblAi.Text = ai;
            lblScreenAi.Text = scr;
            pnlAccent.BackColor = accent;
        }

        /// <summary>Текст кнопки «✅ Я купил: <следующий предмет>».</summary>
        public void SetBuyText(string nextName)
        {
            try
            {
                if (btnBuy == null) return;
                if (!string.IsNullOrEmpty(nextName))
                {
                    btnBuy.Text = "✅ Я купил: " + (nextName.Length > 20 ? nextName.Substring(0, 20) + "…" : nextName);
                    btnBuy.Enabled = true;
                }
                else
                {
                    btnBuy.Text = "✅ Все предметы куплены";
                    btnBuy.Enabled = false;
                }
            }
            catch { }
        }

        /// <summary>Показывает иконку следующего предмета (из кэша cache\items_img). Пустой ключ — скрыть иконку.</summary>
        public void SetNextIcon(string key)
        {
            try
            {
                key = key ?? "";
                // Та же иконка уже загружена — не читаем PNG с диска на каждом тике обновления оверлея.
                if (key == _nextIconKey && (key.Length == 0 || _nextImg != null)) return;
                Image img = string.IsNullOrEmpty(key) ? null : ItemImages.GetCached(key);
                _nextIconKey = key;
                if (_nextImg != null)
                {
                    picNext.Image = null;
                    _nextImg.Dispose();
                    _nextImg = null;
                }
                _nextImg = img;
                picNext.Image = img;
                picNext.Visible = img != null;
            }
            catch { }
        }

        public void SetCorner(string corner, Rectangle screen)
        {
            const int margin = 14;
            int x, y;
            if (corner == "top-left") { x = screen.Left + margin; y = screen.Top + margin; }
            else if (corner == "bottom-left") { x = screen.Left + margin; y = screen.Bottom - Height - margin; }
            else if (corner == "bottom-right") { x = screen.Right - Width - margin; y = screen.Bottom - Height - margin; }
            else { x = screen.Right - Width - margin; y = screen.Top + margin; }
            Location = new Point(x, y);
        }

        public void KeepOnTop()
        {
            try
            {
                if (IsHandleCreated) SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
            }
            catch { }
        }
    }
}
