using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DotaAssistant;

class BuildAuditTest
{
    static int _fail = 0;
    static void Fail(string msg) { _fail++; if (_fail <= 40) Console.WriteLine("FAIL " + msg); }

    static void CheckPlan(string label, int pos, List<BuildItem> plan, List<SituationalItem> sit)
    {
        if (plan == null || plan.Count == 0) { Fail(label + ": empty plan"); return; }
        bool support = pos == 4 || pos == 5;
        int startCount = 0, mainCount = 0, lastOrder = 0, lastCost = -1, boots = 0, startCost = 0;
        HashSet<int> ids = new HashSet<int>();
        HashSet<string> keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool startPhase = true;
        foreach (BuildItem b in plan)
        {
            if (b == null) { Fail(label + ": null item"); continue; }
            if (!ids.Add(b.ItemId)) Fail(label + ": duplicate item id " + b.ItemId + " (" + b.Name + ")");
            if (b.PhaseOrder == 0) { startCount++; startCost += Math.Max(0, b.Cost) * Math.Max(1, b.Count); if (!startPhase) Fail(label + ": start item after main"); continue; }
            startPhase = false;
            mainCount++;
            if (b.PhaseOrder < 1 || b.PhaseOrder > 3) Fail(label + ": bad phase order " + b.PhaseOrder + " for " + b.Name);
            if (b.PhaseOrder < lastOrder) Fail(label + ": phases not sorted (" + b.Name + " phase " + b.PhaseOrder + " after " + lastOrder + ")");
            if (b.PhaseOrder == lastOrder && b.Cost < lastCost) Fail(label + ": items within phase not sorted by cost (" + b.Name + " " + b.Cost + " after " + lastCost + ")");
            lastOrder = b.PhaseOrder; lastCost = b.Cost;
            ItemInfo info = OpenDota.FindItemByKey(b.Key);
            if (info == null) { Fail(label + ": unknown main item key " + b.Key); continue; }
            bool supportExtra = support && (b.Key == "ward_sentry" || b.Key == "smoke_of_deceit");
            if (!supportExtra && !BuildSanitizer.IsMainCandidate(info)) Fail(label + ": non-main/raw item in main: " + b.Name + " [" + b.Key + "]");
            int line = OpenDota.BootLineKey(b.Key);
            if (line > 0) boots++;
            if (support && !supportExtra && !OpenDota.RoleAllowsItem(b.Key, b.Cost, pos)) Fail(label + ": support item not allowed by role: " + b.Name + " (" + b.Cost + ")");
            if (support && BuildRolePolicy.CarryCoreKeys.Contains(b.Key ?? "")) Fail(label + ": carry-core item in support plan: " + b.Name + " [" + b.Key + "]");
            if ((pos == 1 || pos == 2) && BuildRolePolicy.FarmKeys.Contains(b.Key ?? "") && b.IsFarmItem && b.PhaseOrder != 1) Fail(label + ": farm item not in early phase: " + b.Name);
            if (pos == 1 && BuildRolePolicy.BlinkKeys.Contains(b.Key ?? "") && b.PhaseOrder < 3) Fail(label + ": Blink in early/mid on carry: " + b.Name + " phase " + b.PhaseOrder);
            if (!keys.Add(b.Key ?? "")) Fail(label + ": duplicate key " + b.Key);
        }
        if (startCount == 0) Fail(label + ": no start-buy");
        if (startCost > OpenDota.StartBudget) Fail(label + ": start-buy over budget " + startCost);
        if (mainCount == 0) Fail(label + ": no main items");
        if (mainCount > 9) Fail(label + ": main items > 9 (" + mainCount + ")");
        if (boots > 1) Fail(label + ": more than one boot item (" + boots + ")");
        if (sit != null)
        {
            if (sit.Count > 6) Fail(label + ": situational > 6 (" + sit.Count + ")");
            HashSet<int> sitIds = new HashSet<int>();
            foreach (SituationalItem s in sit)
            {
                if (s == null) continue;
                if (ids.Contains(s.ItemId)) Fail(label + ": situational duplicates plan item " + s.Name);
                if (!sitIds.Add(s.ItemId)) Fail(label + ": duplicate situational item " + s.Name);
                ItemInfo info = OpenDota.FindItemByKey(s.Key);
                if (info == null) { Fail(label + ": unknown situational key " + s.Key); continue; }
                if (!BuildSanitizer.IsMainCandidate(info)) Fail(label + ": raw component in situational: " + s.Name + " [" + s.Key + "]");
                if (support && !OpenDota.RoleAllowsItem(s.Key, s.Cost, pos)) Fail(label + ": situational not allowed for support role: " + s.Name + " (" + s.Cost + ")");
                if (OpenDota.BootLineKey(s.Key) > 0) Fail(label + ": boot in situational: " + s.Name);
            }
        }
    }

