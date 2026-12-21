using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class LastHitTest
{
    [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);
    delegate bool EnumWinProc(IntPtr h, IntPtr lp);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWinProc cb, IntPtr lp);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder sb, int n);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    static int CountVisibleTopMostLastHitWindows()
    {
        uint me = (uint)Process.GetCurrentProcess().Id;
        int topmost = 0;
        EnumWindows(delegate(IntPtr h, IntPtr lp)
        {
            uint p; GetWindowThreadProcessId(h, out p); if (p != me) return true;
            var sb = new System.Text.StringBuilder(256); GetWindowText(h, sb, 256);
            if (!sb.ToString().Contains("ластхит")) return true;
            if (IsWindowVisible(h) && (GetWindowLong(h, -20) & 0x00000008) != 0) topmost++;
            return true;
        }, IntPtr.Zero);
        return topmost;
    }
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args); }

    static string Dir = @"C:\Temp\opencode\user_creep_shots";
    static string Dir2 = @"C:\Temp\opencode\user_creep_shots2";
    static bool TrackBool(object t, string n) { return (bool)t.GetType().GetField(n, BindingFlags.Public | BindingFlags.Instance).GetValue(t); }
    static double TrackDouble(object t, string n) { return (double)t.GetType().GetField(n, BindingFlags.Public | BindingFlags.Instance).GetValue(t); }
    static int TrackInt(object t, string n) { return (int)t.GetType().GetField(n, BindingFlags.Public | BindingFlags.Instance).GetValue(t); }
    static string[] Files = new string[]
    {
        "7A630224-C7E3-4570-BFEF-CFE351B4AC83.png.jpg",
        "82A06286-91D0-4276-A808-ED417180CB38.png.jpg",
        "D22EAA8B-A695-431E-8733-3547C7A06388.png.jpg",
        "7B5F451D-4239-44AF-919B-B94B6D5EF4F4.png.jpg"
    };

    static List<CreepBarInfo> DetectOnScreenshot(Bitmap full)
    {
        int W = full.Width, H = full.Height;
        int top = (int)Math.Round(H * 0.06), bottom = (int)Math.Round(H * 0.19);
        Rectangle cap = new Rectangle(0, top, W, H - top - bottom);
        using (Bitmap region = full.Clone(cap, PixelFormat.Format24bppRgb))
            return LastHitVision.Detect(region, cap.X, cap.Y, H);
    }
    static CreepBarInfo FindBar(List<CreepBarInfo> bars, int approxX, int approxY)
    {
        foreach (CreepBarInfo b in bars)
            if (Math.Abs(b.X - approxX) <= 6 && Math.Abs(b.Y - approxY) <= 6) return b;
        return null;
    }
    static CreepBarInfo Mk(double fill, bool ally, int type)
    {
        CreepBarInfo b = new CreepBarInfo();
        b.Fill = fill; b.IsAlly = ally; b.CreepType = type; b.Width = 80; b.Height = 8;
        return b;
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();

        // 1) Чтение урона с HUD на реальных скриншотах
        for (int i = 0; i < Files.Length; i++)
        {
            string path = System.IO.Path.Combine(Dir, Files[i]);
            if (!System.IO.File.Exists(path)) { Check(false, "screenshot exists: " + path); continue; }
            using (Bitmap full = new Bitmap(path))
            {
                int d = HeroDamageReader.ReadFromScreenshot(full);
                int expected = i == 0 ? 54 : 79;
                Check(d == expected, "HUD damage OCR shot " + (i + 1) + " = " + d + " (expected " + expected + ")");
            }
        }
        string newLayoutShot = @"C:\Temp\opencode\live_now_1221.png";
        if (System.IO.File.Exists(newLayoutShot))
        {
            using (Bitmap full = new Bitmap(newLayoutShot))
            {
                int d = HeroDamageReader.ReadFromScreenshot(full);
                Check(d == 240, "HUD damage OCR shifted HUD layout (208+32 -> 240): " + d);
            }
        }
        Check(HeroDamageReader.ParseDamageText("54") == 54, "parse '54' -> 54");
        Check(HeroDamageReader.ParseDamageText("72+7") == 79, "parse '72+7' -> 79");
        Check(HeroDamageReader.ParseDamageText(" 72 + 7\n") == 79, "parse spaces/newline -> 79");
        Check(HeroDamageReader.ParseDamageText("---") == 0 && HeroDamageReader.ParseDamageText("") == 0 && HeroDamageReader.ParseDamageText("72+abc") == 0, "parse rejects garbage");

        // 1b) Новые реальные кадры (урон 62+900 = 962, 8 крипов, враги + союзники)
        if (System.IO.Directory.Exists(Dir2))
        {
            string[] files2 = System.IO.Directory.GetFiles(Dir2, "*.jpg");
            Array.Sort(files2);
            int[] expectGreen = new int[] { 6, 6, 4, 6 };
            int[] expectBars = new int[] { 8, 8, 6, 8 };
            for (int i = 0; i < files2.Length && i < 4; i++)
            {
                using (Bitmap full = new Bitmap(files2[i]))
                {
                    string tag = System.IO.Path.GetFileName(files2[i]).Substring(0, 8);
                    int d = HeroDamageReader.ReadFromScreenshot(full);
                    Check(d == 962, "HUD damage OCR 3 digits " + tag + " = " + d + " (expected 962 from 62+900)");
                    List<CreepBarInfo> bars = DetectOnScreenshot(full);
                    Check(bars.Count == expectBars[i], tag + " detects " + expectBars[i] + " bars: " + bars.Count);
                    int g = CountGreen(bars, 962, 0);
                    Check(g == expectGreen[i], tag + " at 962 damage: " + expectGreen[i] + " GREEN: " + Describe(bars, 962, 0));
                }
            }
        }

        // 2) Детект полосок и типов крипов на 4 реальных кадрах
        List<CreepBarInfo> barsShot4 = null;
        for (int i = 0; i < Files.Length; i++)
        {
            string path = System.IO.Path.Combine(Dir, Files[i]);
            if (!System.IO.File.Exists(path)) continue;
            using (Bitmap full = new Bitmap(path))
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                List<CreepBarInfo> bars = DetectOnScreenshot(full);
                sw.Stop();
                if (i == 0)
                {
                    Check(bars.Count == 4, "shot1 detects 4 lane creep bars: " + bars.Count);
                    CreepBarInfo ranged = FindBar(bars, 889, 436);
                    CreepBarInfo melee = FindBar(bars, 729, 449);
                    CreepBarInfo siege = FindBar(bars, 951, 592);
                    Check(ranged != null && ranged.CreepType == LastHitVision.CreepRanged && Math.Abs(ranged.Fill - 1.0) < 0.03 && !ranged.IsAlly, "shot1 top-right: ranged, full HP, enemy");
                    Check(melee != null && melee.CreepType == LastHitVision.CreepMelee && Math.Abs(melee.Fill - 1.0) < 0.03, "shot1 top-left: melee, full HP");
                    Check(siege != null && siege.CreepType == LastHitVision.CreepSiege && Math.Abs(siege.Fill - 1.0) < 0.03, "shot1 bottom-right: siege, full HP");
                    Check(AllRed(bars, 54, 0), "shot1 damage 54: all 4 stars RED (wait)");
                }
                else if (i == 1)
                {
                    Check(bars.Count == 4, "shot2 detects 4 bars: " + bars.Count);
                    CreepBarInfo ranged = FindBar(bars, 886, 437);
                    CreepBarInfo melee = FindBar(bars, 730, 451);
                    CreepBarInfo siege = FindBar(bars, 946, 590);
                    Check(ranged != null && ranged.CreepType == LastHitVision.CreepRanged && Math.Abs(ranged.Fill - 0.42) < 0.03, "shot2 ranged fill ~42%: " + (ranged != null ? ranged.Fill.ToString("0.00") : "null"));
                    Check(melee != null && melee.CreepType == LastHitVision.CreepMelee && Math.Abs(melee.Fill - 0.35) < 0.03, "shot2 melee fill ~35%: " + (melee != null ? melee.Fill.ToString("0.00") : "null"));
                    Check(siege != null && siege.CreepType == LastHitVision.CreepSiege && Math.Abs(siege.Fill - 0.24) < 0.03, "shot2 siege fill ~24%: " + (siege != null ? siege.Fill.ToString("0.00") : "null"));
                    Check(AllRed(bars, 79, 0), "shot2 damage 79: all 4 stars RED (wait)");
                }
                else if (i == 2)
                {
                    Check(bars.Count == 3, "shot3 detects 3 unoccluded bars (4th overlapped by hero HUD): " + bars.Count);
                    Check(CountGreen(bars, 79, 0) == 1, "shot3 damage 79: 1 GREEN (ranged) and 2 RED (melee armor 2, siege Reinforced): " + Describe(bars, 79, 0));
                    CreepBarInfo ranged = FindBar(bars, 894, 433);
                    CreepBarInfo melee = FindBar(bars, 738, 446);
                    CreepBarInfo siege = FindBar(bars, 955, 584);
                    Check(ranged != null && LastHitVision.ShouldHit(ranged, 79, 0), "shot3 ranged (58 HP, armor 0 -> 79 dmg) GREEN");
                    Check(melee != null && !LastHitVision.ShouldHit(melee, 79, 0), "shot3 melee (113 HP, armor 2 -> 70.5 dmg) RED");
                    Check(siege != null && !LastHitVision.ShouldHit(siege, 79, 0), "shot3 siege (75 HP, Reinforced -> 39.5 dmg) RED");
                }
                else if (i == 3)
                {
                    Check(bars.Count == 4, "shot4 detects 4 bars: " + bars.Count);
                    Check(CountGreen(bars, 79, 0) == 3, "shot4 damage 79: 3 GREEN (ranged + 2 melee) and 1 RED (siege Reinforced): " + Describe(bars, 79, 0));
                    CreepBarInfo siege4 = null;
                    foreach (CreepBarInfo b in bars) if (b.CreepType == LastHitVision.CreepSiege) siege4 = b;
                    Check(siege4 != null && !LastHitVision.ShouldHit(siege4, 79, 0), "shot4 siege (Reinforced halves hero hit) stays RED with 79 dmg");
                    barsShot4 = bars;
                }
                Check(sw.ElapsedMilliseconds < 150, "detect scan fast (" + sw.ElapsedMilliseconds + "ms)");
            }
        }

        // 2b) Подсвеченная полоска выбранной цели (розово-красная рамка) — детектится без дубля, fill читается
        string hlPath = @"C:\Temp\opencode\bar_highlight_6px.png";
        if (System.IO.File.Exists(hlPath))
        {
            using (Bitmap full = new Bitmap(hlPath))
            {
                List<CreepBarInfo> hb = LastHitVision.Detect(full, 0, 0, 1080);
                Check(hb.Count == 1, "highlighted bar detected once (no inner dark duplicate): " + hb.Count);
                if (hb.Count == 1)
                {
                    CreepBarInfo b = hb[0];
                    Check(b.X >= 30 && b.X <= 44 && b.Y >= 10 && b.Y <= 18 && b.Width >= 78 && b.Width <= 90, "highlighted bar geometry: " + b.X + "," + b.Y + " " + b.Width + "x" + b.Height);
                    Check(b.FilledPixels >= 5 && b.FilledPixels <= 8 && b.Fill > 0.05 && b.Fill < 0.11, "highlighted bar low fill not lost: px=" + b.FilledPixels + " fill=" + b.Fill.ToString("0.000"));
                }
            }
        }
        else Check(false, "fixture exists: " + hlPath);

        // 3) Логика союзных крипов (денай): только <50% HP и удар добивает
        Check(LastHitVision.ShouldHit(Mk(0.20, true, LastHitVision.CreepRanged), 79, 0), "ally ranged 20% (60 HP) damage 79 -> GREEN deny");
        Check(!LastHitVision.ShouldHit(Mk(0.60, true, LastHitVision.CreepRanged), 200, 0), "ally 60% HP (above 50%) -> RED even with huge damage");
        Check(!LastHitVision.ShouldHit(Mk(0.51, true, LastHitVision.CreepRanged), 200, 0), "ally 51% -> RED (deny only below 50%)");
        Check(LastHitVision.ShouldHit(Mk(0.45, true, LastHitVision.CreepRanged), 140, 0), "ally 45% (135 HP) damage 140 -> GREEN deny");
        Check(!LastHitVision.ShouldHit(Mk(0.45, true, LastHitVision.CreepMelee), 140, 0), "ally melee 45% (247 HP) damage 140 -> RED (not lethal)");
        Check(LastHitVision.ShouldHit(Mk(0.80, false, LastHitVision.CreepRanged), 250, 0), "enemy 80% (240 HP) damage 250 -> GREEN (no 50% rule for enemies)");
        Check(!LastHitVision.ShouldHit(Mk(0.25, false, LastHitVision.CreepMelee), 120, 0), "enemy melee 25% (137 HP) damage 120 -> RED");

        // 3b) Броня крипа и Reinforced осадного (Liquipedia 7.42):
        // melee/flagbearer — 2 брони, ranged/siege — 0; осадный дополнительно получает 50% урона от атаки героя.
        Check(Math.Abs(LastHitVision.BaseArmor(LastHitVision.CreepMelee) - 2.0) < 0.001 &&
              Math.Abs(LastHitVision.BaseArmor(LastHitVision.CreepRanged)) < 0.001 &&
              Math.Abs(LastHitVision.BaseArmor(LastHitVision.CreepSiege)) < 0.001, "base armor: melee 2, ranged 0, siege 0");
        Check(Math.Abs(LastHitVision.ArmorDamageMultiplier(0) - 1.0) < 0.001 &&
              Math.Abs(LastHitVision.ArmorDamageMultiplier(2) - (1.0 - 0.12 / 1.12)) < 0.001 &&
              Math.Abs(LastHitVision.ArmorDamageMultiplier(-2) - (1.0 + 0.12 / 1.12)) < 0.001, "armor formula: 0 -> 100%, 2 -> 89.29%, -2 -> 110.71%");
        Check(Math.Abs(LastHitVision.EffectiveHeroDamage(49, LastHitVision.CreepMelee) - 49.0 * (1.0 - 0.12 / 1.12)) < 0.01 &&
              Math.Abs(LastHitVision.EffectiveHeroDamage(49, LastHitVision.CreepRanged) - 49.0) < 0.01 &&
              Math.Abs(LastHitVision.EffectiveHeroDamage(49, LastHitVision.CreepSiege) - 24.5) < 0.01, "49 raw hero hit -> melee 43.75, ranged 49, siege 24.5");
        Check(LastHitVision.ShouldHit(Mk(44.0 / 550.0, false, LastHitVision.CreepMelee), 49, 0), "melee 44 HP vs 49 raw (43.75 after armor 2) -> GREEN");
        Check(!LastHitVision.ShouldHit(Mk(45.0 / 550.0, false, LastHitVision.CreepMelee), 49, 0), "melee 45 HP vs 49 raw (43.75 after armor 2) -> RED");
        Check(LastHitVision.ShouldHit(Mk(49.0 / 300.0, false, LastHitVision.CreepRanged), 49, 0), "ranged 49 HP vs 49 raw (armor 0) -> GREEN");
        Check(!LastHitVision.ShouldHit(Mk(50.0 / 300.0, false, LastHitVision.CreepRanged), 49, 0), "ranged 50 HP vs 49 raw (armor 0) -> RED");
        Check(LastHitVision.ShouldHit(Mk(25.0 / 935.0, false, LastHitVision.CreepSiege), 49, 0), "siege 25 HP vs 49 raw (Reinforced -> 24.5) -> GREEN");
        Check(!LastHitVision.ShouldHit(Mk(26.0 / 935.0, false, LastHitVision.CreepSiege), 49, 0), "siege 26 HP vs 49 raw (Reinforced -> 24.5) -> RED");
        Check(LastHitVision.GuaranteedLethal(2.0 / 78.0, false, 49, 0, 0.0, LastHitVision.CreepRanged), "guaranteed lethal: ranged 2 px (~8 HP) vs 49 raw");
        Check(!LastHitVision.GuaranteedLethal(3.0 / 78.0, false, 49, 0, 0.0, LastHitVision.CreepSiege), "guaranteed lethal rejects siege 3 px (~36 HP) vs 49 raw (24.5 after Reinforced)");

        // 3c) Ауры брони от своих активных предметов (7.42)
        double auraAlly, auraEnemy;
        LastHitVision.OwnItemArmorAuras(new string[] { "assault" }, out auraAlly, out auraEnemy);
        Check(Math.Abs(auraAlly - 5) < 0.001 && Math.Abs(auraEnemy + 5) < 0.001, "Assault Cuirass aura: allies +5, enemies -5: " + auraAlly + "/" + auraEnemy);
        LastHitVision.OwnItemArmorAuras(new string[] { "vladmir", "buckler" }, out auraAlly, out auraEnemy);
        Check(Math.Abs(auraAlly - 1) < 0.001 && Math.Abs(auraEnemy) < 0.001, "Vladmir/Buckler aura: allies +1, enemies 0: " + auraAlly + "/" + auraEnemy);
        LastHitVision.OwnItemArmorAuras(new string[] { "crimson_guard", "buckler" }, out auraAlly, out auraEnemy);
        Check(Math.Abs(auraAlly - 2) < 0.001, "Crimson Guard overrides Buckler: allies +2");
        LastHitVision.OwnItemArmorAuras(new string[] { "ristuls_devotion", "vladmir" }, out auraAlly, out auraEnemy);
        Check(Math.Abs(auraAlly - 2) < 0.001, "Ristul's Devotion: allies +2");
        LastHitVision.OwnItemArmorAuras(new string[] { "assault", "vladmir" }, out auraAlly, out auraEnemy);
        Check(Math.Abs(auraAlly - 5) < 0.001 && Math.Abs(auraEnemy + 5) < 0.001, "Assault does not stack with Vladmir (max 5, enemy -5)");
        Check(Math.Abs(LastHitVision.EffectiveHeroDamage(49, LastHitVision.CreepMelee, -5) - 49.0 * (1.0 + 0.18 / 1.18)) < 0.01 &&
              Math.Abs(LastHitVision.EffectiveHeroDamage(49, LastHitVision.CreepRanged, -5) - 49.0 * (1.0 + 0.30 / 1.30)) < 0.01 &&
              Math.Abs(LastHitVision.EffectiveHeroDamage(49, LastHitVision.CreepSiege, -5) - 49.0 * (1.0 + 0.30 / 1.30) * 0.5) < 0.01,
              "AC -5 armor: 49 raw -> melee 56.47, ranged 60.31, siege 30.15 (Reinforced after armor)");
        Check(LastHitVision.ShouldHit(Mk(50.0 / 550.0, false, LastHitVision.CreepMelee), 49, 0, 0.0, -5.0) &&
              !LastHitVision.ShouldHit(Mk(50.0 / 550.0, false, LastHitVision.CreepMelee), 49, 0),
              "enemy melee 50 HP: RED normally (43.75), GREEN under AC -5 (56.47)");
        Check(LastHitVision.ShouldHit(Mk(68.0 / 550.0, true, LastHitVision.CreepMelee), 79, 0) &&
              !LastHitVision.ShouldHit(Mk(68.0 / 550.0, true, LastHitVision.CreepMelee), 79, 0, 0.0, 1.0),
              "ally melee 68 HP deny: GREEN normally (70.5), RED under +1 armor aura (66.95)");
        Check(LastHitVision.GuaranteedLethal(7.0 / 78.0, false, 49, 0, 0.0, LastHitVision.CreepRanged, -5.0) &&
              !LastHitVision.GuaranteedLethal(7.0 / 78.0, false, 49, 0, 0.0, LastHitVision.CreepRanged),
              "guaranteed lethal uses armor aura: ranged 7 px green under AC -5, red normally");

        // 4) Скейлинг HP лайновых крипов по времени (апгрейд каждые 7:30)
        Check(Math.Abs(LastHitVision.MaxHealth(Mk(1, false, LastHitVision.CreepMelee), 0) - 550) < 0.01, "melee HP at 0:00 = 550");
        Check(Math.Abs(LastHitVision.MaxHealth(Mk(1, false, LastHitVision.CreepMelee), 450) - 562) < 0.01, "melee HP at 7:30 = 562");
        Check(Math.Abs(LastHitVision.MaxHealth(Mk(1, false, LastHitVision.CreepRanged), 0) - 300) < 0.01, "ranged HP at 0:00 = 300");
        Check(Math.Abs(LastHitVision.MaxHealth(Mk(1, false, LastHitVision.CreepRanged), 900) - 324) < 0.01, "ranged HP at 15:00 = 324");
        Check(Math.Abs(LastHitVision.MaxHealth(Mk(1, false, LastHitVision.CreepSiege), 3600) - 935) < 0.01, "siege HP constant 935");
        Check(Math.Abs(LastHitVision.MaxHealth(Mk(1, false, LastHitVision.CreepMelee), 3600) - 646) < 0.01, "melee HP at 60:00 = 646");

        // 5) Зелёные (союзные) полоски: перекрашиваем заполнение вражеских баров в зелёный на shot4
        string shot4Path = System.IO.Path.Combine(Dir, Files[3]);
        if (barsShot4 != null && System.IO.File.Exists(shot4Path))
        {
            using (Bitmap full = new Bitmap(shot4Path))
            {
                for (int k = 0; k < barsShot4.Count; k++)
                {
                    CreepBarInfo b = barsShot4[k];
                    for (int y = b.Y + 1; y < b.Y + b.Height - 1; y++)
                    {
                        for (int x = b.X + 1; x < b.X + b.Width - 1; x++)
                        {
                            Color c = full.GetPixel(x, y);
                            if (c.R > c.G + 15 && c.R > c.B + 15) // красное заполнение -> зелёное
                                full.SetPixel(x, y, Color.FromArgb(c.G, c.R, c.B));
                        }
                    }
                }
                int top = (int)Math.Round(full.Height * 0.06), bottom = (int)Math.Round(full.Height * 0.19);
                Rectangle cap = new Rectangle(0, top, full.Width, full.Height - top - bottom);
                using (Bitmap region = full.Clone(cap, PixelFormat.Format24bppRgb))
                {
                    List<CreepBarInfo> allyBars = LastHitVision.Detect(region, cap.X, cap.Y, full.Height);
                    Check(allyBars.Count == 4 && allyBarsTrue(allyBars), "recolored green bars detected as allied: " + allyBars.Count);
                    Check(CountGreen(allyBars, 79, 0) == 3, "allied low-HP & lethal bars -> 3 GREEN deny, 1 siege RED (Reinforced): " + Describe(allyBars, 79, 0));
                }
            }
        }

        // 6) Оверлей звёзд (создание/показ/скрытие без утечек GDI/USER и исключений)
        using (LastHitOverlay ov = new LastHitOverlay())
        {
            List<LastHitStarInfo> stars = new List<LastHitStarInfo>();
            stars.Add(new LastHitStarInfo { X = 300, Y = 300, Green = true });
            stars.Add(new LastHitStarInfo { X = 420, Y = 300, Green = false });
            stars.Add(new LastHitStarInfo { X = 540, Y = 300, Green = true });
            ov.SetStars(stars);
            Application.DoEvents();
            Check(ov.VisibleCount == 3 && ov.PoolCount == 3, "LastHitOverlay shows 3 stars in 3 layered windows");
            Check(CountVisibleTopMostLastHitWindows() == 3, "LastHitOverlay all 3 star windows are visible WS_EX_TOPMOST (not hidden behind game): " + CountVisibleTopMostLastHitWindows());
            uint g0 = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            uint u0 = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
            for (int i = 0; i < 80; i++)
            {
                for (int k = 0; k < stars.Count; k++)
                {
                    stars[k].X = 300 + k * 70 + (i % 2) * 5;
                    stars[k].Green = ((i + k) % 2) == 0;
                }
                ov.SetStars(stars);
                if (i % 20 == 0) Application.DoEvents();
            }
            Application.DoEvents();
            uint g1 = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            uint u1 = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
            int gd = (int)g1 - (int)g0, ud = (int)u1 - (int)u0;
            Check(gd <= 10 && ud <= 10, "LastHitOverlay repeated moves/color switches do not leak GDI/USER (delta " + gd + "/" + ud + ")");
            stars.RemoveAt(2);
            ov.SetStars(stars);
            Application.DoEvents();
            Check(ov.VisibleCount == 2 && ov.PoolCount == 3, "LastHitOverlay hides unused pool window (2 visible / pool 3)");
            ov.HideAll();
            Application.DoEvents();
            Check(ov.VisibleCount == 0, "LastHitOverlay HideAll hides all stars");
        }

        // 6b) Перекрывающиеся звёзды разводятся по X, зелёная остаётся на месте (приоритет)
        {
            List<LastHitStarInfo> hit = new List<LastHitStarInfo>();
            hit.Add(new LastHitStarInfo { X = 500, Y = 300, Green = false });
            hit.Add(new LastHitStarInfo { X = 503, Y = 304, Green = true });
            List<Point> pos = LastHitOverlay.LayoutStarPositions(hit, 26, 1920);
            Check(pos.Count == 2 && pos[1].X == 503 && pos[1].Y == 289, "overlap layout keeps green star at its bar: " + pos[1].X + "," + pos[1].Y);
            int dx = pos[1].X - pos[0].X, dy = pos[1].Y - pos[0].Y;
            Check(dx * dx + dy * dy >= 22 * 22, "overlap layout separates stars >=22 px: " + pos[0].X + "," + pos[0].Y + " vs " + pos[1].X + "," + pos[1].Y);
            List<LastHitStarInfo> triple = new List<LastHitStarInfo>();
            triple.Add(new LastHitStarInfo { X = 800, Y = 400, Green = false });
            triple.Add(new LastHitStarInfo { X = 804, Y = 405, Green = false });
            triple.Add(new LastHitStarInfo { X = 801, Y = 407, Green = true });
            List<Point> p3 = LastHitOverlay.LayoutStarPositions(triple, 26, 1920);
            bool allFar = true;
            for (int a = 0; a < 3; a++) for (int b = a + 1; b < 3; b++)
                {
                    int ddx = p3[a].X - p3[b].X, ddy = p3[a].Y - p3[b].Y;
                    if (ddx * ddx + ddy * ddy < 22 * 22) allFar = false;
                }
            Check(p3.Count == 3 && allFar, "overlap layout separates 3 close stars");
        }

        // 7) Справочник и настройки партиклов
        Check(LastHitParticles.StyleChoices.Length == 4, "particle styles catalog: 4 (sparks/stars/ring/confetti)");
        Check(LastHitParticles.ColorChoices.Length == 9, "particle colors catalog: 9");
        Check(LastHitParticles.NormalizeStyle("confetti") == "confetti" && LastHitParticles.NormalizeStyle("bad") == "sparks" && LastHitParticles.NormalizeStyle(null) == "sparks", "NormalizeStyle validates/falls back to sparks");
        Check(LastHitParticles.NormalizeColorKey("gold", "green") == "gold" && LastHitParticles.NormalizeColorKey("bad", "red") == "red", "NormalizeColorKey validates/falls back");
        Check(LastHitParticles.ColorName("green") == "Зелёный" && LastHitParticles.ColorName("red") == "Красный", "ColorName returns Russian names");
        AppSettings pd = new AppSettings();
        Check(pd.LastHitParticlesEnabled && pd.LastHitParticleStyle == "sparks" && pd.LastHitParticleColorHit == "green" &&
              pd.LastHitParticleColorDeny == "red" && pd.LastHitParticleSize == 100 && pd.LastHitParticleCount == 12,
              "default particle settings: enabled, sparks, green/red, 100%, 12");
        AppSettings fs = new AppSettings();
        using (LastHitParticleForm pf = new LastHitParticleForm(fs, null))
        {
            Check(pf.Text.Contains("Партиклы"), "LastHitParticleForm constructs: " + pf.Text);
            ComboBox cStyle = GetField(pf, "cboStyle") as ComboBox;
            ComboBox cHit = GetField(pf, "cboHitColor") as ComboBox;
            ComboBox cDeny = GetField(pf, "cboDenyColor") as ComboBox;
            NumericUpDown nSize = GetField(pf, "nudSize") as NumericUpDown;
            NumericUpDown nCnt = GetField(pf, "nudCount") as NumericUpDown;
            CheckBox chk = GetField(pf, "chkEnabled") as CheckBox;
            Check(cStyle != null && cStyle.Items.Count == 4 && cHit != null && cHit.Items.Count == 9 && cDeny != null && cDeny.Items.Count == 9, "particle form has 4 styles and 9+9 colors");
            Check(nSize != null && nSize.Minimum == 50 && nSize.Maximum == 160 && nCnt != null && nCnt.Minimum == 4 && nCnt.Maximum == 24 && chk != null, "particle form ranges size 50-160, count 4-24");
            cStyle.SelectedIndex = LastHitParticles.StyleIndex("confetti");
            cHit.SelectedIndex = LastHitParticles.ColorIndex("gold");
            cDeny.SelectedIndex = LastHitParticles.ColorIndex("purple");
            nSize.Value = 140; nCnt.Value = 18; chk.Checked = true;
            MethodInfo apply = typeof(LastHitParticleForm).GetMethod("ApplyTo", BindingFlags.NonPublic | BindingFlags.Instance);
            apply.Invoke(pf, new object[] { fs });
            Check(fs.LastHitParticlesEnabled && fs.LastHitParticleStyle == "confetti" && fs.LastHitParticleColorHit == "gold" &&
                  fs.LastHitParticleColorDeny == "purple" && fs.LastHitParticleSize == 140 && fs.LastHitParticleCount == 18,
                  "particle form ApplyTo saves custom style/colors/size/count");
        }

        // 8) Оверлей партиклов: 4 стиля, автозавершение, нет утечек GDI/USER при повторных запусках
        using (LastHitParticleOverlay po = new LastHitParticleOverlay())
        {
            AppSettings ps = new AppSettings();
            ps.LastHitParticlesEnabled = true;
            string[] styles = new string[] { "sparks", "stars", "ring", "confetti" };
            EventHandler waitIdle = delegate { };
            for (int warm = 0; warm < 2; warm++)
            {
                for (int i = 0; i < styles.Length; i++)
                {
                    ps.LastHitParticleStyle = styles[i];
                    ps.LastHitParticleColorHit = "gold"; ps.LastHitParticleColorDeny = "blue";
                    ps.LastHitParticleSize = 120; ps.LastHitParticleCount = 16;
                    po.Trigger(450 + i * 130, 420, (i % 2) == 1, ps);
                }
                Stopwatch swWait = Stopwatch.StartNew();
                while (po.ActiveCount > 0 && swWait.ElapsedMilliseconds < 2500) { Application.DoEvents(); System.Threading.Thread.Sleep(15); }
                if (warm == 0) Check(po.ActiveCount == 0, "particle overlay 4 styles finish in < 2.5 s");
            }
            uint pg0 = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            uint pu0 = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
            for (int cycle = 0; cycle < 3; cycle++)
            {
                for (int i = 0; i < styles.Length; i++)
                {
                    ps.LastHitParticleStyle = styles[(i + cycle) % 4];
                    ps.LastHitParticleSize = 100 + cycle * 20;
                    ps.LastHitParticleCount = 8 + cycle * 4;
                    po.Trigger(400 + i * 120, 380 + cycle * 20, (i % 2) == 0, ps);
                }
                Stopwatch sw2 = Stopwatch.StartNew();
                while (po.ActiveCount > 0 && sw2.ElapsedMilliseconds < 2500) { Application.DoEvents(); System.Threading.Thread.Sleep(15); }
            }
            Application.DoEvents();
            uint pg1 = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            uint pu1 = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
            int pgd = (int)pg1 - (int)pg0, pud = (int)pu1 - (int)pu0;
            Check(po.ActiveCount == 0, "particle overlay returns to idle");
            Check(po.WindowCount <= 8, "particle overlay reuses at most 8 burst windows: " + po.WindowCount);
            Check(pgd <= 10 && pud <= 10, "particle overlay repeated bursts do not leak GDI/USER (delta " + pgd + "/" + pud + ")");
        }

        // 9) Трекинг звёзд за крипами: сглаживание, удержание при пропадании, гистерезис цвета
        using (MainForm tf = new MainForm(true))
        {
            AppSettings ts = GetField(tf, "_settings") as AppSettings;
            ts.LastHitParticlesEnabled = false;
            SetField(tf, "_lastHitDamage", 79);
            MethodInfo upd = typeof(MainForm).GetMethod("UpdateLastHitTracks", BindingFlags.NonPublic | BindingFlags.Instance);
            DateTime now = DateTime.Now;
            List<LastHitStarInfo> raw = new List<LastHitStarInfo>();
            raw.Add(new LastHitStarInfo { X = 500, Y = 300, Green = true, IsAlly = false, EstimatedHp = 40, Fill = 0.1 });
            upd.Invoke(tf, new object[] { raw, now });
            System.Collections.IList tr = (System.Collections.IList)GetField(tf, "_lastHitTracks");
            Check(tr.Count == 1 && Math.Abs(TrackDouble(tr[0], "X") - 500) < 0.01 && TrackBool(tr[0], "Green"), "tracker creates green track at 500,300");

            raw.Clear(); raw.Add(new LastHitStarInfo { X = 510, Y = 304, Green = false, IsAlly = false, EstimatedHp = 85, Fill = 0.2 });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(200) });
            double tx = tr.Count > 0 ? TrackDouble(tr[0], "X") : -1;
            Check(tr.Count == 1 && Math.Abs(tx - 506.5) < 0.6 && TrackBool(tr[0], "Green"),
                "tracker smooths X 500->510 to ~506.5 and keeps GREEN near damage edge (85 HP vs 79 dmg): x=" + tx.ToString("0.0") + " green=" + (tr.Count > 0 ? TrackBool(tr[0], "Green") : false));

            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 510, Y = 304, Green = false, IsAlly = false, EstimatedHp = 85, Fill = 0.2 });
            raw.Add(new LastHitStarInfo { X = 700, Y = 350, Green = true, IsAlly = true, EstimatedHp = 50, Fill = 0.45 });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(400) });
            Check(tr.Count == 2 && FindTrack(tr, true, 690) != null && TrackBool(FindTrack(tr, true, 690), "Green"), "tracker adds allied green track at 700,350");

            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 510, Y = 304, Green = false, IsAlly = false, EstimatedHp = 85, Fill = 0.2 });
            raw.Add(new LastHitStarInfo { X = 702, Y = 352, Green = false, IsAlly = true, EstimatedHp = 50, Fill = 0.48 });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(600) });
            object at1 = FindTrack(tr, true, 690);
            Check(at1 != null && TrackBool(at1, "Green"), "tracker keeps allied GREEN near threshold when fill <= 50.5%");

            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 510, Y = 304, Green = false, IsAlly = false, EstimatedHp = 85, Fill = 0.2 });
            raw.Add(new LastHitStarInfo { X = 702, Y = 352, Green = false, IsAlly = true, EstimatedHp = 50, Fill = 0.60 });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(800) });
            object at2 = FindTrack(tr, true, 690);
            Check(at2 != null && !TrackBool(at2, "Green"), "tracker drops allied GREEN to RED when fill rises above 50%");

            raw.Clear(); raw.Add(new LastHitStarInfo { X = 702, Y = 352, Green = false, IsAlly = true, EstimatedHp = 50, Fill = 0.60 });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(1000) });
            Check(tr.Count == 2, "tracker retains star for 1 missed frame (short occlusion/flicker): " + tr.Count);

            raw.Clear(); raw.Add(new LastHitStarInfo { X = 702, Y = 352, Green = false, IsAlly = true, EstimatedHp = 50, Fill = 0.60 });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(1200) });
            Check(tr.Count == 1, "tracker drops track after 2 missed frames: " + tr.Count);

            raw.Clear();
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(1400) });
            Check(tr.Count <= 1, "tracker hides stars when no bars visible: " + tr.Count);

            // 9b) Низкое HP ranged/siege: цвет считается по устойчивому типу трека, а 100% добиваемые
            // (хватает даже 935 HP осадного) зеленеют сразу, не дожидаясь 5 кадров подтверждения типа.
            SetField(tf, "_lastHitDamage", 49);
            SetField(tf, "_lastHitBonusHp", 0.0);
            SetField(tf, "_lastHitClock", 0);
            Call(tf, "ClearLastHitTracks");

            // 1. Новый трек: 2 px ranged-крипа (≈8 HP) — гарантированно добиваемый, зелёный сразу.
            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 900, Y = 500, Green = false, IsAlly = false, EstimatedHp = 8, Fill = 2.0 / 78.0, CreepType = LastHitVision.CreepRanged });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(2000) });
            Check(tr.Count == 1 && TrackBool(tr[0], "Green"), "low HP ranged 2px fill (guaranteed <=49 HP) turns GREEN on first frame: " + (tr.Count > 0 ? TrackBool(tr[0], "Green").ToString() : "no track"));

            // 2. Новый трек 6 px ranged (≈23 HP ranged, 42 HP даже если melee): урон 49*0.893=43.75 добивает и melee -> GREEN сразу.
            Call(tf, "ClearLastHitTracks");
            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 900, Y = 500, Green = true, IsAlly = false, EstimatedHp = 23, Fill = 6.0 / 78.0, CreepType = LastHitVision.CreepRanged });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(2050) });
            Check(tr.Count == 1 && TrackBool(tr[0], "Green"), "new unconfirmed ranged 6px fill (melee worst-case 42 HP <= 43.75 after armor) is GREEN immediately");

            // 2b. Новый трек 7 px ranged (≈49 HP если melee > 43.75 после брони): раньше подтверждения типа RED.
            Call(tf, "ClearLastHitTracks");
            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 900, Y = 500, Green = true, IsAlly = false, EstimatedHp = 27, Fill = 7.0 / 78.0, CreepType = LastHitVision.CreepRanged });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(2075) });
            Check(tr.Count == 1 && !TrackBool(tr[0], "Green"), "new unconfirmed ranged 7px fill (melee worst-case 49 HP > 43.75) stays RED until type confirmed");

            // 2c. Осадный крип: Reinforced режет урон героя вдвое (49 -> 24.5), 3 px (~36 HP) не добивается -> RED.
            Call(tf, "ClearLastHitTracks");
            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 900, Y = 500, Green = true, IsAlly = false, EstimatedHp = 36, Fill = 3.0 / 78.0, CreepType = LastHitVision.CreepSiege });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(2090) });
            Check(tr.Count == 1 && !TrackBool(tr[0], "Green"), "new unconfirmed siege 3px fill stays RED (Reinforced halves hero damage)");

            // 3. Новый трек 8 px ranged (≈34 HP): не зеленеет до подтверждения типа (5 кадров, пропуск не сбрасывает счётчик).
            Call(tf, "ClearLastHitTracks");
            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 900, Y = 500, Green = true, IsAlly = false, EstimatedHp = 34, Fill = 8.0 / 78.0, CreepType = LastHitVision.CreepRanged });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(2100) });
            Check(tr.Count == 1 && !TrackBool(tr[0], "Green"), "new ranged track 8px fill (34 HP) stays RED until type confirmed");
            for (int fr = 0; fr < 5; fr++)
            {
                if (fr == 2) upd.Invoke(tf, new object[] { new List<LastHitStarInfo>(), now.AddMilliseconds(2200 + fr * 100) });
                raw.Clear();
                raw.Add(new LastHitStarInfo { X = 900, Y = 500, Green = true, IsAlly = false, EstimatedHp = 34, Fill = 8.0 / 78.0, CreepType = LastHitVision.CreepRanged });
                upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(2200 + fr * 100) });
            }
            Check(tr.Count == 1 && TrackBool(tr[0], "Green") && TrackInt(tr[0], "CreepType") == LastHitVision.CreepRanged,
                "ranged type confirmed after 5 frames despite one missed frame; 34 HP becomes GREEN: green=" + (tr.Count > 0 ? TrackBool(tr[0], "Green").ToString() : "no track") + " type=" + (tr.Count > 0 ? TrackInt(tr[0], "CreepType").ToString() : "-"));

            // 4. Подтверждённый ranged-трек: один кадр с ошибочным melee на 8 px (34 HP) не замораживает красный цвет.
            Call(tf, "ClearLastHitTracks");
            for (int fr = 0; fr < 5; fr++)
            {
                raw.Clear();
                raw.Add(new LastHitStarInfo { X = 900, Y = 500, Green = false, IsAlly = false, EstimatedHp = 120, Fill = 0.4, CreepType = LastHitVision.CreepRanged });
                upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(3000 + fr * 100) });
            }
            Check(tr.Count == 1 && !TrackBool(tr[0], "Green") && TrackInt(tr[0], "CreepType") == LastHitVision.CreepRanged,
                "confirmed ranged track at 40% fill (120 HP) is RED");
            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 900, Y = 500, Green = false, IsAlly = false, EstimatedHp = 62, Fill = 8.0 / 78.0, CreepType = LastHitVision.CreepMelee });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(3600) });
            Check(tr.Count == 1 && TrackBool(tr[0], "Green") && TrackInt(tr[0], "CreepType") == LastHitVision.CreepRanged,
                "confirmed ranged track ignores one melee misread at 8px (34 HP) and turns GREEN immediately");

            // 5. Панорамирование камеры: все полоски уехали на +220/+30 — треки сдвигаются вместе с камерой,
            //    старые звёзды не остаются «хвостом» (без этого было бы 6 треков: 3 старых + 3 новых).
            Call(tf, "ClearLastHitTracks");
            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 400, Y = 300, Green = false, IsAlly = false, EstimatedHp = 300, Fill = 0.5, CreepType = LastHitVision.CreepMelee });
            raw.Add(new LastHitStarInfo { X = 520, Y = 300, Green = false, IsAlly = false, EstimatedHp = 300, Fill = 0.5, CreepType = LastHitVision.CreepMelee });
            raw.Add(new LastHitStarInfo { X = 640, Y = 300, Green = false, IsAlly = false, EstimatedHp = 300, Fill = 0.5, CreepType = LastHitVision.CreepMelee });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(4000) });
            Check(tr.Count == 3, "pan test: 3 tracks created");
            raw.Clear();
            raw.Add(new LastHitStarInfo { X = 620, Y = 330, Green = false, IsAlly = false, EstimatedHp = 300, Fill = 0.5, CreepType = LastHitVision.CreepMelee });
            raw.Add(new LastHitStarInfo { X = 740, Y = 330, Green = false, IsAlly = false, EstimatedHp = 300, Fill = 0.5, CreepType = LastHitVision.CreepMelee });
            raw.Add(new LastHitStarInfo { X = 860, Y = 330, Green = false, IsAlly = false, EstimatedHp = 300, Fill = 0.5, CreepType = LastHitVision.CreepMelee });
            upd.Invoke(tf, new object[] { raw, now.AddMilliseconds(4100) });
            object pan2 = FindTrack(tr, false, 740);
            Check(tr.Count == 3 && FindTrack(tr, false, 620) != null && pan2 != null && FindTrack(tr, false, 860) != null &&
                  Math.Abs(TrackDouble(pan2, "Y") - 330) < 2, "camera pan shifts tracks with no ghost stars: count=" + tr.Count);

            // 6. Ауры брони из GSI: активный инвентарь (slot0..5) учитывается, рюкзак (order>5) — нет
            GsiState auraState = new GsiState();
            auraState.Items.Add(new GsiItem { Key = "assault", Order = 0 });
            auraState.Items.Add(new GsiItem { Key = "crimson_guard", Order = 6 }); // рюкзак
            Call(tf, "UpdateLastHitOwnArmorAuras", auraState);
            double auraA = (double)GetField(tf, "_lastHitArmorBonusAlly");
            double auraE = (double)GetField(tf, "_lastHitArmorBonusEnemy");
            Check(Math.Abs(auraA - 5) < 0.001 && Math.Abs(auraE + 5) < 0.001, "GSI own outfit: active assault gives ally +5 / enemy -5, backpack crimson ignored: " + auraA + "/" + auraE);
            GsiState auraState2 = new GsiState();
            auraState2.Items.Add(new GsiItem { Key = "crimson_guard", Order = 6 });
            auraState2.Items.Add(new GsiItem { Key = "vladmir", Order = 1 });
            Call(tf, "UpdateLastHitOwnArmorAuras", auraState2);
            Check(Math.Abs((double)GetField(tf, "_lastHitArmorBonusAlly") - 1) < 0.001 && Math.Abs((double)GetField(tf, "_lastHitArmorBonusEnemy")) < 0.001,
                "GSI own outfit: active vladmir +1, backpack crimson ignored");
            Call(tf, "UpdateLastHitOwnArmorAuras", (GsiState)null);
            Check(Math.Abs((double)GetField(tf, "_lastHitArmorBonusAlly")) < 0.001 && Math.Abs((double)GetField(tf, "_lastHitArmorBonusEnemy")) < 0.001,
                "GSI own outfit: no state resets aura bonuses to 0");
        }

        // 10) Интеграция настроек/трея
        string settingsPath = AppPaths.SettingsFile;
        byte[] backup = System.IO.File.Exists(settingsPath) ? System.IO.File.ReadAllBytes(settingsPath) : null;
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        System.Windows.Forms.Timer lhT = GetField(f, "_lastHitTimer") as System.Windows.Forms.Timer;
        Check(lhT != null && lhT.Interval == 30, "LastHit UI timer interval 30 ms (adaptive ~10 Hz while creeps visible): " + (lhT != null ? lhT.Interval.ToString() : "null"));
        try
        {
            AppSettings s = GetField(f, "_settings") as AppSettings;
            Check(new AppSettings().LastHitHelperEnabled, "default setting LastHitHelperEnabled = true");
            s.LastHitHelperEnabled = true;
            ToolStripMenuItem tray = GetField(f, "_trayLastHitItem") as ToolStripMenuItem;
            Check(tray != null && tray.Text.Contains("вкл"), "tray item LastHit exists: " + (tray != null ? tray.Text : "null"));
            Call(f, "UpdateLastHitTrayText");
            Check(tray != null && tray.Text.Contains("вкл"), "tray item shows enabled on start");
            Call(f, "ToggleLastHitHelper");
            Application.DoEvents();
            Check(!s.LastHitHelperEnabled && tray.Text.Contains("выкл"), "tray toggle disables LastHit helper: " + tray.Text);
            Call(f, "ToggleLastHitHelper");
            Application.DoEvents();
            Check(s.LastHitHelperEnabled && tray.Text.Contains("вкл"), "tray toggle enables LastHit helper: " + tray.Text);
            // Демо-режим приложения не должен включать помощника (чтобы тесты/демо не рисовали звёзды)
            SetField(f, "_demo", true);
            Call(f, "LastHitTick");
        }
        finally
        {
            try { f.Close(); f.Dispose(); } catch { }
            try { if (backup != null) System.IO.File.WriteAllBytes(settingsPath, backup); else if (System.IO.File.Exists(settingsPath)) System.IO.File.Delete(settingsPath); } catch { }
        }

        Console.WriteLine(_fail == 0 ? "ALL LAST HIT TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }

    static object FindTrack(System.Collections.IList tr, bool ally, double approxX)
    {
        for (int i = 0; i < tr.Count; i++)
            if (TrackBool(tr[i], "Ally") == ally && Math.Abs(TrackDouble(tr[i], "X") - approxX) <= 15) return tr[i];
        return null;
    }
    static void SetField(object o, string n, object v) { o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, v); }
    static bool AllRed(List<CreepBarInfo> bars, int dmg, int clock) { foreach (var b in bars) if (LastHitVision.ShouldHit(b, dmg, clock)) return false; return true; }
    static bool AllGreen(List<CreepBarInfo> bars, int dmg, int clock) { foreach (var b in bars) if (!LastHitVision.ShouldHit(b, dmg, clock)) return false; return true; }
    static int CountGreen(List<CreepBarInfo> bars, int dmg, int clock) { int n = 0; foreach (var b in bars) if (LastHitVision.ShouldHit(b, dmg, clock)) n++; return n; }
    static bool allyBarsTrue(List<CreepBarInfo> bars) { foreach (var b in bars) if (!b.IsAlly) return false; return true; }
    static string Describe(List<CreepBarInfo> bars, int dmg, int clock)
    {
        StringBuilder sb = new StringBuilder();
        foreach (var b in bars) sb.Append((b.IsAlly ? "A" : "E") + (b.CreepType == 1 ? "R" : b.CreepType == 2 ? "S" : "M") + b.Fill.ToString("0.00") + (LastHitVision.ShouldHit(b, dmg, clock) ? "=G " : "=R "));
        return sb.ToString();
    }
}
