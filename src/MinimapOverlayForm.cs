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
    /// Прозрачное (per-pixel alpha через UpdateLayeredWindow) окно поверх мини-карты Dota 2:
    /// рисует метки последнего местонахождения вражеских героев. Не забирает фокус и пропускает клики.
    /// </summary>
    public class MinimapOverlayForm : Form
    {
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int ULW_ALPHA = 2;
        private const byte AC_SRC_OVER = 0, AC_SRC_ALPHA = 1;

        /// <summary>Сколько секунд метка «герой только что был здесь» считается свежей (рисуется яркое кольцо).</summary>
        public const double FreshSeconds = 1.2;
        /// <summary>
        /// Сколько секунд красная метка последнего места героя остаётся на карте после того, как он пропал из видимости.
        /// Враг часто виден на мини-карте всего пару секунд (и его иконка может быть перекрыта твоей), поэтому
        /// 3 секунды было слишком мало — метка исчезала раньше, чем игрок успевал посмотреть на карту.
        /// Теперь метка живёт 15 секунд (первые ~4 с почти яркая, затем плавно гаснет).
        /// </summary>
        public const double LingerSeconds = 15.0;

        public class Marker
        {
            public int HeroId; // 0 — неизвестный враг (контакт поверх своей иконки), рисуется красная метка «!»
            public float NormX;
            public float NormY;
            public bool VisibleNow;
            public double AgeSeconds;
        }

        private List<Marker> _markers = new List<Marker>();
        private int _lastKeepOnTopTick = 0;

        public MinimapOverlayForm()
        {
            Text = "Метки врагов на мини-карте — Dota 2 Помощник";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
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

        public void SetMarkers(List<Marker> markers)
        {
            bool had = _markers != null && _markers.Count > 0;
            _markers = markers ?? new List<Marker>();
            // Когда меток не было и нет — не перерисовываем прозрачный layered-bitmap каждый тик.
            if (!had && _markers.Count == 0) return;
            RenderLayered();
        }

        public int MarkerCount { get { return _markers.Count; } }

        private void DrawMarkers(Graphics g, int W, int H)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            foreach (Marker m in _markers)
            {
                if (m.AgeSeconds > LingerSeconds) continue; // устаревшие метки не рисуем
                int cx = (int)Math.Round(m.NormX * W);
                int cy = (int)Math.Round(m.NormY * H);
                bool live = m.VisibleNow && m.AgeSeconds < FreshSeconds;
                int radius = Math.Max(12, (int)Math.Round(W * 0.062));
                // Плавное затухание последней метки за LingerSeconds секунд после пропажи героя.
                // Первые ~4 секунды держим метку почти полностью яркой, затем плавно гасим до 15-й секунды.
                double fadeT = (m.AgeSeconds - 4.0) / Math.Max(0.1, LingerSeconds - 4.0);
                if (fadeT < 0) fadeT = 0;
                if (fadeT > 1) fadeT = 1;
                int fadeAlpha = (int)Math.Round(240 - 190 * fadeT); // 240 -> 50
                bool generic = m.HeroId <= 0;
                if (generic)
                {
                    // Неизвестный враг (например, стоял вплотную/поверх нашей иконки — видна только его красная стрелка):
                    // рисуем красную метку «!» на месте последнего контакта.
                    int alpha = live ? 255 : fadeAlpha;
                    int r = Math.Max(8, (int)Math.Round(W * 0.043));
                    if (!live)
                    {
                        using (Pen dp = new Pen(Color.FromArgb(Math.Min(fadeAlpha, 200), 255, 65, 50), 2.2f))
                        using (Pen dashed = (Pen)dp.Clone())
                        {
                            dashed.DashStyle = DashStyle.Dash;
                            g.DrawEllipse(dashed, cx - radius, cy - radius, radius * 2, radius * 2);
                        }
                    }
                    using (SolidBrush br = new SolidBrush(Color.FromArgb(alpha, 235, 40, 35)))
                        g.FillEllipse(br, cx - r, cy - r, r * 2, r * 2);
                    using (Pen wp = new Pen(Color.FromArgb(alpha, 255, 255, 255), 2f))
                        g.DrawEllipse(wp, cx - r, cy - r, r * 2, r * 2);
                    using (SolidBrush wb = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
                    using (StringFormat sf = new StringFormat())
                    using (Font font = new Font("Segoe UI", Math.Max(9f, W * 0.058f), FontStyle.Bold, GraphicsUnit.Pixel))
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        g.DrawString("!", font, wb, new RectangleF(cx - r, cy - r - W * 0.004f, r * 2, r * 2), sf);
                    }
                    continue;
                }
                if (live)
                {
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(38, 255, 55, 45)))
                        g.FillEllipse(fill, cx - radius, cy - radius, radius * 2, radius * 2);
                    using (Pen pen = new Pen(Color.FromArgb(240, 255, 60, 45), 3f))
                        g.DrawEllipse(pen, cx - radius, cy - radius, radius * 2, radius * 2);
                }
                else
                {
                    int alpha = fadeAlpha;
                    Bitmap icon = MinimapAssets.GetIconBitmap(m.HeroId);
                    int isz = Math.Max(18, (int)Math.Round(W * 0.11));
                    if (icon != null)
                    {
                        using (ImageAttributes ia = new ImageAttributes())
                        {
                            ColorMatrix cm = new ColorMatrix();
                            cm.Matrix33 = alpha / 255f;
                            ia.SetColorMatrix(cm);
                            Rectangle dst = new Rectangle(cx - isz / 2, cy - isz / 2, isz, isz);
                            g.DrawImage(icon, dst, 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel, ia);
                        }
                    }
                    using (Pen pen = new Pen(Color.FromArgb(alpha, 255, 65, 50), 2.4f))
                    using (Pen dashed = (Pen)pen.Clone())
                    {
                        dashed.DashStyle = DashStyle.Dash;
                        g.DrawEllipse(dashed, cx - radius, cy - radius, radius * 2, radius * 2);
                    }
                    if (icon == null)
                    {
                        using (SolidBrush fb = new SolidBrush(Color.FromArgb(alpha, 255, 70, 55)))
                            g.FillEllipse(fb, cx - radius + 2, cy - radius + 2, radius * 2 - 4, radius * 2 - 4);
                    }
                }
            }
        }

        /// <summary>Отрисовка меток в bitmap (для тестов/превью).</summary>
        public Bitmap RenderPreview(bool withDarkBackground)
        {
            int W = Math.Max(1, Width), H = Math.Max(1, Height);
            Bitmap bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                if (withDarkBackground) g.Clear(Color.FromArgb(30, 50, 40)); else g.Clear(Color.Transparent);
                DrawMarkers(g, W, H);
            }
            return bmp;
        }

        private void RenderLayered()
        {
            try
            {
                if (!IsHandleCreated) return;
                int W = Width, H = Height;
                if (W <= 0 || H <= 0) return;
                using (Bitmap bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Transparent);
                        DrawMarkers(g, W, H);
                    }
                    IntPtr screenDc = IntPtr.Zero;
                    IntPtr memDc = IntPtr.Zero;
                    IntPtr hBitmap = IntPtr.Zero;
                    IntPtr old = IntPtr.Zero;
                    try
                    {
                        screenDc = GetDC(IntPtr.Zero);
                        memDc = CreateCompatibleDC(screenDc);
                        hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                        old = SelectObject(memDc, hBitmap);
                        POINT pptDst = new POINT(); pptDst.X = Left; pptDst.Y = Top;
                        SIZE psize = new SIZE(); psize.cx = W; psize.cy = H;
                        POINT pptSrc = new POINT(); pptSrc.X = 0; pptSrc.Y = 0;
                        BLENDFUNCTION blend = new BLENDFUNCTION();
                        blend.BlendOp = AC_SRC_OVER;
                        blend.BlendFlags = 0;
                        blend.SourceConstantAlpha = 255;
                        blend.AlphaFormat = AC_SRC_ALPHA;
                        UpdateLayeredWindow(Handle, screenDc, ref pptDst, ref psize, memDc, ref pptSrc, 0, ref blend, ULW_ALPHA);
                    }
                    finally
                    {
                        try { if (old != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, old); } catch { }
                        try { if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap); } catch { }
                        try { if (memDc != IntPtr.Zero) DeleteDC(memDc); } catch { }
                        try { if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc); } catch { }
                    }
                }
            }
            catch { }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            RenderLayered();
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            RenderLayered();
        }

        public void KeepOnTop()
        {
            try
            {
                // Не вызываем SetWindowPos несколько раз в секунду: достаточно проверять раз в секунду.
                int now = Environment.TickCount;
                if (unchecked(now - _lastKeepOnTopTick) < 1000) return;
                _lastKeepOnTopTick = now;
                if (IsHandleCreated) SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
            }
            catch { }
        }
    }
}
