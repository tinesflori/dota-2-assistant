using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class V130Test
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string name) { return o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static object Call(object o, string name, params object[] args) { return o.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(o, args); }

    static GsiAbility Ab(string slot, string name, int level, double cd)
    {
        GsiAbility a = new GsiAbility();
        a.Slot = slot; a.Name = name; a.Level = level; a.Cooldown = cd; a.Passive = false;
        return a;
    }

    static GsiState InvokerState()
    {
        string json = "{\"provider\":{\"appid\":570},\"map\":{\"matchid\":\"777\",\"clock_time\":420,\"game_state\":\"DOTA_GAMERULES_STATE_GAME_IN_PROGRESS\",\"radiant_score\":0,\"dire_score\":0}," +
            "\"player\":{\"accountid\":\"1\",\"activity\":\"playing\",\"gold\":100,\"team_name\":\"radiant\"}," +
            "\"hero\":{\"id\":74,\"name\":\"npc_dota_hero_invoker\",\"level\":10,\"alive\":true,\"health\":1000,\"max_health\":1000}," +
            "\"abilities\":{\"ability0\":{\"name\":\"invoker_quas\",\"level\":4,\"passive\":false}," +
            "\"ability1\":{\"name\":\"invoker_wex\",\"level\":4,\"passive\":false}," +
            "\"ability2\":{\"name\":\"invoker_exort\",\"level\":4,\"passive\":false}," +
            "\"ability3\":{\"name\":\"invoker_invoke\",\"level\":1,\"cooldown\":0,\"passive\":false}," +
            "\"ability4\":{\"name\":\"invoker_cold_snap\",\"level\":0,\"cooldown\":12.5,\"passive\":false}," +
            "\"ability5\":{\"name\":\"invoker_empty2\",\"level\":0,\"cooldown\":0,\"passive\":false}}}";
        return GsiServer.Parse(json);
    }

    static MatchInfo Match(long id, DateTime start, int win, int gpm, int lh, int deaths, int durationSec, int xpm, int kills, int assists)
    {
        MatchInfo m = new MatchInfo();
        m.MatchId = id; m.HeroName = "Juggernaut"; m.StartLocal = start; m.Win = win > 0;
        m.Gpm = gpm; m.Xpm = xpm; m.LastHits = lh; m.Deaths = deaths; m.Duration = durationSec;
        m.Kills = kills; m.Assists = assists; m.Denies = 0; m.HeroDamage = 10000; m.TowerDamage = 1000;
        return m;
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();

        // 1) BuildProgress: прогресс к предмету и компоненты
        ItemInfo bf = OpenDota.FindItemByKey("bfury");
        Check(bf != null && bf.Cost == 3900, "items loaded: Battle Fury cost 3900");
        Dictionary<int, int> owned = new Dictionary<int, int>();
        owned[OpenDota.FindItemByKey("broadsword").Id] = 1;
        owned[OpenDota.FindItemByKey("quelling_blade").Id] = 1;
        BuildProgressInfo bp = BuildProgress.Compute(bf, owned, 500, 400, OpenDota.FindItemByKey);
        Check(bp.HasData && bp.TotalCost == 3900 && bp.HaveValue == 1100, "build progress: total 3900 / have 1100 (" + bp.HaveValue + "/" + bp.TotalCost + ")");
        Check(bp.Remaining == 2800 && bp.NeedAfterGold == 2300 && bp.EtaMin == 6 && bp.Percent == 28, "build progress: remaining 2800 / after gold 2300 / eta 6 / 28% (" + bp.Remaining + "/" + bp.NeedAfterGold + "/" + bp.EtaMin + "/" + bp.Percent + ")");
        Check(bp.Have.Count == 2 && bp.Missing.Count == 2, "build progress: 2 owned components + 2 missing (" + bp.Have.Count + "/" + bp.Missing.Count + ")");
        string pl = BuildProgress.ProgressLine(bp);
        Check(pl.Contains("Battle Fury") && pl.Contains("1100 / 3900") && pl.Contains("28%") && pl.Contains("осталось 2800") && pl.Contains("не хватает 2300") && pl.Contains("6 мин"), "progress line: " + pl);
        string cl = BuildProgress.ComponentsLine(bp);
        Check(cl.Contains("докупить") && cl.Contains("Ring of Health") && cl.Contains("Void Stone") && cl.Contains("уже есть") && cl.Contains("Broadsword") && cl.Contains("Quelling Blade"), "components line: " + cl);
        ItemInfo blink = OpenDota.FindItemByKey("blink");
        string blinkComp = BuildProgress.ComponentsLine(BuildProgress.Compute(blink, new Dictionary<int, int>(), 100, 400, OpenDota.FindItemByKey));
        Check(blinkComp.Length == 0, "single-item (no components) has empty components line");
        Check(BuildProgress.ShortStatus(bp).Contains("28%") && BuildProgress.ShortStatus(bp).Contains("2300"), "short status: " + BuildProgress.ShortStatus(bp));
        Check(BuildProgress.ShortProgressLine(bp).Contains("28%") && BuildProgress.ShortProgressLine(bp).Contains("2300"), "short overlay progress: " + BuildProgress.ShortProgressLine(bp));
        Dictionary<int, int> ownedFull = new Dictionary<int, int>();
        ownedFull[bf.Id] = 1;
        Check(!BuildProgress.Compute(bf, ownedFull, 0, 400, OpenDota.FindItemByKey).HasData, "owned root item -> no progress needed");

        // 2) MatchGoals: цели, оценка прошлых целей, недельная динамика, сохранение
        DateTime now = DateTime.Now;
        MatchInfo cur = Match(1001, now, 0, 350, 120, 8, 2400, 350, 3, 4); // 40 мин, 3 LH/мин, 2.0 смертей/10, GPM 350
        List<MatchInfo> recent = new List<MatchInfo>();
        recent.Add(cur);
        recent.Add(Match(1000, now.AddDays(-1), 1, 480, 220, 3, 2100, 450, 8, 10));
        recent.Add(Match(999, now.AddDays(-2), 1, 520, 200, 4, 2000, 480, 7, 9));
        recent.Add(Match(998, now.AddDays(-12), 1, 600, 240, 2, 1900, 500, 9, 9));
        List<MatchGoal> goals = MatchGoals.BuildGoals(cur, recent);
        bool hasGpm = false, hasDeath = false, hasLh = false;
        foreach (MatchGoal g in goals) { if (g.Metric == "gpm") hasGpm = true; if (g.Metric == "deaths10") hasDeath = true; if (g.Metric == "lhmin") hasLh = true; }
        Check(goals.Count >= 2 && goals.Count <= 3 && hasGpm && hasDeath && hasLh, "match goals: GPM + deaths + LH goals (" + goals.Count + ")");
        string gl = MatchGoals.GoalsLine(goals);
        Check(gl.Contains("Цели на следующую игру") && gl.Contains("GPM: ≥") && gl.Contains("Смерти: ≤"), "goals line: " + gl);
        string wl = MatchGoals.WeeklyLine(cur, recent);
        Check(wl.Contains("За 7 дней") && wl.Contains("матчей 3") && wl.Contains("винрейт 67%") && wl.Contains("к своему среднему") == false && wl.Contains("к среднему"), "weekly line: " + wl);
        string wo = MatchGoals.WeeklyOverview(recent);
        Check(wo.Contains("За 7 дней") && wo.Contains("матчей 3"), "weekly overview skips old match: " + wo);
        MatchGoal gGpm = new MatchGoal(); gGpm.Metric = "gpm"; gGpm.Target = 400;
        MatchGoal gDeath = new MatchGoal(); gDeath.Metric = "deaths10"; gDeath.Minimize = true; gDeath.Target = 1.5;
        MatchInfo good = Match(1002, now, 1, 420, 180, 7, 2400, 450, 8, 9); // 1.75 deaths/10
        Check(MatchGoals.Evaluate(gGpm, good).Done, "goal gpm 400 done on 420");
        Check(!MatchGoals.Evaluate(gDeath, good).Done, "goal deaths<=1.5 not done on 1.75");
        MatchInfo better = Match(1003, now, 1, 500, 200, 5, 2400, 450, 8, 9); // 1.25 deaths/10
        Check(MatchGoals.Evaluate(gDeath, better).Done, "goal deaths<=1.5 done on 1.25");
        string storeBackup = File.Exists(MatchGoals.StorePath) ? File.ReadAllText(MatchGoals.StorePath, Encoding.UTF8) : null;
        try
        {
            MatchGoals.SaveStore("1000", "Juggernaut", goals);
            MatchGoalsStore loaded = MatchGoals.LoadStore();
            Check(loaded != null && loaded.MatchId == "1000" && loaded.Goals.Count == goals.Count, "goals store roundtrip");
            List<MatchGoalResult> prevRes = MatchGoals.EvaluatePrevious(loaded, cur);
            Check(prevRes.Count == goals.Count && prevRes[0].Line.Contains("Цель прошлой игры"), "previous goals evaluated on next match: " + (prevRes.Count > 0 ? prevRes[0].Line : "none"));
            Check(MatchGoals.EvaluatePrevious(loaded, Match(1000, now, 0, 300, 100, 5, 1800, 300, 1, 1)).Count == 0, "same match id is not evaluated as next game");
        }
        finally
        {
            try { if (storeBackup != null) File.WriteAllText(MatchGoals.StorePath, storeBackup, new UTF8Encoding(false)); else if (File.Exists(MatchGoals.StorePath)) File.Delete(MatchGoals.StorePath); } catch { }
        }

        // 2b) Автоцели: 2 игры подряд с выполненной целью -> планка следующей цели поднимается на шаг
        MatchInfo win520 = Match(4001, now, 1, 520, 200, 3, 2400, 450, 8, 9);
        MatchInfo win500 = Match(4002, now, 1, 500, 190, 3, 2400, 450, 8, 9);
        MatchInfo lose350 = Match(4003, now, 0, 350, 120, 8, 2400, 350, 3, 4);
        MatchGoal hitGoal = new MatchGoal(); hitGoal.Metric = "gpm"; hitGoal.Target = 480; hitGoal.Text = "GPM: ≥ 480 (сейчас 520)";
        MatchGoalsStore streakStore = new MatchGoalsStore();
        MatchGoals.UpdateStreaks(streakStore, new List<MatchGoalResult> { MatchGoals.Evaluate(hitGoal, win520) });
        GoalStreak gs = null; foreach (GoalStreak x in streakStore.Streaks) if (x.Metric == "gpm") gs = x;
        Check(gs != null && gs.Streak == 1 && Math.Abs(gs.LastTarget - 480) < 0.01, "goal streak 1 after first completed game");
        MatchGoal nextGoal = new MatchGoal(); nextGoal.Metric = "gpm"; nextGoal.Target = 470; nextGoal.Text = "GPM: ≥ 470 (сейчас 460)";
        List<MatchGoal> nextGoals = new List<MatchGoal> { nextGoal };
        List<string> autoNotes; MatchGoals.ApplyAutoRaise(nextGoals, streakStore, out autoNotes);
        Check(nextGoal.Target == 470 && autoNotes.Count == 0, "no auto-raise after only 1 completed game");
        MatchGoal hitGoal2 = new MatchGoal(); hitGoal2.Metric = "gpm"; hitGoal2.Target = 470; hitGoal2.Text = "GPM: ≥ 470 (сейчас 500)";
        MatchGoals.UpdateStreaks(streakStore, new List<MatchGoalResult> { MatchGoals.Evaluate(hitGoal2, win500) });
        foreach (GoalStreak x in streakStore.Streaks) if (x.Metric == "gpm") gs = x;
        Check(gs != null && gs.Streak == 2, "goal streak 2 after two completed games in a row: " + (gs != null ? gs.Streak : -1));
        MatchGoal raiseGoal = new MatchGoal(); raiseGoal.Metric = "gpm"; raiseGoal.Target = 450; raiseGoal.Text = "GPM: ≥ 450 (сейчас 410)";
        nextGoals = new List<MatchGoal> { raiseGoal };
        MatchGoals.ApplyAutoRaise(nextGoals, streakStore, out autoNotes);
        Check(raiseGoal.Target == 490 && raiseGoal.Text.Contains("490") && autoNotes.Count == 1 && autoNotes[0].Contains("2 игры подряд") && autoNotes[0].Contains("490"), "auto-raise after 2-win streak: GPM target 450 -> 490, note: " + (autoNotes.Count > 0 ? autoNotes[0] : "none"));
        MatchGoals.UpdateStreaks(streakStore, new List<MatchGoalResult> { MatchGoals.Evaluate(hitGoal2, lose350) });
        foreach (GoalStreak x in streakStore.Streaks) if (x.Metric == "gpm") gs = x;
        Check(gs != null && gs.Streak == 0, "goal miss resets streak to 0");
        MatchGoal raiseAgain = new MatchGoal(); raiseAgain.Metric = "gpm"; raiseAgain.Target = 450; raiseAgain.Text = "GPM: ≥ 450";
        nextGoals = new List<MatchGoal> { raiseAgain };
        MatchGoals.ApplyAutoRaise(nextGoals, streakStore, out autoNotes);
        Check(raiseAgain.Target == 450 && autoNotes.Count == 0, "no auto-raise after streak reset");
        // смертельные цели (minimize) тоже поднимают планку: 1.5 -> 1.4 после 2 игр подряд
        MatchGoal dGoal = new MatchGoal(); dGoal.Metric = "deaths10"; dGoal.Minimize = true; dGoal.Target = 1.5; dGoal.Text = "Смерти: ≤ 1.5 на 10 мин (сейчас 1.0)";
        MatchGoalsStore dStore = new MatchGoalsStore();
        for (int k = 0; k < 2; k++)
        {
            MatchInfo goodD = Match(4010 + k, now, 1, 500, 200, 3, 2400, 450, 8, 9); // 1.25 deaths/10
            MatchGoals.UpdateStreaks(dStore, new List<MatchGoalResult> { MatchGoals.Evaluate(dGoal, goodD) });
        }
        MatchGoal dNext = new MatchGoal(); dNext.Metric = "deaths10"; dNext.Minimize = true; dNext.Target = 1.5; dNext.Text = "Смерти: ≤ 1.5 на 10 мин (сейчас 1.7)";
        nextGoals = new List<MatchGoal> { dNext };
        MatchGoals.ApplyAutoRaise(nextGoals, dStore, out autoNotes);
        Check(dNext.Target == 1.4 && dNext.Text.Contains("1.4") && autoNotes.Count == 1, "auto-raise deaths goal 1.5 -> 1.4 after 2-win streak: " + dNext.Target + " / " + (autoNotes.Count > 0 ? autoNotes[0] : ""));

        // 3) DraftAdvisor: угрозы, синергия, контр-пики, винрейт
        string threats = DraftAdvisor.ThreatsLine(new int[] { 32, 22 });
        Check(threats.Contains("Riki") && threats.Contains("Zeus") && threats.Contains("Опасаться"), "draft threats: " + threats);
        string syn = DraftAdvisor.SynergyLine(8, new int[] { 5, 2 });
        Check(syn.Contains("Союзники") && syn.Contains("Crystal Maiden") && syn.Contains("Axe") && syn.Contains("керри"), "draft synergy: " + syn);
        Dictionary<int, OpenDota.HeroPubStat> pub = new Dictionary<int, OpenDota.HeroPubStat>();
        foreach (int hid in new int[] { 2, 5, 8, 22, 32, 74 })
        {
            OpenDota.HeroPubStat ps = new OpenDota.HeroPubStat();
            ps.HeroId = hid; ps.WinRate = 50; ps.Picks = 10000;
            pub[hid] = ps;
        }
        pub[8].WinRate = 53;
        Dictionary<int, Dictionary<int, double>> em = new Dictionary<int, Dictionary<int, double>>();
        Dictionary<int, double> m32 = new Dictionary<int, double>(); m32[2] = 45; m32[5] = 52; m32[8] = 44;
        Dictionary<int, double> m22 = new Dictionary<int, double>(); m22[2] = 47; m22[5] = 50; m22[8] = 52;
        em[32] = m32; em[22] = m22;
        List<PickSuggestion> picks = DraftAdvisor.RankCounterPicks(8, new int[] { 7 }, new int[] { 32, 22 }, em, pub, 0, 3);
        Check(picks.Count == 2 && picks[0].HeroId == 2 && Math.Abs(picks[0].CounterWinRate - 54.0) < 0.01 && picks[1].HeroId == 5, "counter picks ranked by matchups: " + (picks.Count > 0 ? picks[0].Name + " " + picks[0].CounterWinRate.ToString("0.0") : "none"));
        Check(picks.Count == 2 && picks[0].Name != "Juggernaut" && picks[0].Name != "Riki" && picks[0].Name != "Zeus" && picks[0].Name != "Crystal Maiden", "draft heroes excluded from counter picks");
        string picksLine = DraftAdvisor.PicksLine(picks, false);
        Check(picksLine.Contains("Взять в ответ") && picksLine.Contains("Axe") && picksLine.Contains("винрейт 50%") && picksLine.Contains("против врагов 54%"), "picks line: " + picksLine);
        string ownLine = DraftAdvisor.OwnHeroLine(8, 1, new int[] { 32, 22 }, em, pub);
        Check(ownLine.Contains("Juggernaut") && ownLine.Contains("поз. 1") && ownLine.Contains("винрейт в пабе 53%") && ownLine.Contains("против врагов 52%"), "own hero line: " + ownLine);
        Check(DraftAdvisor.TypicalPosition(OpenDota.GetHeroesMeta()[2]) == 3 && DraftAdvisor.TypicalPosition(OpenDota.GetHeroesMeta()[5]) == 5 && DraftAdvisor.TypicalPosition(OpenDota.GetHeroesMeta()[8]) == 1, "draft typical positions by primary role");

        // 4) CaptureWatchdog rules
        Check(!CaptureWatchdogUtil.ShouldReinitOnForegroundReturn(1.5) && CaptureWatchdogUtil.ShouldReinitOnForegroundReturn(2.0) && CaptureWatchdogUtil.ShouldReinitOnForegroundReturn(15), "watchdog foreground return threshold 2s");
        Check(CaptureWatchdogUtil.IsUnhealthyGap(13, 0) && !CaptureWatchdogUtil.IsUnhealthyGap(5, 0) && CaptureWatchdogUtil.IsUnhealthyGap(1, 3), "watchdog unhealthy gap/fail streak rules");
        string dchg = CaptureWatchdogUtil.DisplayChangeLabel(new Rectangle(0, 0, 1920, 1080), new Rectangle(0, 0, 2560, 1440));
        Check(dchg.Contains("1920x1080") && dchg.Contains("2560x1440") && dchg.Contains("→"), "watchdog display change label: " + dchg);
        Check(CaptureWatchdogUtil.DisplayChangeLabel(new Rectangle(0, 0, 1920, 1080), new Rectangle(100, 0, 1920, 1080)).Contains("смещение"), "watchdog screen shift label");
        Check(CaptureWatchdogUtil.FormatLogLine(new DateTime(2026, 1, 2, 3, 4, 5), "смена разрешения").Contains("watchdog: смена разрешения"), "watchdog log line format");

        // 5) CrashRecovery rules
        DateTime utcNow = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        List<DateTime> times = new List<DateTime> { utcNow.AddMinutes(-1), utcNow.AddMinutes(-5), utcNow.AddMinutes(-25) };
        Check(CrashRecovery.CountRecentCrashes(times, utcNow, 10) == 2, "crash count in 10 minute window");
        Check(!CrashRecovery.ShouldUseSafeModeForRestart(1) && CrashRecovery.ShouldUseSafeModeForRestart(2), "safe mode after repeated crash (>=2)");
        string[] rArgs = CrashRecovery.BuildRestartArgs(true, true);
        Check(CrashRecovery.HasArg(rArgs, CrashRecovery.SafeModeArg) && CrashRecovery.HasArg(rArgs, CrashRecovery.AfterCrashArg), "restart args include --safe-mode and --after-crash");
        string[] rArgs2 = CrashRecovery.BuildRestartArgs(false, true);
        Check(CrashRecovery.HasArg(rArgs2, CrashRecovery.AfterCrashArg) && !CrashRecovery.HasArg(rArgs2, CrashRecovery.SafeModeArg), "normal restart args without --safe-mode");
        bool origSafe = CrashRecovery.SafeModeActive, origAfter = CrashRecovery.RestartedAfterCrash;
        CrashRecovery.Configure(new string[] { "--safe-mode", "--after-crash" });
        Check(CrashRecovery.SafeModeActive && CrashRecovery.RestartedAfterCrash, "Configure parses crash args");
        CrashRecovery.Configure(new string[0]);
        Check(!CrashRecovery.SafeModeActive && !CrashRecovery.RestartedAfterCrash, "Configure resets flags without args");
        CrashRecovery.SafeModeActive = origSafe; CrashRecovery.RestartedAfterCrash = origAfter;

        // 5b) CrashRecovery: реальный автоперезапуск (дочерний процесс Net8Tests.exe с флагами) + безопасный режим
        string crashEventsPath = CrashRecovery.CrashEventsPath;
        string errorLogPath = Path.Combine(AppPaths.Root, "error.log");
        bool hadCrashEvents = File.Exists(crashEventsPath);
        string crashEventsBackup = hadCrashEvents ? File.ReadAllText(crashEventsPath, Encoding.UTF8) : null;
        bool hadErrorLog = File.Exists(errorLogPath);
        string errorLogBackup = hadErrorLog ? File.ReadAllText(errorLogPath, Encoding.UTF8) : null;
        string markerDir = Path.Combine(Path.GetTempPath(), "da_crash_selftest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(markerDir);
        bool origSafeFlag = CrashRecovery.SafeModeActive;
        try
        {
            // Сценарий A: первый сбой (0 недавних событий) -> перезапуск в обычном режиме
            try { if (File.Exists(crashEventsPath)) File.Delete(crashEventsPath); } catch { }
            string marker1 = Path.Combine(markerDir, "marker1.txt");
            Environment.SetEnvironmentVariable("DA_CRASH_SELFTEST_MARKER", marker1);
            CrashRecovery.SafeModeActive = false;
            CrashRecovery.ResetHandlingForTests();
            bool restarted1 = CrashRecovery.HandleCrash(new Exception("selftest-normal"), "unit-test");
            DateTime until1 = DateTime.Now.AddSeconds(10);
            while (DateTime.Now < until1 && !File.Exists(marker1)) { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
            string m1 = File.Exists(marker1) ? File.ReadAllText(marker1, Encoding.UTF8) : "";
            Check(restarted1 && m1.Contains("safe=0") && m1.Contains("after=1"), "real restart after first crash: child process started normally (--after-crash): " + m1.Replace("\n", " | "));
            string log1 = File.Exists(errorLogPath) ? File.ReadAllText(errorLogPath, Encoding.UTF8) : "";
            Check(log1.Contains("Автоперезапуск после сбоя") && log1.Contains("unit-test"), "first crash logged and restart written to error.log");

            // Сценарий B: повторный сбой за 10 минут (1 недавнее событие + текущий) -> безопасный режим
            Directory.CreateDirectory(AppPaths.ReportsDir);
            File.WriteAllText(crashEventsPath, DateTime.UtcNow.AddMinutes(-1).ToString("o", System.Globalization.CultureInfo.InvariantCulture) + "|unit|seed\n", new UTF8Encoding(false));
            string marker2 = Path.Combine(markerDir, "marker2.txt");
            Environment.SetEnvironmentVariable("DA_CRASH_SELFTEST_MARKER", marker2);
            CrashRecovery.SafeModeActive = false;
            CrashRecovery.ResetHandlingForTests();
            bool restarted2 = CrashRecovery.HandleCrash(new Exception("selftest-repeat"), "unit-test");
            DateTime until2 = DateTime.Now.AddSeconds(10);
            while (DateTime.Now < until2 && !File.Exists(marker2)) { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
            string m2 = File.Exists(marker2) ? File.ReadAllText(marker2, Encoding.UTF8) : "";
            Check(restarted2 && m2.Contains("safe=1") && m2.Contains("after=1"), "repeated crash within 10 min restarts child in safe mode (--safe-mode): " + m2.Replace("\n", " | "));
            string log2 = File.Exists(errorLogPath) ? File.ReadAllText(errorLogPath, Encoding.UTF8) : "";
            Check(log2.Contains("Автоперезапуск в безопасном режиме"), "safe-mode restart written to error.log");

            // Сценарий C: сбой уже в безопасном режиме -> автоперезапуск остановлен (защита от цикла)
            string marker3 = Path.Combine(markerDir, "marker3.txt");
            Environment.SetEnvironmentVariable("DA_CRASH_SELFTEST_MARKER", marker3);
            CrashRecovery.SafeModeActive = true;
            CrashRecovery.ResetHandlingForTests();
            bool restarted3 = CrashRecovery.HandleCrash(new Exception("selftest-safe-crash"), "unit-test");
            System.Threading.Thread.Sleep(400);
            string log3 = File.Exists(errorLogPath) ? File.ReadAllText(errorLogPath, Encoding.UTF8) : "";
            Check(!restarted3 && !File.Exists(marker3) && log3.Contains("автоперезапуск остановлен"), "crash inside safe mode does not restart again (no loop) and logs it");
        }
        finally
        {
            Environment.SetEnvironmentVariable("DA_CRASH_SELFTEST_MARKER", null);
            CrashRecovery.SafeModeActive = origSafeFlag;
            CrashRecovery.ResetHandlingForTests();
            try { if (hadCrashEvents) File.WriteAllText(crashEventsPath, crashEventsBackup, new UTF8Encoding(false)); else if (File.Exists(crashEventsPath)) File.Delete(crashEventsPath); } catch { }
            try { if (hadErrorLog) File.WriteAllText(errorLogPath, errorLogBackup, new UTF8Encoding(false)); else if (File.Exists(errorLogPath)) File.Delete(errorLogPath); } catch { }
            try { if (Directory.Exists(markerDir)) Directory.Delete(markerDir, true); } catch { }
        }

        // 6) UpdateService: лёгкое обновление через DotaAssistant.exe
        string sampleExe = "{\"tag_name\":\"v9.9.9\",\"name\":\"v9.9.9\",\"body\":\"notes\",\"html_url\":\"https://github.com/tinesflori/dota-2-assistant/releases/tag/v9.9.9\",\"assets\":[" +
            "{\"name\":\"DotaAssistant_Setup.exe\",\"size\":190000000,\"browser_download_url\":\"https://example.com/DotaAssistant_Setup.exe\"}," +
            "{\"name\":\"DotaAssistant.exe\",\"size\":64000000,\"browser_download_url\":\"https://example.com/DotaAssistant.exe\"}]}";
        ReleaseInfo rel = UpdateService.ParseLatest(sampleExe);
        Check(rel != null && rel.ExeAsset != null && rel.ExeAsset.Name == "DotaAssistant.exe" && rel.ExeAsset.Size == 64000000 && rel.SetupAsset != null, "ParseLatest picks DotaAssistant.exe asset + Setup fallback");
        Check(UpdateService.CanUseExeUpdate(rel), "CanUseExeUpdate true when exe asset present");
        string sampleSetupOnly = "{\"tag_name\":\"v9.9.8\",\"assets\":[{\"name\":\"DotaAssistant_Setup.exe\",\"size\":190000000,\"browser_download_url\":\"https://example.com/DotaAssistant_Setup.exe\"}]}";
        ReleaseInfo rel2 = UpdateService.ParseLatest(sampleSetupOnly);
        Check(rel2 != null && rel2.ExeAsset == null && !UpdateService.CanUseExeUpdate(rel2), "CanUseExeUpdate false without exe asset (fallback to setup)");
        string applyArgs = UpdateService.BuildApplyUpdateArgs(4321, @"C:\Games\DotaAssistant\DotaAssistant.exe");
        Check(applyArgs.Contains("--apply-update") && applyArgs.Contains("4321") && applyArgs.Contains("DotaAssistant.exe"), "BuildApplyUpdateArgs: " + applyArgs);
        string[] tokens = new string[] { "--apply-update", "4321", @"C:\Games\DotaAssistant\DotaAssistant.exe" };
        int waitPid; string targetExe;
        Check(UpdateService.TryParseApplyUpdateArgs(tokens, out waitPid, out targetExe) && waitPid == 4321 && targetExe == @"C:\Games\DotaAssistant\DotaAssistant.exe", "TryParseApplyUpdateArgs parses pid + target");
        Check(!UpdateService.TryParseApplyUpdateArgs(new string[] { "--demo" }, out waitPid, out targetExe), "TryParseApplyUpdateArgs ignores normal args");
        Check(!UpdateService.TryParseApplyUpdateArgs(new string[] { "--apply-update", "x", "y" }, out waitPid, out targetExe), "TryParseApplyUpdateArgs rejects bad pid");
        ReleaseInfo fakeRel = new ReleaseInfo();
        fakeRel.Tag = "v0.0.0-cancel-test";
        UpdateAsset fakeExe = new UpdateAsset(); fakeExe.Name = UpdateService.ExeAssetName; fakeExe.Url = "https://example.com/DotaAssistant.exe"; fakeExe.Size = 64 * 1024 * 1024;
        fakeRel.ExeAsset = fakeExe;
        string derr;
        string dpath = UpdateService.DownloadExeFile(fakeRel, null, delegate { return true; }, out derr);
        Check(dpath == null && derr.Contains("отменена"), "DownloadExeFile cancellation: " + derr);

        // 6) UpdateService: SHA-256, автообновление и «Что нового»
        string shaText = "# comment\n" + new string('a', 64) + "  *DotaAssistant.exe\n" + new string('0', 64) + "  DotaAssistant_Setup.exe\r\nbadline\n";
        Dictionary<string, string> csMap = UpdateService.ParseChecksums(shaText);
        Check(csMap.Count == 2 && csMap["DotaAssistant.exe"] == new string('a', 64) && csMap["DotaAssistant_Setup.exe"] == new string('0', 64), "ParseChecksums parses SHA256SUMS.txt (comments, *, CRLF)");
        string tmpShaFile = Path.Combine(Path.GetTempPath(), "da_sha_test_" + Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllText(tmpShaFile, "hello dota assistant", new UTF8Encoding(false));
        string realHash = UpdateService.ComputeSha256Hex(tmpShaFile);
        Check(realHash.Length == 64 && UpdateService.VerifyFileSha256(tmpShaFile, realHash) && UpdateService.VerifyFileSha256(tmpShaFile, realHash.ToUpperInvariant()), "ComputeSha256Hex + VerifyFileSha256 (case-insensitive)");
        Check(!UpdateService.VerifyFileSha256(tmpShaFile, new string('f', 64)), "VerifyFileSha256 rejects wrong hash");
        Dictionary<string, string> goodCs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        goodCs["DotaAssistant.exe"] = realHash;
        Dictionary<string, string> badCs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        badCs["DotaAssistant.exe"] = new string('f', 64);
        string csErr;
        Check(UpdateService.VerifyDownloadedChecksum(tmpShaFile, "DotaAssistant.exe", goodCs, out csErr), "VerifyDownloadedChecksum accepts matching hash");
        Check(!UpdateService.VerifyDownloadedChecksum(tmpShaFile, "DotaAssistant.exe", badCs, out csErr) && csErr.Contains("не совпадает"), "VerifyDownloadedChecksum rejects mismatched hash: " + csErr);
        try { File.Delete(tmpShaFile); } catch { }
        string sampleCs = "{\"tag_name\":\"v9.9.9\",\"assets\":[{\"name\":\"DotaAssistant.exe\",\"size\":64000000,\"browser_download_url\":\"https://example.com/DotaAssistant.exe\"},{\"name\":\"SHA256SUMS.txt\",\"size\":200,\"browser_download_url\":\"https://example.com/SHA256SUMS.txt\"}]}";
        ReleaseInfo relCs = UpdateService.ParseLatest(sampleCs);
        Check(relCs != null && relCs.ChecksumsAsset != null && relCs.ChecksumsAsset.Url.EndsWith("SHA256SUMS.txt"), "ParseLatest picks SHA256SUMS.txt asset");
        Check(UpdateService.ShouldAutoApply(true, false, true, "v9.9.9", false, "") && !UpdateService.ShouldAutoApply(false, false, true, "v9.9.9", false, ""), "auto-update applies only when enabled and update available");
        Check(!UpdateService.ShouldAutoApply(true, true, true, "v9.9.9", false, "") && !UpdateService.ShouldAutoApply(true, false, true, "v9.9.9", true, ""), "auto-update skipped in demo mode and while Dota 2 is running");
        Check(!UpdateService.ShouldAutoApply(true, false, true, "v9.9.9", false, "v9.9.9") && !UpdateService.ShouldAutoApply(true, false, false, "v9.9.9", false, ""), "auto-update not repeated for same tag / when no update");

        // 6b) Draft assistant integration: текст совета по драфту и контекст на вкладке «Что делать?»
        string sp2 = AppPaths.SettingsFile;
        string settingsBackup2 = File.Exists(sp2) ? File.ReadAllText(sp2, Encoding.UTF8) : null;
        MainForm fDraft = new MainForm(true);
        IntPtr hDraft = fDraft.Handle;
        try
        {
            FieldInfo gsiF = typeof(MainForm).GetField("_gsi", BindingFlags.NonPublic | BindingFlags.Instance);
            if (gsiF != null) gsiF.SetValue(fDraft, null);
            FieldInfo demoF = typeof(MainForm).GetField("_demoState", BindingFlags.NonPublic | BindingFlags.Instance);
            if (demoF != null) demoF.SetValue(fDraft, null);
            AppSettings sd = GetField(fDraft, "_settings") as AppSettings;
            sd.PreferredPosition = 3;
            FieldInfo pubF = typeof(MainForm).GetField("_draftPubStats", BindingFlags.NonPublic | BindingFlags.Instance);
            if (pubF != null) pubF.SetValue(fDraft, pub);
            FieldInfo emF = typeof(MainForm).GetField("_draftEnemyMatchups", BindingFlags.NonPublic | BindingFlags.Instance);
            Dictionary<int, Dictionary<int, double>> intEm = emF != null ? emF.GetValue(fDraft) as Dictionary<int, Dictionary<int, double>> : null;
            if (intEm != null)
            {
                foreach (KeyValuePair<int, Dictionary<int, double>> kv in em) intEm[kv.Key] = kv.Value;
            }
            GsiState ds = new GsiState();
            ds.Activity = "playing";
            ds.GameState = "DOTA_GAMERULES_STATE_HERO_SELECTION";
            ds.HeroId = 8; ds.TeamName = "radiant"; ds.MatchId = "777";
            ds.DraftTeam2 = new List<int> { 8, 5 };
            ds.DraftTeam3 = new List<int> { 32, 22, 74 };
            MethodInfo updDraft = typeof(MainForm).GetMethod("UpdateDraftAssistant", BindingFlags.NonPublic | BindingFlags.Instance);
            updDraft.Invoke(fDraft, new object[] { ds });
            DateTime until = DateTime.Now.AddSeconds(3);
            while (DateTime.Now < until)
            {
                Application.DoEvents();
                bool busy = (bool)GetField(fDraft, "_draftAdviceBusy");
                if (!busy) break;
                System.Threading.Thread.Sleep(30);
            }
            Application.DoEvents();
            string dtxt = GetField(fDraft, "_draftAdviceText") as string;
            Check(!string.IsNullOrEmpty(dtxt) && dtxt.Contains("Опасаться") && dtxt.Contains("Riki") && dtxt.Contains("Zeus"), "draft assistant threats text: " + (dtxt ?? "").Split('\n')[0]);
            Check(dtxt != null && dtxt.Contains("Взять в ответ") && dtxt.Contains("Axe"), "draft assistant counter pick text");
            Check(dtxt != null && dtxt.Contains("Союзники") && dtxt.Contains("Crystal Maiden") && dtxt.Contains("Твой герой: Juggernaut"), "draft assistant synergy/own hero text");
            Call(fDraft, "UpdateAdviceContext", ds);
            Label ctx = GetField(fDraft, "lblAdviceContext") as Label;
            Check(ctx != null && ctx.Text.Contains("Опасаться") && ctx.Text.Contains("Взять в ответ"), "draft advice shown in advice context label");
        }
        finally
        {
            try { fDraft.Close(); fDraft.Dispose(); } catch { }
            if (settingsBackup2 != null) { try { File.WriteAllText(sp2, settingsBackup2, new UTF8Encoding(false)); } catch { } }
        }

        // 7) Invoker: старая панель КД по умолчанию + переключение вида
        AppSettings defs = new AppSettings();
        Check(defs.InvokerPanelStyle == "classic", "default Invoker panel style is classic (old CD panel): " + defs.InvokerPanelStyle);
        string settingsPath = AppPaths.SettingsFile;
        byte[] backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        try
        {
            FieldInfo gsiField = typeof(MainForm).GetField("_gsi", BindingFlags.NonPublic | BindingFlags.Instance);
            if (gsiField != null) gsiField.SetValue(f, null);
            FieldInfo demoField = typeof(MainForm).GetField("_demoState", BindingFlags.NonPublic | BindingFlags.Instance);
            if (demoField != null) demoField.SetValue(f, null);
            AppSettings s = GetField(f, "_settings") as AppSettings;
            s.InvokerCooldownPanelEnabled = true;
            s.InvokerPanelStyle = "classic";
            s.EnemyCooldownPanelEnabled = false;
            s.InvokerCooldownUseCustomPos = false;
            s.InvokerComboPosition = "top-center";
            GsiState invSt = InvokerState();
            Call(f, "UpdateInvokerCooldownPanel", invSt);
            Application.DoEvents();
            CooldownForm classic = GetField(f, "_invokerClassicForm") as CooldownForm;
            InvokerComboForm combo = GetField(f, "_invokerForm") as InvokerComboForm;
            Check(classic != null && classic.Visible && (combo == null || !combo.Visible), "Invoker classic CD panel visible by default");
            if (classic != null)
            {
                Check(classic.Title.Contains("INVOKER") && classic.RowCount > 0, "classic Invoker panel header/rows: " + classic.Title + " rows=" + classic.RowCount);
            }
            ToolStripMenuItem trayStyle = GetField(f, "_trayInvokerStyleItem") as ToolStripMenuItem;
            Check(trayStyle != null && trayStyle.Text.Contains("старая"), "tray style switch item exists: " + (trayStyle != null ? trayStyle.Text : "null"));
            Call(f, "ToggleInvokerPanelStyle");
            Call(f, "UpdateInvokerCooldownPanel", invSt);
            Application.DoEvents();
            combo = GetField(f, "_invokerForm") as InvokerComboForm;
            classic = GetField(f, "_invokerClassicForm") as CooldownForm;
            Check(s.InvokerPanelStyle == "combo" && combo != null && combo.Visible && (classic == null || !classic.Visible), "toggle switches Invoker panel to combo style");
            Call(f, "ToggleInvokerPanelStyle");
            Call(f, "UpdateInvokerCooldownPanel", invSt);
            Application.DoEvents();
            classic = GetField(f, "_invokerClassicForm") as CooldownForm;
            combo = GetField(f, "_invokerForm") as InvokerComboForm;
            Check(s.InvokerPanelStyle == "classic" && classic != null && classic.Visible && (combo == null || !combo.Visible), "toggle switches Invoker panel back to classic style");
            // не Invoker — панель скрыта
            GsiState jug = new GsiState();
            jug.Activity = "playing"; jug.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS"; jug.HeroId = 8; jug.ClockTime = 300; jug.MatchId = "555";
            Call(f, "UpdateInvokerCooldownPanel", jug);
            Application.DoEvents();
            Check(classic != null && !classic.Visible, "classic Invoker panel hides for non-Invoker hero");
        }
        finally
        {
            try { f.Close(); f.Dispose(); } catch { }
            if (backup != null) { try { File.WriteAllBytes(settingsPath, backup); } catch { } }
        }

        Console.WriteLine(_fail == 0 ? "ALL V130 TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
