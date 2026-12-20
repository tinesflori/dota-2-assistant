using System;
using System.Drawing;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ ПРОФИЛЬ ИГРОКА (v1.31.0) ============================

        private ToolStripMenuItem _trayPlayerProfileItem = null;

        private void UpdatePlayerProfileTrayText()
        {
            try
            {
                if (_trayPlayerProfileItem == null || _settings == null) return;
                _trayPlayerProfileItem.Text = _settings.PlayerProfileEnabled ? "Профиль игрока: вкл" : "Профиль игрока: выкл";
            }
            catch { }
        }

        private void TogglePlayerProfile()
        {
            try
            {
                if (_settings == null) return;
                _settings.PlayerProfileEnabled = !_settings.PlayerProfileEnabled;
                _settings.Save();
                PlayerProfile.Enabled = _settings.PlayerProfileEnabled;
                UpdatePlayerProfileTrayText();
                GsiState st = LiveState();
                try { UpdateAdviceContext(st); } catch { }
                try { UpdateFarmAdvice(st); } catch { }
                if (_overlay != null && _overlay.Visible) try { TryUpdateOverlay(st); } catch { }
                SetFoot(_settings.PlayerProfileEnabled
                    ? "Профиль игрока включён: после матчей статистика и советы подстраиваются под тебя (локально, без ИИ)"
                    : "Профиль игрока выключен: персональные ориентиры и цели скрыты");
            }
            catch { }
        }

        private void ShowPlayerProfileDialog()
        {
            try
            {
                string text = PlayerProfile.BuildReport();
                using (Form f = new Form())
                {
                    f.Text = "Мой профиль — Dota 2 Помощник";
                    f.StartPosition = FormStartPosition.CenterParent;
                    f.ClientSize = new Size(640, 540);
                    f.MinimumSize = new Size(520, 400);
                    f.Font = new Font("Segoe UI", 9.5f);
                    f.BackColor = Color.FromArgb(245, 246, 250);
                    TextBox tb = new TextBox();
                    tb.Multiline = true;
                    tb.ReadOnly = true;
                    tb.ScrollBars = ScrollBars.Vertical;
                    tb.Dock = DockStyle.Fill;
                    tb.BackColor = Color.White;
                    tb.Font = new Font("Segoe UI", 9.5f);
                    tb.Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
                    Panel bottom = new Panel();
                    bottom.Dock = DockStyle.Bottom;
                    bottom.Height = 46;
                    bottom.BackColor = Color.FromArgb(245, 246, 250);
                    Button btnClose = new Button();
                    btnClose.Text = "Закрыть";
                    btnClose.Width = 96;
                    btnClose.Height = 30;
                    btnClose.Anchor = AnchorStyles.Right | AnchorStyles.Top;
                    btnClose.Location = new Point(f.ClientSize.Width - 112, 8);
                    btnClose.DialogResult = DialogResult.OK;
                    bottom.Controls.Add(btnClose);
                    Panel pad = new Panel();
                    pad.Dock = DockStyle.Fill;
                    pad.Padding = new Padding(12, 12, 12, 6);
                    pad.BackColor = Color.FromArgb(245, 246, 250);
                    pad.Controls.Add(tb);
                    f.Controls.Add(pad);
                    f.Controls.Add(bottom);
                    f.AcceptButton = btnClose;
                    f.CancelButton = btnClose;
                    f.ShowDialog(this);
                }
            }
            catch (Exception ex)
            {
                SetFoot("Не удалось открыть профиль: " + ex.Message);
            }
        }
    }
}
