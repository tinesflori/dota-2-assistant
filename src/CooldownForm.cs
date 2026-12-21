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
            public string Key = "";
            public string Name = "";
            public double Remaining;
            public double Total;
            public int Charges;
            public int MaxCharges;
            public bool Ultimate;
            public bool Approx;
            public string CustomRight = "";
        }

        private readonly List<CooldownRow> _rows = new List<CooldownRow>();
        private string _emptyText = "КД врагов нет";
        private float _scale = 1f;
        private float _fontScale = -1f;
        private Font _fontHeader = null;
        private Font _fontEmpty = null;
        private Font _fontFooter = null;
        private Font _fontRow = null;
        private int _opacityPercent = 86;
        private bool _interactive = false;
        private int _pressedRow = -1;
        private string _title = "КД СПОСОБНОСТЕЙ ВРАГОВ";
        private string _hint = "Клик по строке = враг применил способность";
        private bool _rowsClickable = true;
        private bool _dragging = false;
        private bool _dragMoved = false;
        private Point _dragCursor;
        private Point _dragLoc;

        public bool IsInteractive { get { return _interactive; } }
        public string Title { get { return _title; } }
        public string Hint { get { return _hint; } }
        public bool RowsClickable { get { return _rowsClickable; } }

        /// <summary>Настроить заголовок/подсказку и кликабельность строк (для панели скиллов Invoker и др.).</summary>
        public void SetHeader(string title, string hint, bool rowsClickable)
        {
            string t = title ?? "";
            string h = hint ?? "";
            if (_title == t && _hint == h && _rowsClickable == rowsClickable) return;
            _title = t;
            _hint = h;
            _rowsClickable = rowsClickable;
            if (!rowsClickable) _pressedRow = -1;
            Invalidate();
        }
        public event Action MovedByUser;
        public event Action<string> RowClicked;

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

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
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
                // Окно всегда кликабельно (строки и перетаскивание за заголовок), но не забирает фокус
                // и не пропускает клики: WS_EX_NOACTIVATE, без WS_EX_TRANSPARENT.
                ex |= WS_EX_NOACTIVATE;
                ex &= ~WS_EX_TRANSPARENT;
                SetWindowLong(Handle, GWL_EXSTYLE, ex);
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            }
            catch { }
        }

        /// <summary>Совместимость со старым режимом настройки (окно уже всегда кликабельно и двигается за заголовок).</summary>
        public void SetInteractive(bool on)
        {
            _interactive = on;
            Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021 /* WM_MOUSEACTIVATE */)
            {
                m.Result = (IntPtr)3 /* MA_NOACTIVATE */;
                return;
            }
            base.WndProc(ref m);
        }

        private int RowIndexAt(int y)
        {
            if (_rows.Count == 0) return -1;
            float top = 22f * _scale;
            float rh = 26f * _scale;
            if (y < top) return -1;
            int idx = (int)((y - top) / rh);
            if (idx < 0 || idx >= _rows.Count) return -1;
            return idx;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (e.Y <= (int)Math.Round(22f * _scale))
            {
                _dragging = true;
                _dragMoved = false;
                _dragCursor = Cursor.Position;
                _dragLoc = Location;
                try { Capture = true; } catch { }
                return;
            }
            if (!_rowsClickable) return;
            int idx = RowIndexAt(e.Y);
            if (idx >= 0 && idx < _rows.Count && !string.IsNullOrEmpty(_rows[idx].Key))
            {
                _pressedRow = idx;
                try { Capture = true; } catch { }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                Point cur = Cursor.Position;
                int dx = cur.X - _dragCursor.X;
                int dy = cur.Y - _dragCursor.Y;
                if (dx != 0 || dy != 0)
                {
                    Location = new Point(_dragLoc.X + dx, _dragLoc.Y + dy);
                    _dragMoved = true;
                }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging)
            {
                _dragging = false;
                try { Capture = false; } catch { }
                if (_dragMoved && MovedByUser != null) { try { MovedByUser(); } catch { } }
                return;
            }
            if (_pressedRow >= 0)
            {
                int pr = _pressedRow;
                _pressedRow = -1;
                try { Capture = false; } catch { }
                int idx = RowIndexAt(e.Y);
                if (idx == pr && pr < _rows.Count)
                {
                    string key = _rows[pr].Key;
                    if (!string.IsNullOrEmpty(key) && RowClicked != null) { try { RowClicked(key); } catch { } }
                }
            }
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
            if (!_rowsClickable) _pressedRow = -1;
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
                float baseH = _rows.Count > 0 ? (22f + rowCount * 26f + 15f + 6f) : (22f + 26f + 6f);
                int h = (int)Math.Round(baseH * _scale);
                if (w < 110) w = 110;
                if (h < 28) h = 28;
                if (Width != w || Height != h) Size = new Size(w, h);
                Invalidate();
            }
            catch { }
        }

        /// <summary>
        /// Шрифты панели кэшируются на текущий масштаб и пересоздаются только при его изменении
        /// (OnPaint вызывается часто, а каждый new Font — это GDI+-объект).
        /// </summary>
        private void EnsureFonts(float s)
        {
            if (_fontHeader != null && Math.Abs(_fontScale - s) < 0.0005f) return;
            Font nh = new Font("Segoe UI", Math.Max(7.0f, 8.2f * s), FontStyle.Bold);
            Font ne = new Font("Segoe UI", Math.Max(7.5f, 8.8f * s), FontStyle.Bold);
            Font nf = new Font("Segoe UI", Math.Max(6.2f, 7.2f * s), FontStyle.Regular);
            Font nr = new Font("Segoe UI", Math.Max(7.5f, 9.2f * s), FontStyle.Bold);
            Font oldH = _fontHeader, oldE = _fontEmpty, oldF = _fontFooter, oldR = _fontRow;
            _fontHeader = nh; _fontEmpty = ne; _fontFooter = nf; _fontRow = nr;
            _fontScale = s;
            try { if (oldH != null) oldH.Dispose(); } catch { }
            try { if (oldE != null) oldE.Dispose(); } catch { }
            try { if (oldF != null) oldF.Dispose(); } catch { }
            try { if (oldR != null) oldR.Dispose(); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { if (_fontHeader != null) _fontHeader.Dispose(); } catch { }
                try { if (_fontEmpty != null) _fontEmpty.Dispose(); } catch { }
                try { if (_fontFooter != null) _fontFooter.Dispose(); } catch { }
                try { if (_fontRow != null) _fontRow.Dispose(); } catch { }
                _fontHeader = null; _fontEmpty = null; _fontFooter = null; _fontRow = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float s = _scale;
            EnsureFonts(s);
            int W = ClientSize.Width, H = ClientSize.Height;
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(15, 19, 29))) g.FillRectangle(bg, 0, 0, W, H);
            using (Pen border = new Pen(Color.FromArgb(58, 68, 96), Math.Max(1f, 1f * s))) g.DrawRectangle(border, 0, 0, W - 1, H - 1);
            float pad = 9f * s;

            using (SolidBrush hb = new SolidBrush(Color.FromArgb(158, 170, 198)))
            {
                StringFormat hfmt = new StringFormat();
                hfmt.FormatFlags = StringFormatFlags.NoWrap;
                hfmt.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(Loc.TrText(_title), _fontHeader, hb, new RectangleF(pad, 5f * s, W - pad * 2, 14f * s), hfmt);
                hfmt.Dispose();
            }

            float rowsTop = 22f * s;
            if (_rows.Count == 0)
            {
                using (SolidBrush rb = new SolidBrush(Color.FromArgb(120, 220, 150)))
                {
                    StringFormat fmt = new StringFormat();
                    fmt.Alignment = StringAlignment.Center;
                    fmt.LineAlignment = StringAlignment.Center;
                    fmt.FormatFlags = StringFormatFlags.NoWrap;
                    g.DrawString(Loc.TrText(_emptyText), _fontEmpty, rb, new RectangleF(pad, rowsTop, W - pad * 2, 24f * s), fmt);
                    fmt.Dispose();
                }
                return;
            }

            // подсказка внизу окна
            using (SolidBrush fb = new SolidBrush(Color.FromArgb(125, 136, 164)))
            {
                StringFormat fmt = new StringFormat();
                fmt.Alignment = StringAlignment.Center;
                fmt.LineAlignment = StringAlignment.Center;
                fmt.FormatFlags = StringFormatFlags.NoWrap;
                fmt.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(Loc.TrText(_hint), _fontFooter, fb, new RectangleF(pad - 2, H - 16f * s, W - pad * 2 + 4, 13f * s), fmt);
                fmt.Dispose();
            }

            using (SolidBrush nameBrush = new SolidBrush(Color.FromArgb(238, 242, 250)))
            using (SolidBrush timeBrush = new SolidBrush(Color.FromArgb(255, 170, 150)))
            using (SolidBrush ultBrush = new SolidBrush(Color.FromArgb(255, 205, 120)))
            using (SolidBrush readyBrush = new SolidBrush(Color.FromArgb(120, 220, 150)))
            using (SolidBrush barBg = new SolidBrush(Color.FromArgb(38, 46, 66)))
            using (SolidBrush barBlue = new SolidBrush(Color.FromArgb(225, 95, 80)))
            using (SolidBrush barGreen = new SolidBrush(Color.FromArgb(70, 140, 105)))
            using (SolidBrush barGold = new SolidBrush(Color.FromArgb(235, 165, 60)))
            {
                float rowH = 26f * s;
                for (int i = 0; i < _rows.Count; i++)
                {
                    CooldownRow r = _rows[i];
                    float ry = rowsTop + i * rowH;
                    bool chargeRow = r.MaxCharges > 0 && r.Charges < r.MaxCharges;
                    float rightW = (chargeRow ? 84f : 62f) * s;
                    float nameW = Math.Max(20f, W - pad * 2 - rightW - 4f * s);
                    StringFormat nfmt = new StringFormat();
                    nfmt.FormatFlags = StringFormatFlags.NoWrap;
                    nfmt.Trimming = StringTrimming.EllipsisCharacter;
                    nfmt.LineAlignment = StringAlignment.Center;
                    g.DrawString(Loc.TrText(r.Name ?? ""), _fontRow, nameBrush, new RectangleF(pad, ry, nameW, 17f * s), nfmt);
                    nfmt.Dispose();

                    string cdText = r.Remaining > 0.05 ? ((r.Approx ? "≈" : "") + ((int)Math.Ceiling(r.Remaining)) + (Loc.IsEnglish ? "s" : "с")) : "";
                    string right;
                    bool isReadyLike = r.Remaining <= 0.05;
                    if (!string.IsNullOrEmpty(r.CustomRight))
                    {
                        right = r.CustomRight;
                    }
                    else if (chargeRow)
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
                    g.DrawString(Loc.TrText(right), _fontRow, rb, new RectangleF(W - pad - rightW, ry, rightW, 17f * s), rfmt);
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
                    else if (r.Total > 0.05)
                    {
                        // готовая способность: тонкая зелёная полоска
                        frac = 1f;
                    }
                    float barY = ry + 19f * s;
                    float barH = Math.Max(2f, 3f * s);
                    float barW = W - pad * 2;
                    g.FillRectangle(barBg, pad, barY, barW, barH);
                    if (frac > 0.005f)
                    {
                        bool readyRow = r.Remaining <= 0.05;
                        SolidBrush fb = readyRow ? barGreen : (r.Ultimate ? barGold : (frac < 0.25f ? barGreen : barBlue));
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
