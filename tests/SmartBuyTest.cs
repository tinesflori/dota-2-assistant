using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class SmartBuyTest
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
        return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args);
    }
    static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        foreach (string d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }
    static void DeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }
    static bool HasTopKey(SmartBuyResult r, string key)
    {
        if (r == null) return false;
        foreach (BuyPriority p in r.Priorities) if (string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
    static BuildItem MkItem(string key, string phaseId, int phaseOrder)
    {
        ItemInfo info = OpenDota.FindItemByKey(key);
        BuildItem b = new BuildItem();
        b.ItemId = info.Id; b.Key = info.Key; b.Name = info.Name; b.Cost = info.Cost; b.Count = 1;
        b.PhaseId = phaseId; b.Phase = BuildStore.PhaseName(phaseId); b.PhaseOrder = phaseOrder; b.Frequency = "часто";
        OpenDota.SetTargetTiming(b);
        return b;
    }
    static GsiState MakePlaying(string matchId, int clock, int gold, int gpm, int radiant, int dire, int hero)
    {
        GsiState st = new GsiState();
        st.Activity = "playing"; st.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS"; st.MatchId = matchId; st.HeroId = hero;
        st.ClockTime = clock; st.Gold = gold; st.Gpm = gpm; st.Xpm = gpm; st.RadiantScore = radiant; st.DireScore = dire;
        st.TeamName = "radiant"; st.HeroAlive = true; st.HeroMaxHealth = 1000; st.HeroHealth = 900; st.LastHits = (int)(clock / 60.0 * 5);
        return st;
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();

        string learnDir = AppPaths.LearningDir;
        string backupDir = Path.Combine(Path.GetTempPath(), "da_learning_backup_" + Guid.NewGuid().ToString("N"));
        bool hadLearning = Directory.Exists(learnDir);
        if (hadLearning) { try { CopyDir(learnDir, backupDir); DeleteDir(learnDir); } catch { } }

        try
        {
            // ---------- 1) Настройки ----------
            AppSettings defs = new AppSettings();
            Check(defs.SmartBuyEnabled, "default SmartBuyEnabled = true");
            Check(defs.LastHitLearningEnabled, "default LastHitLearningEnabled = true");
            string settingsPath = AppPaths.SettingsFile;
            byte[] backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
            try
            {
                File.WriteAllText(settingsPath, "{\"IntervalSeconds\":8,\"BuildSource\":\"opendota\"}", new UTF8Encoding(false));
                AppSettings old = AppSettings.Load();
                Check(old.SmartBuyEnabled && old.LastHitLearningEnabled, "legacy settings.json without new flags: smart buy + learning default on");
            }
            finally { try { if (backup != null) File.WriteAllBytes(settingsPath, backup); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { } }

            // ---------- 2) Угрозы и приоритеты против врагов ----------
            SmartBuyContext c = new SmartBuyContext();
            c.HeroId = 8; c.Position = 1;
            c.EnemyHeroIds = new List<int> { 22, 32, 44, 59, 25 }; // Zeus, Riki, PA, Huskar, Lina
            SmartBuyResult r = SmartBuy.Analyze(c);
            Console.WriteLine("--- threats ---\n" + r.ThreatLine);
            Check(r.ThreatLine.Contains("магия — Zeus, Lina") || (r.ThreatLine.Contains("магия") && r.ThreatLine.Contains("Zeus") && r.ThreatLine.Contains("Lina")), "threats: magic includes Zeus and Lina");
            Check(r.ThreatLine.Contains("невидимость — Riki"), "threats: invis Riki");
            Check(r.ThreatLine.Contains("физ. урон — Phantom Assassin"), "threats: phys PA");
            Check(r.ThreatLine.Contains("лечение — Huskar"), "threats: heal Huskar");
            Check(r.ThreatLine.Contains("уклонение — Phantom Assassin"), "threats: evasion PA");
            Console.WriteLine("--- priorities (no build) ---");
            foreach (BuyPriority p in r.Priorities) Console.WriteLine("  " + p.Score.ToString("0.0") + " | " + SmartBuy.PriorityLine(p, 1));
            Check(r.Priorities.Count == 3 && r.Priorities[0].Key == "black_king_bar", "top priority vs Zeus+Lina+PA+Riki+Huskar is BKB: " + (r.Priorities.Count > 0 ? r.Priorities[0].Key : "none"));
            Check(r.Priorities[0].Reason.Contains("Zeus") && r.Priorities[0].Reason.Contains("Lina"), "BKB reason names Zeus and Lina: " + r.Priorities[0].Reason);
            Check(r.OverlayLine.StartsWith("🧠 Сейчас: Black King Bar"), "overlay line: " + r.OverlayLine);
            Check(r.Lines.Contains("Приоритет сейчас:"), "lines include priority header");
            // одиночные угрозы дают свой ключевой контр-предмет в топе
            SmartBuyContext one = new SmartBuyContext(); one.HeroId = 8; one.Position = 1;
            one.EnemyHeroIds = new List<int> { 59 }; // Huskar
            Check(HasTopKey(SmartBuy.Analyze(one), "spirit_vessel"), "Huskar alone -> Spirit Vessel in top-3");
            one.EnemyHeroIds = new List<int> { 44 }; // PA
            Check(HasTopKey(SmartBuy.Analyze(one), "monkey_king_bar") || HasTopKey(SmartBuy.Analyze(one), "ghost") || HasTopKey(SmartBuy.Analyze(one), "heavens_halberd"), "PA alone -> MKB/Ghost/Halberd in top-3");
            one.EnemyHeroIds = new List<int> { 32 }; // Riki
            Check(HasTopKey(SmartBuy.Analyze(one), "ward_sentry") || HasTopKey(SmartBuy.Analyze(one), "dust"), "Riki alone -> Sentry/Dust in top-3");

            // ---------- 3) Темп: позади — защитные/контр-предметы, впереди — темповые ----------
            List<BuildItem> greedyPlan = new List<BuildItem> { MkItem("greater_crit", "late", 3) }; // Daedalus — дорогой «жадный» предмет
            SmartBuyContext even = new SmartBuyContext();
            even.HeroId = 8; even.Position = 1; even.InGame = true; even.ClockSeconds = 20 * 60; even.Gold = 500; even.Gpm = 450;
            even.RadiantScore = 10; even.DireScore = 10; even.TeamName = "radiant";
            even.EnemyHeroIds = new List<int> { 44 };
            even.BuildItems = greedyPlan;
            SmartBuyResult re = SmartBuy.Analyze(even);
            Check(re.TempoLabel == "ровно" && re.Priorities[0].Key == "greater_crit" && re.Priorities[0].FromBuild, "even game: greedy build item Daedalus stays #1: " + re.Priorities[0].Key);

            SmartBuyContext behind = new SmartBuyContext();
            behind.HeroId = 8; behind.Position = 1; behind.InGame = true; behind.ClockSeconds = 20 * 60; behind.Gold = 500; behind.Gpm = 450;
            behind.RadiantScore = 4; behind.DireScore = 14; behind.TeamName = "radiant";
            behind.EnemyHeroIds = new List<int> { 44 };
            behind.BuildItems = greedyPlan;
            SmartBuyResult rb = SmartBuy.Analyze(behind);
            Console.WriteLine("--- behind (4:14) ---\n" + string.Join("\n", rb.Lines.ToArray()));
            Check(rb.Behind && rb.TempoLine.Contains("позади") && rb.TempoLine.Contains("4:14"), "behind tempo detected: " + rb.TempoLine);
            Check(rb.Priorities[0].Key == "monkey_king_bar" || rb.Priorities[0].Key == "ghost" || rb.Priorities[0].Key == "heavens_halberd", "behind: defensive counter vs PA outranks greedy Daedalus: " + rb.Priorities[0].Key);
            Check(!rb.Priorities[0].FromBuild && rb.Priorities[0].Reason.Contains("Phantom Assassin"), "behind top is counter with reason vs PA: " + rb.Priorities[0].Reason);
            Check(!HasTopKey(rb, "greater_crit"), "behind: greedy Daedalus drops out of top-3");

            List<BuildItem> desoPlan = new List<BuildItem> { MkItem("desolator", "mid", 2) };
            SmartBuyContext ahead = new SmartBuyContext();
            ahead.HeroId = 8; ahead.Position = 1; ahead.InGame = true; ahead.ClockSeconds = 20 * 60; ahead.Gold = 500; ahead.Gpm = 500;
            ahead.RadiantScore = 20; ahead.DireScore = 8; ahead.TeamName = "radiant";
            ahead.BuildItems = desoPlan;
            SmartBuyResult ra = SmartBuy.Analyze(ahead);
            SmartBuyContext evenDeso = new SmartBuyContext();
            evenDeso.HeroId = 8; evenDeso.Position = 1; evenDeso.InGame = true; evenDeso.ClockSeconds = 20 * 60; evenDeso.Gold = 500; evenDeso.Gpm = 500;
            evenDeso.RadiantScore = 10; evenDeso.DireScore = 10; evenDeso.TeamName = "radiant";
            evenDeso.BuildItems = desoPlan;
            SmartBuyResult rEvenDeso = SmartBuy.Analyze(evenDeso);
            Check(ra.Ahead && ra.TempoLine.Contains("впереди") && ra.Priorities[0].Key == "desolator", "ahead: Desolator stays #1: " + ra.TempoLine);
            Check(ra.Priorities[0].Score > rEvenDeso.Priorities[0].Score + 0.5, "ahead: tempo item score boosted (" + rEvenDeso.Priorities[0].Score.ToString("0.0") + " -> " + ra.Priorities[0].Score.ToString("0.0") + ")");

            // низкий GPM на 10+ минуте тоже считается «позади»
            SmartBuyContext lowFarm = new SmartBuyContext();
            lowFarm.HeroId = 8; lowFarm.Position = 1; lowFarm.InGame = true; lowFarm.ClockSeconds = 12 * 60; lowFarm.Gpm = 250; lowFarm.RadiantScore = 3; lowFarm.DireScore = 3; lowFarm.TeamName = "radiant";
            SmartBuyResult rl = SmartBuy.Analyze(lowFarm);
            Check(rl.Behind && rl.TempoLine.Contains("GPM 250"), "low GPM behind detection: " + rl.TempoLine);

            // ---------- 4) Aghanim's Shard: закрыт до 15:00 ----------
            List<BuildItem> shardPlan = new List<BuildItem> { MkItem("aghanims_shard", "mid", 2), MkItem("black_king_bar", "mid", 2) };
            SmartBuyContext sc = new SmartBuyContext();
            sc.HeroId = 8; sc.Position = 1; sc.InGame = true; sc.ClockSeconds = 8 * 60; sc.Gold = 1400; sc.Gpm = 400; sc.TeamName = "radiant";
            sc.BuildItems = shardPlan;
            SmartBuyResult rs8 = SmartBuy.Analyze(sc);
            bool hasShard8 = false;
            foreach (BuyPriority p in rs8.Priorities) if (p.Key == "aghanims_shard") hasShard8 = true;
            Check(!hasShard8 && rs8.Priorities[0].Key == "black_king_bar", "8:00: locked Shard is not a priority; BKB is next: " + rs8.Priorities[0].Key);
            string lines8 = string.Join("\n", rs8.Lines.ToArray());
            Check(!lines8.Contains("можно покупать") && !lines8.Contains("~8 мин"), "8:00 smart lines never say 'можно покупать' or '~8 мин'");
            sc.ClockSeconds = 15 * 60;
            SmartBuyResult rs15 = SmartBuy.Analyze(sc);
            Check(rs15.Priorities[0].Key == "aghanims_shard" && rs15.Priorities[0].Status.Contains("золота хватает"), "15:00: unlocked Shard is #1 and affordable: " + SmartBuy.PriorityLine(rs15.Priorities[0], 1));
            string lines15 = string.Join("\n", rs15.Lines.ToArray());
            Check(!lines15.Contains("появится в магазине"), "15:00 smart lines do not claim shop lock");

            // ---------- 5) Чего не хватает своей команде ----------
            SmartBuyContext tg = new SmartBuyContext();
            tg.HeroId = 8; tg.Position = 1; tg.EnemyHeroIds = new List<int> { 32 }; tg.AllyHeroIds = new List<int> { 8, 44 };
            SmartBuyResult rt = SmartBuy.Analyze(tg);
            Console.WriteLine("TEAM1: " + rt.TeamGapLine);
            Check(rt.TeamGapLine.Contains("контроля") && rt.TeamGapLine.Contains("сейва") && rt.TeamGapLine.Contains("детекта") && rt.TeamGapLine.Contains("Riki"), "team gaps without control/save/detect vs Riki");
            tg.AllyHeroIds = new List<int> { 8, 26, 50 }; // Juggernaut + Lion + Dazzle
            rt = SmartBuy.Analyze(tg);
            Console.WriteLine("TEAM2: " + rt.TeamGapLine);
            Check(rt.TeamGapLine.Contains("детекта") && !rt.TeamGapLine.Contains("контроля") && !rt.TeamGapLine.Contains("сейва"), "team with Lion+Dazzle only lacks detect: " + rt.TeamGapLine);
            tg.AllyHeroIds = new List<int> { 8, 26, 50, 62 }; // + Bounty Hunter
            rt = SmartBuy.Analyze(tg);
            Console.WriteLine("TEAM3: " + rt.TeamGapLine);
            Check(rt.TeamGapLine.Contains("закрыты"), "team with control/save/detect has no gaps: " + rt.TeamGapLine);
            SmartBuyContext solo = new SmartBuyContext();
            solo.HeroId = 8; solo.Position = 1; solo.EnemyHeroIds = new List<int> { 32 };
            SmartBuyResult rsolo = SmartBuy.Analyze(solo);
            Check(rsolo.TeamGapLine.Length == 0, "no team gap claims without draft allies");

            // ---------- 6) Золото: хватает / не хватает ----------
            BuildItem blink = MkItem("blink", "mid", 2);
            SmartBuyContext gc = new SmartBuyContext();
            gc.HeroId = 8; gc.Position = 1; gc.InGame = true; gc.ClockSeconds = 10 * 60; gc.Gpm = 400; gc.TeamName = "radiant";
            gc.Gold = blink.Cost - 250; gc.BuildItems = new List<BuildItem> { blink };
            SmartBuyResult rg = SmartBuy.Analyze(gc);
            Console.WriteLine("GOLD1: " + SmartBuy.PriorityLine(rg.Priorities[0], 1));
            Check(rg.Priorities[0].Key == "blink" && rg.Priorities[0].Status.Contains("не хватает 250 зол.") && rg.Priorities[0].Status.Contains("мин при твоём GPM"), "gold status: short by 250: " + rg.Priorities[0].Status);
            gc.Gold = blink.Cost;
            rg = SmartBuy.Analyze(gc);
            Check(rg.Priorities[0].Status.Contains("золота хватает — бери при первой возможности"), "gold status: enough to buy: " + rg.Priorities[0].Status);

            // ---------- 7) Личная история покупок (обучается по матчам) ----------
            BuyHistory.Clear();
            int mantaId = OpenDota.FindItemByKey("manta").Id;
            BuyHistory.NotePurchase("m1", 8, 1, mantaId, "manta", "Manta Style", 24 * 60 + 10, true);
            BuyHistory.NotePurchase("m1", 8, 1, mantaId, "manta", "Manta Style", 25 * 60, true); // повтор игнорируется
            BuyHistory.NotePurchase("m1", 8, 1, 1, "blink", "Blink Dagger", 15 * 60, true);
            BuyHistory.FinalizeCurrent("m1", "radiant", "radiant", 2400, 8, 2, 10, 220, 520);
            BuyHistory.NotePurchase("m2", 8, 1, mantaId, "manta", "Manta Style", 23 * 60 + 50, true);
            BuyHistory.FinalizeCurrent("m2", "", "radiant", 1900, 3, 6, 4, 150, 380);
            Check(File.Exists(BuyHistory.FilePath) && BuyHistory.FilePath.EndsWith(Path.Combine("learning", "buy_history.json")), "buy history saved locally: " + BuyHistory.FilePath);
            Check(BuyHistory.SetResult("m2", false, 1900, 3, 6, 4, 150, 380), "OpenDota result applied to match m2");
            BuyHistory.ResetCache();
            PurchaseStats ps = BuyHistory.GetStats(8, 1);
            Check(ps.Matches == 2 && ps.Wins == 1 && ps.Losses == 1 && ps.WinRatePercent == 50, "history stats: 2 matches, 1-1, 50%: " + ps.Matches + " " + ps.Wins + "-" + ps.Losses);
            ItemPersonalStat ms = ps.Find(mantaId);
            Check(ms != null && ms.Bought == 2 && Math.Abs(ms.AvgMin - 24.0) < 0.05 && ms.Decided == 2 && ms.WinRatePercent == 50, "item Manta: bought 2, avg 24:00, WR 50%: " + (ms != null ? ms.AvgMin.ToString("0.00") : "null"));

            SmartBuyContext pc = new SmartBuyContext();
            pc.HeroId = 8; pc.Position = 1; pc.BuildItems = new List<BuildItem> { MkItem("manta", "mid", 2) }; pc.Personal = ps;
            SmartBuyResult rp = SmartBuy.Analyze(pc);
            Console.WriteLine("PERSONAL PRIORITY: " + SmartBuy.PriorityLine(rp.Priorities[0], 1));
            Check(rp.Priorities[0].Key == "manta" && rp.Priorities[0].TimingNote.Contains("обычно берёшь на 24:00") && rp.Priorities[0].TimingNote.Contains("цель ~22 мин") && rp.Priorities[0].TimingNote.Contains("винрейт 50% (1–1)"), "personal timing in priority: " + rp.Priorities[0].TimingNote);
            Check(rp.PersonalLines.Count >= 2 && rp.PersonalLines[0].Contains("2 матча") && rp.PersonalLines[0].Contains("побед 50% (1–1)") && rp.PersonalLines[1].Contains("Manta Style") && rp.PersonalLines[1].Contains("24:00"), "personal summary lines: " + string.Join(" | ", rp.PersonalLines.ToArray()));

            BuyHistory.Clear();
            Check(!File.Exists(BuyHistory.FilePath) && BuyHistory.GetStats(8, 1).Matches == 0, "clear removes history file and stats");

            // ---------- 8) MainForm: вкладка билда, локальный совет, оверлей, тренер ----------
            byte[] backup2 = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
            MainForm f = new MainForm(true);
            IntPtr h = f.Handle;
            try
            {
                try { System.Windows.Forms.Timer lt = GetField(f, "_liveTimer") as System.Windows.Forms.Timer; if (lt != null) lt.Stop(); } catch { }
                try { System.Windows.Forms.Timer mt = GetField(f, "_minimapTimer") as System.Windows.Forms.Timer; if (mt != null) mt.Stop(); } catch { }
                AppSettings fs = GetField(f, "_settings") as AppSettings;
                fs.SmartBuyEnabled = true;
                TextBox advice = GetField(f, "txtBuildAdvice") as TextBox;
                Check(GetField(f, "_traySmartBuyItem") != null, "tray has smart-buy toggle item");
                List<BuildItem> plan = new List<BuildItem> { MkItem("manta", "mid", 2), MkItem("black_king_bar", "mid", 2) };
                SetField(f, "_buildItems", plan);
                SetField(f, "_buildHeroId", 8);
                SetField(f, "_buildPosition", 1);
                SetField(f, "_buildSourceUsed", "opendota");
                SetField(f, "_buildExtras", new HeroBuildExtras());
                SetField(f, "_buildSituational", new List<SituationalItem>());
                SetField(f, "_buildArtifacts", new List<HeroArtifactPick>());
                SetField(f, "_enemyHeroIds", new List<int> { 22, 32, 44, 59 });
                Call(f, "UpdateFarmAdvice", new object[] { null });
                string adv = advice.Text;
                Check(adv.Contains("Умный закуп") && adv.Contains("Угрозы врагов") && adv.Contains("Приоритет сейчас") && adv.Contains("Black King Bar") && adv.Contains("BKB от магии"), "build tab shows smart buy block with threats and priorities");
                Check(adv.Contains("Личная статистика появится после матчей с GSI"), "build tab hints how personal stats are collected");

                GsiState st = MakePlaying("888", 20 * 60, 1500, 330, 4, 14, 8);
                Call(f, "UpdateFarmAdvice", new object[] { st });
                adv = advice.Text;
                Console.WriteLine("--- in-game advice (first 1400) ---\n" + (adv.Length > 1400 ? adv.Substring(0, 1400) : adv));
                Check(adv.Contains("Темп: вы позади") && adv.Contains("Ghost Scepter") && adv.Contains("золота хватает — бери при первой возможности"), "in-game behind advice: tempo, Ghost Scepter affordable");
                string loc = (string)Call(f, "BuildLocalAdvice", st, "Что купить дальше?");
                Check(loc.Contains("Умный закуп: сейчас в приоритете «Black King Bar»") && loc.Contains("BKB"), "local advice includes smart buy top priority: " + (loc.Length > 400 ? loc.Substring(0, 400) : loc));
                SmartBuyResult ovr = (SmartBuyResult)Call(f, "ComputeSmartBuy", st);
                Check(ovr != null && ovr.OverlayLine.StartsWith("🧠 Сейчас: Black King Bar"), "overlay smart line: " + (ovr != null ? ovr.OverlayLine : "null"));

                // Тренер: золота хватает на важный контр-предмет (Sentry Ward против Riki) — одноразовая подсказка.
                Call(f, "ResetCoachForNewMatch");
                SetField(f, "_buildItems", new List<BuildItem>());
                SetField(f, "_enemyHeroIds", new List<int> { 32 });
                GsiState sc2 = MakePlaying("999", 12 * 60, 100, 400, 10, 10, 8);
                GsiItem tp = new GsiItem(); tp.Id = 46; tp.Key = "tpscroll"; tp.Slot = "Слот 1"; sc2.Items.Add(tp);
                Call(f, "EvaluateCoachEvents", sc2);
                string ev = (string)GetField(f, "_lastEventText");
                Console.WriteLine("COACH EV: " + ev);
                Check(ev.Contains("Хватает золота на Sentry Ward") && ev.Contains("Покупай!"), "coach announces affordable key counter item: " + ev);
                SetField(f, "_lastEventText", "");
                Call(f, "EvaluateCoachEvents", sc2);
                ev = (string)GetField(f, "_lastEventText");
                Check(string.IsNullOrEmpty(ev), "coach does not repeat the same smart-buy announcement: " + ev);

                // Выключенный умный закуп не добавляет блок
                SetField(f, "_buildItems", plan);
                SetField(f, "_enemyHeroIds", new List<int> { 22, 32, 44, 59 });
                fs.SmartBuyEnabled = false;
                Call(f, "UpdateFarmAdvice", new object[] { st });
                adv = advice.Text;
                Check(adv.Length > 0 && !adv.Contains("Умный закуп"), "disabled smart buy hides the block");
                fs.SmartBuyEnabled = true;
            }
            finally
            {
                try { f.Close(); f.Dispose(); } catch { }
                try { if (backup2 != null) File.WriteAllBytes(settingsPath, backup2); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { }
            }
        }
        finally
        {
            try { BuyHistory.ResetCache(); } catch { }
            try { DeleteDir(learnDir); } catch { }
            if (hadLearning) { try { CopyDir(backupDir, learnDir); } catch { } try { DeleteDir(backupDir); } catch { } }
        }

        Console.WriteLine(_fail == 0 ? "ALL SMART BUY TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
