using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Полупрозрачное окно-оверлей поверх игры. Не забирает фокус (WS_EX_NOACTIVATE),
    /// не появляется на панели задач (WS_EX_TOOLWINDOW) и пропускает клики мыши (WS_EX_TRANSPARENT).
    /// Два режима: полный (герой, статистика, сборка, советы, ИИ) и компактный «только сборка».
    /// </summary>
    public class OverlayForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;

        private const int FULL_HEIGHT = 468;
        private const int BUILD_HEIGHT = 168;
        private const int ROW_STATS = 2;
        private const int ROW_TIPS = 5;
        private const int ROW_AI_TITLE = 6;
        private const int ROW_AI = 7;
        private const int ROW_SCR_TITLE = 8;
        private const int ROW_SCR = 9;

        private Panel pnlAccent;
        private TableLayoutPanel table;
        private Label lblTitle;
        private Label lblEvent;
        private Label lblStats;
        private Label lblNext;
        private Label lblComponents;
        private Label lblTips;
        private Label lblAiTitle;
        private Label lblAi;
        private Label lblScreenAiTitle;
        private Label lblScreenAi;
        private PictureBox picNext;
        private Image _nextImg = null;
        private bool _buildOnly = false;

        public OverlayForm()
        {
            Text = "Dota 2 Помощник — оверлей";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(16, 20, 30);
            Opacity = 0.86;
            Size = new Size(452, FULL_HEIGHT);
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.None;

            Panel root = new Panel();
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
            table.RowCount = 10;
            table.BackColor = Color.FromArgb(16, 20, 30);
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));   // 0 title
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));   // 1 event
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));   // 2 stats
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));   // 3 next (goal + icon)
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));   // 4 components
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // 5 tips
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));   // 6 ai title
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));   // 7 ai text
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));   // 8 screen ai title
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));   // 9 screen ai text

            lblTitle = MakeLabel(12.5f, FontStyle.Bold, Color.White, ContentAlignment.MiddleLeft);
            lblTitle.Margin = new Padding(0, 4, 0, 0);
            lblTitle.Text = "Dota 2 Помощник";

            lblEvent = MakeLabel(9.5f, FontStyle.Bold, Color.FromArgb(255, 196, 84), ContentAlignment.MiddleLeft);
            lblEvent.AutoEllipsis = true;

            lblStats = MakeLabel(9f, FontStyle.Regular, Color.FromArgb(202, 210, 228), ContentAlignment.TopLeft);
            lblStats.Text = "Ожидание данных из игры...";

            lblNext = MakeLabel(9.5f, FontStyle.Bold, Color.FromArgb(255, 214, 102), ContentAlignment.TopLeft);
            lblNext.Text = "";

            lblComponents = MakeLabel(9f, FontStyle.Regular, Color.FromArgb(190, 230, 200), ContentAlignment.TopLeft);
            lblComponents.Text = "";

            lblTips = MakeLabel(9.5f, FontStyle.Regular, Color.FromArgb(240, 243, 250), ContentAlignment.TopLeft);
            lblTips.Margin = new Padding(0, 2, 0, 2);
            lblTips.Text = "";

            lblAiTitle = MakeLabel(8.5f, FontStyle.Bold, Color.FromArgb(140, 195, 255), ContentAlignment.MiddleLeft);
            lblAiTitle.Text = "Совет ИИ (Ctrl+Shift+A — спросить сейчас):";

            lblAi = MakeLabel(9f, FontStyle.Regular, Color.FromArgb(225, 232, 245), ContentAlignment.TopLeft);
            lblAi.Text = "";

            lblScreenAiTitle = MakeLabel(8.5f, FontStyle.Bold, Color.FromArgb(150, 230, 200), ContentAlignment.MiddleLeft);
            lblScreenAiTitle.Text = "ИИ-взгляд на экран (Ctrl+Shift+Q — посмотреть сейчас):";

            lblScreenAi = MakeLabel(9f, FontStyle.Regular, Color.FromArgb(225, 232, 245), ContentAlignment.TopLeft);
            lblScreenAi.Text = "";

            // строка цели покупки: иконка предмета + текст
            TableLayoutPanel pNextRow = new TableLayoutPanel();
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

            table.Controls.Add(lblTitle, 0, 0);
            table.Controls.Add(lblEvent, 0, 1);
            table.Controls.Add(lblStats, 0, 2);
            table.Controls.Add(pNextRow, 0, 3);
            table.Controls.Add(lblComponents, 0, 4);
            table.Controls.Add(lblTips, 0, 5);
            table.Controls.Add(lblAiTitle, 0, 6);
            table.Controls.Add(lblAi, 0, 7);
            table.Controls.Add(lblScreenAiTitle, 0, 8);
            table.Controls.Add(lblScreenAi, 0, 9);

            root.Controls.Add(table);
            root.Controls.Add(pnlAccent);
            Controls.Add(root);
        }

        private static Label MakeLabel(float size, FontStyle style, Color color, ContentAlignment align)
        {
            Label l = new Label();
            l.Dock = DockStyle.Fill;
            l.AutoSize = false;
            l.AutoEllipsis = false;
            l.Font = new Font("Segoe UI", size, style);
            l.ForeColor = color;
            l.TextAlign = align;
            l.Margin = new Padding(0);
            return l;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 /* WS_EX_NOACTIVATE */ | 0x00000080 /* WS_EX_TOOLWINDOW */ | 0x00000020 /* WS_EX_TRANSPARENT */;
                return cp;
            }
        }

        /// <summary>Компактный режим «только сборка»: скрывает статистику, советы и блоки ИИ.</summary>
        public void SetBuildOnly(bool buildOnly)
        {
            if (_buildOnly == buildOnly) return;
            _buildOnly = buildOnly;
            bool full = !buildOnly;
            lblStats.Visible = full;
            lblTips.Visible = full;
            lblAiTitle.Visible = full;
            lblAi.Visible = full;
            lblScreenAiTitle.Visible = full;
            lblScreenAi.Visible = full;
            table.RowStyles[ROW_STATS] = new RowStyle(SizeType.Absolute, full ? 38 : 0);
            table.RowStyles[ROW_TIPS] = full ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, 0);
            table.RowStyles[ROW_AI_TITLE] = new RowStyle(SizeType.Absolute, full ? 20 : 0);
            table.RowStyles[ROW_AI] = new RowStyle(SizeType.Absolute, full ? 72 : 0);
            table.RowStyles[ROW_SCR_TITLE] = new RowStyle(SizeType.Absolute, full ? 20 : 0);
            table.RowStyles[ROW_SCR] = new RowStyle(SizeType.Absolute, full ? 54 : 0);
            int newHeight = buildOnly ? BUILD_HEIGHT : FULL_HEIGHT;
            if (Height != newHeight) Height = newHeight;
        }

        public void SetContent(string title, string eventText, string stats, string next, string components, string tips, Color accent, string aiText, string screenAiText)
        {
            lblTitle.Text = title ?? "";
            lblEvent.Text = eventText ?? "";
            lblStats.Text = stats ?? "";
            lblNext.Text = next ?? "";
            lblComponents.Text = components ?? "";
            lblTips.Text = tips ?? "";
            lblAi.Text = !string.IsNullOrEmpty(aiText) ? aiText : "Пока нет совета ИИ. Нажми Ctrl+Shift+A во время игры — ИИ подскажет, что делать прямо сейчас.";
            lblScreenAi.Text = !string.IsNullOrEmpty(screenAiText) ? screenAiText : "Нажми Ctrl+Shift+Q — ИИ посмотрит на экран игры и подскажет, что происходит и что делать.";
            pnlAccent.BackColor = accent;
        }

        /// <summary>Показывает иконку следующего предмета (из кэша cache\items_img). Пустой ключ — скрыть иконку.</summary>
        public void SetNextIcon(string key)
        {
            try
            {
                Image img = string.IsNullOrEmpty(key) ? null : ItemImages.GetCached(key);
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
