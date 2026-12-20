using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class BuildFeatureTest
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

    static bool HasSuggestion(List<CounterSuggestion> list, string key)
    {
        foreach (CounterSuggestion s in list) if (string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();

        // ---------- 1) Настройки ----------
        AppSettings defs = new AppSettings();
        Check(defs.BuildSource == "opendota", "default BuildSource = opendota");
        Check(defs.OverlayShowCounters, "default OverlayShowCounters = true");

        // ---------- 2) Контр-предметы против врагов (патч 7.42) ----------
        List<int> enemies = new List<int> { 22, 32, 44, 59 }; // Zeus, Riki, Phantom Assassin, Huskar
        List<CounterSuggestion> sug = CounterItems.Suggest(enemies, 1, null);
        Console.WriteLine("--- counters core (Zeus, Riki, PA, Huskar) ---");
        foreach (CounterSuggestion s in sug) Console.WriteLine("  " + s.Score.ToString("0.0") + " | " + s.ShortLine);
        Check(sug.Count >= 5, "counter suggestions produced: " + sug.Count);
        Check(HasSuggestion(sug, "black_king_bar"), "BKB suggested vs Zeus magic");
        Check(HasSuggestion(sug, "monkey_king_bar"), "MKB suggested vs PA evasion (7.42)");
        Check(HasSuggestion(sug, "ward_sentry") || HasSuggestion(sug, "dust"), "Sentry/Dust suggested vs Riki invis");
        Check(HasSuggestion(sug, "spirit_vessel"), "Spirit Vessel suggested vs Huskar heal");
        Check(!HasSuggestion(sug, "bloodthorn"), "Bloodthorn NOT suggested as evasion counter (7.42 removed pierce)");
        CounterSuggestion bkb = null; foreach (CounterSuggestion s in sug) if (s.Key == "black_king_bar") bkb = s;
        Check(bkb != null && bkb.Against.Contains("Zeus"), "BKB suggestion names Zeus as target: " + (bkb != null ? bkb.Against : ""));

        // поддержка: приоритет дешёвым саппорт-предметам, без дорогих кор-предметов наверху
        List<CounterSuggestion> sup = CounterItems.Suggest(enemies, 5, null);
        Console.WriteLine("--- counters support pos5 ---");
        foreach (CounterSuggestion s in sup) Console.WriteLine("  " + s.Score.ToString("0.0") + " | " + s.Name);
        Check(sup.Count > 0 && sup[0].Cost <= 3000, "support top counter is affordable: " + (sup.Count > 0 ? sup[0].Name + " " + sup[0].Cost : "none"));
        Check(HasSuggestion(sup, "ward_sentry") || HasSuggestion(sup, "dust") || HasSuggestion(sup, "glimmer_cape"), "support gets detection/glimmer suggestions");

        // уже купленное скрывается
        ItemInfo bkbInfo = OpenDota.FindItemByKey("black_king_bar");
        List<CounterSuggestion> owned = CounterItems.Suggest(enemies, 1, delegate(int id) { return id == bkbInfo.Id; });
        Check(!HasSuggestion(owned, "black_king_bar"), "owned BKB hidden from counter suggestions");

        // предметы текущего патча в кэше
        ItemInfo wraps = OpenDota.FindItemByKey("consecrated_wraps");
        ItemInfo halberd = OpenDota.FindItemByKey("heavens_halberd");
        ItemInfo abyssal = OpenDota.FindItemByKey("abyssal_blade");
        ItemInfo bloodthorn = OpenDota.FindItemByKey("bloodthorn");
        Check(wraps != null && wraps.Cost == 2600, "7.42 item Consecrated Wraps in cache (2600)");
        Check(halberd != null && halberd.Cost == 2400, "7.42 Heaven's Halberd cost 2400 in cache");
        Check(abyssal != null && Array.IndexOf(abyssal.Components, "dragon_lance") >= 0, "7.42 Abyssal Blade recipe via Dragon Lance in cache");
        Check(bloodthorn != null && Array.IndexOf(bloodthorn.Components, "oblivion_staff") >= 0, "7.42 Bloodthorn recipe via Oblivion Staff in cache");

        // ---------- 3) Парсинг Dotabuff (сохранённые образцы) ----------
        string html = File.ReadAllText(@"C:\Temp\opencode\db_builds.html", Encoding.UTF8);
        DotabuffHeroData dbData = DotabuffSource.ParseBuildsHtml(html);
        Check(dbData.SkillPicks.Count >= 16, "Dotabuff HTML: skill picks parsed: " + dbData.SkillPicks.Count);
        Check(dbData.Talents.Count == 4, "Dotabuff HTML: 4 talent tiers parsed: " + dbData.Talents.Count);
        bool hasLvl1 = false, hasR6 = false, hasTalent10 = false;
        foreach (DbSkillPick p in dbData.SkillPicks)
        {
            if (p.Level == 1 && p.Name == "Blade Fury" && p.Key == "Q") hasLvl1 = true;
            if (p.Level == 6 && p.Name == "Omnislash") hasR6 = true;
            if (p.Level == 10 && p.IsTalent) hasTalent10 = true;
        }
        Check(hasLvl1, "Dotabuff HTML: level 1 = Blade Fury (Q)");
        Check(hasR6, "Dotabuff HTML: level 6 = Omnislash (R)");
        Check(hasTalent10, "Dotabuff HTML: level 10 is a talent");
        foreach (DbTalentTier t in dbData.Talents)
        {
            Check(t.Level == 10 || t.Level == 15 || t.Level == 20 || t.Level == 25, "talent tier level valid: " + t.Level);
            Check(t.Options.Count == 2 && t.Options[0].Name.Length > 2 && t.Options[1].Name.Length > 2, "tier " + t.Level + " has 2 named options");
            Check(t.Options[0].PickRate > 0 && t.Options[1].PickRate > 0 && t.Options[0].WinRate > 0, "tier " + t.Level + " has pick/win rates");
        }
        HeroBuildExtras dbEx = DotabuffSource.ToExtras(dbData);
        Check(dbEx.Source == "Dotabuff" && dbEx.Steps.Count == 18, "Dotabuff extras: 18 skill steps");
        Check(dbEx.Talents.Count == 4 && dbEx.HasSkills, "Dotabuff extras: talents and skills");
        int talentSteps = 0; foreach (SkillBuildStep st in dbEx.Steps) if (st.IsTalent) talentSteps++;
        Check(talentSteps >= 2, "Dotabuff extras: talent steps in level sequence: " + talentSteps);

        string itemsMd = File.ReadAllText(@"C:\Temp\opencode\db_items.md", Encoding.UTF8);
        List<DotabuffItemStat> stats = DotabuffSource.ParseItemsMarkdown(itemsMd);
        Check(stats.Count >= 200, "Dotabuff items markdown parsed rows: " + stats.Count);
        bool hasBf = false, hasTreads = false;
        foreach (DotabuffItemStat s in stats)
        {
            if (s.Name == "Battle Fury" && s.Matches == 1315449) hasBf = true;
            if (s.Name == "Power Treads" && s.WinRate > 49.0 && s.WinRate < 49.5) hasTreads = true;
        }
        Check(hasBf, "Dotabuff items: Battle Fury 1,315,449 matches");
        Check(hasTreads, "Dotabuff items: Power Treads ~49.38% win rate");

        dbData.Items = stats;
        string perr;
        List<BuildItem> dbPlan = DotabuffSource.BuildPlan(8, 1, dbData, out perr);
        int startCnt = 0, mainCnt = 0, earlyCnt = 0, midCnt = 0, lateCnt = 0;
        bool boots = false, hasBF = false, hasManta = false, hasTreadsPlan = false, bootDup = false;
        HashSet<string> bootLines = new HashSet<string>();
        foreach (BuildItem b in dbPlan)
        {
            if (b.PhaseOrder == 0) startCnt++;
            else
            {
                mainCnt++;
                if (b.PhaseOrder == 1) earlyCnt++;
                else if (b.PhaseOrder == 2) midCnt++;
                else if (b.PhaseOrder == 3) lateCnt++;
                if (b.Key == "bfury" || b.Key == "battle_fury") hasBF = true;
                if (b.Key == "manta") hasManta = true;
                if (b.Key == "power_treads") hasTreadsPlan = true;
                int line = OpenDota.BootLineKey(b.Key);
                if (line >= 2) { if (!bootLines.Add(line.ToString())) bootDup = true; }
                if (b.TargetMin <= 0) perr += " (no target for " + b.Key + ")";
                if (b.Count != 1) perr += " (count for " + b.Key + ")";
            }
        }
        Console.WriteLine("Dotabuff plan: start=" + startCnt + " main=" + mainCnt + " early=" + earlyCnt + " mid=" + midCnt + " late=" + lateCnt + " err=" + perr);
        foreach (BuildItem b in dbPlan) Console.WriteLine("  " + b.Phase + " | " + b.Name + " | " + b.Cost + " | " + b.Frequency + " | " + b.TargetLabel);
        Check(startCnt >= 3, "Dotabuff plan has start-buy: " + startCnt);
        Check(mainCnt >= 6, "Dotabuff plan has main items: " + mainCnt);
        Check(earlyCnt > 0 && midCnt > 0 && lateCnt > 0, "Dotabuff plan spans early/mid/late");
        Check(hasBF && hasManta && hasTreadsPlan, "Dotabuff plan includes Battle Fury, Manta Style, Power Treads");
        Check(!bootDup, "Dotabuff plan has only one boot line");
        // Aghanim's Shard появляется в магазине только с 15:00 — не должен советоваться на ~8 минуте и в ранней фазе
        foreach (BuildItem b in dbPlan)
        {
            if (b.Key == "aghanims_shard")
                Check(b.PhaseOrder == 2 && b.TargetMin >= 15.0 && b.TargetLabel == "~15 мин", "Dotabuff plan: Aghanim's Shard in mid phase ~15 min: " + b.Phase + " | " + b.TargetLabel);
        }
        BuildItem shardTiming = new BuildItem();
        shardTiming.Key = "aghanims_shard"; shardTiming.Name = "Aghanim's Shard"; shardTiming.Cost = 1400; shardTiming.PhaseOrder = 2;
        OpenDota.SetTargetTiming(shardTiming);
        Check(OpenDota.PhaseOrderForItem("aghanims_shard", 1400) == 2 && OpenDota.PhaseOrderForItem("item_aghanims_shard", 1400) == 2 && OpenDota.PhaseOrderForItem("power_treads", 1400) == 1, "phase order: Aghanim's Shard is mid, regular 1400g item is early");
        Check(Math.Abs(shardTiming.TargetMin - (12.0 + 1400.0 / 450.0)) < 0.01 && shardTiming.TargetLabel == "~15 мин", "Aghanim's Shard target timing ~15 min: " + shardTiming.TargetLabel + " (" + shardTiming.TargetMin.ToString("0.00") + ")");
        BuildItem shardEarly = new BuildItem();
        shardEarly.Key = "aghanims_shard"; shardEarly.Name = "Aghanim's Shard"; shardEarly.Cost = 1400; shardEarly.PhaseOrder = 1;
        OpenDota.SetTargetTiming(shardEarly);
        Check(shardEarly.TargetMin >= 15.0 && shardEarly.TargetLabel == "~15 мин", "Aghanim's Shard timing is clamped to 15:00 even in early/custom phase: " + shardEarly.TargetMin.ToString("0.00") + " -> " + shardEarly.TargetLabel);
        double shardUnlock;
        Check(OpenDota.IsItemLockedNow(shardTiming, 8 * 60, out shardUnlock) && Math.Abs(shardUnlock - 15.0) < 0.001 && OpenDota.FormatShopMinute(shardUnlock) == "15:00", "Aghanim's Shard shop lock active at 8:00 desk with unlock 15:00");
        Check(!OpenDota.IsItemLockedNow(shardTiming, 15 * 60, out shardUnlock), "Aghanim's Shard shop lock cleared at 15:00");
        Check(!OpenDota.IsItemLockedNow(new BuildItem { Key = "power_treads", Cost = 1400, PhaseOrder = 1 }, 8 * 60, out shardUnlock), "regular items are not shop-locked");

        // «По ситуации»: остаток таблицы Dotabuff (иногда покупаемые предметы), без дублей основного плана
        List<SituationalItem> sitDb = new List<SituationalItem>();
        SituationalItems.CollectDotabuff(dbData, 1, dbPlan, 6, sitDb);
        bool sitHasKeyItem = false, sitOverlapsMain = false;
        HashSet<int> mainIds = new HashSet<int>();
        foreach (BuildItem b in dbPlan) mainIds.Add(b.ItemId);
        foreach (SituationalItem si in sitDb)
        {
            if (si.Name == "Swift Blink" || si.Name == "Abyssal Blade" || si.Name == "Eye of Skadi") sitHasKeyItem = true;
            if (mainIds.Contains(si.ItemId)) sitOverlapsMain = true;
        }
        Console.WriteLine("situational Dotabuff (" + sitDb.Count + "): " + SituationalItems.OverlayLine(sitDb, 10));
        Check(sitDb.Count >= 3 && sitHasKeyItem, "Dotabuff situational items include sometimes-bought luxury (Swift Blink/Abyssal/Skadi): " + sitDb.Count);
        Check(!sitOverlapsMain, "Dotabuff situational items do not duplicate main plan");
        bool sitRaw = false; foreach (SituationalItem si in sitDb) { ItemInfo ii = OpenDota.FindItemByKey(si.Key); if (ii != null && !BuildSanitizer.IsMainCandidate(ii)) sitRaw = true; }
        Check(!sitRaw, "Dotabuff situational items are complete items only (no raw components)");

        // ---------- 3b) Артефакты (нейтральные предметы) и чары 7.42 ----------
        Check(HeroArtifacts.TotalArtifacts == 48 && HeroArtifacts.TotalEnchantments == 19, "artifacts catalog: 48 artifacts / 19 enchantments: " + HeroArtifacts.TotalArtifacts + "/" + HeroArtifacts.TotalEnchantments);
        bool artTiersOk = true;
        for (int tier = 1; tier <= 4; tier++)
        {
            List<string> keys = HeroArtifacts.ArtifactKeysForTier(tier);
            if (keys.Count != 12) artTiersOk = false;
            int[] poolCounts = new int[5];
            foreach (string k in keys) { int pool = HeroArtifacts.PoolOfArtifact(k); if (pool >= 1 && pool <= 4) poolCounts[pool]++; else artTiersOk = false; ItemInfo ii = OpenDota.FindItemByKey(k); if (ii == null) artTiersOk = false; }
            for (int p = 1; p <= 4; p++) if (poolCounts[p] != 3) artTiersOk = false;
            if (HeroArtifacts.EnchantmentKeysForTier(tier).Count == 0) artTiersOk = false;
        }
        Check(artTiersOk, "artifacts 7.42: 4 tiers × 12 (4 pools × 3) and tier enchantments, all keys exist in items cache");
        List<HeroArtifactPick> fbCarry = HeroArtifacts.Recommend(8, null, 1, null);
        bool fbOk = fbCarry != null && fbCarry.Count == 4;
        if (fbOk)
        {
            for (int i = 0; i < 4; i++)
            {
                HeroArtifactPick ap = fbCarry[i];
                if (ap.Tier != i + 1 || ap.UnlockMinute != HeroArtifacts.TierUnlockMinutes[i] || !HeroArtifacts.IsArtifactKey(ap.ArtifactKey) || HeroArtifacts.TierOfArtifact(ap.ArtifactKey) != i + 1 || string.IsNullOrEmpty(ap.ArtifactName) || string.IsNullOrEmpty(ap.EnchantmentName) || ap.ArtifactFromStats) fbOk = false;
            }
        }
        Check(fbOk && fbCarry[0].ArtifactKey == "possessed_mask" && fbCarry[1].ArtifactKey == "imp_claw" && fbCarry[2].ArtifactKey == "serrated_shiv" && fbCarry[3].ArtifactKey == "divine_regalia", "fallback artifact picks by role pos 1 carry: " + (fbCarry != null ? fbCarry[0].ArtifactKey + "," + fbCarry[1].ArtifactKey + "," + fbCarry[2].ArtifactKey + "," + fbCarry[3].ArtifactKey : "null"));
        List<HeroArtifactPick> fbSupp = HeroArtifacts.Recommend(5, null, 5, null);
        Check(fbSupp != null && fbSupp.Count == 4 && fbSupp[0].ArtifactKey == "ash_legion_shield" && fbSupp[1].ArtifactKey == "safety_bubble" && fbSupp[2].ArtifactKey == "dandelion_amulet" && fbSupp[3].ArtifactKey == "minotaur_horn" && fbSupp[0].EnchantmentKey == "enhancement_quickened", "fallback artifact picks by role pos 5 support: " + (fbSupp != null ? fbSupp[0].ArtifactKey + "," + fbSupp[1].ArtifactKey + "," + fbSupp[2].ArtifactKey + "," + fbSupp[3].ArtifactKey + " ench=" + fbSupp[0].EnchantmentKey : "null"));
        Check(HeroArtifacts.TierForClock(0) == 1 && HeroArtifacts.TierForClock(15 * 60) == 2 && HeroArtifacts.TierForClock(30 * 60) == 3 && HeroArtifacts.TierForClock(50 * 60) == 4 && HeroArtifacts.OverlayCurrentLine(fbCarry, 20 * 60).Contains("Нейтралка T2") && HeroArtifacts.OverlayCurrentLine(fbCarry, 20 * 60).Contains("Imp Claw"), "artifact tier by clock and overlay line: " + HeroArtifacts.OverlayCurrentLine(fbCarry, 20 * 60));
        HeroArtifactPick testPick = new HeroArtifactPick(); testPick.Tier = 2; testPick.UnlockMinute = 15; testPick.ArtifactKey = "imp_claw"; testPick.ArtifactName = "Imp Claw"; testPick.EnchantmentKey = "enhancement_quickened"; testPick.EnchantmentName = "Quickened"; testPick.ArtifactMatches = 12345; testPick.ArtifactFromStats = true;
        string testPickLine = HeroArtifacts.PickLine(testPick);
        Check(testPickLine.Contains("Imp Claw") && testPickLine.Contains("Quickened") && testPickLine.Contains("Dotabuff") && testPickLine.Contains("матчей"), "artifact pick line formatting: " + testPickLine);

        // ---------- 4) Живая загрузка Dotabuff и OpenDota ----------
        HeroInfo hero;
        string lerr;
        HeroBuildData dbLive = HeroBuildService.Load(8, 1, "dotabuff", false, out hero, out lerr);
        int liveMain = 0, liveStart = 0;
        foreach (BuildItem b in dbLive.Items) { if (b.PhaseOrder == 0) liveStart++; else liveMain++; }
        Console.WriteLine("dotabuff live: source=" + dbLive.Source + " start=" + liveStart + " main=" + liveMain + " skills=" + dbLive.Extras.Steps.Count + " talents=" + dbLive.Extras.Talents.Count + " note=" + dbLive.Note + " err=" + lerr);
        Check(liveStart > 0 && liveMain > 0, "live Dotabuff load returned items: start=" + liveStart + " main=" + liveMain + " src=" + dbLive.Source);
        Check(dbLive.Extras.HasSkills, "live Dotabuff load returned skill build/talents");
        Check(dbLive.Situational.Count > 0, "live Dotabuff load returned situational items: " + dbLive.Situational.Count + " -> " + SituationalItems.OverlayLine(dbLive.Situational, 6));
        Check(dbLive.Artifacts != null && dbLive.Artifacts.Count == 4, "live Dotabuff load returned 4 artifact tier picks: " + (dbLive.Artifacts != null ? dbLive.Artifacts.Count : -1));
        if (dbLive.Artifacts != null && dbLive.Artifacts.Count == 4)
        {
            bool artLiveOk = true; string artLiveDbg = "";
            foreach (HeroArtifactPick ap in dbLive.Artifacts)
            {
                if (ap == null || !HeroArtifacts.IsArtifactKey(ap.ArtifactKey) || HeroArtifacts.TierOfArtifact(ap.ArtifactKey) != ap.Tier || string.IsNullOrEmpty(ap.ArtifactName) || string.IsNullOrEmpty(ap.EnchantmentName)) artLiveOk = false;
                artLiveDbg += ap.Tier + ":" + ap.ArtifactName + "/" + ap.EnchantmentName + (ap.ArtifactFromStats ? "(стат)" : "(база)") + " ";
            }
            Check(artLiveOk, "live Dotabuff artifact picks valid for all 4 tiers: " + artLiveDbg);
        }

        HeroInfo hero2;
        string oerr;
        HeroBuildData od = HeroBuildService.Load(8, 1, "opendota", false, out hero2, out oerr);
        int odMain = 0; foreach (BuildItem b in od.Items) if (b.PhaseOrder > 0) odMain++;
        Console.WriteLine("opendota live: source=" + od.Source + " main=" + odMain + " skills=" + od.Extras.Steps.Count + " talents=" + od.Extras.Talents.Count + " note=" + od.Extras.Note + " err=" + oerr);
        Check(od.Source == "opendota" && odMain > 0, "live OpenDota load returned main items: " + odMain);
        Check(od.Extras.Talents.Count == 4, "live OpenDota extras: 4 talent tiers");
        bool odTalentNames = true; foreach (TalentTier t in od.Extras.Talents) if (t.Left.Name.Length < 2 || t.Right.Name.Length < 2) odTalentNames = false;
        Check(odTalentNames, "live OpenDota extras: talent names filled");
        Check(od.Extras.Steps.Count >= 10, "live OpenDota extras: skill steps from explorer: " + od.Extras.Steps.Count);
        bool odBlessing = false; foreach (SituationalItem si in od.Situational) if (si.Name != null && si.Name.IndexOf("Blessing", StringComparison.OrdinalIgnoreCase) >= 0) odBlessing = true;
        Check(od.Situational.Count > 0 && !odBlessing, "live OpenDota load returned situational items without consumables: " + od.Situational.Count + " -> " + SituationalItems.OverlayLine(od.Situational, 6));
        Check(od.Artifacts != null && od.Artifacts.Count == 4, "live OpenDota load returned 4 artifact tier picks: " + (od.Artifacts != null ? od.Artifacts.Count : -1));

        // ---------- 5) Оверлей: отдельная ветка контр-предметов ----------
        OverlayForm ov = new OverlayForm();
        ov.StartPosition = FormStartPosition.Manual;
        ov.Location = new Point(-4000, -4000);
        ov.Show();
        Application.DoEvents();
        ov.ApplySettings(1f, 86, true, false, true);
        int baseH = ov.Height;
        ov.SetContent("Juggernaut · ур. 8", "", "stats", "next", "components", "tips", Color.Green);
        ov.SetCounters("🛡 Контр-предметы против врагов (Zeus, Riki):", "Black King Bar (BKB) · Sentry Ward (детект) · Monkey King Bar (MKB)");
        Application.DoEvents();
        int withCntH = ov.Height;
        Label lblCnt = GetField(ov, "lblCounters") as Label;
        Label lblCntTitle = GetField(ov, "lblCountersTitle") as Label;
        Check(ov.HasCounters && ov.CountersText.Contains("Black King Bar"), "overlay stores counters text");
        Check(lblCnt != null && lblCnt.Visible && lblCntTitle != null && lblCntTitle.Visible, "overlay counter labels visible");
        Check(withCntH > baseH, "overlay grows for counter branch: " + baseH + " -> " + withCntH);
        ov.ApplySettings(1f, 86, true, true, true); // compact "build only" still shows counter branch
        Application.DoEvents();
        Check(lblCnt.Visible && ov.Height >= 100, "compact build-only overlay shows counter branch (h=" + ov.Height + ")");
        ov.ApplySettings(1f, 86, true, false, false); // branch disabled in settings
        Application.DoEvents();
        Check(!lblCnt.Visible && !lblCntTitle.Visible, "overlay hides counter branch when disabled");
        ov.ApplySettings(1f, 86, true, false, true);
        ov.SetCounters("", "");
        Application.DoEvents();
        Check(!ov.HasCounters && ov.Height == baseH, "overlay returns to base height without counters: " + ov.Height + " vs " + baseH);
        ov.Close(); ov.Dispose();

        // ---------- 6) SettingsForm: новые опции и размер окна ----------
        string settingsPath = AppPaths.SettingsFile;
        byte[] backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        try
        {
            AppSettings s0 = new AppSettings();
            SettingsForm sf = new SettingsForm(s0);
            sf.StartPosition = FormStartPosition.Manual;
            sf.Location = new Point(-4000, -4000);
            sf.Show();
            Application.DoEvents();
            Check(sf.ClientSize.Width == 620 && sf.ClientSize.Height == 760, "SettingsForm compact size after AI removal: " + sf.ClientSize);
            ComboBox cbo = GetField(sf, "cboBuildSource") as ComboBox;
            CheckBox chkCnt = GetField(sf, "chkOverlayCounters") as CheckBox;
            Check(cbo != null && cbo.Items.Count == 2 && cbo.SelectedIndex == 0, "SettingsForm has build source combo (OpenDota default)");
            Check(chkCnt != null && chkCnt.Checked, "SettingsForm has counter branch checkbox (on)");
            cbo.SelectedIndex = 1; chkCnt.Checked = false;
            sf.GetType().GetMethod("ApplyTo", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(sf, new object[] { s0 });
            s0.Save();
            AppSettings loaded = AppSettings.Load();
            Check(loaded.BuildSource == "dotabuff" && !loaded.OverlayShowCounters, "settings round-trip: " + loaded.BuildSource + " counters=" + loaded.OverlayShowCounters);
            // нижняя кнопка «Сохранить» должна быть внутри клиентской области
            Button btnOk = null;
            foreach (Control c in sf.Controls[0].Controls) { Button b = c as Button; if (b != null && b.Text == "Сохранить") btnOk = b; }
            if (btnOk == null)
            {
                foreach (Control c in sf.Controls[0].Controls)
                {
                    FlowLayoutPanel fl = c as FlowLayoutPanel;
                    if (fl == null) continue;
                    foreach (Control cc in fl.Controls) { Button b = cc as Button; if (b != null && b.Text == "Сохранить") btnOk = b; }
                }
            }
            bool fits = false; string bounds = "btnOk null";
            if (btnOk != null)
            {
                Point pt = sf.PointToClient(btnOk.PointToScreen(new Point(0, btnOk.Height)));
                bounds = "btnOk bottom=" + pt.Y + " clientH=" + sf.ClientSize.Height;
                fits = pt.Y <= sf.ClientSize.Height + 1 && pt.Y > 0;
            }
            Check(fits, "SettingsForm save button fits inside window: " + bounds);
            sf.Close(); sf.Dispose();
        }
        finally
        {
            try { if (backup != null) File.WriteAllBytes(settingsPath, backup); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { }
        }

        // ---------- 7) MainForm: вкладка билда, источник, скиллы, контр-предметы ----------
        byte[] backup2 = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        try
        {
            try { System.Windows.Forms.Timer lt = GetField(f, "_liveTimer") as System.Windows.Forms.Timer; if (lt != null) lt.Stop(); } catch { }
            try { System.Windows.Forms.Timer mt = GetField(f, "_minimapTimer") as System.Windows.Forms.Timer; if (mt != null) mt.Stop(); } catch { }
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-4000, -4000);
            f.Show();
            Application.DoEvents();
            ModernTabControl mtabs = GetField(f, "tabs") as ModernTabControl;
            TabPage tabBuild = GetField(f, "_tabBuild") as TabPage;
            if (mtabs != null && tabBuild != null) { mtabs.SelectedTab = tabBuild; Application.DoEvents(); }
            try { System.Windows.Forms.Timer lt = GetField(f, "_liveTimer") as System.Windows.Forms.Timer; if (lt != null) lt.Stop(); } catch { }
            try { System.Windows.Forms.Timer mt = GetField(f, "_minimapTimer") as System.Windows.Forms.Timer; if (mt != null) mt.Stop(); } catch { }
            ComboBox cboSrc = GetField(f, "cboBuildSource") as ComboBox;
            TextBox advice = GetField(f, "txtBuildAdvice") as TextBox;
            Check(cboSrc != null && cboSrc.Items.Count == 2, "MainForm build source combo exists");
            Check(GetField(f, "txtSkillBuild") == null && GetField(f, "txtCounterItems") == null && GetField(f, "btnSubAdvice") == null, "no nested second tab row (unified build view)");
            Check(advice != null && advice.Visible && advice.Width > 300 && advice.Height > 150, "unified build text area visible with usable size: " + (advice != null ? advice.Size.ToString() : "null"));
            // единый текст: план покупок + скилл-билд/таланты + контр-предметы, без переключения под-вкладок
            HeroBuildExtras ex = new HeroBuildExtras();
            ex.Source = "Dotabuff";
            ex.Steps = dbEx.Steps; ex.Talents = dbEx.Talents;
            SetField(f, "_buildItems", dbPlan);
            SetField(f, "_buildHeroId", 8);
            SetField(f, "_buildPosition", 1);
            SetField(f, "_buildExtras", ex);
            SetField(f, "_buildSituational", sitDb);
            SetField(f, "_buildArtifacts", HeroArtifacts.Recommend(8, hero, 1, null));
            SetField(f, "_buildSourceUsed", "dotabuff");
            SetField(f, "_enemyHeroIds", new List<int> { 22, 32, 44, 59 });
            f.GetType().GetMethod("UpdateFarmAdvice", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, new object[] { null });
            Application.DoEvents();
            string all = advice.Text;
            Console.WriteLine("--- MainForm unified build text (first 900) ---\n" + (all.Length > 900 ? all.Substring(0, 900) : all));
            Check(all.Contains("План покупок") && all.Contains("Battle Fury"), "unified text shows purchase plan and Dotabuff items");
            Check(all.Contains("Скилл-билд и таланты") && all.Contains("Blade Fury") && all.Contains("Ур. 10") && all.Contains("Рекомендуемый выбор"), "unified text shows skill build and talent tree");
            Check(all.Contains("По ситуации") && all.Contains("Против врагов") && all.Contains("Zeus") && (all.Contains("Black King Bar") || all.Contains("Sentry Ward")), "unified text shows «По ситуации» counter items against enemies");
            Check(all.Contains("Герой иногда собирает") && (all.Contains("Swift Blink") || all.Contains("Abyssal Blade") || all.Contains("Eye of Skadi")), "unified text shows hero sometimes-bought items in «По ситуации»");
            Check(all.Contains("Артефакты и чары") && all.Contains("Разряд 1 (0:00)") && all.Contains("Possessed Mask") && all.Contains("Разряд 4 (50:00)") && all.Contains("Divine Regalia"), "unified text shows artifact/enchantment recommendations for 4 tiers");

            // Aghanim's Shard: в игре на 8-й минуте совет не должен говорить «покупай/хватает» — только магазин с 15:00
            BuildItem shardMain = new BuildItem();
            shardMain.ItemId = 609; shardMain.Key = "aghanims_shard"; shardMain.Name = "Aghanim's Shard"; shardMain.Cost = 1400; shardMain.Count = 1;
            shardMain.PhaseId = "mid"; shardMain.Phase = "Середина"; shardMain.PhaseOrder = 2; shardMain.Frequency = "часто";
            OpenDota.SetTargetTiming(shardMain);
            List<BuildItem> shardPlan = new List<BuildItem>(); shardPlan.Add(shardMain);
            SetField(f, "_buildItems", shardPlan);
            SetField(f, "_buildHeroId", 8);
            GsiState st8 = new GsiState();
            st8.Activity = "playing"; st8.GameState = "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS"; st8.MatchId = "777"; st8.HeroId = 8;
            st8.ClockTime = 8 * 60; st8.Gold = 1400; st8.Gpm = 400; st8.HeroAlive = true; st8.TeamName = "radiant";
            f.GetType().GetMethod("UpdateFarmAdvice", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, new object[] { st8 });
            Application.DoEvents();
            string adviceShard8 = advice.Text;
            Check(adviceShard8.Contains("Aghanim's Shard") && adviceShard8.Contains("Середина") && adviceShard8.Contains("~15 мин") && adviceShard8.Contains("15:00") && adviceShard8.Contains("появится в магазине") && adviceShard8.Contains("Tormentor") && !adviceShard8.Contains("можно покупать") && !adviceShard8.Contains("~8 мин"), "in-game build advice on 8:00: shard is mid ~15 min, shop unlocks 15:00, no buy advice: " + adviceShard8.Replace("\r\n", " | "));
            string localAdvice8 = (string)f.GetType().GetMethod("BuildLocalAdvice", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, new object[] { st8, "Что купить дальше?" });
            Check(localAdvice8.Contains("Aghanim's Shard") && localAdvice8.Contains("15:00") && localAdvice8.Contains("Turbo") && !localAdvice8.Contains("купи его при первой возможности"), "local advice on 8:00: shard unlocks at 15:00, no buy-now advice: " + localAdvice8.Replace("\r\n", " | "));
            st8.ClockTime = 15 * 60;
            f.GetType().GetMethod("UpdateFarmAdvice", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, new object[] { st8 });
            Application.DoEvents();
            string adviceShard15 = advice.Text;
            Check(adviceShard15.Contains("Aghanim's Shard") && adviceShard15.Contains("можно покупать") && !adviceShard15.Contains("появится в магазине"), "in-game build advice on 15:00: shard is available to buy: " + adviceShard15.Replace("\r\n", " | "));
        }
        finally
        {
            try { f.Close(); f.Dispose(); } catch { }
            try { if (backup2 != null) File.WriteAllBytes(settingsPath, backup2); else if (File.Exists(settingsPath)) File.Delete(settingsPath); } catch { }
        }

        Console.WriteLine(_fail == 0 ? "ALL BUILD FEATURE TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
