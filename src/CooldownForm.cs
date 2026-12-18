using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Отдельное маленькое окно поверх Dota 2: показывает способности героя, которые сейчас на перезарядке
    /// (оставшиеся секунды, заряды и полосу прогресса). В обычном режиме не забирает фокус и пропускает клики
    /// (WS_EX_NOACTIVATE + WS_EX_TRANSPARENT), в режиме настройки оверлея (Ctrl+Shift+E) его можно перетаскивать мышью.
    /// </summary>
    public class CooldownForm : Form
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

        public class CooldownRow
        {
            public string Name = "";
            public double Remaining;
            public double Total;
            public int Charges;
            public int MaxCharges;
            public bool Ultimate;
            public bool Approx;
        }

        private readonly List<CooldownRow> _rows = new List<CooldownRow>();
        private string _emptyText = "КД врагов нет";
        private float _scale = 1f;
        private int _opacityPercent = 86;
        private bool _interactive = false;

        public bool IsInteractive { get { return _interactive; } }
        public event Action MovedByUser;

        public CooldownForm()
        {
            Text = "КД способностей — Dota 2 Помощник";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(15, 19, 29);
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(204, 48);
            Opacity = 0.86;
        }

        protected override bool ShowWithoutActivation { get { return !_interactive; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW;
                if (!_interactive) cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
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

        /// <summary>Режим настройки (Ctrl+Shift+E): окно становится кликабельным и перетаскивается мышью.</summary>
        public void SetInteractive(bool on)
        {
            if (_interactive == on) return;
            _interactive = on;
            ApplyExStyle();
            Invalidate();
            if (on) { try { Activate(); } catch { } }
        }

        protected override void WndProc(ref Message m)
        {
            if (_interactive)
            {
                if (m.Msg == 0x0084 /* WM_NCHITTEST */)
                {
                    base.WndProc(ref m);
                    if (m.Result.ToInt32() == 1 /* HTCLIENT */) m.Result = (IntPtr)2 /* HTCAPTION */;
                    return;
                }
                if (m.Msg == 0x0232 /* WM_EXITSIZEMOVE */)
                {
                    if (MovedByUser != null) { try { MovedByUser(); } catch { } }
                }
            }
            base.WndProc(ref m);
        }

        /// <summary>Масштаб и прозрачность (берутся из настроек оверлея).</summary>
        public void ApplyLook(float scale, int opacityPercent)
        {
            if (scale < 0.6f) scale = 0.6f;
            if (scale > 2.0f) scale = 2.0f;
            if (opacityPercent < 25) opacityPercent = 25;
            if (opacityPercent > 100) opacityPercent = 100;
            bool scaleChanged = Math.Abs(_scale - scale) > 0.001f;
            bool opChanged = _opacityPercent != opacityPercent;
            _scale = scale;
            _opacityPercent = opacityPercent;
            if (opChanged)
            {
                try { Opacity = Math.Max(0.25, Math.Min(1.0, opacityPercent / 100.0)); } catch { }
            }
            if (scaleChanged) ResizeToRows();
        }

        /// <summary>Текст-заглушка, когда нет способностей на перезарядке (ожидание матча, сканирование и т.п.).</summary>
        public void SetEmptyText(string text)
        {
            string t = string.IsNullOrEmpty(text) ? "КД врагов нет" : text;
            if (_emptyText == t) return;
            _emptyText = t;
            if (_rows.Count == 0) Invalidate();
        }

        public string EmptyText { get { return _emptyText; } }

        /// <summary>Обновить список способностей на перезарядке (вызывается из UI-потока).</summary>
        public void SetRows(List<CooldownRow> rows)
        {
            _rows.Clear();
            if (rows != null) foreach (CooldownRow r in rows) if (r != null) _rows.Add(r);
            ResizeToRows();
        }

        public int RowCount { get { return _rows.Count; } }

        public string GetRowsDebug()
        {
            string s = "";
            for (int i = 0; i < _rows.Count; i++)
            {
                if (i > 0) s += "; ";
                CooldownRow r = _rows[i];
                s += r.Name + " " + (r.Approx ? "≈" : "") + ((int)Math.Ceiling(Math.Max(0, r.Remaining))) + "s";
                if (r.MaxCharges > 0) s += " " + r.Charges + "/" + r.MaxCharges;
            }
            return s;
        }

        private void ResizeToRows()
        {
            try
            {
                int rowCount = _rows.Count > 0 ? _rows.Count : 1;
                int baseW = _rows.Count > 0 ? 246 : 210;
                int w = (int)Math.Round(baseW * _scale);
                int h = (int)Math.Round((22f + rowCount * 26f + 8f) * _scale);
                if (w < 110) w = 110;
                if (h < 28) h = 28;
                if (Width != w || Height != h) Size = new Size(w, h);
                Invalidate();
            }
            catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float s = _scale;
            int W = ClientSize.Width, H = ClientSize.Height;
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(15, 19, 29))) g.FillRectangle(bg, 0, 0, W, H);
            using (Pen border = new Pen(Color.FromArgb(58, 68, 96), Math.Max(1f, 1f * s))) g.DrawRectangle(border, 0, 0, W - 1, H - 1);
            float pad = 9f * s;

            using (Font hf = new Font("Segoe UI", Math.Max(7.0f, 8.2f * s), FontStyle.Bold))
            using (SolidBrush hb = new SolidBrush(Color.FromArgb(158, 170, 198)))
            {
                StringFormat hfmt = new StringFormat();
                hfmt.FormatFlags = StringFormatFlags.NoWrap;
                hfmt.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString("КД СПОСОБНОСТЕЙ ВРАГОВ", hf, hb, new RectangleF(pad, 5f * s, W - pad * 2, 14f * s), hfmt);
                hfmt.Dispose();
            }

            float rowsTop = 22f * s;
            if (_rows.Count == 0)
            {
                using (Font rf = new Font("Segoe UI", Math.Max(7.5f, 8.8f * s), FontStyle.Bold))
                using (SolidBrush rb = new SolidBrush(Color.FromArgb(120, 220, 150)))
                {
                    StringFormat fmt = new StringFormat();
                    fmt.Alignment = StringAlignment.Center;
                    fmt.LineAlignment = StringAlignment.Center;
                    fmt.FormatFlags = StringFormatFlags.NoWrap;
                    g.DrawString(_emptyText, rf, rb, new RectangleF(pad, rowsTop, W - pad * 2, 24f * s), fmt);
                    fmt.Dispose();
                }
                return;
            }

            using (Font nf = new Font("Segoe UI", Math.Max(7.5f, 9.2f * s), FontStyle.Bold))
            using (Font tf = new Font("Segoe UI", Math.Max(7.5f, 9.2f * s), FontStyle.Bold))
            using (SolidBrush nameBrush = new SolidBrush(Color.FromArgb(238, 242, 250)))
            using (SolidBrush timeBrush = new SolidBrush(Color.FromArgb(255, 170, 150)))
            using (SolidBrush ultBrush = new SolidBrush(Color.FromArgb(255, 205, 120)))
            using (SolidBrush readyBrush = new SolidBrush(Color.FromArgb(120, 220, 150)))
            using (SolidBrush barBg = new SolidBrush(Color.FromArgb(38, 46, 66)))
            using (SolidBrush barBlue = new SolidBrush(Color.FromArgb(225, 95, 80)))
            using (SolidBrush barGreen = new SolidBrush(Color.FromArgb(90, 200, 130)))
            using (SolidBrush barGold = new SolidBrush(Color.FromArgb(235, 165, 60)))
            {
                float rowH = 26f * s;
                for (int i = 0; i < _rows.Count; i++)
                {
                    CooldownRow r = _rows[i];
                    float ry = rowsTop + i * rowH;
                    bool chargeRow = r.MaxCharges > 0 && r.Charges < r.MaxCharges;
                    float rightW = (chargeRow ? 84f : 44f) * s;
                    float nameW = Math.Max(20f, W - pad * 2 - rightW - 4f * s);
                    StringFormat nfmt = new StringFormat();
                    nfmt.FormatFlags = StringFormatFlags.NoWrap;
                    nfmt.Trimming = StringTrimming.EllipsisCharacter;
                    nfmt.LineAlignment = StringAlignment.Center;
                    g.DrawString(r.Name ?? "", nf, nameBrush, new RectangleF(pad, ry, nameW, 17f * s), nfmt);
                    nfmt.Dispose();

                    string cdText = r.Remaining > 0.05 ? ((r.Approx ? "≈" : "") + ((int)Math.Ceiling(r.Remaining)) + "с") : "";
                    string right;
                    bool isReadyLike = r.Remaining <= 0.05;
                    if (chargeRow)
                    {
                        right = r.Charges + "/" + r.MaxCharges + (cdText.Length > 0 ? " · " + cdText : "");
                    }
                    else
                    {
                        right = cdText;
                        if (right.Length == 0) right = "готово";
                    }
                    SolidBrush rb = isReadyLike && r.Remaining <= 0.05 && r.MaxCharges <= 0 ? readyBrush : (r.Ultimate ? ultBrush : timeBrush);
                    StringFormat rfmt = new StringFormat();
                    rfmt.Alignment = StringAlignment.Far;
                    rfmt.LineAlignment = StringAlignment.Center;
                    rfmt.FormatFlags = StringFormatFlags.NoWrap;
                    rfmt.Trimming = StringTrimming.EllipsisCharacter;
                    g.DrawString(right, tf, rb, new RectangleF(W - pad - rightW, ry, rightW, 17f * s), rfmt);
                    rfmt.Dispose();

                    float frac = 0f;
                    if (r.Remaining > 0.05)
                    {
                        double total = r.Total > 0.05 ? r.Total : Math.Max(r.Remaining, 0.05);
                        frac = (float)Math.Max(0.0, Math.Min(1.0, r.Remaining / total));
                    }
                    else if (r.MaxCharges > 0)
                    {
                        frac = (float)Math.Max(0.0, Math.Min(1.0, (double)r.Charges / Math.Max(1, r.MaxCharges)));
                    }
                    float barY = ry + 19f * s;
                    float barH = Math.Max(2f, 3f * s);
                    float barW = W - pad * 2;
                    g.FillRectangle(barBg, pad, barY, barW, barH);
                    if (frac > 0.005f)
                    {
                        SolidBrush fb = r.Ultimate ? barGold : (frac < 0.25f ? barGreen : barBlue);
                        g.FillRectangle(fb, pad, barY, Math.Max(1f, barW * frac), barH);
                    }
                }
            }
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
