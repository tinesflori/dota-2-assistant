using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class SafetyTest
{
    [DllImport("user32.dll")]
    static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);

    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static uint Gdi() { return GetGuiResources(Process.GetCurrentProcess().Handle, 0); }
    static uint User() { return GetGuiResources(Process.GetCurrentProcess().Handle, 1); }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        double cpu = SystemGuard.CpuPercent;
        Console.WriteLine("CPU=" + cpu.ToString("0.0") + "% RAM=" + SystemGuard.MemoryLoadPercent + "% freeMB=" + SystemGuard.AvailablePhysMB + " highLoad=" + SystemGuard.IsHighLoad());
        Check(cpu >= 0 && cpu <= 100, "SystemGuard CPU percent in 0..100: " + cpu.ToString("0.0"));
        Check(SystemGuard.MemoryLoadPercent >= 0 && SystemGuard.MemoryLoadPercent <= 100, "SystemGuard memory load in 0..100: " + SystemGuard.MemoryLoadPercent);
        Check(SystemGuard.AvailablePhysMB > 200, "SystemGuard available physical memory sane: " + SystemGuard.AvailablePhysMB + " MB");
        bool hi = SystemGuard.IsHighLoad();
        Check(!hi || cpu >= 85 || SystemGuard.MemoryLoadPercent >= 88 || SystemGuard.AvailablePhysMB < 1400, "IsHighLoad true only under real load (cpu=" + cpu.ToString("0") + "%, mem=" + SystemGuard.MemoryLoadPercent + "%, free=" + SystemGuard.AvailablePhysMB + "MB)");
        string cool;
        Check(!OcrService.IsCoolingDown(out cool), "OCR is not in failure backoff on fresh start");
        string ocrErr;
        Check(OcrService.IsAvailable(out ocrErr), "OCR engine available: " + ocrErr);

        // Быстрый автоматический режим OCR (не более 2 PSM-проходов) на реальном скриншоте с ошибками.
        string shotPath = @"C:\Temp\opencode\composite.png";
        if (File.Exists(shotPath))
        {
            OcrResult fastOcr = OcrService.Recognize(File.ReadAllBytes(shotPath), "rus+eng", true);
            Console.WriteLine("Fast OCR: " + fastOcr.Seconds.ToString("0.00") + "s err='" + fastOcr.Error + "' letters=" + fastOcr.Text.Length);
            Check(fastOcr.Error.Length == 0 && fastOcr.Text.Length > 20 && fastOcr.Seconds < 20, "fast OCR mode returns text within budget (" + fastOcr.Seconds.ToString("0.00") + "s)");
            using (Bitmap shotBmp = new Bitmap(shotPath))
            {
                OcrResult bmpOcr = OcrService.Recognize(shotBmp, "rus+eng", true);
                Console.WriteLine("Bitmap OCR: " + bmpOcr.Seconds.ToString("0.00") + "s err='" + bmpOcr.Error + "' letters=" + bmpOcr.Text.Length);
                Check(bmpOcr.Error.Length == 0 && bmpOcr.Text.Length > 20 && bmpOcr.Text == fastOcr.Text, "Bitmap BMP OCR path returns the same text without PNG encoding (" + bmpOcr.Seconds.ToString("0.00") + "s)");
            }
        }

        // Отпечаток экрана: одинаковые картинки дают одинаковый хеш, изменённые — разный (пропуск повторного OCR).
        using (Bitmap fpBmp = new Bitmap(320, 180, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
        {
            using (Graphics g = Graphics.FromImage(fpBmp)) { g.Clear(Color.FromArgb(20, 30, 40)); g.FillRectangle(Brushes.OrangeRed, 80, 40, 100, 60); }
            ulong h1 = ScreenCapture.Fingerprint(fpBmp);
            ulong h2 = ScreenCapture.Fingerprint(fpBmp);
            using (Graphics g = Graphics.FromImage(fpBmp)) g.FillRectangle(Brushes.White, 90, 50, 80, 40);
            ulong h3 = ScreenCapture.Fingerprint(fpBmp);
            Check(h1 != 0 && h1 == h2 && h1 != h3, "ScreenCapture.Fingerprint stable for same image and changes with screen content");
        }
        AppSettings defs = new AppSettings();
        Check(defs.IntervalSeconds == 8, "default screen-check interval is 8s");

        // Регрессия утечки GDI-шрифтов в панели оверлея: сотни обновлений текста/масштаба не должны плодить хендлы.
        Application.EnableVisualStyles();
        OverlayBarForm bar = new OverlayBarForm();
        bar.ShowInTaskbar = false;
        bar.StartPosition = FormStartPosition.Manual;
        bar.Location = new Point(-4000, -4000);
        bar.Show();
        bar.SetBuyText("Black King Bar");
        bar.ApplyLook(1.05f, 80);
        Application.DoEvents();
        uint g0 = Gdi(), u0 = User();
        string[] names = new string[] { "Black King Bar", "Aghanim's Scepter", "Blink Dagger", "Satanic", "Butterfly" };
        for (int i = 0; i < 400; i++)
        {
            bar.SetBuyText(names[i % names.Length] + (i % 7 == 0 ? " +1" : ""));
            if (i % 8 == 0) bar.ApplyLook(1f + (i % 3) * 0.05f, 80);
            if (i % 25 == 0) Application.DoEvents();
        }
        Application.DoEvents();
        uint g1 = Gdi(), u1 = User();
        int gd = (int)g1 - (int)g0, ud = (int)u1 - (int)u0;
        bar.Close();
        bar.Dispose();
        Application.DoEvents();
        Console.WriteLine("OverlayBar resources while updating: GDI " + g0 + "->" + g1 + " (delta " + gd + "), USER " + u0 + "->" + u1 + " (delta " + ud + ")");
        Check(gd <= 20 && ud <= 20, "OverlayBar repeated updates/scale changes do not leak GDI/USER handles (delta " + gd + "/" + ud + ")");

        // Регрессия утечки GDI/USER при частой перерисовке прозрачного окна меток мини-карты.
        MinimapOverlayForm mv = new MinimapOverlayForm();
        mv.StartPosition = FormStartPosition.Manual;
        mv.Location = new Point(-4000, -4000);
        mv.Size = new Size(256, 256);
        mv.Show();
        mv.SetMarkers(new List<MinimapOverlayForm.Marker>());
        Application.DoEvents();
        uint g2 = Gdi(), u2 = User();
        for (int i = 0; i < 120; i++)
        {
            List<MinimapOverlayForm.Marker> marks = new List<MinimapOverlayForm.Marker>();
            if (i % 3 == 0) marks.Add(new MinimapOverlayForm.Marker { HeroId = 0, NormX = 0.5f, NormY = 0.5f, VisibleNow = false, AgeSeconds = 1.0 });
            mv.SetMarkers(marks);
            if (i % 20 == 0) Application.DoEvents();
        }
        Application.DoEvents();
        uint g3 = Gdi(), u3 = User();
        int gd2 = (int)g3 - (int)g2, ud2 = (int)u3 - (int)u2;
        mv.Close();
        mv.Dispose();
        Application.DoEvents();
        Console.WriteLine("MinimapOverlay resources while rendering: GDI " + g2 + "->" + g3 + " (delta " + gd2 + "), USER " + u2 + "->" + u3 + " (delta " + ud2 + ")");
        Check(gd2 <= 20 && ud2 <= 20, "MinimapOverlay repeated layered renders do not leak GDI/USER handles (delta " + gd2 + "/" + ud2 + ")");

        Console.WriteLine(_fail == 0 ? "ALL SAFETY TESTS PASSED" : ("FAILED: " + _fail));
        Environment.ExitCode = _fail == 0 ? 0 : 1;
        return Environment.ExitCode;
    }
}
