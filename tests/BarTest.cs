using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class BarTest
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static void SetField(object o, string n, object v) { o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, v); }

    static Bitmap Capture(IntPtr h)
    {
        RECT r; GetWindowRect(h, out r);
        int w = r.Right - r.Left, hh = r.Bottom - r.Top;
        Bitmap bmp = new Bitmap(w, hh);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(58, 86, 62));
            IntPtr hdc = g.GetHdc();
            PrintWindow(h, hdc, 2);
            g.ReleaseHdc(hdc);
        }
        return bmp;
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        string settingsPath = AppPaths.SettingsFile;
        byte[] backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        try
        {
            HeroInfo hero; string err;
            List<BuildItem> plan = OpenDota.BuildPlan(8, 1, out hero, out err);
            MainForm mf = new MainForm(true);
            IntPtr h = mf.Handle;
            SetField(mf, "_buildHeroId", 8);
            SetField(mf, "_buildPosition", 1);
            SetField(mf, "_buildItems", plan);
            string json = "{\"provider\":{\"appid\":570},\"map\":{\"matchid\":\"777\",\"clock_time\":520,\"game_state\":\"DOTA_GAMERULES_STATE_GAME_IN_PROGRESS\"},\"player\":{\"accountid\":\"1265515258\",\"activity\":\"playing\",\"gold\":100,\"gpm\":400,\"xpm\":400,\"team_name\":\"radiant\"},\"hero\":{\"id\":8,\"name\":\"npc_dota_hero_juggernaut\",\"level\":6,\"alive\":true,\"health\":900,\"max_health\":1000},\"items\":{\"slot0\":{\"id\":0,\"name\":\"empty\"}}}";
            GsiState st = GsiServer.Parse(json);
            SetField(mf, "_demoState", st);
            // принудительно полный вид и 100% для проверки
            AppSettings s = GetField(mf, "_settings") as AppSettings;
            s.OverlayMode = "full"; s.OverlayScale = 100; s.OverlayShowBar = true; s.OverlayUseCustomPos = false; s.OverlayShowTips = true;

            MethodInfo showOverlay = typeof(MainForm).GetMethod("ShowOverlay", BindingFlags.NonPublic | BindingFlags.Instance);
            showOverlay.Invoke(mf, null);
            Application.DoEvents();
            System.Threading.Thread.Sleep(400);
            Application.DoEvents();
            OverlayService overlaySvc = GetField(mf, "_overlayService") as OverlayService;
            OverlayForm ov = overlaySvc != null ? overlaySvc.Window : null;
            OverlayBarForm bar = overlaySvc != null ? overlaySvc.Bar : null;
            Check(ov != null && ov.Visible, "overlay visible");
            Check(bar != null && bar.Visible, "bar visible without Ctrl+Shift+E");
            if (ov == null || bar == null) { return 1; }

            // переводим оба окна за пределы экрана, чтобы не мешать
            ov.Location = new Point(-4000, -4000);
            bar.Location = new Point(-4000, -4000 + ov.Height);
            Check(bar.Width == ov.Width && bar.Location.Y == ov.Location.Y + ov.Height, "bar attached under overlay: bar=" + bar.Width + "x" + bar.Height + " at " + bar.Location);
            int ex = GetWindowLong(bar.Handle, -20);
            Check((ex & 0x08000000) != 0 && (ex & 0x20) == 0 && (ex & 0x80) != 0, "bar exstyle: NOACTIVATE + TOOLWINDOW, clickable (0x" + ex.ToString("X8") + ")");

            // скриншот: оверлей + панель
            using (Bitmap top = Capture(ov.Handle))
            using (Bitmap bottom = Capture(bar.Handle))
            {
                using (Bitmap all = new Bitmap(Math.Max(top.Width, bottom.Width), top.Height + bottom.Height))
                {
                    using (Graphics g = Graphics.FromImage(all))
                    {
                        g.Clear(Color.FromArgb(58, 86, 62));
                        g.DrawImage(top, 0, 0);
                        g.DrawImage(bottom, 0, top.Height);
                    }
                    all.Save(@"C:\Temp\opencode\ui_overlay_withbar.png", System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            Console.WriteLine("shot saved: ui_overlay_withbar.png " + ov.Width + "x" + ov.Height + " + bar " + bar.Width + "x" + bar.Height);

            // масштаб из панели
            MethodInfo scaleStep = typeof(MainForm).GetMethod("OnBarScaleStep", BindingFlags.NonPublic | BindingFlags.Instance);
            scaleStep.Invoke(mf, new object[] { 10 });
            Application.DoEvents();
            Check(s.OverlayScale == 110 && ov.Width == (int)Math.Round(452 * 1.10) && bar.Width == ov.Width, "bar scale +10% -> scale=" + s.OverlayScale + " overlayW=" + ov.Width + " barW=" + bar.Width);
            scaleStep.Invoke(mf, new object[] { -10 });
            Application.DoEvents();

            // перетаскивание из панели
            MethodInfo dragBy = typeof(MainForm).GetMethod("OnBarDragBy", BindingFlags.NonPublic | BindingFlags.Instance);
            MethodInfo dragEnd = typeof(MainForm).GetMethod("OnBarDragEnd", BindingFlags.NonPublic | BindingFlags.Instance);
            Point o1 = ov.Location;
            dragBy.Invoke(mf, new object[] { 30, 40 });
            Application.DoEvents();
            Check(ov.Location.X == o1.X + 30 && ov.Location.Y == o1.Y + 40 && bar.Location.Y == ov.Location.Y + ov.Height, "bar drag moves overlay and bar together");
            dragEnd.Invoke(mf, null);
            Application.DoEvents();
            Check(s.OverlayUseCustomPos && s.OverlayLeft == ov.Location.X && s.OverlayTop == ov.Location.Y, "drag end saves custom position: " + s.OverlayLeft + "," + s.OverlayTop);

            // интерактивный режим Ctrl+Shift+E скрывает панель (в оверлее свои кнопки), выход — возвращает
            MethodInfo toggle = typeof(MainForm).GetMethod("ToggleOverlayInteractive", BindingFlags.NonPublic | BindingFlags.Instance);
            toggle.Invoke(mf, null);
            Application.DoEvents();
            Check(ov.IsInteractive && !bar.Visible, "Ctrl+Shift+E mode: bar hidden (overlay has own buttons)");
            toggle.Invoke(mf, null);
            Application.DoEvents();
            Check(!ov.IsInteractive && bar.Visible, "exit edit mode: bar visible again");

            // кнопка «Я купил» в панели через общий обработчик (отключаем возможный реальный GSI, чтобы LiveState взял демо-состояние)
            SetField(mf, "_gsi", null);
            MethodInfo buy = typeof(MainForm).GetMethod("OnOverlayBuyNext", BindingFlags.NonPublic | BindingFlags.Instance);
            MethodInfo next = typeof(MainForm).GetMethod("FindNextBuildItem", BindingFlags.NonPublic | BindingFlags.Instance);
            BuildItem n1 = next.Invoke(mf, new object[] { st }) as BuildItem;
            buy.Invoke(mf, null);
            HashSet<int> manual = GetField(mf, "_manualOwned") as HashSet<int>;
            Check(n1 != null && manual.Contains(n1.ItemId), "bar buy handler marks next item (" + (n1 != null ? n1.Name : "?") + ")");

            try { mf.Close(); mf.Dispose(); } catch { }
        }
        finally
        {
            try { if (backup != null) File.WriteAllBytes(settingsPath, backup); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { }
        }
        Console.WriteLine(_fail == 0 ? "ALL BAR TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
