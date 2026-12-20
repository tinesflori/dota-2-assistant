using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using DotaAssistant;

class MinimapTest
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
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args); }
    static MinimapDetection MkDet(int id, float cx, float cy, double score, int size, bool enemy) { MinimapDetection d = new MinimapDetection(); d.HeroId = id; d.CenterX = cx; d.CenterY = cy; d.Score = score; d.IconSize = size; d.EnemyArrow = enemy; return d; }
    static int MinimapTestContactKey() { return -1; }
    static void SetLastSeenAge(object entry, double secondsAgo) { entry.GetType().GetField("LastSeenUtc").SetValue(entry, DateTime.UtcNow.AddSeconds(-secondsAgo)); }
    static bool HasInt(System.Collections.IEnumerable e, int val) { foreach (object o in e) if (o is int && (int)o == val) return true; return false; }
    static int CountE(System.Collections.IEnumerable e) { int n = 0; foreach (object o in e) n++; return n; }

    static Bitmap CropRegion(string shot, Rectangle r)
    {
        using (Bitmap src = new Bitmap(shot))
        {
            Bitmap dst = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(dst)) g.DrawImage(src, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel);
            return dst;
        }
    }

    static void Shot(Form f, string path)
    {
        RECT r; GetWindowRect(f.Handle, out r);
        int w = r.Right - r.Left, hh = r.Bottom - r.Top;
        if (w <= 0 || hh <= 0) return;
        using (Bitmap bmp = new Bitmap(w, hh))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(58, 86, 62));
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
        OpenDota.WarmupCaches();
        MinimapAssets.EnsureAllAsync();
        DateTime until = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < until && !MinimapAssets.IsReady) { Thread.Sleep(200); }
        Check(MinimapAssets.IsReady, "minimap assets ready (embedded sheet)");
        Check(MinimapAssets.HasIcon(74) && MinimapAssets.HasIcon(62) && MinimapAssets.GetIconBitmap(74) != null, "minimap icon map loaded, icon 74 size=" + (MinimapAssets.GetIconBitmap(74) != null ? MinimapAssets.GetIconBitmap(74).Width + "x" + MinimapAssets.GetIconBitmap(74).Height : "null"));
        Check(MinimapAssets.HasIcon(74) && !MinimapAssets.HasIcon(500), "hero 74 present, unknown hero 500 absent from sheet");
        List<int> allIconIds = MinimapAssets.GetHeroIds();
        Check(allIconIds.Count == 127, "embedded minimap icon sheet has all 127 current heroes: " + allIconIds.Count);
        int[] newHeroIds = { 131, 136, 137, 138, 145, 155 };
        bool newIconsOk = true; string newIconsDbg = "";
        foreach (int nid in newHeroIds)
        {
            Bitmap nib = MinimapAssets.GetIconBitmap(nid);
            if (nib == null || nib.Width != 32 || nib.Height != 32) { newIconsOk = false; newIconsDbg += nid + ":bad "; }
            else newIconsDbg += nid + ":32x32 ";
        }
        Check(newIconsOk, "new heroes Ringmaster(131)/Marci(136)/Primal Beast(137)/Muerta(138)/Kez(145)/Largo(155) have 32x32 pixel icons: " + newIconsDbg);
        Check(!MinimapAssets.HasIcon(150), "unreleased Bex(150) has no minimap icon (same as game/Liquipedia)");
        Check(MinimapAssets.GetIconBitmap(74).Width == 32 && MinimapAssets.GetIconBitmap(74).Height == 32, "Invoker(74) uses actual 32x32 minimap pixel icon");
        // Синтетическая мини-карта: иконка нового героя Kez должна распознаваться, а Invoker — нет
        using (Bitmap synthIcon = new Bitmap(160, 160, PixelFormat.Format24bppRgb))
        {
            using (Graphics sg = Graphics.FromImage(synthIcon))
            {
                sg.Clear(Color.FromArgb(18, 20, 26));
                sg.DrawImage(MinimapAssets.GetIconBitmap(145), new Rectangle(64, 64, 34, 34));
            }
            Dictionary<int, MinimapDetection> synthRes = MinimapVision.DetectAll(synthIcon, new List<int> { 145, 74 }, 1f);
            MinimapDetection kezD, invD;
            bool kezOk = synthRes.TryGetValue(145, out kezD) && kezD != null && kezD.Score >= MinimapVision.MinScore;
            bool invOk = synthRes.TryGetValue(74, out invD) && invD != null && invD.Score >= MinimapVision.MinScore;
            Check(kezOk && !invOk && Math.Abs(kezD.CenterX - 81f) <= 6 && Math.Abs(kezD.CenterY - 81f) <= 6, "new hero Kez(145) pixel icon recognized on synthetic minimap (score=" + (kezD != null ? kezD.Score.ToString("0.000") + " at " + kezD.CenterX.ToString("0") + "," + kezD.CenterY.ToString("0") : "?") + ", invoker=" + (invD != null ? invD.Score.ToString("0.000") : "?") + ")");
        }
        string liveAfter = @"C:\Temp\opencode\live_after_fix.png";
        if (File.Exists(liveAfter))
        {
            using (Bitmap regA = CropRegion(liveAfter, new Rectangle(1684, 844, 223, 223)))
            {
                MinimapDetection calA = MinimapVision.CalibrateIconSize(regA, 74, 34f);
                Check(calA != null && calA.IconSize >= 33 && calA.IconSize <= 38 && calA.Score >= 0.6, "live Dota screenshot: Invoker(74) pixel icon calibrated on minimap: " + (calA != null ? "size=" + calA.IconSize + " score=" + calA.Score.ToString("0.000") : "null"));
                Dictionary<int, MinimapDetection> fastA = MinimapVision.DetectFast(regA, new List<int> { 74 }, calA != null ? calA.IconSize / 34f : 1f);
                MinimapDetection detA;
                bool okA = fastA.TryGetValue(74, out detA) && detA != null && detA.Score >= MinimapVision.MinScore;
                Check(okA, "live Dota screenshot: Invoker(74) found on minimap by DetectFast: " + (detA != null ? "score=" + detA.Score.ToString("0.000") + " at " + detA.CenterX.ToString("0") + "," + detA.CenterY.ToString("0") + " size=" + detA.IconSize : "null"));
            }
        }

        // 1) real Dota screenshot: detect visible enemy hero icons on minimap, reject absent heroes
        string shot = @"C:\Temp\opencode\dota_minimap_shot1.jpg";
        if (!File.Exists(shot)) { Console.WriteLine("FAILED: missing " + shot); return 1; }
        using (Bitmap region = CropRegion(shot, new Rectangle(1664, 824, 256, 256)))
        {
            List<int> visibleIds = new List<int> { 74, 54, 19, 32, 93 };
            List<int> absentIds = new List<int> { 62, 28, 22, 67, 46 };
            List<int> all = new List<int>(visibleIds); all.AddRange(absentIds);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Dictionary<int, MinimapDetection> allScores = MinimapVision.DetectAll(region, all, 1f);
            Dictionary<int, MinimapDetection> dets = MinimapVision.Detect(region, all, 1f);
            sw.Stop();
            Console.WriteLine("detect elapsed " + sw.ElapsedMilliseconds + "ms for " + all.Count + " heroes");
            foreach (int id in all)
            {
                MinimapDetection d0;
                if (allScores.TryGetValue(id, out d0))
                    Console.WriteLine("  score hero " + id + " = " + d0.Score.ToString("0.000") + " at " + d0.CenterX.ToString("0") + "," + d0.CenterY.ToString("0") + " size=" + d0.IconSize);
            }
            foreach (int id in visibleIds)
            {
                MinimapDetection d;
                bool ok = dets.TryGetValue(id, out d);
                Check(ok, "visible hero " + id + " detected" + (ok ? " score=" + d.Score.ToString("0.000") + " at " + d.CenterX.ToString("0") + "," + d.CenterY.ToString("0") + " size=" + d.IconSize : ""));
            }
            foreach (int id in absentIds)
            {
                MinimapDetection d;
                bool found = dets.TryGetValue(id, out d);
                Check(!found, "absent hero " + id + " rejected" + (found ? " (FALSE score=" + d.Score.ToString("0.000") + ")" : ""));
            }
            // expected approximate positions from screenshot calibration
            MinimapDetection d74;
            if (dets.TryGetValue(74, out d74))
            {
                double dx = d74.CenterX - (1820 - 1664), dy = d74.CenterY - (991 - 824);
                Check(Math.Abs(dx) <= 12 && Math.Abs(dy) <= 12, "hero 74 position near expected (" + d74.CenterX.ToString("0") + "," + d74.CenterY.ToString("0") + ")");
            }

            // 1b) auto-discovery: scan ALL heroes in parallel, classify red-arrow enemies vs green-arrow allies
            var swAll = System.Diagnostics.Stopwatch.StartNew();
            Dictionary<int, MinimapDetection> allHeroes = MinimapVision.DetectAllHeroes(region, 1f, null);
            swAll.Stop();
            Dictionary<int, MinimapDetection> conf = new Dictionary<int, MinimapDetection>();
            foreach (KeyValuePair<int, MinimapDetection> kv in allHeroes)
                if (kv.Value != null && kv.Value.Score >= MinimapVision.MinScore) conf[kv.Key] = kv.Value;
            MinimapVision.AnalyzeArrows(region, conf.Values);
            Console.WriteLine("all-hero parallel scan " + swAll.ElapsedMilliseconds + "ms, confident=" + conf.Count + ", sheet heroes=" + MinimapAssets.GetHeroIds().Count);
            Check(conf.Count == 5 && conf.ContainsKey(74) && conf.ContainsKey(54) && conf.ContainsKey(19) && conf.ContainsKey(32) && conf.ContainsKey(93), "all-hero scan finds exactly the 5 visible hero icons: " + conf.Count);
            Check(conf.ContainsKey(19) && conf[19].EnemyArrow && conf.ContainsKey(32) && conf[32].EnemyArrow && conf.ContainsKey(93) && conf[93].EnemyArrow, "auto-discovery marks all 3 red-arrow enemy heroes (19,32,93): " + (conf.ContainsKey(19) ? conf[19].RedComponent + "/" + conf[19].GreenComponent : "?") + " " + (conf.ContainsKey(32) ? conf[32].RedComponent + "/" + conf[32].GreenComponent : "?") + " " + (conf.ContainsKey(93) ? conf[93].RedComponent + "/" + conf[93].GreenComponent : "?"));
            Check(conf.ContainsKey(74) && !conf[74].EnemyArrow && conf.ContainsKey(54) && !conf[54].EnemyArrow, "auto-discovery does not mark green-arrow allies (74,54)");
            Check(swAll.ElapsedMilliseconds < 5000, "parallel all-hero scan is fast enough: " + swAll.ElapsedMilliseconds + "ms");
            // Новый быстрый проход по небольшому списку (враги + свой герой) должен совпадать по качеству с полным DetectAll.
            var swFast = System.Diagnostics.Stopwatch.StartNew();
            Dictionary<int, MinimapDetection> fastHeroes = MinimapVision.DetectFast(region, all, 1f);
            swFast.Stop();
            int fastVisible = 0, fastAbsentFalse = 0;
            foreach (int id in visibleIds) { MinimapDetection fd; if (fastHeroes.TryGetValue(id, out fd) && fd != null && fd.Score >= MinimapVision.MinScore) fastVisible++; }
            foreach (int id in absentIds) { MinimapDetection fd; if (fastHeroes.TryGetValue(id, out fd) && fd != null && fd.Score >= MinimapVision.MinScore) fastAbsentFalse++; }
            Check(fastVisible == visibleIds.Count && fastAbsentFalse == 0, "DetectFast finds all 5 visible enemies and rejects absent heroes (" + swFast.ElapsedMilliseconds + "ms vs DetectAll)");

            // 1c) контакт врага поверх своей иконки (реальные скриншоты демо-режима)
            string liveNow = @"C:\Temp\opencode\live_now.png";
            if (File.Exists(liveNow))
            {
                using (Bitmap reg = CropRegion(liveNow, new Rectangle(1664, 824, 256, 256)))
                {
                    Dictionary<int, MinimapDetection> own = MinimapVision.DetectAll(reg, new List<int> { 77 }, 1f);
                    MinimapDetection od;
                    bool ok = own.TryGetValue(77, out od) && od != null && od.Score >= 0.45;
                    if (ok) MinimapVision.AnalyzeArrows(reg, new MinimapDetection[] { od });
                    Check(ok && od.RedTouchesBox && od.RedComponent >= 14, "own hero (77) contact: red enemy arrow adjacent to own icon detected (score=" + (ok ? od.Score.ToString("0.000") + " red=" + od.RedComponent + " green=" + od.GreenComponent + " touches=" + od.RedTouchesBox : "?") + ")");
                }
            }
            string userShot = @"C:\Temp\opencode\user_shot.png";
            if (File.Exists(userShot))
            {
                using (Bitmap reg = CropRegion(userShot, new Rectangle(1661, 822, 256, 256)))
                {
                    Dictionary<int, MinimapDetection> own = MinimapVision.DetectAll(reg, new List<int> { 77 }, 1f);
                    MinimapDetection od;
                    bool ok = own.TryGetValue(77, out od) && od != null;
                    if (ok) MinimapVision.AnalyzeArrows(reg, new MinimapDetection[] { od });
                    bool contact = ok && od.RedTouchesBox && od.RedComponent >= 14;
                    Check(ok && !contact, "own hero (77) alone has no enemy contact (score=" + (ok ? od.Score.ToString("0.000") + " red=" + od.RedComponent + " green=" + od.GreenComponent + " touches=" + od.RedTouchesBox : "?") + ")");
                }
            }
        }

        // 1d) автоопределение геометрии мини-карты: сторона (слева/справа), размер, масштаб иконок (Minimap Hero Size)
        MinimapConfigHints hints = MinimapConfigHints.Read("1265515258");
        Console.WriteLine("config hints: side=" + hints.Side + " heroSize=" + hints.HeroSize.ToString("0.##") + " extraLarge=" + hints.ExtraLarge + " hintPx=" + hints.IconSizeHintPx(1080).ToString("0.0") + " src=" + hints.Source);
        if (!string.IsNullOrEmpty(hints.Source))
            Check((hints.Side == 1 || hints.Side == -1) && hints.HeroSize > 100 && hints.HeroSize < 5000, "Dota config hints parsed: side=" + hints.Side + " hero_size=" + hints.HeroSize.ToString("0.#"));
        using (Bitmap live = new Bitmap(@"C:\Temp\opencode\live_now.png"))
        {
            MinimapGeometry g = MinimapLocator.Detect(live, hints);
            Console.WriteLine("locator live_now: side=" + g.Side + " rect=" + g.Rect + " strong=" + g.Strong + " conf=" + g.Confidence.ToString("0.00"));
            Check(g.Strong && g.Side == "right" && Math.Abs(g.Rect.X - 1684) <= 8 && Math.Abs(g.Rect.Y - 844) <= 8 && Math.Abs(g.Rect.Width - 223) <= 8, "auto-detect minimap position/size on real screenshot (right): " + g.Rect);
            using (Bitmap map = live.Clone(g.Rect, PixelFormat.Format24bppRgb))
            {
                MinimapDetection cal = MinimapVision.CalibrateIconSize(map, 77, hints.IconSizeHintPx(live.Height));
                Console.WriteLine("calibrate own hero scale: " + (cal != null ? "size=" + cal.IconSize + " score=" + cal.Score.ToString("0.000") : "null"));
                Check(cal != null && cal.IconSize >= 32 && cal.IconSize <= 39 && cal.Score >= 0.6, "auto-calibrate hero icon size (own hero 77): " + (cal != null ? "size=" + cal.IconSize + " score=" + cal.Score.ToString("0.000") : "null"));
                if (cal != null)
                {
                    float sc = cal.IconSize / 34f;
                    Dictionary<int, MinimapDetection> own = MinimapVision.DetectAll(map, new List<int> { 77 }, sc);
                    MinimapDetection od;
                    bool ok = own.TryGetValue(77, out od) && od != null;
                    if (ok) MinimapVision.AnalyzeArrows(map, new MinimapDetection[] { od }, sc);
                    int minContactRed = Math.Max(7, (int)Math.Round(14f * sc));
                    Check(ok && od.RedTouchesBox && od.RedComponent >= minContactRed, "contact detected with calibrated icon scale on inner map: " + (ok ? "size=" + od.IconSize + " red=" + od.RedComponent + " green=" + od.GreenComponent + " touches=" + od.RedTouchesBox : "null"));
                }
            }
        }
        string synthLeft = @"C:\Temp\opencode\synth_left.png";
        if (File.Exists(synthLeft))
        {
            using (Bitmap b = new Bitmap(synthLeft))
            {
                MinimapGeometry g = MinimapLocator.Detect(b, hints);
                Console.WriteLine("locator synth_left: side=" + g.Side + " rect=" + g.Rect + " strong=" + g.Strong);
                Check(g.Strong && g.Side == "left" && Math.Abs(g.Rect.X - 13) <= 8 && Math.Abs(g.Rect.Y - 844) <= 8 && Math.Abs(g.Rect.Width - 223) <= 8, "auto-detect minimap on LEFT side (mirrored HUD): " + g.Rect);
            }
        }
        string synthLeftShot = @"C:\Temp\opencode\synth_left_shot1.png";
        if (File.Exists(synthLeftShot))
        {
            using (Bitmap b = new Bitmap(synthLeftShot))
            {
                MinimapGeometry g = MinimapLocator.Detect(b, hints);
                Check(g.Strong && g.Side == "left" && Math.Abs(g.Rect.X - 13) <= 8 && Math.Abs(g.Rect.Width - 224) <= 8, "left-side minimap frame recognized for enemy detection: " + g.Rect);
                using (Bitmap map = b.Clone(g.Rect, PixelFormat.Format24bppRgb))
                {
                    MinimapDetection cal = MinimapVision.CalibrateIconSize(map, 74, hints.IconSizeHintPx(b.Height));
                    Check(cal != null && Math.Abs(cal.IconSize - 34) <= 2 && cal.Score >= 0.6, "calibrate icon size on left-side map: " + (cal != null ? "size=" + cal.IconSize + " score=" + cal.Score.ToString("0.000") : "null"));
                    if (cal != null)
                    {
                        float sc = cal.IconSize / 34f;
                        Dictionary<int, MinimapDetection> all = MinimapVision.DetectAllHeroes(map, sc, null);
                        Dictionary<int, MinimapDetection> conf = new Dictionary<int, MinimapDetection>();
                        foreach (KeyValuePair<int, MinimapDetection> kv in all) if (kv.Value != null && kv.Value.Score >= MinimapVision.MinScore) conf[kv.Key] = kv.Value;
                        MinimapVision.AnalyzeArrows(map, conf.Values, sc);
                        bool e19 = conf.ContainsKey(19) && conf[19].EnemyArrow, e32 = conf.ContainsKey(32) && conf[32].EnemyArrow, e93 = conf.ContainsKey(93) && conf[93].EnemyArrow;
                        Check(e19 && e32 && e93, "left-side minimap: all 3 red-arrow enemies detected (19,32,93): " + (conf.ContainsKey(19) ? conf[19].RedComponent + "/" + conf[19].GreenComponent : "?") + " " + (conf.ContainsKey(32) ? conf[32].RedComponent + "/" + conf[32].GreenComponent : "?") + " " + (conf.ContainsKey(93) ? conf[93].RedComponent + "/" + conf[93].GreenComponent : "?"));
                    }
                }
            }
        }
        string synthXl = @"C:\Temp\opencode\synth_xl.png";
        if (File.Exists(synthXl))
        {
            using (Bitmap b = new Bitmap(synthXl))
            {
                MinimapGeometry g = MinimapLocator.Detect(b, hints);
                Check(g.Strong && g.Side == "right" && Math.Abs(g.Rect.Width - 280) <= 8, "auto-detect enlarged minimap (Extra Large, 1.25x): " + g.Rect);
                using (Bitmap map = b.Clone(g.Rect, PixelFormat.Format24bppRgb))
                {
                    MinimapDetection cal = MinimapVision.CalibrateIconSize(map, 77, hints.IconSizeHintPx(b.Height) * 1.25f);
                    Check(cal != null && Math.Abs(cal.IconSize - 44) <= 4 && cal.Score >= 0.6, "calibrate icon size on enlarged minimap: " + (cal != null ? "size=" + cal.IconSize + " score=" + cal.Score.ToString("0.000") : "null"));
                }
            }
        }
        string synthSmall = @"C:\Temp\opencode\synth_small.png";
        if (File.Exists(synthSmall))
        {
            using (Bitmap b = new Bitmap(synthSmall))
            {
                MinimapGeometry g = MinimapLocator.Detect(b, hints);
                Check(g.Strong && g.Side == "right" && Math.Abs(g.Rect.Width - 135) <= 8, "auto-detect small minimap: " + g.Rect);
                using (Bitmap map = b.Clone(g.Rect, PixelFormat.Format24bppRgb))
                {
                    MinimapDetection cal = MinimapVision.CalibrateIconSize(map, 77, 0f);
                    Check(cal != null && Math.Abs(cal.IconSize - 22) <= 4 && cal.Score >= 0.55, "calibrate icon size on small minimap without size hint: " + (cal != null ? "size=" + cal.IconSize + " score=" + cal.Score.ToString("0.000") : "null"));
                    if (cal != null)
                    {
                        float sc = cal.IconSize / 34f;
                        Dictionary<int, MinimapDetection> dets = MinimapVision.DetectAll(map, new List<int> { 77 }, sc);
                        MinimapDetection od;
                        bool ok = dets.TryGetValue(77, out od) && od != null;
                        if (ok) MinimapVision.AnalyzeArrows(map, new MinimapDetection[] { od }, sc);
                        Check(ok && od.RedTouchesBox && od.RedComponent >= Math.Max(7, (int)Math.Round(14f * sc)), "contact detected on small minimap with scaled arrows: " + (ok ? "red=" + od.RedComponent + " green=" + od.GreenComponent + " touches=" + od.RedTouchesBox : "null"));
                    }
                }
            }
        }
        string synthShot1Small = @"C:\Temp\opencode\synth_shot1_small.png";
        if (File.Exists(synthShot1Small))
        {
            using (Bitmap b = new Bitmap(synthShot1Small))
            {
                MinimapGeometry g = MinimapLocator.Detect(b, hints);
                Check(g.Strong && g.Side == "right" && Math.Abs(g.Rect.Width - 134) <= 8, "auto-detect small minimap with enemies: " + g.Rect);
                using (Bitmap map = b.Clone(g.Rect, PixelFormat.Format24bppRgb))
                {
                    MinimapDetection cal = MinimapVision.CalibrateIconSize(map, 74, 0f);
                    Check(cal != null && Math.Abs(cal.IconSize - 20) <= 4 && cal.Score >= 0.55, "calibrate icon size on small minimap with enemies (default ~600 hero size): " + (cal != null ? "size=" + cal.IconSize + " score=" + cal.Score.ToString("0.000") : "null"));
                    if (cal != null)
                    {
                        float sc = cal.IconSize / 34f;
                        Dictionary<int, MinimapDetection> all = MinimapVision.DetectAllHeroes(map, sc, null);
                        Dictionary<int, MinimapDetection> conf = new Dictionary<int, MinimapDetection>();
                        foreach (KeyValuePair<int, MinimapDetection> kv in all) if (kv.Value != null && kv.Value.Score >= MinimapVision.MinScore) conf[kv.Key] = kv.Value;
                        MinimapVision.AnalyzeArrows(map, conf.Values, sc);
                        bool e19 = conf.ContainsKey(19) && conf[19].EnemyArrow, e32 = conf.ContainsKey(32) && conf[32].EnemyArrow, e93 = conf.ContainsKey(93) && conf[93].EnemyArrow;
                        Check(e19 && e32 && e93, "small icons (~20px, default Minimap Hero Size): all 3 enemies detected with scaled arrows: " + (conf.ContainsKey(19) ? conf[19].RedComponent + "/" + conf[19].GreenComponent : "?") + " " + (conf.ContainsKey(32) ? conf[32].RedComponent + "/" + conf[32].GreenComponent : "?") + " " + (conf.ContainsKey(93) ? conf[93].RedComponent + "/" + conf[93].GreenComponent : "?"));
                    }
                }
            }
        }
        // Запасной вариант по настройкам Dota 2 (если рамка карты не распознана): сторона/Extra Large из подсказок
        using (Bitmap blank = new Bitmap(1920, 1080, PixelFormat.Format24bppRgb))
        {
            using (Graphics gb = Graphics.FromImage(blank)) gb.Clear(Color.FromArgb(12, 14, 20));
            MinimapConfigHints hl = new MinimapConfigHints(); hl.Side = -1; hl.HeroSize = 600;
            MinimapGeometry gl = MinimapLocator.Detect(blank, hl);
            Check(!gl.Strong && gl.Side == "left" && Math.Abs(gl.Rect.X - 13) <= 3 && Math.Abs(gl.Rect.Width - 223) <= 4, "fallback (no frame): hints side=left -> minimap bottom-left: " + gl.Rect);
            MinimapConfigHints hx = new MinimapConfigHints(); hx.Side = 1; hx.HeroSize = 600; hx.ExtraLarge = true;
            MinimapGeometry gx = MinimapLocator.Detect(blank, hx);
            Check(!gx.Strong && gx.Side == "right" && Math.Abs(gx.Rect.Width - 279) <= 6 && Math.Abs(gx.Rect.Right - 1907) <= 4, "fallback (no frame): hints side=right + ExtraLarge -> larger map bottom-right: " + gx.Rect);
            MinimapConfigHints hd = new MinimapConfigHints(); hd.Side = -1; hd.HeroSize = 600; hd.ExtraLarge = false;
            Check(Math.Abs(hd.IconSizeHintPx(1080) - 20.7f) <= 0.5f && Math.Abs(hd.IconScaleHint(1080) - 0.608f) <= 0.02f, "config hint for default Minimap Hero Size 600 -> icon ~20.7px (scale ~0.608): " + hd.IconSizeHintPx(1080).ToString("0.00") + "px");
        }
        using (Bitmap blankR = new Bitmap(100, 100))
        {
            MinimapConfigHints none = new MinimapConfigHints();
            MinimapGeometry gdef = MinimapLocator.Detect(blankR, none);
            Check(!gdef.Strong && gdef.Side == "right", "fallback without hints defaults to right side (modern Dota default)");
        }

        // 2) overlay form: transparent click-through, markers drawn
        MinimapOverlayForm ov = new MinimapOverlayForm();
        ov.StartPosition = FormStartPosition.Manual;
        ov.Location = new Point(-4000, -4000);
        ov.Size = new Size(256, 256);
        ov.Show();
        Application.DoEvents();
        int ex = GetWindowLong(ov.Handle, -20);
        // В .NET 8 WinForms не выставляет бит WS_EX_TOPMOST (0x8) в ExStyle — topmost обеспечивается свойством TopMost / SetWindowPos(HWND_TOPMOST), поэтому его проверяем отдельно ниже.
        Check((ex & 0x20) != 0 && (ex & 0x80000) != 0 && (ex & 0x08000000) != 0 && (ex & 0x80) != 0, "minimap overlay style: LAYERED+TRANSPARENT+NOACTIVATE+TOOLWINDOW (0x" + ex.ToString("X8") + ")");
        Check(ov.TopMost, "overlay topmost");
        List<MinimapOverlayForm.Marker> marks = new List<MinimapOverlayForm.Marker>();
        marks.Add(new MinimapOverlayForm.Marker { HeroId = 74, NormX = 0.6f, NormY = 0.65f, VisibleNow = true, AgeSeconds = 0.2 });
        marks.Add(new MinimapOverlayForm.Marker { HeroId = 54, NormX = 0.53f, NormY = 0.52f, VisibleNow = false, AgeSeconds = 1.8 });
        marks.Add(new MinimapOverlayForm.Marker { HeroId = 19, NormX = 0.2f, NormY = 0.3f, VisibleNow = false, AgeSeconds = 2.4 });
        marks.Add(new MinimapOverlayForm.Marker { HeroId = 0, NormX = 0.42f, NormY = 0.55f, VisibleNow = false, AgeSeconds = 2.0 });
        ov.SetMarkers(marks);
        Application.DoEvents();
        Check(ov.MarkerCount == 4, "overlay markers set: " + ov.MarkerCount);
        using (Bitmap preview = ov.RenderPreview(true)) preview.Save(@"C:\Temp\opencode\ui_minimap_overlay.png", System.Drawing.Imaging.ImageFormat.Png);
        // метка «последнее место» должна исчезать через ~3 секунды (проверяем, что старые метки не рисуются)
        List<MinimapOverlayForm.Marker> oldMarks = new List<MinimapOverlayForm.Marker>();
        oldMarks.Add(new MinimapOverlayForm.Marker { HeroId = 74, NormX = 0.5f, NormY = 0.5f, VisibleNow = false, AgeSeconds = MinimapOverlayForm.LingerSeconds + 0.1 });
        ov.SetMarkers(oldMarks);
        Application.DoEvents();
        using (Bitmap oldPreview = ov.RenderPreview(false))
        {
            bool anyOpaque = false;
            for (int yy = 0; yy < oldPreview.Height && !anyOpaque; yy += 2) for (int xx = 0; xx < oldPreview.Width; xx += 2) if (oldPreview.GetPixel(xx, yy).A > 0) { anyOpaque = true; break; }
            Check(!anyOpaque, "overlay draws nothing for markers older than LingerSeconds=" + MinimapOverlayForm.LingerSeconds + "s");
        }
        ov.Close(); ov.Dispose();

        // 3) MainForm tracker: last seen coords normalized, markers preserved when hero disappears, cleared on reset
        string settingsPath = AppPaths.SettingsFile;
        byte[] backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        try { System.Windows.Forms.Timer lt = GetField(f, "_liveTimer") as System.Windows.Forms.Timer; if (lt != null) lt.Stop(); } catch { }
        try { System.Windows.Forms.Timer mt = GetField(f, "_minimapTimer") as System.Windows.Forms.Timer; if (mt != null) mt.Stop(); } catch { }
        try
        {
            AppSettings s = GetField(f, "_settings") as AppSettings;
            s.MinimapOverlayEnabled = true;
            Call(f, "ResetMinimapTracking");
            int epoch = (int)GetField(f, "_minimapEpoch");
            Dictionary<int, MinimapDetection> dets = new Dictionary<int, MinimapDetection>();
            MinimapDetection d1 = new MinimapDetection(); d1.HeroId = 74; d1.CenterX = 150; d1.CenterY = 165; d1.Score = 0.8; d1.IconSize = 34; dets[74] = d1;
            List<int> scanned = new List<int> { 74, 54 };
            Rectangle rect = new Rectangle(0, 0, 256, 256);
            f.GetType().GetMethod("OnMinimapDetected", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, new object[] { epoch, dets, scanned, rect, false, 0, false, 0f, 0f });
            Application.DoEvents();
            System.Collections.IDictionary lastSeen = GetField(f, "_enemyLastSeen") as System.Collections.IDictionary;
            Check(lastSeen != null && lastSeen.Count == 1, "last seen entry added for detected enemy: " + (lastSeen != null ? lastSeen.Count : -1));
            object eobj = lastSeen[74];
            float nx = (float)eobj.GetType().GetField("NormX").GetValue(eobj), ny = (float)eobj.GetType().GetField("NormY").GetValue(eobj);
            Check(Math.Abs(nx - 150f / 256f) < 0.001f && Math.Abs(ny - 165f / 256f) < 0.001f, "normalized last seen position: " + nx.ToString("0.000") + "," + ny.ToString("0.000"));
            // next scan: 74 disappeared, 54 appeared -> 74 stays last known, 54 added
            dets.Clear();
            MinimapDetection d2 = new MinimapDetection(); d2.HeroId = 54; d2.CenterX = 137; d2.CenterY = 132; d2.Score = 0.78; d2.IconSize = 34; dets[54] = d2;
            epoch = (int)GetField(f, "_minimapEpoch");
            f.GetType().GetMethod("OnMinimapDetected", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, new object[] { epoch, dets, scanned, rect, false, 0, false, 0f, 0f });
            Application.DoEvents();
            Check(lastSeen.Count == 2 && lastSeen[74] != null && lastSeen[54] != null, "hero disappearance keeps last seen marker; new hero added");
            // overlay markers when shown offscreen
            MinimapOverlayForm mfov = new MinimapOverlayForm();
            mfov.StartPosition = FormStartPosition.Manual; mfov.Location = new Point(-4000, -4000); mfov.Size = new Size(256, 256); mfov.Show();
            SetField(f, "_minimapOverlay", mfov);
            Call(f, "UpdateMinimapMarkers");
            Application.DoEvents();
            Check(mfov.MarkerCount == 2, "overlay receives 2 last-seen markers: " + mfov.MarkerCount);

            // 4) auto-discovery in MainForm: red-arrow icons become enemies when enemy list is unknown; own hero and allies skipped
            Call(f, "ResetMinimapTracking");
            Application.DoEvents();
            Check(lastSeen.Count == 0 && mfov.MarkerCount == 0, "reset before auto-discovery clears markers");
            epoch = (int)GetField(f, "_minimapEpoch");
            Dictionary<int, MinimapDetection> disc = new Dictionary<int, MinimapDetection>();
            disc[19] = MkDet(19, 100, 120, 0.874, 34, true);
            disc[74] = MkDet(74, 60, 60, 0.882, 34, false);
            disc[32] = MkDet(32, 140, 80, 0.686, 28, true);
            disc[10] = MkDet(10, 68, 155, 0.844, 34, true); // own hero — must be excluded by ownHero=10
            Call(f, "OnMinimapDetected", epoch, disc, new List<int>(), rect, true, 10, false, 0f, 0f);
            Application.DoEvents();
            System.Collections.IEnumerable autoSet = GetField(f, "_minimapAutoEnemies") as System.Collections.IEnumerable;
            Check(autoSet != null && CountE(autoSet) == 2 && HasInt(autoSet, 19) && HasInt(autoSet, 32) && !HasInt(autoSet, 74) && !HasInt(autoSet, 10), "auto-discovery adds only red-arrow enemy heroes (not ally 74 / own 10): " + (autoSet != null ? CountE(autoSet) : -1));
            Check(lastSeen.Count == 2 && lastSeen[19] != null && lastSeen[32] != null && lastSeen[74] == null && lastSeen[10] == null, "auto-discovered enemies get last-seen markers");
            Check(mfov.MarkerCount == 2, "overlay shows auto-discovered enemy markers: " + mfov.MarkerCount);
            // next targeted scan: 32 vanished, 19 still visible -> both last-seen preserved, 19 position updated
            object e19before = lastSeen[19];
            epoch = (int)GetField(f, "_minimapEpoch");
            Dictionary<int, MinimapDetection> tgt = new Dictionary<int, MinimapDetection>();
            tgt[19] = MkDet(19, 111, 131, 0.880, 34, false);
            Call(f, "OnMinimapDetected", epoch, tgt, new List<int> { 19, 32 }, rect, false, 10, false, 0f, 0f);
            Application.DoEvents();
            Check(lastSeen.Count == 2 && lastSeen[19] != null && lastSeen[32] != null && ReferenceEquals(lastSeen[19], e19before), "targeted scan keeps last-seen markers for vanished auto enemy");
            float nx19 = (float)lastSeen[19].GetType().GetField("NormX").GetValue(lastSeen[19]);
            Check(Math.Abs(nx19 - 111f / 256f) < 0.001f, "targeted scan updates visible auto enemy position: " + nx19.ToString("0.000"));
            // discovery with nothing visible: auto enemies remembered, markers stay (last-seen linger ~3s)
            epoch = (int)GetField(f, "_minimapEpoch");
            Call(f, "OnMinimapDetected", epoch, new Dictionary<int, MinimapDetection>(), new List<int>(), rect, true, 10, false, 0f, 0f);
            Application.DoEvents();
            Check(CountE(autoSet) == 2 && lastSeen.Count == 2 && mfov.MarkerCount == 2, "empty discovery keeps auto enemies and last-seen markers");
            Call(f, "ResetMinimapTracking");
            Application.DoEvents();
            Check(CountE(autoSet) == 0 && lastSeen.Count == 0 && mfov.MarkerCount == 0, "ResetMinimapTracking clears auto-discovered enemies and markers");

            // 5) «красная метка» последнего места: герой пропал -> метка живёт 3 сек и исчезает;
            //    контакт поверх своей иконки (враг вплотную, видна только красная стрелка) даёт анонимную метку.
            Dictionary<int, MinimapDetection> emptyDets = new Dictionary<int, MinimapDetection>();
            epoch = (int)GetField(f, "_minimapEpoch");
            Call(f, "OnMinimapDetected", epoch, emptyDets, new List<int>(), rect, false, 77, true, 60f, 150f);
            Application.DoEvents();
            Check(lastSeen[MinimapTestContactKey()] != null && mfov.MarkerCount == 1, "own-hero contact adds anonymous last-seen marker: " + mfov.MarkerCount);
            object contactObj = lastSeen[MinimapTestContactKey()];
            float cnx = (float)contactObj.GetType().GetField("NormX").GetValue(contactObj), cny = (float)contactObj.GetType().GetField("NormY").GetValue(contactObj);
            Check((int)contactObj.GetType().GetField("HeroId").GetValue(contactObj) == 0 && Math.Abs(cnx - 60f / 256f) < 0.001f && Math.Abs(cny - 150f / 256f) < 0.001f, "contact marker stored as generic (HeroId=0) at own hero position");
            // 13.8s after last contact — метка ещё на карте; 15.4s — исчезла
            SetLastSeenAge(contactObj, 13.8);
            Call(f, "UpdateMinimapMarkers");
            Application.DoEvents();
            Check(mfov.MarkerCount == 1, "last-seen marker still visible at 13.8s (< 15.0s)");
            SetLastSeenAge(contactObj, 15.4);
            Call(f, "UpdateMinimapMarkers");
            Application.DoEvents();
            Check(mfov.MarkerCount == 0 && lastSeen.Count == 0, "last-seen marker expires after 15.0s (count=" + lastSeen.Count + ", overlay=" + mfov.MarkerCount + ")");
            // contact suppressed when a separate red-arrow enemy icon is visible nearby
            epoch = (int)GetField(f, "_minimapEpoch");
            Dictionary<int, MinimapDetection> nearDet = new Dictionary<int, MinimapDetection>();
            nearDet[19] = MkDet(19, 80, 150, 0.875, 34, true);
            Call(f, "OnMinimapDetected", epoch, nearDet, new List<int> { 19 }, rect, false, 77, true, 100f, 150f);
            Application.DoEvents();
            Check(lastSeen.Count == 1 && lastSeen[19] != null && lastSeen[MinimapTestContactKey()] == null, "contact marker suppressed when separate enemy icon (19) is visible nearby");
            // именованный маркер тоже исчезает через 15 сек
            SetLastSeenAge(lastSeen[19], 15.4);
            Call(f, "UpdateMinimapMarkers");
            Application.DoEvents();
            Check(lastSeen.Count == 0 && mfov.MarkerCount == 0, "named enemy last-seen marker expires after 15.0s");
            // toggle off/on via tray
            ToolStripMenuItem tray = GetField(f, "_trayMinimapItem") as ToolStripMenuItem;
            Check(tray != null && tray.Text.Contains("вкл"), "minimap tray item exists: " + (tray != null ? tray.Text : "null"));
            Call(f, "ToggleMinimapOverlay");
            Check(!s.MinimapOverlayEnabled && tray.Text.Contains("выкл") && !mfov.Visible, "tray toggle disables minimap markers");
            Call(f, "ToggleMinimapOverlay");
            Check(s.MinimapOverlayEnabled && tray.Text.Contains("вкл"), "tray toggle enables minimap markers");
            // reset clears all
            Call(f, "ResetMinimapTracking");
            Application.DoEvents();
            Check(lastSeen.Count == 0 && mfov.MarkerCount == 0, "ResetMinimapTracking clears last seen markers (overlay=" + mfov.MarkerCount + ")");
            // 6) Автоопределение геометрии в MainForm: сторона/квадрат/масштаб иконок + обновление оверлея
            int gep = (int)GetField(f, "_minimapGeometryEpoch");
            MinimapGeometry geoL = new MinimapGeometry();
            geoL.Side = "left"; geoL.Rect = new Rectangle(13, 844, 223, 223); geoL.Strong = true;
            Call(f, "OnMinimapGeometry", gep, geoL, 1.0f);
            Application.DoEvents();
            Rectangle mr = (Rectangle)GetField(f, "_minimapMapRect");
            string side = (string)GetField(f, "_minimapSide");
            float isc = (float)GetField(f, "_minimapIconScale");
            Rectangle expectedAbsL = new Rectangle(13 + Screen.PrimaryScreen.Bounds.Left, 844 + Screen.PrimaryScreen.Bounds.Top, 223, 223);
            Check(mr == expectedAbsL && side == "left" && Math.Abs(isc - 1.0f) < 0.001f, "MainForm geometry auto-detected: side=" + side + " rect=" + mr + " iconScale=" + isc.ToString("0.000"));
            Check(mfov.Bounds == expectedAbsL, "overlay moved to auto-detected minimap square (left): " + mfov.Bounds);
            // маркер на новой геометрии
            epoch = (int)GetField(f, "_minimapEpoch");
            Dictionary<int, MinimapDetection> gd = new Dictionary<int, MinimapDetection>();
            gd[54] = MkDet(54, 100, 110, 0.82, 34, true);
            Call(f, "OnMinimapDetected", epoch, gd, new List<int> { 54 }, geoL.Rect, false, 77, false, 0f, 0f);
            Application.DoEvents();
            Check(lastSeen.Count == 1 && mfov.MarkerCount == 1, "marker stored on auto-detected minimap geometry");
            // смена стороны (игрок переключил карту вправо) — метки сбрасываются, оверлей переезжает
            gep = (int)GetField(f, "_minimapGeometryEpoch");
            MinimapGeometry geoR = new MinimapGeometry();
            geoR.Side = "right"; geoR.Rect = new Rectangle(1684, 844, 223, 223); geoR.Strong = true;
            Call(f, "OnMinimapGeometry", gep, geoR, 0.6f);
            Application.DoEvents();
            Rectangle expectedAbsR = new Rectangle(1684 + Screen.PrimaryScreen.Bounds.Left, 844 + Screen.PrimaryScreen.Bounds.Top, 223, 223);
            isc = (float)GetField(f, "_minimapIconScale");
            Check((Rectangle)GetField(f, "_minimapMapRect") == expectedAbsR && (string)GetField(f, "_minimapSide") == "right" && Math.Abs(isc - 0.6f) < 0.001f, "side switch left->right updates map rect/icon scale: " + GetField(f, "_minimapSide") + " " + GetField(f, "_minimapMapRect") + " scale=" + isc.ToString("0.000"));
            Check(lastSeen.Count == 0 && mfov.MarkerCount == 0 && mfov.Bounds == expectedAbsR, "side switch clears old-side markers and moves overlay to right square");
            // слабый (fallback) результат не перебивает уже найденную сильную геометрию
            gep = (int)GetField(f, "_minimapGeometryEpoch");
            MinimapGeometry geoWeak = new MinimapGeometry();
            geoWeak.Side = "left"; geoWeak.Rect = new Rectangle(100, 100, 200, 200); geoWeak.Strong = false;
            Call(f, "OnMinimapGeometry", gep, geoWeak, 0.6f);
            Application.DoEvents();
            Check((Rectangle)GetField(f, "_minimapMapRect") == expectedAbsR && (string)GetField(f, "_minimapSide") == "right", "weak/fallback geometry does not override strong detected minimap");
            try { mfov.Close(); mfov.Dispose(); } catch { }
            s.MinimapOverlayEnabled = false;
            Call(f, "HideMinimapOverlay");
        }
        finally
        {
            try { f.Close(); f.Dispose(); } catch { }
            try { if (backup != null) File.WriteAllBytes(settingsPath, backup); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { }
        }
        Console.WriteLine(_fail == 0 ? "ALL MINIMAP TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
