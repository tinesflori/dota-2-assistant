using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class DraftStateTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n)
    {
        Type t = o.GetType();
        while (t != null)
        {
            FieldInfo f = t.GetField(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            if (f != null) return f.GetValue(o);
            t = t.BaseType;
        }
        return null;
    }
    static void SetField(object o, string n, object v)
    {
        Type t = o.GetType();
        while (t != null)
        {
            FieldInfo f = t.GetField(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            if (f != null) { f.SetValue(o, v); return; }
            t = t.BaseType;
        }
    }
    static object Call(object o, string n, params object[] args)
    {
        return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args);
    }
    static string Join(List<int> ids)
    {
        if (ids == null) return "null";
        StringBuilder sb = new StringBuilder();
        foreach (int id in ids) { if (sb.Length > 0) sb.Append(","); sb.Append(id); }
        return sb.ToString();
    }
    static DraftVisionFrame MakeFrame(int[] left, int[] right)
    {
        DraftVisionFrame f = new DraftVisionFrame();
        for (int i = 0; i < 5; i++)
        {
            f.Left[i] = left != null && i < left.Length ? left[i] : 0;
            f.Right[i] = right != null && i < right.Length ? right[i] : 0;
        }
        return f;
    }
    static GsiState Playing(string mid, int hero, string team)
    {
        GsiState st = new GsiState();
        st.Activity = "playing"; st.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS"; st.MatchId = mid; st.HeroId = hero;
        st.TeamName = team; st.ClockTime = 300; st.HeroAlive = true; st.HeroMaxHealth = 1000; st.HeroHealth = 900; st.LastHits = 10;
        st.RadiantScore = 3; st.DireScore = 2; st.Gpm = 400; st.Xpm = 400; st.Gold = 500;
        return st;
    }
    static BuildItem DummyItem()
    {
        ItemInfo info = OpenDota.FindItemByKey("blink");
        BuildItem b = new BuildItem();
        b.ItemId = info.Id; b.Key = info.Key; b.Name = info.Name; b.Cost = info.Cost; b.Count = 1;
        b.PhaseId = "mid"; b.Phase = "Середина"; b.PhaseOrder = 2; b.Frequency = "часто";
        OpenDota.SetTargetTiming(b);
        return b;
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();
        string settingsPath = AppPaths.SettingsFile;
        byte[] backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        try
        {
            try { System.Windows.Forms.Timer lt = GetField(f, "_liveTimer") as System.Windows.Forms.Timer; if (lt != null) lt.Stop(); } catch { }
            try { System.Windows.Forms.Timer mt = GetField(f, "_minimapTimer") as System.Windows.Forms.Timer; if (mt != null) mt.Stop(); } catch { }
            AppSettings fs = GetField(f, "_settings") as AppSettings;
            fs.OverlayEnabled = false; fs.SmartBuyEnabled = true;
            SetField(f, "_buildItems", new List<BuildItem> { DummyItem() });
            SetField(f, "_buildHeroId", 8);

            // ---------- 1) ResolveDraftSides: герой — главный якорь, team_name — запасной ----------
            List<int> t2 = new List<int> { 8, 26, 50, 62, 1 };      // Radiant
            List<int> t3 = new List<int> { 22, 32, 44, 59, 25 };    // Dire
            SetField(f, "_savedDraftTeam2", new List<int>(t2));
            SetField(f, "_savedDraftTeam3", new List<int>(t3));
            SetField(f, "_savedDraftMatchId", "");
            SetField(f, "_savedDraftAtUtc", DateTime.UtcNow);
            MethodInfo resolve = typeof(MainForm).GetMethod("ResolveDraftSides", BindingFlags.NonPublic | BindingFlags.Instance);

            GsiState contradict = Playing("900", 8, "dire"); // герой 8 в team2, но team_name противоречит
            object[] args = new object[] { contradict, null, null };
            resolve.Invoke(f, args);
            List<int> allies = args[1] as List<int>;
            List<int> enemies = args[2] as List<int>;
            Check(enemies != null && enemies.Count == 5 && enemies.Contains(44) && enemies.Contains(32) && !enemies.Contains(8), "hero membership wins over contradictory team_name: enemies = opposite team: " + Join(enemies));
            Check(allies != null && allies.Contains(8) && allies.Contains(26) && allies.Contains(50) && !allies.Contains(44), "allies = hero's team: " + Join(allies));
            // наш герой вообще не в списках — работает запасной якорь team_name (dire → team3 свои, team2 враги)
            GsiState notListed = Playing("900", 99, "dire");
            args = new object[] { notListed, null, null };
            resolve.Invoke(f, args);
            allies = args[1] as List<int>; enemies = args[2] as List<int>;
            Check(enemies != null && enemies.Count == 5 && enemies.Contains(8) && enemies.Contains(26) && !enemies.Contains(44), "fallback to team_name (dire): enemies = team2: " + Join(enemies));
            Check(allies != null && allies.Contains(99) && allies.Contains(44) && allies.Contains(32) && !allies.Contains(8), "fallback allies = team3 + self: " + Join(allies));
            // герой есть в обеих командах (битый драфт) — не выбираем наугад, используем team_name
            SetField(f, "_savedDraftTeam3", new List<int>(new int[] { 8, 32, 44, 59, 25 }));
            GsiState dupHero = Playing("900", 8, "radiant");
            args = new object[] { dupHero, null, null };
            resolve.Invoke(f, args);
            allies = args[1] as List<int>; enemies = args[2] as List<int>;
            Check(enemies != null && enemies.Contains(32) && !enemies.Contains(8), "hero present in both lists -> fallback to team_name without swapping: " + Join(enemies));
            SetField(f, "_savedDraftTeam3", new List<int>(t3));

            // ---------- 2) Экранный драфт: Dire-игрок, раскладка «своя команда слева» ----------
            Call(f, "ResetScreenDraftState");
            SetField(f, "_enemyHeroIds", new List<int>());
            int[] ownDire = new int[] { 44, 32, 22, 59, 25 };
            int[] enemyRadiant = new int[] { 8, 26, 50, 62, 1 };
            DraftVisionFrame ownLeftFrame = MakeFrame(ownDire, enemyRadiant);
            Call(f, "OnDraftFrameRead", ownLeftFrame, "dire", 44, "901");
            Call(f, "OnDraftFrameRead", ownLeftFrame, "dire", 44, "901");
            List<int> e1 = GetField(f, "_enemyHeroIds") as List<int>;
            Check(e1 != null && e1.Count == 5 && e1.Contains(8) && e1.Contains(26) && !e1.Contains(44), "Dire player, own team on screen-left: enemies = right side (Radiant): " + Join(e1));
            List<int> saved2 = GetField(f, "_savedDraftTeam2") as List<int>;
            List<int> saved3 = GetField(f, "_savedDraftTeam3") as List<int>;
            Check(saved2 != null && saved2.Contains(8) && saved2.Contains(26) && !saved2.Contains(44) && saved3 != null && saved3.Contains(44) && saved3.Contains(32) && !saved3.Contains(8), "canonical save: team2=Radiant(enemies), team3=Dire(our team)");
            Check((string)GetField(f, "_savedDraftMyTeam") == "dire" && (int)GetField(f, "_savedDraftOwnHero") == 44 && (string)GetField(f, "_savedDraftMatchId") == "901", "saved draft remembers own hero=44, side=dire, matchId=901");
            GsiState stDire = Playing("901", 44, "dire");
            args = new object[] { stDire, null, null };
            resolve.Invoke(f, args);
            allies = args[1] as List<int>; enemies = args[2] as List<int>;
            Check(enemies != null && enemies.Count == 5 && enemies.Contains(8) && enemies.Contains(26) && !enemies.Contains(44) && allies.Contains(44) && allies.Contains(32) && !allies.Contains(8), "Dire player: our team is allies, Radiant is enemies — no swap");

            // Radiant всегда слева (стандартная раскладка), игрок Dire — наш герой справа
            Call(f, "ResetScreenDraftState");
            SetField(f, "_enemyHeroIds", new List<int>());
            DraftVisionFrame radiantLeftFrame = MakeFrame(enemyRadiant, ownDire);
            Call(f, "OnDraftFrameRead", radiantLeftFrame, "dire", 44, "901");
            Call(f, "OnDraftFrameRead", radiantLeftFrame, "dire", 44, "901");
            e1 = GetField(f, "_enemyHeroIds") as List<int>;
            Check(e1 != null && e1.Count == 5 && e1.Contains(8) && !e1.Contains(44), "Dire player, Radiant-left layout: enemies still Radiant: " + Join(e1));
            saved2 = GetField(f, "_savedDraftTeam2") as List<int>;
            saved3 = GetField(f, "_savedDraftTeam3") as List<int>;
            Check(saved2 != null && saved2.Contains(8) && !saved2.Contains(44) && saved3 != null && saved3.Contains(44) && !saved3.Contains(8), "Radiant-left layout normalized the same way");

            // ---------- 3) SavedDraftBelongsToMatch: свежесть/герой/сторона/matchId ----------
            MethodInfo belongs = typeof(MainForm).GetMethod("SavedDraftBelongsToMatch", BindingFlags.NonPublic | BindingFlags.Instance);
            object[] bargs = new object[] { stDire, false };
            bool keep = (bool)belongs.Invoke(f, bargs);
            bool adopt = (bool)bargs[1];
            Check(keep && !adopt, "draft with real matchId 901 kept for the same match 901");
            GsiState nextMatch = Playing("902", 44, "dire");
            bargs = new object[] { nextMatch, false };
            Check(!(bool)belongs.Invoke(f, bargs), "draft of match 901 is NOT reused in new match 902");
            // драфт распознан до прихода matchid (matchId ""), свежий
            SetField(f, "_savedDraftMatchId", "");
            SetField(f, "_savedDraftAtUtc", DateTime.UtcNow);
            SetField(f, "_savedDraftOwnHero", 44);
            SetField(f, "_savedDraftMyTeam", "dire");
            bargs = new object[] { nextMatch, false };
            keep = (bool)belongs.Invoke(f, bargs); adopt = (bool)bargs[1];
            Check(keep && adopt, "fresh pre-match draft without matchId is kept & adopts new matchId when hero/side match");
            bargs = new object[] { Playing("902", 44, "radiant"), false };
            Check(!(bool)belongs.Invoke(f, bargs), "same draft rejected when player's side changed (dire -> radiant)");
            bargs = new object[] { Playing("902", 8, "dire"), false };
            Check(!(bool)belongs.Invoke(f, bargs), "same draft rejected when player's hero changed (44 -> 8)");
            SetField(f, "_savedDraftAtUtc", DateTime.UtcNow.AddMinutes(-10));
            bargs = new object[] { nextMatch, false };
            Check(!(bool)belongs.Invoke(f, bargs), "stale draft without matchId (>5 min) is NOT reused in a new match");

            // ---------- 4) ProcessGsiState: старые враги не переезжают в новый матч ----------
            Call(f, "ClearSavedDraft");
            SetField(f, "_sessionKey", "");
            SetField(f, "_enemyHeroIds", new List<int>());
            SetField(f, "_buildHeroId", 8);
            SetField(f, "_buildItems", new List<BuildItem> { DummyItem() });
            GsiState draft111 = Playing("0", 8, "radiant");
            draft111.ClockTime = -1; draft111.GameState = "DOTA_GAMERULES_STATE_STRATEGY_TIME";
            draft111.DraftTeam2.AddRange(new int[] { 8, 26, 50, 62, 1 });
            draft111.DraftTeam3.AddRange(new int[] { 22, 32, 44, 59, 25 });
            Call(f, "UpdateEnemiesFromGsi", draft111);
            List<int> en = GetField(f, "_enemyHeroIds") as List<int>;
            Check(en != null && en.Count == 5 && en.Contains(22) && en.Contains(44) && !en.Contains(8), "match 111 draft phase (matchId 0): enemies = team3: " + Join(en));
            GsiState m1 = Playing("111", 8, "radiant");
            Call(f, "ProcessGsiState", m1);
            en = GetField(f, "_enemyHeroIds") as List<int>;
            Check(en != null && en.Count == 5 && en.Contains(22) && en.Contains(44) && !en.Contains(8), "match 111 start (no draft block): this match's fresh draft kept, enemies still team3: " + Join(en));
            Check((string)GetField(f, "_savedDraftMatchId") == "111", "fresh draft adopted matchId 111: " + GetField(f, "_savedDraftMatchId"));

            // новый матч 222: другой герой 44, сторона dire, драфта пока нет
            SetField(f, "_buildHeroId", 44);
            SetField(f, "_buildItems", new List<BuildItem> { DummyItem() });
            GsiState m2 = Playing("222", 44, "dire");
            Call(f, "ProcessGsiState", m2);
            en = GetField(f, "_enemyHeroIds") as List<int>;
            Check(en != null && en.Count == 0, "new match 222 without draft: stale enemies from match 111 cleared: " + Join(en));
            saved2 = GetField(f, "_savedDraftTeam2") as List<int>;
            saved3 = GetField(f, "_savedDraftTeam3") as List<int>;
            Check(saved2.Count == 0 && saved3.Count == 0 && ((string)GetField(f, "_savedDraftMatchId")).Length == 0 && (int)GetField(f, "_savedDraftOwnHero") == 0 && (string)GetField(f, "_savedDraftMyTeam") == "", "saved draft fully cleared on new match");

            // драфт матча 222 приходит с matchid "0" (фаза стратегии): враги = Radiant (team2), т.к. мы Dire (team3)
            GsiState draft222 = Playing("0", 44, "dire");
            draft222.ClockTime = -1; draft222.GameState = "DOTA_GAMERULES_STATE_STRATEGY_TIME";
            draft222.DraftTeam2.AddRange(new int[] { 8, 26, 50, 62, 1 });
            draft222.DraftTeam3.AddRange(new int[] { 44, 32, 22, 59, 25 });
            Call(f, "UpdateEnemiesFromGsi", draft222);
            en = GetField(f, "_enemyHeroIds") as List<int>;
            Check(en != null && en.Count == 5 && en.Contains(8) && en.Contains(26) && !en.Contains(44), "match 222 draft phase (dire hero 44): enemies = Radiant team2 (not our team): " + Join(en));
            SetField(f, "_sessionKey", "");
            Call(f, "ProcessGsiState", m2);
            en = GetField(f, "_enemyHeroIds") as List<int>;
            Check(en != null && en.Count == 5 && en.Contains(8) && en.Contains(26) && !en.Contains(44) && !en.Contains(32), "match 222 start (no draft block): fresh draft kept, enemies = Radiant: " + Join(en));
            Check((string)GetField(f, "_savedDraftMatchId") == "222", "draft of match 222 adopted matchId 222: " + GetField(f, "_savedDraftMatchId"));

            // ---------- 5) Ситуативные/контр-предметы меняются вместе с врагами нового матча ----------
            List<int> newEnemies = GetField(f, "_enemyHeroIds") as List<int>;
            SmartBuyResult sb = Call(f, "ComputeSmartBuy", m2) as SmartBuyResult;
            Check(sb != null && sb.ThreatLine.Contains("Lion") && sb.ThreatLine.Contains("Bounty Hunter") && !sb.ThreatLine.Contains("Huskar") && !sb.ThreatLine.Contains("Phantom Assassin"), "smart buy threats use only new match enemies: " + (sb != null ? sb.ThreatLine : "null"));
            List<int> allyIds = Call(f, "GetAllyHeroIds", m2) as List<int>;
            Check(allyIds != null && allyIds.Contains(44) && allyIds.Contains(32) && !allyIds.Contains(8) && !allyIds.Contains(26), "allies for team-gap analysis use our new team only: " + Join(allyIds));

            // ClearSavedDraft напрямую
            Call(f, "ClearSavedDraft");
            Check(((List<int>)GetField(f, "_savedDraftTeam2")).Count == 0 && ((List<int>)GetField(f, "_savedDraftTeam3")).Count == 0 && ((string)GetField(f, "_savedDraftMatchId")).Length == 0 && (int)GetField(f, "_savedDraftOwnHero") == 0 && (string)GetField(f, "_savedDraftMyTeam") == "" && (DateTime)GetField(f, "_savedDraftAtUtc") == DateTime.MinValue, "ClearSavedDraft resets teams, matchId, hero, side and timestamp");
        }
        finally
        {
            try { f.Close(); f.Dispose(); } catch { }
            try { if (backup != null) File.WriteAllBytes(settingsPath, backup); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { }
        }
        Console.WriteLine(_fail == 0 ? "ALL DRAFT STATE TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
