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
    /// Настраиваемые партиклы на успешный ластхит / денай. Каждый всплеск — отдельное
    /// маленькое click-through layered-окно, которое живёт ~0.5–0.9 с и анимируется 30 к/с;
    /// в покое таймер и окна не работают.
    /// </summary>
    public class LastHitParticleOverlay : IDisposable
    {
        private class Particle
        {
            public float X0, Y0, VX, VY, Gravity, Size, Rot, VRot, Delay, Life;
            public Color Color;
        }

        private class Burst
        {
            public bool Active;
            public bool Deny;
            public string Style = "sparks";
            public float SizeScale = 1f;
            public int X, Y, WindowSize;
            public double Elapsed, Duration;
            public readonly List<Particle> Particles = new List<Particle>();
            public Bitmap Bitmap;
            public BurstWindow Window;
        }

        private readonly List<Burst> _bursts = new List<Burst>();
        private readonly Timer _timer = new Timer();
        private readonly Random _rnd = new Random();
        private DateTime _lastTickUtc = DateTime.UtcNow;

        public int ActiveCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _bursts.Count; i++) if (_bursts[i].Active) n++;
                return n;
            }
        }

        public int WindowCount { get { return _bursts.Count; } }

        public LastHitParticleOverlay()
        {
            _timer.Interval = 33;
            _timer.Tick += delegate { try { Tick(); } catch { } };
        }

        public void Trigger(int screenX, int screenY, bool deny, AppSettings s)
        {
            if (s == null || !s.LastHitParticlesEnabled) return;
            string style = LastHitParticles.NormalizeStyle(s.LastHitParticleStyle);
            Color baseColor = LastHitParticles.GetColor(deny ? s.LastHitParticleColorDeny : s.LastHitParticleColorHit);
            int sizePct = Math.Max(50, Math.Min(160, s.LastHitParticleSize));
            int count = Math.Max(4, Math.Min(24, s.LastHitParticleCount));
            float scale = sizePct / 100f;
            int winSize = (int)Math.Round(220 * scale);
            if (winSize < 120) winSize = 120;
            if (winSize > 360) winSize = 360;
            if ((winSize & 1) != 0) winSize++;

            Burst b = null;
            for (int i = 0; i < _bursts.Count; i++) if (!_bursts[i].Active) { b = _bursts[i]; break; }
            if (b == null)
            {
                if (_bursts.Count >= 8)
                {
                    // Все окна заняты — переиспользуем самое старое.
                    double oldest = -1;
                    for (int i = 0; i < _bursts.Count; i++)
                        if (_bursts[i].Elapsed > oldest) { oldest = _bursts[i].Elapsed; b = _bursts[i]; }
                    if (b == null) return;
                }
                else
                {
                    b = new Burst();
                    b.Window = new BurstWindow();
                    _bursts.Add(b);
                }
            }
            if (b.Bitmap == null || b.Bitmap.Width != winSize)
            {
                if (b.Bitmap != null) { try { b.Bitmap.Dispose(); } catch { } }
                b.Bitmap = new Bitmap(winSize, winSize, PixelFormat.Format32bppArgb);
            }
            b.WindowSize = winSize;
            b.X = screenX;
            b.Y = screenY;
            b.Deny = deny;
            b.Style = style;
            b.SizeScale = scale;
            b.Elapsed = 0;
            b.Particles.Clear();
            double maxLife = 0;

            Color light = MixColor(baseColor, Color.White, 0.35f);
            Color dark = MixColor(baseColor, Color.Black, 0.15f);

            if (style == "confetti")
            {
                for (int i = 0; i < count; i++)
                {
                    Particle p = new Particle();
                    p.X0 = ((float)_rnd.NextDouble() - 0.5f) * 26f * scale;
                    p.Y0 = ((float)_rnd.NextDouble() - 0.5f) * 12f * scale;
                    double ang = (-90f + ((float)_rnd.NextDouble() - 0.5f) * 120f) * Math.PI / 180.0;
                    float sp = (130f + (float)_rnd.NextDouble() * 150f) * scale;
                    p.VX = (float)Math.Cos(ang) * sp;
                    p.VY = (float)Math.Sin(ang) * sp;
                    p.Gravity = 330f * scale;
                    p.Size = (4.0f + (float)_rnd.NextDouble() * 4.0f) * scale;
                    p.Rot = (float)_rnd.NextDouble() * 360f;
                    p.VRot = ((float)_rnd.NextDouble() - 0.5f) * 700f;
                    p.Life = 0.62f + (float)_rnd.NextDouble() * 0.38f;
                    p.Color = (i % 3 == 0) ? light : ((i % 3 == 1) ? baseColor : dark);
                    b.Particles.Add(p);
                    if (p.Life > maxLife) maxLife = p.Life;
                }
            }
            else if (style == "ring")
            {
                for (int i = 0; i < count; i++)
                {
                    Particle p = new Particle();
                    double ang = i * 2.0 * Math.PI / count + ((float)_rnd.NextDouble() - 0.5f) * 0.28;
                    float r0 = 9f * scale;
                    p.X0 = (float)Math.Cos(ang) * r0;
                    p.Y0 = (float)Math.Sin(ang) * r0;
                    float sp = (125f + (float)_rnd.NextDouble() * 55f) * scale;
                    p.VX = (float)Math.Cos(ang) * sp;
                    p.VY = (float)Math.Sin(ang) * sp;
                    p.Gravity = 0f;
                    p.Size = (3.2f + (float)_rnd.NextDouble() * 2.6f) * scale;
                    p.Life = 0.45f + (float)_rnd.NextDouble() * 0.20f;
                    p.Color = (i % 2 == 0) ? light : baseColor;
                    b.Particles.Add(p);
                    if (p.Life > maxLife) maxLife = p.Life;
                }
                if (maxLife < 0.38) maxLife = 0.38;
            }
            else if (style == "stars")
            {
                for (int i = 0; i < count; i++)
                {
                    Particle p = new Particle();
                    double ang = _rnd.NextDouble() * Math.PI * 2.0;
                    float sp = (45f + (float)_rnd.NextDouble() * 130f) * scale;
                    p.X0 = 0; p.Y0 = 0;
                    p.VX = (float)Math.Cos(ang) * sp;
                    p.VY = (float)Math.Sin(ang) * sp - 18f * scale;
                    p.Gravity = 28f * scale;
                    p.Size = (5.5f + (float)_rnd.NextDouble() * 5.5f) * scale;
                    p.Life = 0.50f + (float)_rnd.NextDouble() * 0.42f;
                    p.Delay = (float)_rnd.NextDouble() * 0.10f;
                    p.Color = (i % 2 == 0) ? light : baseColor;
                    b.Particles.Add(p);
                    if (p.Delay + p.Life > maxLife) maxLife = p.Delay + p.Life;
                }
            }
            else // sparks
            {
                for (int i = 0; i < count; i++)
                {
                    Particle p = new Particle();
                    double ang = _rnd.NextDouble() * Math.PI * 2.0;
                    float sp = (70f + (float)_rnd.NextDouble() * 190f) * scale;
                    p.X0 = ((float)_rnd.NextDouble() - 0.5f) * 6f * scale;
                    p.Y0 = ((float)_rnd.NextDouble() - 0.5f) * 6f * scale;
                    p.VX = (float)Math.Cos(ang) * sp;
                    p.VY = (float)Math.Sin(ang) * sp;
                    p.Gravity = 95f * scale;
                    p.Size = (2.0f + (float)_rnd.NextDouble() * 2.8f) * scale;
                    p.Life = 0.42f + (float)_rnd.NextDouble() * 0.34f;
                    p.Delay = (float)_rnd.NextDouble() * 0.04f;
                    p.Color = (i % 3 == 0) ? light : baseColor;
                    b.Particles.Add(p);
                    if (p.Delay + p.Life > maxLife) maxLife = p.Delay + p.Life;
                }
            }
            b.Duration = Math.Max(0.25, maxLife);
            b.Active = true;
            RenderBurst(b, 0);
            if (!_timer.Enabled)
            {
                _lastTickUtc = DateTime.UtcNow;
                _timer.Start();
            }
        }

        private static Color MixColor(Color a, Color b, float t)
        {
            int r = (int)Math.Round(a.R + (b.R - a.R) * t);
            int g = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(255, Math.Max(0, Math.Min(255, r)), Math.Max(0, Math.Min(255, g)), Math.Max(0, Math.Min(255, bl)));
        }

        private void Tick()
        {
            DateTime now = DateTime.UtcNow;
            double dt = (now - _lastTickUtc).TotalSeconds;
            if (dt <= 0) dt = 0.033;
            if (dt > 0.10) dt = 0.10;
            _lastTickUtc = now;
            bool any = false;
            for (int i = 0; i < _bursts.Count; i++)
            {
                Burst b = _bursts[i];
                if (!b.Active) continue;
                b.Elapsed += dt;
                if (b.Elapsed >= b.Duration)
                {
                    b.Active = false;
                    b.Window.HideBurst();
                    continue;
                }
                RenderBurst(b, b.Elapsed);
                any = true;
            }
            if (!any) _timer.Stop();
        }

        private void RenderBurst(Burst b, double t)
        {
            if (b.Bitmap == null || b.Window == null) return;
            int W = b.Bitmap.Width;
            float cx = W / 2f, cy = W / 2f;
            using (Graphics g = Graphics.FromImage(b.Bitmap))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                if (b.Style == "ring")
                {
                    float rad = (10f + (float)t * 130f) * b.SizeScale;
                    float fade = 1f - (float)(t / Math.Max(0.25, b.Duration));
                    if (fade > 0)
                    {
                        Color ringCol = LastHitParticles.GetColor(b.Deny ? "red" : "green");
                        foreach (Particle p in b.Particles) { ringCol = p.Color; break; }
                        int a = (int)(190 * Math.Max(0, fade));
                        if (a > 4)
                        {
                            using (Pen pen = new Pen(Color.FromArgb(a, ringCol.R, ringCol.G, ringCol.B), Math.Max(1.8f, 2.6f * b.SizeScale)))
                            {
                                g.DrawEllipse(pen, cx - rad, cy - rad, rad * 2, rad * 2);
                            }
                        }
                    }
                }

                for (int i = 0; i < b.Particles.Count; i++)
                {
                    Particle p = b.Particles[i];
                    double lt = t - p.Delay;
                    if (lt < 0 || lt >= p.Life) continue;
                    double fade = 1.0 - lt / p.Life;
                    int alpha = (int)Math.Round(245.0 * fade * fade);
                    if (alpha < 3) continue;
                    if (alpha > 255) alpha = 255;
                    float x = cx + p.X0 + (float)(p.VX * lt);
                    float y = cy + p.Y0 + (float)(p.VY * lt + 0.5 * p.Gravity * lt * lt);
                    Color col = Color.FromArgb(alpha, p.Color.R, p.Color.G, p.Color.B);

                    if (b.Style == "stars")
                    {
                        float outer = p.Size * (0.75f + 0.25f * (float)fade);
                        float inner = outer * 0.40f;
                        PointF[] pts = new PointF[8];
                        for (int k = 0; k < 8; k++)
                        {
                            double ang = -Math.PI / 2.0 + k * Math.PI / 4.0;
                            float rad = (k % 2 == 0) ? outer : inner;
                            pts[k] = new PointF(x + (float)Math.Cos(ang) * rad, y + (float)Math.Sin(ang) * rad);
                        }
                        using (SolidBrush br = new SolidBrush(col)) g.FillPolygon(br, pts);
                    }
                    else if (b.Style == "confetti")
                    {
                        GraphicsState st = g.Save();
                        try
                        {
                            g.TranslateTransform(x, y);
                            g.RotateTransform(p.Rot + p.VRot * (float)lt);
                            float w = p.Size * 1.35f, h = p.Size * 0.65f;
                            using (SolidBrush br = new SolidBrush(col))
                                g.FillRectangle(br, -w / 2f, -h / 2f, w, h);
                        }
                        finally { g.Restore(st); }
                    }
                    else if (b.Style == "ring")
                    {
                        float r = p.Size * (0.7f + 0.3f * (float)fade);
                        using (SolidBrush br = new SolidBrush(col)) g.FillEllipse(br, x - r, y - r, r * 2f, r * 2f);
                    }
                    else // sparks
                    {
                        float vx = p.VX;
                        float vy = p.VY + p.Gravity * (float)lt;
                        float tail = Math.Max(0.018f, 0.034f * b.SizeScale);
                        using (Pen pen = new Pen(col, Math.Max(1.4f, p.Size * 0.55f)))
                        {
                            pen.StartCap = LineCap.Round;
                            pen.EndCap = LineCap.Round;
                            g.DrawLine(pen, x - vx * tail, y - vy * tail, x, y);
                        }
                        float r = Math.Max(1f, p.Size * 0.36f);
                        using (SolidBrush br = new SolidBrush(Color.FromArgb(Math.Min(255, alpha + 20), 255, 255, 255)))
                            g.FillEllipse(br, x - r, y - r, r * 2f, r * 2f);
                    }
                }
            }
            b.Window.Render(b.Bitmap, b.X - W / 2, b.Y - W / 2);
        }

        public void Dispose()
        {
            try { _timer.Stop(); _timer.Dispose(); } catch { }
            for (int i = 0; i < _bursts.Count; i++)
            {
                try { if (_bursts[i].Window != null) { _bursts[i].Window.Close(); _bursts[i].Window.Dispose(); } } catch { }
                try { if (_bursts[i].Bitmap != null) _bursts[i].Bitmap.Dispose(); } catch { }
            }
            _bursts.Clear();
        }

        private class BurstWindow : Form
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

            public BurstWindow()
            {
                Text = "Dota 2 Помощник — партиклы ластхита";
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

            public void HideBurst()
            {
                try { if (Visible) Hide(); } catch { }
            }

            public void Render(Bitmap bmp, int x, int y)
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