    static void Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();
        string[] files = Directory.GetFiles(AppPaths.CacheDir, "popularity_*.json");
        Array.Sort(files);
        int plans = 0;
        int[] positions = new int[] { 1, 2, 3, 4, 5 };
        foreach (string f in files)
        {
            string name = Path.GetFileNameWithoutExtension(f);
            int heroId;
            if (!int.TryParse(name.Substring("popularity_".Length), out heroId) || heroId <= 0) continue;
            HeroInfo hero = null;
            OpenDota.GetHeroesMeta().TryGetValue(heroId, out hero);
            string hname = hero != null && !string.IsNullOrEmpty(hero.Name) ? hero.Name : ("#" + heroId);
            foreach (int pos in positions)
            {
                string err = "";
                HeroInfo hh;
                List<BuildItem> plan = null;
                try { plan = OpenDota.BuildPlan(heroId, pos, out hh, out err); } catch (Exception ex) { err = ex.Message; }
                List<SituationalItem> sit = new List<SituationalItem>();
                try { SituationalItems.CollectOpenDota(heroId, pos, plan, 6, sit); } catch { }
                string label = hname + " p" + pos + " [OpenDota]";
                if (err.Length > 0) Fail(label + ": error " + err);
                CheckPlan(label, pos, plan, sit);
                plans++;
            }
        }
        // Все кешированные герои Dotabuff (позиции 1–5): те же проверки структуры и роль-политики
        try
        {
            string[] dbfiles = Directory.GetFiles(AppPaths.CacheDir, "dotabuff_*.json");
            Array.Sort(dbfiles);
            foreach (string df in dbfiles)
            {
                string dn = Path.GetFileNameWithoutExtension(df);
                int dbHero;
                if (!int.TryParse(dn.Substring("dotabuff_".Length), out dbHero) || dbHero <= 0) continue;
                DotabuffHeroData db = DotabuffSource.TryLoadCache(df);
                if (db == null || !db.HasItems) continue;
                HeroInfo hero = null;
                OpenDota.GetHeroesMeta().TryGetValue(dbHero, out hero);
                string hname = hero != null && !string.IsNullOrEmpty(hero.Name) ? hero.Name : ("#" + dbHero);
                foreach (int pos in positions)
                {
                    string perr;
                    List<BuildItem> plan = DotabuffSource.BuildPlan(dbHero, pos, db, out perr);
                    List<SituationalItem> sit = new List<SituationalItem>();
                    SituationalItems.CollectDotabuff(db, pos, plan, 6, sit);
                    string label = hname + " p" + pos + " [Dotabuff]";
                    if (perr.Length > 0) Fail(label + ": error " + perr);
                    CheckPlan(label, pos, plan, sit);
                    plans++;
                }
            }
            DotabuffHeroData dbj = DotabuffSource.TryLoadCache(DotabuffSource.CacheFile(8));
            if (dbj != null && dbj.HasItems)
            {
                List<SituationalItem> sj = new List<SituationalItem>();
                string dj;
                List<BuildItem> pj = DotabuffSource.BuildPlan(8, 1, dbj, out dj);
                SituationalItems.CollectDotabuff(dbj, 1, pj, 6, sj);
                Console.WriteLine("Juggernaut Dotabuff p1 situational (" + sj.Count + "): " + SituationalItems.OverlayLine(sj, 8));
            }
        }
        catch (Exception ex) { Fail("Dotabuff audit exception: " + ex.Message); }

        Console.WriteLine("AUDIT: cached popularity files=" + files.Length + ", plans checked=" + plans + ", failures=" + _fail);
        Console.WriteLine(_fail == 0 ? "ALL BUILD AUDIT TESTS PASSED" : "BUILD AUDIT FAILED");
        Environment.ExitCode = _fail == 0 ? 0 : 1;
    }
}
