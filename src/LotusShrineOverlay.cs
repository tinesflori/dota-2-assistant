using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>Данные таблички, «приклеенной» к шрайну Lotus Pool на экране.</summary>
    public class LotusShrineTag
    {
        public int AnchorX;        // координата на экране, куда указывает носик таблички
        public int AnchorY;
        public int Remaining;
        public int Interval;
        public int NextSpawnAt;
        public string TierShort = "Healing";
        public int Expected;
        public int Max = 6;
        public bool Full;
        public bool Flash;
        public bool Turbo;
    }

    /// <summary>
    /// Оверлей табличек контроллера лотосов, привязанных к видимым на экране шрайнам Lotus Pool.
    /// До двух маленьких click-through layered-окон (per-pixel alpha), перерисовка только при
    /// смене секунды/состояния; в покое таймеров нет.
    /// </summary>
    public class LotusShrineOverlay : IDisposable
    {
        private class Slot
        {
            public TagWindow Window;
            public Bitmap Bitmap;
            public string Key = "";
            public bool Visible;
        }

        private readonly List<Slot> _slots = new List<Slot>();
        private const int MaxTags = 2;

        public int VisibleCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _slots.Count; i++) if (_slots[i].Visible) n++;
                return n;
            }
        }

        public int LastBitmapWidth { get; private set; }
        public int LastBitmapHeight { get; private set; }

        private static string BuildKey(LotusShrineTag t, int w, int h, int opacity)
        {
            return (t.Flash ? "1" : "0") + "|" + t.Remaining + "|" + t.Interval + "|" + t.NextSpawnAt + "|" +
                   t.TierShort + "|" + t.Expected + "/" + t.Max + "|" + (t.Full ? "1" : "0") + "|" +
                   (t.Turbo ? "1" : "0") + "|" + w + "x" + h + "|" + opacity;
        }

        /// <summary>Показать/обновить таблички у шрайнов; tags=null/пусто — скрыть все.</summary>
        public void SetTags(List<LotusShrineTag> tags, float uiScale, int opacityPercent)
        {
            while (_slots.Count < MaxTags)
            {
                Slot s = new Slot();
                s.Window = new TagWindow();
                _slots.Add(s);
            }
            if (uiScale < 0.6f) uiScale = 0.6f;
            if (uiScale > 1.8f) uiScale = 1.8f;
            if (opacityPercent < 25) opacityPercent = 25;
            if (opacityPercent > 100) opacityPercent = 100;
            int n = tags != null ? Math.Min(tags.Count, MaxTags) : 0;
            int w = (int)Math.Round(280f * uiScale);
            int h = (int)Math.Round(68f * uiScale);
            if (w < 120) w = 120;
            if (h < 40) h = 40;
            Rectangle scr = Screen.PrimaryScreen.Bounds;
            try
            {
                for (int i = 0; i < MaxTags; i++)
                {
                    Slot s = _slots[i];
                    if (i >= n)
                    {
                        HideSlot(s);
                        continue;
                    }
                    LotusShrineTag t = tags[i];
                    string key = BuildKey(t, w, h, opacityPercent);
                    if (s.Bitmap == null || s.Bitmap.Width != w || s.Bitmap.Height != h || s.Key != key)
                    {
                        try { if (s.Bitmap != null) s.Bitmap.Dispose(); } catch { }
                        s.Bitmap = RenderTag(t, w, h, uiScale, opacityPercent);
                        s.Key = key;
                    }
                    LastBitmapWidth = w;
                    LastBitmapHeight = h;
                    int x = t.AnchorX - w / 2;
                    int y = t.AnchorY - h;
                    if (y < scr.Top + 2) y = scr.Top + 2;
                    if (x < scr.Left + 2) x = scr.Left + 2;
                    if (x + w > scr.Right - 2) x = scr.Right - w - 2;
                    s.Window.ShowTag(s.Bitmap, x, y);
                    s.Visible = true;
                }
            }
            catch { }
        }

        private static void HideSlot(Slot s)
        {
            s.Visible = false;
            try { s.Window.HideTag(); } catch { }
        }

        public void Clear()
        {
            for (int i = 0; i < _slots.Count; i++) HideSlot(_slots[i]);
        }

        private static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static Bitmap RenderTag(LotusShrineTag t, int W, int H, float s, int opacityPercent)
        {
            Bitmap bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                float pointer = 10f * s;
                float mainH = H - pointer;
                float pad = 12f * s;
                int bgA = (int)Math.Round(240.0 * opacityPercent / 100.0);
                if (bgA < 150) bgA = 150;
                Color bg = Color.FromArgb(bgA, 13, 17, 27);
                Color borderCol = t.Flash ? Color.FromArgb(240, 110, 225, 155) : Color.FromArgb(220, 78, 104, 150);
                Color accent = Color.FromArgb(255, 150, 180, 218);
                Color warm = Color.FromArgb(255, 255, 178, 156);
                Color green = Color.FromArgb(255, 118, 235, 152);
                Color light = Color.FromArgb(255, 220, 228, 242);

                RectangleF rect = new RectangleF(0.6f, 0.6f, W - 1.2f, mainH - 1.2f);
                using (GraphicsPath path = RoundRect(rect, 9f * s))
                using (SolidBrush bgBrush = new SolidBrush(bg))
                using (Pen border = new Pen(borderCol, Math.Max(1.2f, 1.35f * s)))
                {
                    g.FillPath(bgBrush, path);
                    g.DrawPath(border, path);
                }

                // Носик-указатель на шрайн (бесшовно под нижней границей карточки).
                float cx = W / 2f;
                float tipY = H - 1.2f;
                float baseY = mainH - 1.0f;
                PointF[] tri = new PointF[]
                {
                    new PointF(cx - 8.5f * s, baseY),
                    new PointF(cx, tipY),
                    new PointF(cx + 8.5f * s, baseY)
                };
                using (SolidBrush bgBrush = new SolidBrush(bg))
                using (Pen border = new Pen(borderCol, Math.Max(1.2f, 1.35f * s)))
                {
                    g.FillPolygon(bgBrush, tri);
                    border.StartCap = LineCap.Round;
                    border.EndCap = LineCap.Round;
                    g.DrawLines(border, new PointF[] { tri[0], tri[1], tri[2] });
                }

                // Верхняя строка: «ЛОТУС · 27:00 · HEALING»
                string head = (t.Flash ? "ЛОТУС · СЛЕДУЮЩИЙ " : "ЛОТУС · ") +
                              LotusSchedule.FormatClock(t.NextSpawnAt) + " · " + (t.TierShort ?? "").ToUpperInvariant();
                using (Font hf = new Font("Segoe UI", Math.Max(6.5f, 8.1f * s), FontStyle.Bold))
                using (SolidBrush hb = new SolidBrush(accent))
                using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap))
                {
                    sf.Trimming = StringTrimming.EllipsisCharacter;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(Loc.TrText(head), hf, hb, new RectangleF(pad, 5f * s, W - pad * 2f, 16f * s), sf);
                }

                // Крупно: обратный отсчёт или «СПАВН!»
                string big = t.Flash ? "СПАВН!" : LotusSchedule.FormatClock(t.Remaining);
                using (Font bf = new Font("Segoe UI", Math.Max(10f, 17.5f * s), FontStyle.Bold))
                using (SolidBrush bb = new SolidBrush(t.Flash ? green : warm))
                using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap))
                {
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(Loc.TrText(big), bf, bb, new RectangleF(pad - 1f, 19f * s, 118f * s, 29f * s), sf);
                }

                // Справа: «6/6 полон» / «3/6 в пуле» / «заспавнился!»
                string right = t.Flash ? "заспавнился!" :
                               ((t.Expected + "/" + t.Max) + (t.Full ? " полон" : " в пуле"));
                using (Font rf = new Font("Segoe UI", Math.Max(7.2f, 9.4f * s), FontStyle.Bold))
                using (SolidBrush rb = new SolidBrush(t.Flash ? Color.FromArgb(255, 165, 238, 185) : (t.Full ? Color.FromArgb(255, 255, 196, 150) : light)))
                using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap))
                {
                    sf.Alignment = StringAlignment.Far;
                    sf.LineAlignment = StringAlignment.Center;
                    sf.Trimming = StringTrimming.EllipsisCharacter;
                    g.DrawString(Loc.TrText(right), rf, rb, new RectangleF(W * 0.42f, 27f * s, W * 0.58f - pad, 19f * s), sf);
                }

                // Полоса прогресса до спавна
                float barX = pad;
                float barY = mainH - 13f * s;
                float barW = W - pad * 2f;
                float barH = Math.Max(2.5f, 3.1f * s);
                using (SolidBrush bgBar = new SolidBrush(Color.FromArgb(150, 38, 46, 66)))
                    g.FillRectangle(bgBar, barX, barY, barW, barH);
                float frac;
                Color barCol;
                if (t.Flash) { frac = 1f; barCol = Color.FromArgb(235, 105, 215, 145); }
                else
                {
                    frac = t.Interval > 0 ? Math.Max(0f, Math.Min(1f, (float)t.Remaining / t.Interval)) : 0f;
                    barCol = t.Remaining <= 30 ? Color.FromArgb(235, 102, 208, 142) : Color.FromArgb(235, 220, 112, 95);
                }
                if (frac > 0.004f)
                    using (SolidBrush fill = new SolidBrush(barCol))
                        g.FillRectangle(fill, barX, barY, Math.Max(1f, barW * frac), barH);
            }
            return bmp;
        }

        public void Dispose()
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                try { if (_slots[i].Window != null) { _slots[i].Window.Close(); _slots[i].Window.Dispose(); } } catch { }
                try { if (_slots[i].Bitmap != null) _slots[i].Bitmap.Dispose(); } catch { }
            }
            _slots.Clear();
        }

        private class TagWindow : Form
        {
            [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
            [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
            [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
            [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
            [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
            [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
            [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
            [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);

            [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
            [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
            [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

            private const int WS_EX_TRANSPARENT = 0x00000020;
            private const int WS_EX_TOOLWINDOW = 0x00000080;
            private const int WS_EX_LAYERED = 0x00080000;
            private const int WS_EX_NOACTIVATE = 0x08000000;
            private const int ULW_ALPHA = 2;
            private const byte AC_SRC_OVER = 0, AC_SRC_ALPHA = 1;
            private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010;
            private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

            public TagWindow()
            {
                Text = "Dota 2 Помощник — лотос";
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                Size = new Size(1, 1);
                Location = new Point(-10000, -10000);
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }

            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                    return cp;
                }
            }
            protected override void OnPaintBackground(PaintEventArgs e) { }
            protected override void OnPaint(PaintEventArgs e) { }

            public void HideTag()
            {
                try { if (Visible) Hide(); } catch { }
            }

            public void ShowTag(Bitmap bmp, int x, int y)
            {
                if (bmp == null) return;
                try
                {
                    if (!IsHandleCreated || !Visible)
                    {
                        Location = new Point(-10000, -10000);
                        Show();
                    }
                    IntPtr screenDc = IntPtr.Zero, memDc = IntPtr.Zero, hBitmap = IntPtr.Zero, old = IntPtr.Zero;
                    try
                    {
                        screenDc = GetDC(IntPtr.Zero);
                        memDc = CreateCompatibleDC(screenDc);
                        hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                        old = SelectObject(memDc, hBitmap);
                        POINT dst = new POINT(); dst.X = x; dst.Y = y;
                        SIZE size = new SIZE(); size.cx = bmp.Width; size.cy = bmp.Height;
                        POINT src = new POINT(); src.X = 0; src.Y = 0;
                        BLENDFUNCTION blend = new BLENDFUNCTION();
                        blend.BlendOp = AC_SRC_OVER;
                        blend.BlendFlags = 0;
                        blend.SourceConstantAlpha = 255;
                        blend.AlphaFormat = AC_SRC_ALPHA;
                        UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
                        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                    }
                    finally
                    {
                        try { if (old != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, old); } catch { }
                        try { if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap); } catch { }
                        try { if (memDc != IntPtr.Zero) DeleteDC(memDc); } catch { }
                        try { if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc); } catch { }
                    }
                }
                catch { }
            }
        }
    }
}
