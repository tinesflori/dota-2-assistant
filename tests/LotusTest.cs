using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class LotusTest
{
    [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).GetValue(o); }
    static void SetField(object o, string n, object v) { o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, v); }
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args); }

    static List<CooldownForm.CooldownRow> Rows(CooldownForm f)
    {
        return (List<CooldownForm.CooldownRow>)GetField(f, "_rows");
    }

    static GsiState Match(string matchId, int clock, int heroId)
    {
        GsiState st = new GsiState();
        st.Activity = "playing";
        st.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS";
        st.HeroId = heroId;
        st.ClockTime = clock;
        st.MatchId = matchId;
        st.HeroAlive = true;
        st.TeamName = "radiant";
        return st;
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();

        // 1) Настройки по умолчанию
        AppSettings defs = new AppSettings();
        Check(defs.LotusControllerEnabled && !defs.LotusTurboMode && !defs.LotusControllerUseCustomPos, "defaults: lotus controller on, normal mode, auto position");
        Check(LotusSchedule.MaxLotuses == 6 && LotusSchedule.NormalInterval == 180 && LotusSchedule.TurboInterval == 90, "constants: max 6, normal 180s, turbo 90s");
        Check(LotusSchedule.NormalGreatAt == 1800 && LotusSchedule.NormalGreaterAt == 3000 && LotusSchedule.TurboGreatAt == 900 && LotusSchedule.TurboGreaterAt == 1500, "tier thresholds: 30:00/50:00, turbo 15:00/25:00");

        // 2) Обычный матч: таймеры и вместимость пула
        LotusSnapshot s = LotusSchedule.Compute(24 * 60 + 49, false); // 24:49 как на скриншоте
        Check(s.Interval == 180 && s.NextSpawnAt == 1620 && s.Remaining == 131, "24:49 -> next spawn 27:00, remaining 131s: next=" + s.NextSpawnAt + " rem=" + s.Remaining);
        Check(s.ExpectedInPool == 6 && s.FullExpected, "24:49 -> pool full by timer 6/6");
        Check(s.TierShort == "Healing" && s.TierFull == "Healing Lotus", "next at 27:00 is Healing Lotus: " + s.TierFull);
        Check(LotusSchedule.FormatClock(131) == "02:11" && LotusSchedule.FormatClock(1620) == "27:00" && LotusSchedule.FormatClock(0) == "00:00", "FormatClock mm:ss");

        s = LotusSchedule.Compute(0, false);
        Check(s.NextSpawnAt == 180 && s.Remaining == 180 && s.ExpectedInPool == 0 && !s.FullExpected, "0:00 -> first at 3:00, pool 0/6");
        s = LotusSchedule.Compute(179, false);
        Check(s.NextSpawnAt == 180 && s.Remaining == 1 && s.ExpectedInPool == 0, "2:59 -> spawn in 1s, pool 0/6");
        s = LotusSchedule.Compute(180, false);
        Check(s.NextSpawnAt == 360 && s.Remaining == 180 && s.ExpectedInPool == 1, "3:00 -> pool 1/6, next at 6:00");
        s = LotusSchedule.Compute(1079, false);
        Check(s.ExpectedInPool == 5 && !s.FullExpected && s.Remaining == 1, "17:59 -> pool 5/6");
        s = LotusSchedule.Compute(1080, false);
        Check(s.ExpectedInPool == 6 && s.FullExpected, "18:00 -> pool 6/6 full");
        s = LotusSchedule.Compute(1489 + 3600, false);
        Check(s.ExpectedInPool == 6 && s.FullExpected && s.Remaining > 0 && s.Remaining <= 180, "late game pool remains capped at 6/6");

        // 3) Типы лотосов по времени (следующий спавн)
        Check(LotusSchedule.TierShortAt(1799, false) == "Healing" && LotusSchedule.TierShortAt(1800, false) == "Great" &&
              LotusSchedule.TierShortAt(2999, false) == "Great" && LotusSchedule.TierShortAt(3000, false) == "Greater", "normal tiers: Healing <30:00, Great 30-50, Greater 50+");
        s = LotusSchedule.Compute(1800, false); // next 33:00
        Check(s.TierShort == "Great", "after 30:00 next spawn is Great: " + s.TierShort);
        s = LotusSchedule.Compute(2879, false); // next 48:00
        Check(s.NextSpawnAt == 2880 && s.TierShort == "Great", "next spawn at 48:00 is still Great: " + s.TierShort);
        s = LotusSchedule.Compute(2880, false); // next 51:00
        Check(s.NextSpawnAt == 3060 && s.TierShort == "Greater" && s.TierFull == "Greater Healing Lotus", "next spawn at 51:00 is Greater: " + s.NextSpawnAt + " " + s.TierShort);
        s = LotusSchedule.Compute(1680, false); // next 1800 exactly
        Check(s.NextSpawnAt == 1800 && s.TierShort == "Great", "spawn exactly at 30:00 is Great");

        // 4) Turbo: такт 1:30, Great с 15:00, Greater с 25:00
        s = LotusSchedule.Compute(24 * 60 + 49, true);
        Check(s.Interval == 90 && s.NextSpawnAt == 1530 && s.Remaining == 41, "turbo 24:49 -> next 25:30, remaining 41s");
        Check(s.ExpectedInPool == 6 && s.FullExpected && s.TierShort == "Greater", "turbo 24:49 -> 6/6 and next is Greater");
        s = LotusSchedule.Compute(0, true);
        Check(s.NextSpawnAt == 90 && s.Remaining == 90 && s.ExpectedInPool == 0, "turbo 0:00 -> first at 1:30");
        Check(LotusSchedule.TierShortAt(899, true) == "Healing" && LotusSchedule.TierShortAt(900, true) == "Great" &&
              LotusSchedule.TierShortAt(1499, true) == "Great" && LotusSchedule.TierShortAt(1500, true) == "Greater", "turbo tiers: Healing <15:00, Great 15-25, Greater 25+");
        s = LotusSchedule.Compute(540, true);
        Check(s.ExpectedInPool == 6 && s.FullExpected, "turbo 9:00 -> pool 6/6");
        s = LotusSchedule.Compute(809, true); // next 810 = 13:30
        Check(s.NextSpawnAt == 810 && s.TierShort == "Healing", "turbo next 13:30 is still Healing");
        s = LotusSchedule.Compute(810, true); // next 900 = 15:00
        Check(s.NextSpawnAt == 900 && s.TierShort == "Great", "turbo spawn at 15:00 is Great: " + s.NextSpawnAt + " " + s.TierShort);
        s = LotusSchedule.Compute(899, true); // next 900 = 15:00
        Check(s.NextSpawnAt == 900 && s.TierShort == "Great", "turbo 14:59 -> next 15:00 Great");
        s = LotusSchedule.Compute(900, true); // next 990 = 16:30
        Check(s.NextSpawnAt == 990 && s.TierShort == "Great", "turbo after 15:00 next is Great");

        // 6) Распознавание шрайнов Lotus Pool на реальных скриншотах (Radiant + Dire темы)
        string shotsDir = @"C:\Temp\opencode\user_lotus_shots";
        string radFile = Path.Combine(shotsDir, "4A76CB60-71BB-483B-A571-B56F87AC51E9.png.jpg");
        string direFile = Path.Combine(shotsDir, "15513A0C-C073-4F15-B598-21818959E21F.png.jpg");
        if (File.Exists(radFile) && File.Exists(direFile))
        {
            using (Bitmap full = new Bitmap(radFile))
            {
                List<LotusShrineDetection> det = LotusShrineVision.DetectScreenshot(full);
                Check(det.Count == 1 && det[0].PoolKey == "radiant" && det[0].Score > 0.7, "vision finds radiant lotus shrine: " + (det.Count > 0 ? det[0].PoolKey + " score=" + det[0].Score.ToString("0.000") : "none"));
                if (det.Count == 1)
                {
                    Check(Math.Abs(det[0].CenterX - 854) <= 12 && Math.Abs(det[0].CenterY - 552) <= 12, "radiant shrine center near (854,552): (" + det[0].CenterX + "," + det[0].CenterY + ")");
                    Check(Math.Abs(det[0].BoxTop - 297) <= 12 && det[0].BoxWidth >= 610 && det[0].BoxWidth <= 630, "radiant shrine box top ~297, width ~620: top=" + det[0].BoxTop + " w=" + det[0].BoxWidth);
                }
                // Runtime-путь: матчинг по области 0.06..0.81 высоты экрана
                int topR = (int)Math.Round(full.Height * 0.06), botR = (int)Math.Round(full.Height * 0.81);
                Rectangle rc = new Rectangle(0, topR, full.Width, botR - topR);
                using (Bitmap region = full.Clone(rc, PixelFormat.Format24bppRgb))
                {
                    List<LotusShrineDetection> d2 = LotusShrineVision.DetectRegion(region, rc, full.Height);
                    Check(d2.Count == 1 && d2[0].PoolKey == "radiant" && Math.Abs(d2[0].CenterX - 854) <= 12 && Math.Abs(d2[0].CenterY - 552) <= 12, "vision region runtime path finds radiant at (854,552): " + (d2.Count > 0 ? d2[0].CenterX + "," + d2[0].CenterY : "none"));
                }
                // Масштаб 1440p (нормализация к 1080p): тот же шрайн, координаты x1.333
                using (Bitmap up = new Bitmap(2560, 1440, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(up))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(full, 0, 0, 2560, 1440);
                    }
                    int top2 = (int)Math.Round(1440 * 0.06), bot2 = (int)Math.Round(1440 * 0.81);
                    Rectangle r2 = new Rectangle(0, top2, 2560, bot2 - top2);
                    using (Bitmap reg2 = up.Clone(r2, PixelFormat.Format24bppRgb))
                    {
                        List<LotusShrineDetection> d3 = LotusShrineVision.DetectRegion(reg2, r2, 1440);
                        Check(d3.Count == 1 && d3[0].PoolKey == "radiant" && Math.Abs(d3[0].CenterX - 854 * 1440.0 / 1080.0) <= 16 && Math.Abs(d3[0].CenterY - 552 * 1440.0 / 1080.0) <= 16, "vision 1440p normalized path finds radiant near (1139,736): " + (d3.Count > 0 ? d3[0].CenterX + "," + d3[0].CenterY : "none"));
                    }
                }
            }
            using (Bitmap full = new Bitmap(direFile))
            {
                List<LotusShrineDetection> det = LotusShrineVision.DetectScreenshot(full);
                Check(det.Count == 1 && det[0].PoolKey == "dire" && det[0].Score > 0.8, "vision finds dire lotus shrine: " + (det.Count > 0 ? det[0].PoolKey + " score=" + det[0].Score.ToString("0.000") : "none"));
                if (det.Count == 1)
                    Check(Math.Abs(det[0].CenterX - 1024) <= 12 && Math.Abs(det[0].CenterY - 477) <= 12 && Math.Abs(det[0].BoxTop - 217) <= 12, "dire shrine center near (1024,477) top ~217: (" + det[0].CenterX + "," + det[0].CenterY + ") top=" + det[0].BoxTop);
            }
            string newShot = Path.Combine(@"C:\Temp\opencode\user_lotus_shots3", "F222716E-D2FD-49BE-8BE6-37B0A689BB8B.png.jpg");
            if (File.Exists(newShot))
            {
                using (Bitmap full = new Bitmap(newShot))
                {
                    List<LotusShrineDetection> det = LotusShrineVision.DetectScreenshot(full);
                    Check(det.Count == 1 && det[0].PoolKey == "radiant" && det[0].ScaleKey == "alt" && det[0].Score > 0.5, "vision finds radiant shrine in live close-up view (alt scale): " + (det.Count > 0 ? det[0].PoolKey + "/" + det[0].ScaleKey + " score=" + det[0].Score.ToString("0.000") : "none"));
                    if (det.Count == 1)
                    {
                        Check(Math.Abs(det[0].CenterX - 795) <= 18 && Math.Abs(det[0].CenterY - 671) <= 18, "alt radiant center near (795,671): (" + det[0].CenterX + "," + det[0].CenterY + ")");
                        Check(Math.Abs(det[0].BoxTop - 375) <= 16 && det[0].BoxWidth >= 670 && det[0].BoxWidth <= 725 && det[0].BoxHeight >= 565 && det[0].BoxHeight <= 620, "alt radiant box top ~375, ~698x592: top=" + det[0].BoxTop + " " + det[0].BoxWidth + "x" + det[0].BoxHeight);
                    }
                    int topN = (int)Math.Round(full.Height * 0.06), botN = (int)Math.Round(full.Height * 0.81);
                    Rectangle rcN = new Rectangle(0, topN, full.Width, botN - topN);
                    using (Bitmap regN = full.Clone(rcN, PixelFormat.Format24bppRgb))
                    {
                        List<LotusShrineDetection> dPref = LotusShrineVision.DetectRegion(regN, rcN, full.Height, LotusShrineVision.DefaultThreshold, "alt", true);
                        Check(dPref.Count == 1 && dPref[0].ScaleKey == "alt" && dPref[0].PoolKey == "radiant", "runtime preferred-scale alt + stopAfterFirst finds shrine: " + (dPref.Count > 0 ? dPref[0].PoolKey + "/" + dPref[0].ScaleKey : "none"));
                        List<LotusShrineDetection> dWrongPref = LotusShrineVision.DetectRegion(regN, rcN, full.Height, LotusShrineVision.DefaultThreshold, "std", true);
                        Check(dWrongPref.Count == 1 && dWrongPref[0].ScaleKey == "alt", "runtime falls back to other scale when preferred std is wrong: " + (dWrongPref.Count > 0 ? dWrongPref[0].ScaleKey : "none"));
                    }
                }
            }
        }

        // 6b) Ложные срабатывания: 8 кадров лайна без Lotus Pool — ничего не находим
        int falseHits = 0;
        foreach (string d in new string[] { @"C:\Temp\opencode\user_creep_shots", @"C:\Temp\opencode\user_creep_shots2" })
        {
            if (!Directory.Exists(d)) continue;
            string[] fs = Directory.GetFiles(d, "*.jpg");
            Array.Sort(fs);
            foreach (string vf in fs)
            {
                using (Bitmap b = new Bitmap(vf))
                {
                    List<LotusShrineDetection> det = LotusShrineVision.DetectScreenshot(b);
                    if (det.Count > 0) { falseHits++; Console.WriteLine("  false hit " + Path.GetFileName(vf) + " " + det[0].PoolKey + " " + det[0].Score.ToString("0.000")); }
                }
            }
        }
        Check(falseHits == 0, "vision no false lotus shrines on 8 lane screenshots: " + falseHits);

        // 6c) Устойчивость: затемнение/гамма/оттенок/перекрытие героем — шрайн всё ещё найден
        string varDir = @"C:\Temp\opencode\lotus_variants";
        if (Directory.Exists(varDir) && File.Exists(radFile) && File.Exists(direFile))
        {
            int okVar = 0, totalVar = 0;
            foreach (string vf in Directory.GetFiles(varDir, "*.png"))
            {
                totalVar++;
                string name = Path.GetFileName(vf);
                string want = name.Contains("_dir_") ? "dire" : "radiant";
                using (Bitmap b = new Bitmap(vf))
                {
                    List<LotusShrineDetection> det = LotusShrineVision.DetectScreenshot(b);
                    if (det.Count == 1 && det[0].PoolKey == want) okVar++;
                    else Console.WriteLine("  variant miss " + name + " -> " + (det.Count > 0 ? det[0].PoolKey : "none"));
                }
            }
            Check(totalVar >= 10 && okVar == totalVar, "vision robust to dim/gamma/tint/hero occlusion variants: " + okVar + "/" + totalVar);
        }

        // 6d) Оверлей табличек у шрайнов: показ/обновление/скрытие без утечек GDI/USER
        using (LotusShrineOverlay ov = new LotusShrineOverlay())
        {
            List<LotusShrineTag> tags = new List<LotusShrineTag>();
            LotusShrineTag t1 = new LotusShrineTag(); t1.AnchorX = 400; t1.AnchorY = 360; t1.Remaining = 131; t1.Interval = 180; t1.NextSpawnAt = 1620; t1.TierShort = "Healing"; t1.Expected = 6; t1.Max = 6; t1.Full = true;
            LotusShrineTag t2 = new LotusShrineTag(); t2.AnchorX = 900; t2.AnchorY = 420; t2.Remaining = 131; t2.Interval = 180; t2.NextSpawnAt = 1620; t2.TierShort = "Healing"; t2.Expected = 6; t2.Max = 6; t2.Full = true;
            tags.Add(t1); tags.Add(t2);
            for (int warm = 0; warm < 2; warm++) { ov.SetTags(tags, 1f, 86); Application.DoEvents(); }
            Check(ov.VisibleCount == 2 && ov.LastBitmapWidth == 280 && ov.LastBitmapHeight == 68, "shrine overlay shows 2 tags (280x68 at 1080p): " + ov.VisibleCount + " " + ov.LastBitmapWidth + "x" + ov.LastBitmapHeight);
            uint g0 = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            uint u0 = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
            for (int i = 0; i < 60; i++)
            {
                t1.Remaining = 131 - (i % 20); t2.Remaining = t1.Remaining;
                t1.Flash = (i % 10) == 0; t2.Flash = t1.Flash;
                t2.TierShort = (i % 7 == 0) ? "Great" : "Healing";
                tags[0] = t1; tags[1] = t2;
                if (i % 5 == 0) { ov.SetTags(tags, 1f + (i % 3) * 0.1f, 86); Application.DoEvents(); }
            }
            Application.DoEvents();
            uint g1 = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            uint u1 = GetGuiResources(Process.GetCurrentProcess().Handle, 1);
            int gd = (int)g1 - (int)g0, ud = (int)u1 - (int)u0;
            Check(gd <= 12 && ud <= 12, "shrine overlay repeated state changes do not leak GDI/USER (delta " + gd + "/" + ud + ")");
            tags.RemoveAt(1);
            ov.SetTags(tags, 1f, 86); Application.DoEvents();
            Check(ov.VisibleCount == 1, "shrine overlay hides second tag when one shrine visible: " + ov.VisibleCount);
            ov.Clear(); Application.DoEvents();
            Check(ov.VisibleCount == 0, "shrine overlay Clear hides all tags");
        }

        // 5) Интеграция в MainForm: панель, строки, «СПАВН!», масштаб, позиция, трей
        string settingsPath = AppPaths.SettingsFile;
        byte[] backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        System.Windows.Forms.Timer scanT = GetField(f, "_lotusScanTimer") as System.Windows.Forms.Timer;
        if (scanT != null) scanT.Stop();
        try
        {
            SetField(f, "_gsi", null);
            SetField(f, "_demoState", null);
            AppSettings st = GetField(f, "_settings") as AppSettings;
            st.LotusControllerEnabled = true;
            st.LotusTurboMode = false;
            st.LotusControllerUseCustomPos = false;
            st.EnemyCooldownScale = 100; st.EnemyCooldownOpacity = 86;
            st.EnemyCooldownPanelEnabled = false; st.InvokerCooldownPanelEnabled = false;

            // Не в матче -> панель скрыта
            GsiState menu = new GsiState();
            menu.Activity = "menu";
            Call(f, "UpdateLotusControllerPanel", menu);
            Application.DoEvents();
            CooldownForm lf = GetField(f, "_lotusForm") as CooldownForm;
            Check(lf == null || !lf.Visible, "lotus panel hidden outside match");

            // Матч Riki 24:49 -> панель видна, 4 строки
            GsiState m1 = Match("888", 1489, 8);
            Call(f, "UpdateLotusControllerPanel", m1);
            Application.DoEvents();
            lf = GetField(f, "_lotusForm") as CooldownForm;
            Check(lf != null && lf.Visible, "lotus panel visible for any hero in match");
            if (lf != null)
            {
                Check(lf.Title == "КОНТРОЛЛЕР ЛОТУСОВ" && lf.Hint.Contains("3:00") && lf.Hint.Contains("Great 30:00") && lf.Hint.Contains("Greater 50:00"), "lotus header/hint: '" + lf.Title + "' / '" + lf.Hint + "'");
                Check(!lf.RowsClickable, "lotus panel rows are non-clickable");
                List<CooldownForm.CooldownRow> rows = Rows(lf);
                Check(lf.RowCount == 4 && rows.Count == 4, "lotus panel has 4 rows: " + lf.RowCount);
                Check(rows[0].Name == "До спавна" && rows[0].CustomRight == "02:11" && Math.Abs(rows[0].Remaining - 131) < 0.01 && Math.Abs(rows[0].Total - 180) < 0.01, "row countdown: " + rows[0].Name + " " + rows[0].CustomRight);
                Check(rows[1].Name == "Спавн в игре" && rows[1].CustomRight == "27:00", "row spawn game time: " + rows[1].CustomRight);
                Check(rows[2].Name == "Тип лотоса" && rows[2].CustomRight == "Healing", "row lotus type: " + rows[2].CustomRight);
                Check(rows[3].Name == "Пул полон — забери" && rows[3].CustomRight == "6/6" && rows[3].MaxCharges == 6 && rows[3].Charges == 6, "row pool 6/6 full by timer: " + rows[3].Name + " " + rows[3].CustomRight);

                // Переход 1489 -> 1620 (27:00): вспышка «СПАВН!» на 5 секунд, следующие 30:00 и Great
                GsiState m2 = Match("888", 1620, 8);
                Call(f, "UpdateLotusControllerPanel", m2);
                Application.DoEvents();
                rows = Rows(lf);
                Check(rows[0].Name == "ЛОТУС ЗАСПАВНИЛСЯ!" && rows[0].CustomRight == "СПАВН!", "spawn flash row at 27:00: " + rows[0].Name + " / " + rows[0].CustomRight);
                Check(rows[1].Name == "Следующий спавн" && rows[1].CustomRight == "30:00", "flash shows next spawn 30:00: " + rows[1].CustomRight);
                Check(rows[2].CustomRight == "Great", "next spawn at 30:00 is Great: " + rows[2].CustomRight);

                // Масштаб/прозрачность — общие с панелью КД врагов
                st.EnemyCooldownScale = 125; st.EnemyCooldownOpacity = 70;
                Call(f, "ApplyCooldownPanelLookAndPosition");
                Application.DoEvents();
                Check(lf.Width == (int)Math.Round(246 * 1.25) && Math.Abs(lf.Opacity - 0.70) < 0.02, "lotus panel scale/opacity follow cooldown panel settings: " + lf.Width + "x" + lf.Height + " op=" + lf.Opacity.ToString("0.00"));
                st.EnemyCooldownScale = 100; st.EnemyCooldownOpacity = 86;
                Call(f, "ApplyCooldownPanelLookAndPosition");
                Application.DoEvents();

                // Перетаскивание сохраняет свою позицию
                lf.Location = new Point(-3955, -3965);
                Call(f, "SaveLotusControllerCustomPosition");
                Check(st.LotusControllerUseCustomPos && st.LotusControllerLeft == -3955 && st.LotusControllerTop == -3965, "lotus panel custom position saved: " + st.LotusControllerLeft + "," + st.LotusControllerTop);
                st.LotusControllerUseCustomPos = false;

                // Трей: вкл/выкл
                ToolStripMenuItem tray = GetField(f, "_trayLotusItem") as ToolStripMenuItem;
                Check(tray != null && tray.Text.Contains("вкл"), "tray item for lotus controller exists: " + (tray != null ? tray.Text : "null"));
                SetField(f, "_demoState", Match("888", 1621, 8));
                Call(f, "ToggleLotusController");
                Application.DoEvents();
                Check(!st.LotusControllerEnabled && tray.Text.Contains("выкл") && !lf.Visible, "tray toggle disables lotus controller: " + tray.Text);
                SetField(f, "_demoState", Match("888", 1489, 8));
                Call(f, "ToggleLotusController");
                Application.DoEvents();
                Check(st.LotusControllerEnabled && tray.Text.Contains("вкл") && lf.Visible, "tray toggle enables lotus controller again: " + tray.Text);

                // Трей: Turbo-режим
                ToolStripMenuItem tt = GetField(f, "_trayLotusTurboItem") as ToolStripMenuItem;
                Check(tt != null && tt.Text.Contains("обычный"), "tray turbo item shows normal mode: " + (tt != null ? tt.Text : "null"));
                SetField(f, "_demoState", Match("888", 1489, 8));
                Call(f, "ToggleLotusTurboMode");
                Application.DoEvents();
                rows = Rows(lf);
                Check(st.LotusTurboMode && tt.Text.Contains("Turbo (такт 1:30") && lf.Hint.Contains("1:30") && lf.Hint.Contains("Great 15:00") && lf.Hint.Contains("Greater 25:00"), "turbo tray + hint updated: " + tt.Text + " / " + lf.Hint);
                Check(rows[0].CustomRight == "00:41" && rows[2].CustomRight == "Greater", "turbo rows at 24:49: countdown " + rows[0].CustomRight + ", type " + rows[2].CustomRight);
                Call(f, "ToggleLotusTurboMode");
                Application.DoEvents();
                Check(!st.LotusTurboMode && tt.Text.Contains("обычный") && lf.Hint.Contains("3:00"), "turbo toggled back to normal");

                // Новая строка матча сбрасывает состояние (без ложной вспышки), в обычном режиме 3:00
                Call(f, "UpdateLotusControllerPanel", Match("889", 0, 8));
                Application.DoEvents();
                rows = Rows(lf);
                Check(rows[0].Name == "До спавна" && rows[0].CustomRight == "03:00" && rows[3].CustomRight == "0/6", "new match at 0:00: countdown 03:00, pool 0/6, no flash");
                Check(lf.Visible, "lotus panel stays visible in new match");

                // Привязка к шрайну: при обнаружении пула верхняя панель прячется, появляется табличка у шрайна
                GsiState m3 = Match("890", 1489, 8);
                SetField(f, "_demoState", m3);
                Call(f, "UpdateLotusControllerPanel", m3);
                Application.DoEvents();
                Check(lf.Visible, "fallback top panel shown while no shrine on screen");
                List<LotusShrineDetection> det = new List<LotusShrineDetection>();
                LotusShrineDetection dRad = new LotusShrineDetection();
                dRad.PoolKey = "radiant"; dRad.Score = 0.8; dRad.CenterX = 854; dRad.CenterY = 552; dRad.BoxLeft = 544; dRad.BoxTop = 297; dRad.BoxWidth = 620; dRad.BoxHeight = 510;
                det.Add(dRad);
                int ep = (int)GetField(f, "_lotusScanEpoch");
                Call(f, "HandleLotusScanResult", ep, det);
                Application.DoEvents();
                LotusShrineOverlay ov = GetField(f, "_lotusShrineOverlay") as LotusShrineOverlay;
                Check((bool)GetField(f, "_lotusHadTags") && ov != null && ov.VisibleCount == 1, "shrine found -> 1 attached tag visible: " + (ov != null ? ov.VisibleCount : -1));
                Check(!lf.Visible, "attached mode hides fallback top panel");

                // Короткое пропадание (перекрытие) — табличка держится, панель не мигает
                Call(f, "HandleLotusScanResult", ep, new List<LotusShrineDetection>());
                Application.DoEvents();
                Check(ov.VisibleCount == 1 && !lf.Visible, "brief miss holds attached tag and keeps top panel hidden: " + ov.VisibleCount);

                // Долгое пропадание — табличка скрывается, возвращается верхняя панель
                SetField(f, "_lotusLastDetectionAt", DateTime.Now.AddSeconds(-1.5));
                Call(f, "HandleLotusScanResult", ep, new List<LotusShrineDetection>());
                Application.DoEvents();
                Check(!(bool)GetField(f, "_lotusHadTags") && ov.VisibleCount == 0 && lf.Visible, "long miss hides attached tag and restores fallback panel: tags=" + ov.VisibleCount + " panel=" + lf.Visible);

                // Оба шрайна в кадре -> две таблички, верхняя панель скрыта
                LotusShrineDetection dDir = new LotusShrineDetection();
                dDir.PoolKey = "dire"; dDir.Score = 0.9; dDir.CenterX = 1024; dDir.CenterY = 477; dDir.BoxLeft = 704; dDir.BoxTop = 217; dDir.BoxWidth = 640; dDir.BoxHeight = 520;
                det = new List<LotusShrineDetection>();
                det.Add(dRad); det.Add(dDir);
                Call(f, "HandleLotusScanResult", ep, det);
                Application.DoEvents();
                Check(ov.VisibleCount == 2 && !lf.Visible, "both shrines visible -> 2 attached tags, top panel hidden: " + ov.VisibleCount);
                GsiState m4 = Match("890", 1620, 8);
                SetField(f, "_demoState", m4);
                Call(f, "UpdateLotusControllerPanel", m4); // 27:00 -> вспышка «СПАВН!» и в табличках
                Application.DoEvents();
                Check(ov.VisibleCount == 2 && !lf.Visible, "attached tags stay visible/updated during spawn flash");

                // Выключение контроллера скрывает и таблички, и панель; включение возвращает запасную панель
                Call(f, "ToggleLotusController");
                Application.DoEvents();
                Check(!st.LotusControllerEnabled && ov.VisibleCount == 0 && !lf.Visible, "disabling controller hides attached tags: tags=" + ov.VisibleCount + " panel=" + lf.Visible);
                Call(f, "ToggleLotusController");
                Application.DoEvents();
                Check(st.LotusControllerEnabled && lf.Visible && ov.VisibleCount == 0, "re-enable shows fallback top panel until shrine detected again: tags=" + ov.VisibleCount + " panel=" + lf.Visible);

                // Вне матча панель и таблички скрываются
                Call(f, "UpdateLotusControllerPanel", (object)null);
                Application.DoEvents();
                Check(!lf.Visible && ov.VisibleCount == 0, "lotus panel and attached tags hide when GSI state lost");
            }
        }
        finally
        {
            try { f.Close(); f.Dispose(); } catch { }
            try { if (backup != null) File.WriteAllBytes(settingsPath, backup); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { }
        }

        Console.WriteLine(_fail == 0 ? "ALL LOTUS TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
