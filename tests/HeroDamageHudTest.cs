using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using DotaAssistant;

class HeroDamageHudTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }

    static Bitmap MakeFullWithBand(string bandPath)
    {
        Bitmap full = new Bitmap(1920, 1080, PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(full))
        {
            g.Clear(Color.Black);
            if (File.Exists(bandPath))
                using (Bitmap band = new Bitmap(bandPath))
                    g.DrawImageUnscaled(band, 480, 944);
        }
        return full;
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        string f70 = @"C:\Temp\opencode\hud_band_70.png";
        string f91 = @"C:\Temp\opencode\hud_band_91_plus2.png";
        string f118 = @"C:\Temp\opencode\hud_band_118_plus2.png";
        Check(File.Exists(f70) && File.Exists(f91) && File.Exists(f118), "HUD band fixtures exist (70 / 91+2 / 118+2)");
        if (!File.Exists(f70) || !File.Exists(f91) || !File.Exists(f118)) return 1;

        Check(HeroDamageReader.ParseDamageText("91+2") == 93, "parse '91+2' -> 93");
        Check(HeroDamageReader.ParseDamageText("118+2") == 120, "parse '118+2' -> 120");

        // 1) New HUD with green bonus: base and "+N" are separate bright groups with a small gap ("91 +2").
        HeroDamageReader.ResetLayoutAnchor();
        using (Bitmap full = MakeFullWithBand(f91))
            Check(HeroDamageReader.ReadFromScreenshot(full) == 93, "new HUD 91+2 reads 93 (base + green bonus, not just 91)");
        using (Bitmap full = MakeFullWithBand(f91))
            Check(HeroDamageReader.ReadFromScreenshot(full) == 93, "repeated 91+2 read stays 93 with anchor");

        // 2) Anchor transition 70 (no bonus) -> 91+2 -> 118+2 -> 70 must never stick on "+2" (was 0 before fix).
        HeroDamageReader.ResetLayoutAnchor();
        using (Bitmap full = MakeFullWithBand(f70))
            Check(HeroDamageReader.ReadFromScreenshot(full) == 70, "transition: 70 -> 70");
        using (Bitmap full = MakeFullWithBand(f91))
            Check(HeroDamageReader.ReadFromScreenshot(full) == 93, "transition: 70 -> 91+2 reads 93 (no stuck anchor on bonus)");
        using (Bitmap full = MakeFullWithBand(f118))
            Check(HeroDamageReader.ReadFromScreenshot(full) == 120, "transition: 91+2 -> 118+2 reads 120");
        using (Bitmap full = MakeFullWithBand(f70))
            Check(HeroDamageReader.ReadFromScreenshot(full) == 70, "transition: 118+2 -> 70 reads 70");

        // 3) Fresh 118+2
        HeroDamageReader.ResetLayoutAnchor();
        using (Bitmap full = MakeFullWithBand(f118))
            Check(HeroDamageReader.ReadFromScreenshot(full) == 120, "fresh new HUD 118+2 reads 120");

        HeroDamageReader.ResetLayoutAnchor();
        Console.WriteLine(_fail == 0 ? "ALL HERO DAMAGE HUD TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
