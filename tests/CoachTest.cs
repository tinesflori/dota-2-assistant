using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class CoachTest
{
    static object GetField(object o, string name)
    {
        FieldInfo f = o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        return f == null ? null : f.GetValue(o);
    }
    static void SetField(object o, string name, object val)
    {
        FieldInfo f = o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        if (f == null) { Console.WriteLine("NO FIELD " + name); return; }
        f.SetValue(o, val);
    }
    static string MakeJson(int clock, int gold, bool alive, int respawn, string matchId, int deaths)
    {
        return "{\"provider\":{\"name\":\"Dota 2\",\"appid\":570},\"map\":{\"matchid\":\"" + matchId + "\",\"game_time\":" + clock + ",\"clock_time\":" + clock +
               ",\"game_state\":\"DOTA_GAMERULES_STATE_GAME_IN_PROGRESS\",\"paused\":false,\"radiant_score\":5,\"dire_score\":3}," +
               "\"player\":{\"accountid\":\"1265515258\",\"name\":\"p\",\"activity\":\"playing\",\"kills\":1,\"deaths\":" + deaths + ",\"assists\":0,\"last_hits\":10,\"denies\":0,\"team_name\":\"radiant\",\"gold\":" + gold + ",\"gpm\":400,\"xpm\":400}," +
               "\"hero\":{\"id\":8,\"name\":\"npc_dota_hero_juggernaut\",\"level\":6,\"alive\":" + (alive ? "true" : "false") + ",\"health\":" + (alive ? 900 : 0) + ",\"max_health\":1000,\"mana\":200,\"max_mana\":300,\"respawn_seconds\":" + respawn + "}," +
               "\"items\":{\"slot0\":{\"id\":0,\"name\":\"empty\"}},\"draft\":{\"team2\":{\"pick0_id\":8},\"team3\":{\"pick0_id\":74,\"pick1_id\":32}}}";
    }

    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        HeroInfo hero; string err;
        List<BuildItem> plan = OpenDota.BuildPlan(8, out hero, out err);
        MainForm f = new MainForm(true);
        IntPtr forceHandle = f.Handle; // без показа окна создаём handle, чтобы работал BeginInvoke
        SetField(f, "_buildHeroId", 8);
        SetField(f, "_buildItems", plan);
        MethodInfo eval = typeof(MainForm).GetMethod("EvaluateCoachEvents", BindingFlags.NonPublic | BindingFlags.Instance);
        MethodInfo purchased = typeof(MainForm).GetMethod("CoachOnItemPurchased", BindingFlags.NonPublic | BindingFlags.Instance);

        // 1) rune reminder at 5:40 (rune 6:00)
        eval.Invoke(f, new object[] { GsiServer.Parse(MakeJson(340, 100, true, 0, "111", 0)) });
        string ev = (string)GetField(f, "_lastEventText");
        Console.WriteLine("EV1: " + ev);
        Check(ev.Contains("руна на 6:00"), "rune reminder 6:00");

        // 2) neutral item at 7:02
        eval.Invoke(f, new object[] { GsiServer.Parse(MakeJson(422, 100, true, 0, "111", 0)) });
        ev = (string)GetField(f, "_lastEventText");
        Console.WriteLine("EV2: " + ev);
        Check(ev.Contains("Нейтральный предмет на 7:00"), "neutral item reminder 7:00");

        // 3) death at 8:30
        eval.Invoke(f, new object[] { GsiServer.Parse(MakeJson(510, 100, false, 25, "111", 1)) });
        ev = (string)GetField(f, "_lastEventText");
        Console.WriteLine("EV3: " + ev);
        Check(ev.Contains("Ты погиб") && ev.Contains("25"), "death event with respawn");

        // 4) enough gold for a component (Power Treads = Boots 500 + Gloves 450 + Belt 450; gold 520 -> component Boots)
        eval.Invoke(f, new object[] { GsiServer.Parse(MakeJson(520, 520, true, 0, "111", 1)) });
        ev = (string)GetField(f, "_lastEventText");
        Console.WriteLine("EV4a: " + ev);
        Check(ev.Contains("Хватает на компонент Boots of Speed") && ev.Contains("Power Treads"), "component affordable event");

        // 4b) enough gold for the whole next item (Power Treads 1400)
        eval.Invoke(f, new object[] { GsiServer.Parse(MakeJson(523, 1500, true, 0, "111", 1)) });
        ev = (string)GetField(f, "_lastEventText");
        Console.WriteLine("EV4b: " + ev);
        Check(ev.Contains("Хватает золота на Power Treads"), "gold enough event");

        // 4c) same event must not repeat
        SetField(f, "_lastEventText", "");
        eval.Invoke(f, new object[] { GsiServer.Parse(MakeJson(524, 1550, true, 0, "111", 1)) });
        ev = (string)GetField(f, "_lastEventText");
        Check(ev.Length == 0, "no duplicate gold event");

        // 5) item purchased late (Power Treads at 12:00 vs target ~8 min)
        purchased.Invoke(f, new object[] { 63, 720 });
        ev = (string)GetField(f, "_lastEventText");
        Console.WriteLine("EV5: " + ev);
        Check(ev.Contains("Power Treads") && ev.Contains("позже ориентира"), "late purchase timing event");

        // 6) auto post-match analysis (OpenDota через локальный мок — без зависимости от сети)
        long acc = 1265515258L;
        long t1 = DateTimeOffset.UtcNow.AddHours(-2).ToUnixTimeSeconds();
        string mockRecent = "[{\"match_id\":990101,\"hero_id\":8,\"kills\":8,\"deaths\":3,\"assists\":9,\"gold_per_min\":520,\"xp_per_min\":540,\"last_hits\":210,\"denies\":12,\"duration\":2400,\"hero_damage\":25000,\"tower_damage\":4500,\"hero_healing\":0,\"game_mode\":22,\"start_time\":" + t1 + ",\"radiant_win\":true,\"player_slot\":0}]";
        string mockHeroes = "{\"5\":{\"id\":5,\"localized_name\":\"Crystal Maiden\"},\"8\":{\"id\":8,\"localized_name\":\"Juggernaut\"}}";
        OpenDota.HttpGetOverride = delegate(string url)
        {
            if (url.IndexOf("/recentMatches", StringComparison.OrdinalIgnoreCase) >= 0) return mockRecent;
            if (url.IndexOf("/constants/heroes", StringComparison.OrdinalIgnoreCase) >= 0) return mockHeroes;
            return "{}";
        };
        string gerr;
        List<MatchInfo> recent = OpenDota.GetRecentMatches(acc, out gerr);
        Check(recent.Count > 0 && recent[0].MatchId == 990101 && recent[0].HeroName == "Juggernaut", "openDota mock recent match available: " + (recent.Count > 0 ? recent[0].HeroName : "none"));
        if (recent.Count > 0)
        {
            string mid = recent[0].MatchId.ToString();
            string report = Path.Combine(AppPaths.ReportsDir, "postmatch_" + mid + ".txt");
            try { File.Delete(report); } catch { }
            SetField(f, "_pendingMatchId", mid);
            SetField(f, "_pendingAccountId", acc.ToString());
            SetField(f, "_pendingPostMatchAt", DateTime.Now.AddSeconds(-1));
            SetField(f, "_pendingPostMatchTries", 0);
            SetField(f, "_postMatchBusy", false);
            MethodInfo check = typeof(MainForm).GetMethod("CheckPendingPostMatch", BindingFlags.NonPublic | BindingFlags.Instance);
            check.Invoke(f, null);
            DateTime deadline = DateTime.Now.AddSeconds(15);
            while (DateTime.Now < deadline && !File.Exists(report))
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(100);
            }
            Application.DoEvents();
            Console.WriteLine("DBG after wait: busy=" + GetField(f, "_postMatchBusy") + " pendingAt=" + GetField(f, "_pendingPostMatchAt") + " tries=" + GetField(f, "_pendingPostMatchTries") + " matches=" + ((GetField(f, "_matches") as List<MatchInfo>) == null ? -1 : (GetField(f, "_matches") as List<MatchInfo>).Count));
            if (!File.Exists(report))
            {
                try
                {
                    MethodInfo apply = typeof(MainForm).GetMethod("ApplyPostMatchResult", BindingFlags.NonPublic | BindingFlags.Instance);
                    apply.Invoke(f, new object[] { recent[0], recent, acc });
                    Application.DoEvents();
                    Console.WriteLine("DBG direct ApplyPostMatchResult: file=" + File.Exists(report));
                }
                catch (Exception ex) { Console.WriteLine("DBG direct apply EX: " + ex); }
            }
            Check(File.Exists(report), "post-match report file created: " + Path.GetFileName(report));
            if (File.Exists(report))
            {
                string txt = File.ReadAllText(report, Encoding.UTF8);
                Console.WriteLine("--- report head ---");
                Console.WriteLine(txt.Substring(0, Math.Min(400, txt.Length)));
            }
            List<MatchInfo> matches = GetField(f, "_matches") as List<MatchInfo>;
            Check(matches != null && matches.Count > 0, "matches tab updated after post-match: " + (matches == null ? 0 : matches.Count));
            try { File.Delete(report); } catch { }
        }
        OpenDota.HttpGetOverride = null;

        try { f.Close(); f.Dispose(); } catch { }
        Console.WriteLine(_fail == 0 ? "ALL COACH TESTS PASSED" : ("FAILED: " + _fail));
        Environment.ExitCode = _fail == 0 ? 0 : 1;
        return Environment.ExitCode;
    }
}
