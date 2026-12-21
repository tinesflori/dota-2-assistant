using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ ПРОФИЛЬ ИГРОКА (v1.31.0 → v1.32.0) ============================

        private ToolStripMenuItem _trayPlayerProfileItem = null;

        /// <summary>Позиция для профиля/советов: выбранная в настройках, иначе определяется по роли героя.</summary>
        private int PlayerProfilePosition(int heroId)
        {
            try
            {
                if (_settings != null && _settings.PreferredPosition >= 1 && _settings.PreferredPosition <= 5)
                    return _settings.PreferredPosition;
                if (heroId > 0)
                {
                    HeroInfo h;
                    if (OpenDota.GetHeroesMeta().TryGetValue(heroId, out h) && h != null)
                    {
                        int p = OpenDota.ResolvePosition(0, h);
                        if (p >= 1 && p <= 5) return p;
                    }
                }
            }
            catch { }
            return 0;
        }

        /// <summary>Сбросить только профиль игрока (история матчей, покупки, ластхит и цели не тронуты).</summary>
        private void ResetPlayerProfileData()
        {
            try
            {
                PlayerProfile.Clear();
                GsiState st = LiveState();
                try { UpdateAdviceContext(st); } catch { }
                try { UpdateFarmAdvice(st); } catch { }
                if (_overlay != null && _overlay.Visible) try { TryUpdateOverlay(st); } catch { }
                SetFoot("Профиль игрока сброшен: статистика по героям и позициям очищена, остальные данные сохранены");
            }
            catch { }
        }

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

        /// <summary>График прогресса: столбцы среднего GPM по неделям + линия винрейта (0–100%).</summary>
        private class ProfileChartPanel : Panel
        {
            private List<WeeklyProfilePoint> _data = new List<WeeklyProfilePoint>();
            private bool _enabled = true;

            public ProfileChartPanel()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }

            public void SetData(List<WeeklyProfilePoint> data, bool enabled)
            {
                _data = data ?? new List<WeeklyProfilePoint>();
                _enabled = enabled;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle b = ClientRectangle;
                if (b.Width < 60 || b.Height < 60) return;
                using (LinearGradientBrush bg = new LinearGradientBrush(b, Color.FromArgb(23, 32, 58), Color.FromArgb(14, 22, 44), 60f))
                    g.FillRectangle(bg, b);

                using (Font fSmall = new Font("Segoe UI", 8f, FontStyle.Regular))
                using (Font fBold = new Font("Segoe UI", 8.5f, FontStyle.Bold))
                using (Font fEmpty = new Font("Segoe UI", 9.5f, FontStyle.Regular))
                {
                    int left = 56, right = 44, top = 44, bottom = 48;
                    int plotW = b.Width - left - right;
                    int plotH = b.Height - top - bottom;
                    if (plotW < 60 || plotH < 40) return;

                    bool hasData = false;
                    double maxGpm = 0;
                    int n = _data.Count;
                    foreach (WeeklyProfilePoint p in _data)
                    {
                        if (p == null || p.Matches <= 0) continue;
                        hasData = true;
                        if (p.AvgGpm > maxGpm) maxGpm = p.AvgGpm;
                    }
                    using (Pen grid = new Pen(Color.FromArgb(55, 140, 160, 220), 1f))
                    {
                        for (int i = 0; i <= 3; i++)
                        {
                            int y = top + plotH * i / 3;
                            g.DrawLine(grid, left, y, left + plotW, y);
                        }
                    }
                    // Легенда
                    using (SolidBrush lg = new SolidBrush(Color.FromArgb(88, 225, 170)))
                        g.FillRectangle(lg, left, 14, 12, 12);
                    using (SolidBrush tb = new SolidBrush(Color.FromArgb(210, 225, 245)))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.LineAlignment = StringAlignment.Center;
                        g.DrawString(Loc.T("GPM за неделю"), fBold, tb, new RectangleF(left + 18, 10, 150, 20), sf);
                    }
                    using (Pen lp = new Pen(Color.FromArgb(255, 209, 102), 2.5f))
                    {
                        lp.StartCap = LineCap.Round; lp.EndCap = LineCap.Round;
                        g.DrawLine(lp, left + 160, 20, left + 184, 20);
                    }
                    using (SolidBrush tb = new SolidBrush(Color.FromArgb(210, 225, 245)))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.LineAlignment = StringAlignment.Center;
                        g.DrawString(Loc.T("винрейт, %"), fBold, tb, new RectangleF(left + 190, 10, 120, 20), sf);
                    }

                    if (!_enabled || !hasData || n == 0)
                    {
                        string msg = !_enabled
                            ? "Профиль игрока выключен — включи его в меню трея"
                            : "График появится после сыгранных матчей (история копится автоматически)";
                        using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        using (SolidBrush br = new SolidBrush(Color.FromArgb(170, 188, 215)))
                            g.DrawString(Loc.TrText(msg), fEmpty, br, new RectangleF(left, top, plotW, plotH), sf);
                        return;
                    }

                    double yMax = Math.Max(400.0, Math.Ceiling((maxGpm + 30.402) / 100.0) * 100.0);
                    // Подписи левой оси (GPM)
                    using (SolidBrush axis = new SolidBrush(Color.FromArgb(160, 178, 205)))
                    using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                    {
                        for (int i = 0; i <= 2; i++)
                        {
                            double val = yMax * (2 - i) / 2.0;
                            int y = top + plotH * i / 3;
                            g.DrawString(val.ToString("0", CultureInfo.InvariantCulture), fSmall, axis, new RectangleF(4, y - 9, left - 10, 18), sf);
                        }
                    }

                    float slot = plotW / (float)n;
                    // Столбцы GPM
                    for (int i = 7; i >= 0; i--)
                    {
                        if (i >= n) continue;
                        WeeklyProfilePoint p = _data[i];
                        float cx = left + slot * i + slot / 2f;
                        if (p != null && p.Matches > 0)
                        {
                            float bh = (float)(Math.Min(p.AvgGpm, yMax) / yMax * plotH);
                            if (bh < 3f) bh = 3f;
                            float bw = Math.Max(6f, slot * 0.52f);
                            RectangleF bar = new RectangleF(cx - bw / 2f, top + plotH - bh, bw, bh);
                            using (LinearGradientBrush bgb = new LinearGradientBrush(new RectangleF(bar.X, bar.Y - 1, bar.Width, bar.Height + 2),
                                Color.FromArgb(115, 150, 255), Color.FromArgb(52, 211, 153), 90f))
                                g.FillRectangle(bgb, bar);
                            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Far })
                            using (SolidBrush br = new SolidBrush(Color.FromArgb(225, 240, 255)))
                                g.DrawString(p.AvgGpm.ToString("0", CultureInfo.InvariantCulture), fBold, br, new RectangleF(cx - slot / 2f, top + plotH - bh - 18, slot, 16), sf);
                        }
                        // подпись недели и число матчей
                        using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near })
                        using (SolidBrush br = new SolidBrush(Color.FromArgb(170, 188, 215)))
                        {
                            string label = p != null ? p.Label : "";
                            string sub = p != null && p.Matches > 0 ?
                                (Loc.IsEnglish ? (p.Matches + (p.Matches == 1 ? " match" : " matches")) : (p.Matches + " " + (p.Matches == 1 ? "матч" : (p.Matches >= 2 && p.Matches <= 4 ? "матча" : "матчей")))) : "—";
                            g.DrawString(label, fSmall, br, new RectangleF(cx - slot / 2f, top + plotH + 5, slot, 16), sf);
                            using (SolidBrush br2 = new SolidBrush(Color.FromArgb(120, 140, 170)))
                                g.DrawString(sub, fSmall, br2, new RectangleF(cx - slot / 2f, top + plotH + 21, slot, 16), sf);
                        }
                    }

                    // Линия винрейта (0–100%) по правой оси
                    PointF prev = PointF.Empty;
                    bool hasPrev = false;
                    List<PointF> pts = new List<PointF>();
                    for (int i = 0; i < n; i++)
                    {
                        WeeklyProfilePoint p = _data[i];
                        if (p == null || p.Matches <= 0) { hasPrev = false; continue; }
                        float cx = left + slot * i + slot / 2f;
                        float wr = (float)Math.Max(0.0, Math.Min(100.0, p.WinRate));
                        PointF cur = new PointF(cx, top + plotH - (float)(wr / 100.0 * plotH));
                        if (hasPrev)
                        {
                            using (Pen pen = new Pen(Color.FromArgb(230, 255, 209, 102), 2.5f))
                            {
                                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                                g.DrawLine(pen, prev, cur);
                            }
                        }
                        pts.Add(cur);
                        prev = cur;
                        hasPrev = true;
                    }
                    foreach (PointF pt in pts)
                    {
                        using (SolidBrush dot = new SolidBrush(Color.FromArgb(255, 226, 140)))
                            g.FillEllipse(dot, pt.X - 4.5f, pt.Y - 4.5f, 9f, 9f);
                        using (Pen edge = new Pen(Color.FromArgb(40, 30, 10), 1.5f))
                            g.DrawEllipse(edge, pt.X - 4.5f, pt.Y - 4.5f, 9f, 9f);
                    }
                    // Правая ось: 0 / 50 / 100%
                    using (SolidBrush axis = new SolidBrush(Color.FromArgb(190, 255, 220, 130)))
                    using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                    {
                        g.DrawString("100%", fSmall, axis, new RectangleF(left + plotW + 6, top - 8, 40, 16), sf);
                        g.DrawString("50%", fSmall, axis, new RectangleF(left + plotW + 6, top + plotH / 2 - 8, 40, 16), sf);
                        g.DrawString("0%", fSmall, axis, new RectangleF(left + plotW + 6, top + plotH - 8, 40, 16), sf);
                    }
                }
            }
        }

        private void ShowPlayerProfileDialog()
        {
            try
            {
                using (Form f = new Form())
                {
                    f.Text = "Мой профиль — Dota 2 Помощник";
                    f.StartPosition = FormStartPosition.CenterParent;
                    f.ClientSize = new Size(780, 740);
                    f.MinimumSize = new Size(640, 560);
                    f.Font = new Font("Segoe UI", 9.5f);
                    f.BackColor = Color.FromArgb(245, 246, 250);

                    TableLayoutPanel tl = new TableLayoutPanel();
                    tl.Dock = DockStyle.Fill;
                    tl.ColumnCount = 1;
                    tl.RowCount = 4;
                    tl.Padding = new Padding(12, 8, 12, 8);
                    tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
                    tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 250));
                    tl.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                    tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));

                    Label lblTitle = new Label();
                    lblTitle.Dock = DockStyle.Fill;
                    lblTitle.Text = "👤 Мой профиль игрока — прогресс по неделям";
                    lblTitle.Font = new Font("Segoe UI", 12.5f, FontStyle.Bold);
                    lblTitle.ForeColor = Color.FromArgb(28, 36, 58);
                    lblTitle.TextAlign = ContentAlignment.MiddleLeft;

                    ProfileChartPanel chart = new ProfileChartPanel();
                    chart.Dock = DockStyle.Fill;
                    chart.Margin = new Padding(0, 2, 0, 8);
                    chart.SetData(PlayerProfile.WeeklySeries(8), PlayerProfile.Enabled);

                    TextBox tb = new TextBox();
                    tb.Multiline = true;
                    tb.ReadOnly = true;
                    tb.ScrollBars = ScrollBars.Vertical;
                    tb.Dock = DockStyle.Fill;
                    tb.BackColor = Color.White;
                    tb.Font = new Font("Segoe UI", 9.5f);
                    tb.Text = PlayerProfile.BuildReport().Replace("\r\n", "\n").Replace("\n", "\r\n");

                    FlowLayoutPanel bottom = new FlowLayoutPanel();
                    bottom.Dock = DockStyle.Fill;
                    bottom.FlowDirection = FlowDirection.RightToLeft;
                    bottom.WrapContents = false;
                    bottom.Padding = new Padding(0, 6, 0, 0);

                    Button btnClose = new Button();
                    btnClose.Text = "Закрыть";
                    btnClose.Width = 100;
                    btnClose.Height = 30;
                    btnClose.DialogResult = DialogResult.OK;
                    bottom.Controls.Add(btnClose);

                    Button btnReset = new Button();
                    btnReset.Text = "Сбросить только профиль";
                    btnReset.Width = 190;
                    btnReset.Height = 30;
                    btnReset.ForeColor = Color.FromArgb(150, 45, 45);
                    btnReset.Click += delegate
                    {
                        DialogResult dr = Loc.Msg(f,
                            "Сбросить только профиль игрока?\n\nБудут удалены: статистика по героям, позициям и недельный график (learning\\player_profile.json).\n\nИстория матчей, покупки «Умного закупа», обучение ластхита и цели на игру останутся на месте.",
                            "Сбросить профиль", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                        if (dr != DialogResult.Yes) return;
                        ResetPlayerProfileData();
                        chart.SetData(PlayerProfile.WeeklySeries(8), PlayerProfile.Enabled);
                        tb.Text = PlayerProfile.BuildReport().Replace("\r\n", "\n").Replace("\n", "\r\n");
                    };
                    bottom.Controls.Add(btnReset);

                    tl.Controls.Add(lblTitle, 0, 0);
                    tl.Controls.Add(chart, 0, 1);
                    tl.Controls.Add(tb, 0, 2);
                    tl.Controls.Add(bottom, 0, 3);
                    f.Controls.Add(tl);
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
