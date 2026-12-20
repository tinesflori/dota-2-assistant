using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class InteractTest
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

    static void Shot(OverlayForm f, string path)
    {
        RECT r; GetWindowRect(f.Handle, out r);
        int w = r.Right - r.Left, hh = r.Bottom - r.Top;
        using (Bitmap bmp = new Bitmap(w, hh))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(60, 90, 60));
                IntPtr hdc = g.GetHdc();
                PrintWindow(f.Handle, hdc, 2);
                g.ReleaseHdc(hdc);
            }
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OverlayForm f = new OverlayForm();
        f.Location = new Point(-4000, -4000);
        f.SetContent("Sniper · ур. 8", "🔔 Хватает золота на компонент Ogre Axe (1000 зол.) для Black King Bar — купи в магазине",
            "12:25  ·  K/D/A 0/3/0  ·  LH 338 (27.2/мин)  ·  золото 1040  ·  GPM 586\r\nСчёт 0:10 (-10)  ·  XPM 458  ·  GPM-оценка: отлично",
            "Цель: Black King Bar (4050 зол.) — не хватает 3010 зол. ≈ 5 мин  ·  ориентир ~21 мин",
            "Компоненты Black King Bar: Mithril Hammer (1600) · Ogre Axe (1000) — докупить на 2600 зол.",
            "• Много смертей — не ходи один в туман и за реку без вардов.\r\n• Вы отстаёте: играйте от обороны, ловите врагов по одному.",
            Color.FromArgb(192, 57, 43));
        f.SetNextIcon("black_king_bar");
        f.SetBuyText("Black King Bar");
        f.Show();
        Application.DoEvents();
        System.Threading.Thread.Sleep(300);
        Application.DoEvents();

        // 1) non-interactive: click-through + no-activate
        int ex1 = GetWindowLong(f.Handle, -20);
        Check((ex1 & 0x20) != 0 && (ex1 & 0x08000000) != 0, "normal mode: TRANSPARENT+NOACTIVATE set (0x" + ex1.ToString("X8") + ")");
        Console.WriteLine("full normal size: " + f.Width + "x" + f.Height);
        int baseFullH = f.Height;
        Shot(f, @"C:\Temp\opencode\ui_overlay.png");

        // 2) interactive: clickable + draggable + toolbar with buy button
        f.SetInteractive(true);
        Application.DoEvents();
        System.Threading.Thread.Sleep(300);
        Application.DoEvents();
        int ex2 = GetWindowLong(f.Handle, -20);
        Check((ex2 & 0x20) == 0 && (ex2 & 0x08000000) == 0, "interactive mode: clicks & activation allowed (0x" + ex2.ToString("X8") + ")");
        Check(f.Height == baseFullH + 44 && f.IsInteractive, "interactive toolbar adds height: " + baseFullH + " -> " + f.Height);
        Shot(f, @"C:\Temp\opencode\ui_overlay_interactive.png");

        // 3) exit interactive → click-through again
        f.SetInteractive(false);
        Application.DoEvents();
        int ex3 = GetWindowLong(f.Handle, -20);
        Check((ex3 & 0x20) != 0 && (ex3 & 0x08000000) != 0, "after interactive off: TRANSPARENT+NOACTIVATE restored");

        // 4) scale & opacity & blocks
        int baseH = f.Height;
        f.ApplySettings(1.25f, 70, true, false);
        Application.DoEvents();
        Console.WriteLine("scale 1.25 size: " + f.Width + "x" + f.Height + " opacity=" + f.Opacity);
        Check(f.Width == (int)Math.Round(452 * 1.25) && f.Height > baseH && Math.Abs(f.Opacity - 0.70) < 0.01, "scale 125% and opacity 70% applied");
        Shot(f, @"C:\Temp\opencode\ui_overlay_scaled.png");
        f.ApplySettings(1.0f, 86, false, false);
        Application.DoEvents();
        int hNoTips = f.Height;
        Check(hNoTips < baseH - 100, "hiding tips block reduces height: " + baseH + " -> " + hNoTips);
        f.ApplySettings(1.0f, 86, true, true);
        Application.DoEvents();
        Shot(f, @"C:\Temp\opencode\ui_overlay_build.png");
        Console.WriteLine("build-only size: " + f.Width + "x" + f.Height);
        Check(f.Height < 200, "build-only compact height: " + f.Height);
        f.Close();
        f.Dispose();

        // 5) MainForm: overlay buy button handler marks the current next item as owned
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
        MethodInfo buy = typeof(MainForm).GetMethod("OnOverlayBuyNext", BindingFlags.NonPublic | BindingFlags.Instance);
        MethodInfo next = typeof(MainForm).GetMethod("FindNextBuildItem", BindingFlags.NonPublic | BindingFlags.Instance);
        BuildItem n1 = next.Invoke(mf, new object[] { st }) as BuildItem;
        buy.Invoke(mf, null);
        HashSet<int> manual = GetField(mf, "_manualOwned") as HashSet<int>;
        BuildItem n2 = next.Invoke(mf, new object[] { st }) as BuildItem;
        Check(n1 != null && manual.Contains(n1.ItemId) && (n2 == null || n2.ItemId != n1.ItemId), "OnOverlayBuyNext marks next item (" + (n1 != null ? n1.Name : "?") + ") -> new next (" + (n2 != null ? n2.Name : "null") + ")");
        try { mf.Close(); mf.Dispose(); } catch { }

        Console.WriteLine(_fail == 0 ? "ALL INTERACT TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
