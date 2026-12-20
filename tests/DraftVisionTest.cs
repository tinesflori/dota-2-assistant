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

class DraftVisionTest
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static void SetField(object o, string n, object v) { o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, v); }
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args); }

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

    static int FindHero(Dictionary<int, HeroInfo> meta, string name)
    {
        foreach (KeyValuePair<int, HeroInfo> kv in meta)
            if (kv.Value != null && kv.Value.Name == name) return kv.Key;
        return 0;
    }

    static void DrawSlot(Bitmap screen, Graphics g, int heroId, Rectangle box)
    {
        using (Bitmap img = HeroPortraits.LoadBitmap(heroId))
        {
            if (img != null) g.DrawImage(img, box);
        }
    }

    static DraftVisionFrame MakeFrame(int[] left, int[] right)
    {
        DraftVisionFrame f = new DraftVisionFrame();
        for (int i = 0; i < 5; i++) { f.Left[i] = left != null && i < left.Length ? left[i] : 0; f.Right[i] = right != null && i < right.Length ? right[i] : 0; }
        return f;
    }

    static void UpdatePanel(MainForm f, GsiState st) { f.GetType().GetMethod("UpdateCooldownPanel", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, new object[] { st }); }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();
        Dictionary<int, HeroInfo> meta = OpenDota.GetHeroesMeta();
        Check(meta != null && meta.Count > 100, "heroes meta loaded: " + (meta != null ? meta.Count : 0));

        // 1) download reference portraits (once) from Steam CDN
        HeroPortraits.EnsureAllAsync();
        DateTime until = DateTime.UtcNow.AddSeconds(40);
        int cached = HeroPortraits.CachedCount();
        while (DateTime.UtcNow < until && cached < 110)
        {
            Thread.Sleep(300);
            cached = HeroPortraits.CachedCount();
        }
        Console.WriteLine("hero portraits cached: " + cached + " in " + HeroPortraits.CacheDir);
        Check(cached >= 100, "hero portraits downloaded from CDN: " + cached);
        int refCount = DraftVision.ReferenceCount();
        Check(refCount >= 100, "recognizer reference descriptors loaded: " + refCount);

        string[] leftNames = new string[] { "Juggernaut", "Axe", "Crystal Maiden", "Drow Ranger", "Earthshaker" };
        string[] rightNames = new string[] { "Bounty Hunter", "Slardar", "Zeus", "Spectre", "Templar Assassin" };
        int[] leftIds = new int[5], rightIds = new int[5];
        bool allHave = true;
        for (int i = 0; i < 5; i++)
        {
            leftIds[i] = FindHero(meta, leftNames[i]);
            rightIds[i] = FindHero(meta, rightNames[i]);
            if (leftIds[i] <= 0 || !HeroPortraits.HasPortrait(leftIds[i])) { allHave = false; Console.WriteLine("missing left portrait: " + leftNames[i] + " id=" + leftIds[i]); }
            if (rightIds[i] <= 0 || !HeroPortraits.HasPortrait(rightIds[i])) { allHave = false; Console.WriteLine("missing right portrait: " + rightNames[i] + " id=" + rightIds[i]); }
        }
        Check(allHave, "all test hero portraits available");

        // 2) synthetic 1920x1080 draft bar: recognizer must find all 10 heroes by top-bar geometry
        using (Bitmap screen = new Bitmap(1920, 1080, PixelFormat.Format24bppRgb))
        using (Graphics g = Graphics.FromImage(screen))
        {
            g.Clear(Color.FromArgb(22, 26, 34));
            for (int i = 0; i < 5; i++)
            {
                DrawSlot(screen, g, leftIds[i], DraftVision.SlotBox(1920, 1080, true, i));
                DrawSlot(screen, g, rightIds[i], DraftVision.SlotBox(1920, 1080, false, i));
            }
            DraftVisionFrame fr = DraftVision.ReadFrame(screen);
            Console.WriteLine("recognized left: " + string.Join(",", Array.ConvertAll(fr.Left, delegate(int x) { return x.ToString(); })) + " | expected: " + string.Join(",", Array.ConvertAll(leftIds, delegate(int x) { return x.ToString(); })));
            Console.WriteLine("recognized right: " + string.Join(",", Array.ConvertAll(fr.Right, delegate(int x) { return x.ToString(); })) + " | expected: " + string.Join(",", Array.ConvertAll(rightIds, delegate(int x) { return x.ToString(); })));
            bool leftOk = true, rightOk = true;
            for (int i = 0; i < 5; i++) { if (fr.Left[i] != leftIds[i]) leftOk = false; if (fr.Right[i] != rightIds[i]) rightOk = false; }
            Check(leftOk, "synthetic draft: all 5 left team heroes recognized exactly");
            Check(rightOk, "synthetic draft: all 5 right team heroes recognized exactly");
        }
        // empty top bar must not hallucinate heroes
        using (Bitmap empty = new Bitmap(1920, 1080, PixelFormat.Format24bppRgb))
        using (Graphics g = Graphics.FromImage(empty))
        {
            g.Clear(Color.FromArgb(24, 28, 36));
            DraftVisionFrame fr = DraftVision.ReadFrame(empty);
            bool allZero = true;
            for (int i = 0; i < 5; i++) if (fr.Left[i] != 0 || fr.Right[i] != 0) allZero = false;
            Check(allZero, "empty top bar -> no false heroes");
        }
        // voting: name accepted only after 2 agreeing frames
        DraftVisionTracker tr = new DraftVisionTracker();
        DraftVisionFrame vf1 = tr.Vote(MakeFrame(new int[] { leftIds[0] }, new int[] { rightIds[0] }));
        Check(vf1.Left[0] == 0 && vf1.Right[0] == 0, "voting: first frame not accepted yet (right=" + vf1.Right[0] + ")");
        DraftVisionFrame vf2 = tr.Vote(MakeFrame(new int[] { leftIds[0] }, new int[] { rightIds[0] }));
        Check(vf2.Left[0] == leftIds[0] && vf2.Right[0] == rightIds[0], "voting: 2 agreeing frames accepted (" + vf2.Left[0] + "," + vf2.Right[0] + ")");
        tr.Reset();
        vf1 = tr.Vote(MakeFrame(new int[] { 0 }, new int[] { 0 }));
        Check(vf1.Left[0] == 0, "voting reset clears votes");

        // 3) MainForm pipeline: AI-free screenshot draft reading fills saved draft + enemy cooldown window automatically
        string settingsPath = AppPaths.SettingsFile;
        byte[] backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        try
        {
            AppSettings s = GetField(f, "_settings") as AppSettings;
            s.EnemyCooldownPanelEnabled = true; s.EnemyManualHeroes = "";
            // reset draft/screen state
            SetField(f, "_savedDraftTeam2", new List<int>()); SetField(f, "_savedDraftTeam3", new List<int>()); SetField(f, "_savedDraftMatchId", "");
            SetField(f, "_enemyHeroIds", new List<int>()); SetField(f, "_enemyPanelNames", new List<string>());
            Call(f, "ResetScreenDraftState");
            DraftVisionFrame frame = MakeFrame(leftIds, rightIds);
            // two votes -> accepted; own side known by team_name=radiant and own hero Juggernaut in left team
            Call(f, "OnDraftFrameRead", frame, "radiant", leftIds[0], "777");
            Call(f, "OnDraftFrameRead", frame, "radiant", leftIds[0], "777");
            List<int> saved2 = GetField(f, "_savedDraftTeam2") as List<int>;
            List<int> saved3 = GetField(f, "_savedDraftTeam3") as List<int>;
            List<int> enemies = GetField(f, "_enemyHeroIds") as List<int>;
            Check(saved2 != null && saved2.Contains(leftIds[0]) && saved2.Contains(leftIds[4]), "screen draft saves allied team from top bar: " + (saved2 != null ? saved2.Count : -1));
            Check(saved3 != null && saved3.Count == 5 && enemies != null && enemies.Count == 5 && enemies.Contains(rightIds[0]) && enemies.Contains(rightIds[4]) && !enemies.Contains(leftIds[0]), "screen draft saves 5 enemy heroes: " + (enemies != null ? string.Join(",", enemies.ConvertAll(delegate(int x) { return x.ToString(); }).ToArray()) : "null"));
            ToolStripStatusLabel foot = GetField(f, "lblFoot") as ToolStripStatusLabel;
            Check(foot != null && foot.Text.Contains("Пик врагов определён автоматически") && foot.Text.Contains("Bounty Hunter") && foot.Text.Contains("Slardar"), "auto draft foot notification: " + (foot != null ? foot.Text : "null"));

            // enemy cooldown window automatically shows ready rows for detected enemies (draft/strategy phase, no manual picker)
            GsiState pre = new GsiState();
            pre.Activity = "playing"; pre.GameState = "DOTA_GAMERULES_STATE_HERO_SELECTION"; pre.TeamName = "radiant"; pre.HeroId = leftIds[0]; pre.MatchId = "777"; pre.ClockTime = -1;
            UpdatePanel(f, pre);
            Application.DoEvents();
            CooldownForm cf = GetField(f, "_cooldownForm") as CooldownForm;
            Check(cf != null && cf.Visible, "cooldown window visible during hero selection");
            string dbg = cf != null ? cf.GetRowsDebug() : "";
            Check(dbg.Contains("Bounty Hunter — Track") && dbg.Contains("Slardar — Amplify Damage") && dbg.Contains("Spectre — Haunt"), "auto-detected enemy vision abilities appear in window: " + dbg);
            Check(!dbg.Contains("Juggernaut") && !dbg.Contains("Blade Fury") && !dbg.Contains("Выбрать врагов вручную"), "own team / picker row not mixed in: " + dbg);
            if (cf != null) { cf.Location = new Point(-4000, -4000); Shot(cf, @"C:\Temp\opencode\ui_enemy_cooldown_auto.png"); }

            // 4) own-side anchor by local hero (team_name empty) and conflict rejection
            SetField(f, "_savedDraftTeam2", new List<int>()); SetField(f, "_savedDraftTeam3", new List<int>()); SetField(f, "_savedDraftMatchId", "");
            SetField(f, "_enemyHeroIds", new List<int>()); Call(f, "ResetScreenDraftState");
            DraftVisionFrame rev = MakeFrame(rightIds, leftIds); // local hero (leftIds[0]) is now on right side
            Call(f, "OnDraftFrameRead", rev, "", leftIds[0], "778");
            Call(f, "OnDraftFrameRead", rev, "", leftIds[0], "778");
            enemies = GetField(f, "_enemyHeroIds") as List<int>;
            Check(enemies != null && enemies.Count == 5 && enemies.Contains(rightIds[0]) && enemies.Contains(rightIds[4]), "side resolved by local hero anchor when team_name empty -> enemies are opposite side");
            // team_name=radiant, но наш герой на экране в правой половине: главный якорь — сам герой,
            // стороны нормализуются в канонические team2=Radiant (наша команда), team3=Dire (враги)
            SetField(f, "_savedDraftTeam2", new List<int>()); SetField(f, "_savedDraftTeam3", new List<int>()); SetField(f, "_savedDraftMatchId", "");
            SetField(f, "_enemyHeroIds", new List<int>()); Call(f, "ResetScreenDraftState");
            Call(f, "OnDraftFrameRead", rev, "radiant", leftIds[0], "779");
            Call(f, "OnDraftFrameRead", rev, "radiant", leftIds[0], "779");
            List<int> en2 = GetField(f, "_enemyHeroIds") as List<int>;
            Check(en2 != null && en2.Count == 5 && en2.Contains(rightIds[0]) && en2.Contains(rightIds[4]) && !en2.Contains(leftIds[0]), "own-hero anchor wins: enemies are the opposite side of our hero: " + (en2 != null ? string.Join(",", en2.ConvertAll(delegate(int x) { return x.ToString(); }).ToArray()) : "null"));
            List<int> norm2 = GetField(f, "_savedDraftTeam2") as List<int>;
            List<int> norm3 = GetField(f, "_savedDraftTeam3") as List<int>;
            Check(norm2 != null && norm2.Count == 5 && norm2.Contains(leftIds[0]) && !norm2.Contains(rightIds[0]) && norm3 != null && norm3.Contains(rightIds[0]) && !norm3.Contains(leftIds[0]), "screen draft normalized to canonical Radiant(team2)=own side / Dire(team3)=enemies");

            // 5) GSI draft still works and takes priority when provided
            Call(f, "ResetScreenDraftState");
            SetField(f, "_savedDraftTeam2", new List<int>()); SetField(f, "_savedDraftTeam3", new List<int>()); SetField(f, "_savedDraftMatchId", "");
            SetField(f, "_enemyHeroIds", new List<int>());
            GsiState gsiDraft = new GsiState();
            gsiDraft.Activity = "playing"; gsiDraft.GameState = "DOTA_GAMERULES_STATE_STRATEGY_TIME"; gsiDraft.MatchId = "880"; gsiDraft.TeamName = "radiant";
            gsiDraft.DraftTeam2.Add(leftIds[0]); gsiDraft.DraftTeam3.Add(rightIds[0]);
            Call(f, "UpdateEnemiesFromGsi", gsiDraft);
            List<int> gEn = GetField(f, "_enemyHeroIds") as List<int>;
            Check(gEn != null && gEn.Contains(rightIds[0]), "GSI draft still used when available");

            s.EnemyCooldownPanelEnabled = false;
            UpdatePanel(f, null);
            Application.DoEvents();
        }
        finally
        {
            try { UpdatePanel(f, null); } catch { }
            try { f.Close(); f.Dispose(); } catch { }
            try { if (backup != null) File.WriteAllBytes(settingsPath, backup); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { }
        }
        Console.WriteLine(_fail == 0 ? "ALL DRAFT VISION TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
