using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Слой маленьких прозрачных окон-звёзд поверх крипов. Каждая звезда — отдельное
    /// click-through layered-окно (per-pixel alpha), поэтому перерисовка дешёвая и не
    /// нагружает ПК полноэкранным bitmap. Зелёная = бить/денаить, красная = ждать.
    /// </summary>
    public class LastHitOverlay : IDisposable
    {
        private readonly int _size;
        private List<StarWindow> _pool = new List<StarWindow>();
        private int _visible = 0;

        public int StarSize { get { return _size; } }
        public int VisibleCount { get { return _visible; } }
        public int PoolCount { get { return _pool.Count; } }

        public static int DefaultStarSize()
        {
            double s = Screen.PrimaryScreen.Bounds.Height / 1080.0;
            if (s < 0.5) s = 0.5;
            return Math.Max(18, Math.Min(48, (int)Math.Round(26.0 * s)));
        }

        public LastHitOverlay()
        {
            // Меньше и мягче, чем раньше (26 px вместо 34) — не «режет» глаза в бою.
            _size = DefaultStarSize();
        }

        public void SetStars(List<LastHitStarInfo> stars)
        {
            int n = stars != null ? stars.Count : 0;
            if (n > 16) n = 16;
            while (_pool.Count < n)
            {
                StarWindow w = new StarWindow(_size);
                _pool.Add(w);
            }
            List<LastHitStarInfo> list = new List<LastHitStarInfo>();
            if (stars != null) for (int i = 0; i < n; i++) list.Add(stars[i]);
            int screenW = 1920;
            try { screenW = Screen.PrimaryScreen.Bounds.Width; } catch { }
            List<Point> pos = LayoutStarPositions(list, _size, screenW);
            // Сначала рисуем красные, потом зелёные — при касании/перекрытии зелёная остаётся сверху.
            int slot = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                bool wantGreen = pass == 1;
                for (int i = 0; i < n; i++)
                {
                    if (list[i].Green != wantGreen) continue;
                    _pool[slot].ShowStar(pos[i].X, pos[i].Y, list[i].Green);
                    slot++;
                }
            }
            for (int i = slot; i < _pool.Count; i++) _pool[i].HideStar();
            _visible = n;
        }

        /// <summary>
        /// Разводит перекрывающиеся звёзды по X (приоритет у зелёных — они остаются на месте),
        /// чтобы при двух полосках рядом были видны обе. Возвращает центры в исходном порядке.
        /// </summary>
        public static List<Point> LayoutStarPositions(List<LastHitStarInfo> stars, int size, int screenWidth)
        {
            int n = stars != null ? Math.Min(16, stars.Count) : 0;
            List<Point> res = new List<Point>(n);
            if (n == 0) return res;
            if (screenWidth < size * 2 + 8) screenWidth = size * 2 + 8;
            int margin = size / 2 + 2;
            for (int i = 0; i < n; i++) res.Add(Point.Empty);
            bool[] placed = new bool[n];
            int minDist = Math.Max(8, size - 3);
            int minDist2 = minDist * minDist;
            int gap = Math.Max(8, size - 2);
            // Зелёные размещаем первыми (они важнее для ластхита и остаются у своей полоски).
            List<int> order = new List<int>(n);
            for (int i = 0; i < n; i++) if (stars[i].Green) order.Add(i);
            for (int i = 0; i < n; i++) if (!stars[i].Green) order.Add(i);
            for (int oi = 0; oi < order.Count; oi++)
            {
                int i = order[oi];
                LastHitStarInfo st = stars[i];
                int cy = st.Y - 2 - size / 2;
                if (cy < size / 2 + 2) cy = size / 2 + 2;
                int baseX = st.X;
                int chosen = baseX;
                bool found = false;
                for (int attempt = 0; attempt <= 24 && !found; attempt++)
                {
                    int k = (attempt + 1) / 2;
                    int dir = (attempt % 2 == 1) ? 1 : -1;
                    int cx = attempt == 0 ? baseX : baseX + dir * k * gap;
                    if (cx < margin || cx > screenWidth - margin) continue;
                    bool free = true;
                    for (int j = 0; j < n; j++)
                    {
                        if (!placed[j]) continue;
                        int dx = cx - res[j].X, dy = cy - res[j].Y;
                        if (dx * dx + dy * dy < minDist2) { free = false; break; }
                    }
                    if (free) { chosen = cx; found = true; }
                }
                if (!found)
                {
                    int dir = (i % 2 == 0) ? 1 : -1;
                    chosen = Math.Max(margin, Math.Min(screenWidth - margin, baseX + dir * gap));
                }
                res[i] = new Point(chosen, cy);
                placed[i] = true;
            }
            return res;
        }

        public void HideAll()
        {
            for (int i = 0; i < _pool.Count; i++) _pool[i].HideStar();
            _visible = 0;
        }

        public void Dispose()
        {
            for (int i = 0; i < _pool.Count; i++)
            {
                try { _pool[i].Close(); _pool[i].Dispose(); } catch { }
            }
            _pool.Clear();
            _visible = 0;
        }

        private class StarWindow : Form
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

            private static readonly object _cacheLock = new object();
            private static readonly Dictionary<string, Bitmap> _cache = new Dictionary<string, Bitmap>();
            private readonly int _size;

            public StarWindow(int size)
            {
                _size = size;
                Text = "Dota 2 Помощник — ластхит";
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                Size = new Size(size, size);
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

            public void ShowStar(int centerX, int centerY, bool green)
            {
                try
                {
                    Bitmap bmp = GetStarBitmap(green, _size);
                    if (bmp == null) return;
                    if (!IsHandleCreated || !Visible)
                    {
                        Location = new Point(-10000, -10000);
                        Show();
                    }
                    Render(bmp, centerX - _size / 2, centerY - _size / 2);
                    // UpdateLayeredWindow/Show may leave the first layered window without WS_EX_TOPMOST
                    // (then it stays behind the game and is invisible). Явно поднимаем каждую звезду наверх.
                    try { SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); } catch { }
                }
                catch { }
            }

            public void HideStar()
            {
                try { if (Visible) Hide(); } catch { }
            }

            private void Render(Bitmap bmp, int x, int y)
            {
                IntPtr screenDc = IntPtr.Zero, memDc = IntPtr.Zero, hBitmap = IntPtr.Zero, old = IntPtr.Zero;
                try
                {
                    screenDc = GetDC(IntPtr.Zero);
                    memDc = CreateCompatibleDC(screenDc);
                    hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                    old = SelectObject(memDc, hBitmap);
                    POINT dst = new POINT(); dst.X = x; dst.Y = y;
                    SIZE size = new SIZE(); size.cx = _size; size.cy = _size;
                    POINT src = new POINT(); src.X = 0; src.Y = 0;
                    BLENDFUNCTION blend = new BLENDFUNCTION();
                    blend.BlendOp = AC_SRC_OVER;
                    blend.BlendFlags = 0;
                    blend.SourceConstantAlpha = 255;
                    blend.AlphaFormat = AC_SRC_ALPHA;
                    UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
                }
                catch { }
                finally
                {
                    try { if (old != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, old); } catch { }
                    try { if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap); } catch { }
                    try { if (memDc != IntPtr.Zero) DeleteDC(memDc); } catch { }
                    try { if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc); } catch { }
                }
            }

            private static Bitmap GetStarBitmap(bool green, int size)
            {
                string key = (green ? "g" : "r") + "|" + size;
                lock (_cacheLock)
                {
                    Bitmap cached;
                    if (_cache.TryGetValue(key, out cached)) return cached;
                    Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.Clear(Color.Transparent);
                        float cx = size / 2f, cy = size / 2f + size * 0.02f;
                        float outer = size * 0.44f, inner = size * 0.19f;
                        PointF[] pts = new PointF[10];
                        for (int i = 0; i < 10; i++)
                        {
                            double ang = -Math.PI / 2.0 + i * Math.PI / 5.0;
                            float rad = (i % 2 == 0) ? outer : inner;
                            pts[i] = new PointF(cx + (float)(Math.Cos(ang) * rad), cy + (float)(Math.Sin(ang) * rad));
                        }
                        Color fill = green ? Color.FromArgb(224, 82, 214, 128) : Color.FromArgb(224, 232, 92, 92);
                        Color outline = green ? Color.FromArgb(180, 14, 68, 32) : Color.FromArgb(180, 88, 18, 18);
                        using (Pen border = new Pen(outline, Math.Max(1.3f, size * 0.095f)))
                        using (SolidBrush br = new SolidBrush(fill))
                        {
                            border.LineJoin = LineJoin.Round;
                            g.FillPolygon(br, pts);
                            g.DrawPolygon(border, pts);
                        }
                    }
                    _cache[key] = bmp;
                    return bmp;
                }
            }
        }
    }
}
