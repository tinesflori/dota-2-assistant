using System;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>Красивое окно «Что нового»: заметки релиза с заголовками, жирными акцентами и списками.</summary>
    public class ReleaseNotesForm : Form
    {
        private readonly ReleaseInfo _rel;

        public ReleaseNotesForm(ReleaseInfo rel)
        {
            _rel = rel ?? new ReleaseInfo();
            Text = "Что нового — " + (!string.IsNullOrEmpty(_rel.Tag) ? _rel.Tag : "обновление");
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(720, 640);
            MinimumSize = new Size(560, 460);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(245, 246, 250);

            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 64;
            header.BackColor = Color.FromArgb(28, 36, 64);
            Label lblTag = new Label();
            lblTag.Dock = DockStyle.Fill;
            lblTag.ForeColor = Color.White;
            lblTag.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
            lblTag.TextAlign = ContentAlignment.MiddleLeft;
            lblTag.Padding = new Padding(14, 0, 10, 0);
            lblTag.Text = "📰 " + (!string.IsNullOrEmpty(_rel.Name) ? _rel.Name : ("Обновление " + _rel.Tag));
            header.Controls.Add(lblTag);

            RichTextBox rtb = new RichTextBox();
            rtb.Dock = DockStyle.Fill;
            rtb.ReadOnly = true;
            rtb.BorderStyle = BorderStyle.None;
            rtb.BackColor = Color.White;
            rtb.Font = new Font("Segoe UI", 10f);
            rtb.DetectUrls = false;
            rtb.WordWrap = true;
            rtb.Margin = new Padding(0);
            FormatInto(rtb, _rel.Notes, _rel.Tag);

            Panel pad = new Panel();
            pad.Dock = DockStyle.Fill;
            pad.Padding = new Padding(16, 12, 16, 10);
            pad.BackColor = Color.White;
            pad.Controls.Add(rtb);

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 50;
            bottom.BackColor = Color.FromArgb(245, 246, 250);
            FlowLayoutPanel flp = new FlowLayoutPanel();
            flp.Dock = DockStyle.Fill;
            flp.FlowDirection = FlowDirection.RightToLeft;
            flp.Padding = new Padding(0, 8, 8, 0);
            Button btnClose = new Button();
            btnClose.Text = "Закрыть";
            btnClose.Width = 96;
            btnClose.Height = 30;
            btnClose.DialogResult = DialogResult.OK;
            flp.Controls.Add(btnClose);
            Button btnGitHub = new Button();
            btnGitHub.Text = "Открыть на GitHub";
            btnGitHub.Width = 150;
            btnGitHub.Height = 30;
            btnGitHub.Click += delegate
            {
                string url = !string.IsNullOrEmpty(_rel.HtmlUrl) ? _rel.HtmlUrl : AppInfo.ReleasesPageUrl;
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
            };
            flp.Controls.Add(btnGitHub);
            bottom.Controls.Add(flp);

            Controls.Add(pad);
            Controls.Add(header);
            Controls.Add(bottom);
            AcceptButton = btnClose;
            CancelButton = btnClose;
        }

        public static void Show(IWin32Window owner, ReleaseInfo rel)
        {
            using (ReleaseNotesForm f = new ReleaseNotesForm(rel))
                f.ShowDialog(owner);
        }

        /// <summary>Заполняет RichTextBox: заголовки # → крупный цветной жирный, списки → «•», **текст** → жирный.</summary>
        public static void FormatInto(RichTextBox rtb, string markdown, string tag)
        {
            if (rtb == null) return;
            rtb.Clear();
            try { rtb.SelectionIndent = 0; rtb.SelectionHangingIndent = 0; } catch { }
            string md = (markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            if (md.Trim().Length == 0)
            {
                rtb.SelectionFont = new Font("Segoe UI", 10f, FontStyle.Regular);
                rtb.SelectionColor = Color.FromArgb(70, 80, 100);
                rtb.AppendText("Описание изменений не указано — открой страницу релиза на GitHub.");
                return;
            }
            string[] lines = md.Split('\n');
            bool first = true;
            foreach (string raw in lines)
            {
                string line = raw ?? "";
                string trimmed = line.Trim();
                if (trimmed.Length == 0)
                {
                    if (!first) rtb.AppendText("\n");
                    first = false;
                    continue;
                }
                int hashes = 0;
                while (hashes < trimmed.Length && trimmed[hashes] == '#') hashes++;
                bool heading = hashes > 0 && hashes <= 4 && hashes < trimmed.Length && trimmed[hashes] == ' ';
                if (heading)
                {
                    string title = trimmed.Substring(hashes + 1).Trim();
                    if (!first) rtb.AppendText("\n");
                    rtb.SelectionFont = new Font("Segoe UI", hashes <= 1 ? 14f : (hashes == 2 ? 12.5f : 11.5f), FontStyle.Bold);
                    rtb.SelectionColor = hashes <= 2 ? Color.FromArgb(28, 52, 110) : Color.FromArgb(35, 78, 150);
                    rtb.AppendText(StripMarkdown(title) + "\n");
                    rtb.SelectionFont = new Font("Segoe UI", 10f, FontStyle.Regular);
                    rtb.SelectionColor = Color.FromArgb(45, 55, 75);
                    first = false;
                    continue;
                }
                bool bullet = trimmed.StartsWith("- ") || trimmed.StartsWith("* ") || trimmed.StartsWith("• ");
                string body = bullet ? trimmed.Substring(2).Trim() : line.Trim();
                bool numbered = false;
                // строки "1. ..." оставляем как есть с отступом
                if (!bullet && body.Length > 2 && char.IsDigit(body[0]) && (body[1] == '.' || body[1] == ')')) numbered = true;
                if (!first && !rtb.Text.EndsWith("\n")) rtb.AppendText("\n");
                rtb.SelectionFont = new Font("Segoe UI", 10f, FontStyle.Regular);
                rtb.SelectionColor = Color.FromArgb(40, 48, 68);
                if (bullet)
                {
                    rtb.SelectionIndent = 16;
                    rtb.SelectionHangingIndent = -16;
                    rtb.SelectionFont = new Font("Segoe UI", 10f, FontStyle.Regular);
                    rtb.SelectionColor = Color.FromArgb(45, 110, 190);
                    rtb.AppendText("•  ");
                    rtb.SelectionColor = Color.FromArgb(40, 48, 68);
                    AppendInline(rtb, body);
                    rtb.AppendText("\n");
                    rtb.SelectionIndent = 0;
                    rtb.SelectionHangingIndent = 0;
                }
                else
                {
                    if (numbered)
                    {
                        rtb.SelectionIndent = 12;
                        rtb.SelectionHangingIndent = -12;
                    }
                    AppendInline(rtb, body);
                    rtb.AppendText("\n");
                    rtb.SelectionIndent = 0;
                    rtb.SelectionHangingIndent = 0;
                }
                first = false;
            }
            rtb.SelectionStart = 0;
            rtb.ScrollToCaret();
        }

        private static string StripMarkdown(string s)
        {
            return (s ?? "").Replace("**", "").Replace("__", "").Replace("`", "");
        }

        private static void AppendInline(RichTextBox rtb, string text)
        {
            text = text ?? "";
            int i = 0;
            while (i < text.Length)
            {
                int a = text.IndexOf("**", i, StringComparison.Ordinal);
                if (a < 0)
                {
                    rtb.SelectionFont = new Font("Segoe UI", 10f, FontStyle.Regular);
                    rtb.AppendText(text.Substring(i).Replace("__", "").Replace("`", ""));
                    break;
                }
                int b = text.IndexOf("**", a + 2, StringComparison.Ordinal);
                if (b < 0)
                {
                    rtb.SelectionFont = new Font("Segoe UI", 10f, FontStyle.Regular);
                    rtb.AppendText(text.Substring(i).Replace("**", "").Replace("__", "").Replace("`", ""));
                    break;
                }
                if (a > i)
                {
                    rtb.SelectionFont = new Font("Segoe UI", 10f, FontStyle.Regular);
                    rtb.AppendText(text.Substring(i, a - i).Replace("__", "").Replace("`", ""));
                }
                rtb.SelectionFont = new Font("Segoe UI", 10f, FontStyle.Bold);
                rtb.SelectionColor = Color.FromArgb(26, 38, 64);
                rtb.AppendText(text.Substring(a + 2, b - a - 2).Replace("__", "").Replace("`", ""));
                i = b + 2;
            }
        }
    }
}
