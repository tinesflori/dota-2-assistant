using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Полупрозрачное окно-оверлей поверх игры. Не забирает фокус (WS_EX_NOACTIVATE),
    /// не появляется на панели задач (WS_EX_TOOLWINDOW) и пропускает клики мыши (WS_EX_TRANSPARENT).
    /// </summary>
    public class OverlayForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;

        private Panel pnlAccent;
        private Label lblTitle;
        private Label lblEvent;
        private Label lblStats;
        private Label lblNext;
        private Label lblTips;
        private Label lblAiTitle;
        private Label lblAi;

        public OverlayForm()
        {
            Text = "Dota 2 Помощник — оверлей";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(16, 20, 30);
            Opacity = 0.86;
            Size = new Size(452, 386);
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

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.RowCount = 7;
            t.BackColor = Color.FromArgb(16, 20, 30);
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));

            lblTitle = new Label();
            lblTitle.Dock = DockStyle.Fill;
            lblTitle.AutoSize = false;
            lblTitle.AutoEllipsis = true;
            lblTitle.Font = new Font("Segoe UI", 12.5f, FontStyle.Bold);
            lblTitle.ForeColor = Color.White;
            lblTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblTitle.Margin = new Padding(0, 4, 0, 0);
            lblTitle.Text = "Dota 2 Помощник";

            lblEvent = new Label();
            lblEvent.Dock = DockStyle.Fill;
            lblEvent.AutoSize = false;
            lblEvent.AutoEllipsis = true;
            lblEvent.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lblEvent.ForeColor = Color.FromArgb(255, 196, 84);
            lblEvent.TextAlign = ContentAlignment.MiddleLeft;
            lblEvent.Margin = new Padding(0);
            lblEvent.Text = "";

            lblStats = new Label();
            lblStats.Dock = DockStyle.Fill;
            lblStats.AutoSize = false;
            lblStats.Font = new Font("Segoe UI", 9f);
            lblStats.ForeColor = Color.FromArgb(202, 210, 228);
            lblStats.TextAlign = ContentAlignment.TopLeft;
            lblStats.Margin = new Padding(0);
            lblStats.Text = "Ожидание данных из игры...";

            lblNext = new Label();
            lblNext.Dock = DockStyle.Fill;
            lblNext.AutoSize = false;
            lblNext.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lblNext.ForeColor = Color.FromArgb(255, 214, 102);
            lblNext.TextAlign = ContentAlignment.TopLeft;
            lblNext.Margin = new Padding(0);
            lblNext.Text = "";

            lblTips = new Label();
            lblTips.Dock = DockStyle.Fill;
            lblTips.AutoSize = false;
            lblTips.Font = new Font("Segoe UI", 9.5f);
            lblTips.ForeColor = Color.FromArgb(240, 243, 250);
            lblTips.TextAlign = ContentAlignment.TopLeft;
            lblTips.Margin = new Padding(0, 2, 0, 2);
            lblTips.Text = "";

            lblAiTitle = new Label();
            lblAiTitle.Dock = DockStyle.Fill;
            lblAiTitle.AutoSize = false;
            lblAiTitle.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            lblAiTitle.ForeColor = Color.FromArgb(140, 195, 255);
            lblAiTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblAiTitle.Margin = new Padding(0);
            lblAiTitle.Text = "Совет ИИ (Ctrl+Shift+A — спросить сейчас):";

            lblAi = new Label();
            lblAi.Dock = DockStyle.Fill;
            lblAi.AutoSize = false;
            lblAi.Font = new Font("Segoe UI", 9f);
            lblAi.ForeColor = Color.FromArgb(225, 232, 245);
            lblAi.TextAlign = ContentAlignment.TopLeft;
            lblAi.Margin = new Padding(0);
            lblAi.Text = "";

            t.Controls.Add(lblTitle, 0, 0);
            t.Controls.Add(lblEvent, 0, 1);
            t.Controls.Add(lblStats, 0, 2);
            t.Controls.Add(lblNext, 0, 3);
            t.Controls.Add(lblTips, 0, 4);
            t.Controls.Add(lblAiTitle, 0, 5);
            t.Controls.Add(lblAi, 0, 6);

            root.Controls.Add(t);
            root.Controls.Add(pnlAccent);
            Controls.Add(root);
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

        public void SetContent(string title, string eventText, string stats, string next, string tips, Color accent, string aiText)
        {
            lblTitle.Text = title ?? "";
            lblEvent.Text = eventText ?? "";
            lblStats.Text = stats ?? "";
            lblNext.Text = next ?? "";
            lblTips.Text = tips ?? "";
            lblAi.Text = !string.IsNullOrEmpty(aiText) ? aiText : "Пока нет совета ИИ. Нажми Ctrl+Shift+A во время игры — ИИ подскажет, что делать прямо сейчас.";
            pnlAccent.BackColor = accent;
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
