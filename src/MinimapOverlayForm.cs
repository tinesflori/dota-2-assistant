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

        public class Marker
        {
            public int HeroId;
            public float NormX;
            public float NormY;
            public bool VisibleNow;
            public double AgeSeconds;
        }

        private List<Marker> _markers = new List<Marker>();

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
            _markers = markers ?? new List<Marker>();
            RenderLayered();
        }

        public int MarkerCount { get { return _markers.Count; } }

        private void DrawMarkers(Graphics g, int W, int H)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            foreach (Marker m in _markers)
            {
                int cx = (int)Math.Round(m.NormX * W);
                int cy = (int)Math.Round(m.NormY * H);
                bool live = m.VisibleNow && m.AgeSeconds < 1.8;
                int radius = Math.Max(12, (int)Math.Round(W * 0.062));
                if (live)
                {
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(38, 255, 55, 45)))
                        g.FillEllipse(fill, cx - radius, cy - radius, radius * 2, radius * 2);
                    using (Pen pen = new Pen(Color.FromArgb(240, 255, 60, 45), 3f))
                        g.DrawEllipse(pen, cx - radius, cy - radius, radius * 2, radius * 2);
                }
                else
                {
                    int alpha = m.AgeSeconds > 25 ? 95 : (m.AgeSeconds > 8 ? 140 : 195);
                    Bitmap icon = MinimapAssets.GetIconBitmap(m.HeroId);
                    int isz = Math.Max(18, (int)Math.Round(W * 0.094));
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
                    {
                        using (Pen dashed = (Pen)pen.Clone())
                        {
                            dashed.DashStyle = DashStyle.Dash;
                            g.DrawEllipse(dashed, cx - radius, cy - radius, radius * 2, radius * 2);
                        }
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
                    IntPtr screenDc = GetDC(IntPtr.Zero);
                    IntPtr memDc = CreateCompatibleDC(screenDc);
                    IntPtr hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                    IntPtr old = SelectObject(memDc, hBitmap);
                    try
                    {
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
                        SelectObject(memDc, old);
                        DeleteObject(hBitmap);
                        DeleteDC(memDc);
                        ReleaseDC(IntPtr.Zero, screenDc);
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
                if (IsHandleCreated) SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
            }
            catch { }
        }
    }
}
