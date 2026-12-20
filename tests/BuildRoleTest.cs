using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DotaAssistant;

class BuildRoleTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static string Fmt(List<BuildItem> plan)
    {
        StringBuilder sb = new StringBuilder();
        foreach (BuildItem b in plan)
        {
            if (b == null || b.PhaseOrder == 0) continue;
            sb.Append(b.Key).Append("[").Append(b.PhaseOrder).Append("/").Append(b.TargetLabel).Append("] ");
        }
        return sb.ToString().Trim();
    }
    static BuildItem Find(List<BuildItem> plan, string key)
    {
        foreach (BuildItem b in plan) if (b != null && string.Equals(b.Key, key, StringComparison.OrdinalIgnoreCase)) return b;
        return null;
    }
    static bool Has(List<BuildItem> plan, string key) { return Find(plan, key) != null; }
    static string FirstKey(List<BuildItem> plan, HashSet<string> keys)
    {
        foreach (BuildItem b in plan) if (b != null && b.PhaseOrder > 0 && keys.Contains(b.Key ?? "")) return b.Key;
        return null;
    }
    static BuildItem BootOf(List<BuildItem> plan)
    {
        foreach (BuildItem b in plan) if (b != null && b.PhaseOrder > 0 && OpenDota.BootLineKey(b.Key) > 0) return b;
        return null;
    }
    static List<int> CachedDbHeroes()
    {
        List<int> ids = new List<int>();
        foreach (string f in Directory.GetFiles(AppPaths.CacheDir, "dotabuff_*.json"))
        {
            string n = Path.GetFileNameWithoutExtension(f).Substring("dotabuff_".Length);
            int id; if (int.TryParse(n, out id) && !ids.Contains(id)) ids.Add(id);
        }
        ids.Sort();
        return ids;
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();
        string err;

        // ---------- 1) Юнит-правила AllowedForPosition / FarmTargetMin ----------
        Check(BuildRolePolicy.AllowedForPosition("vladmir", 2200, 1, 0.12) == false, "vladmir at 12% popularity is NOT allowed for carry pos 1");
        Check(BuildRolePolicy.AllowedForPosition("vladmir", 2200, 1, 0.50) == true, "vladmir allowed for carry only if truly frequent (>=45%)");
        Check(BuildRolePolicy.AllowedForPosition("vladmir", 2200, 2, 0.12) == false, "vladmir not allowed for mid pos 2 at 12%");
        Check(BuildRolePolicy.AllowedForPosition("vladmir", 2200, 3, 0.12) == false && BuildRolePolicy.AllowedForPosition("vladmir", 2200, 3, 0.30) == true, "offlane vladmir threshold 25%");
        Check(BuildRolePolicy.AllowedForPosition("radiance", 4700, 1, 0.10) == true && BuildRolePolicy.AllowedForPosition("radiance", 4700, 1, 0.01) == false, "carry farm item threshold 5%");
        Check(BuildRolePolicy.AllowedForPosition("bfury", 3900, 3, 0.10) == false && BuildRolePolicy.AllowedForPosition("bfury", 3900, 3, 0.25) == true, "offlane farm item threshold 20%");
        Check(BuildRolePolicy.AllowedForPosition("octarine_core", 5100, 4, 0.9) == false && BuildRolePolicy.AllowedForPosition("octarine_core", 5100, 5, 0.9) == false, "carry core items forbidden for supports regardless of popularity");
        Check(BuildRolePolicy.AllowedForPosition("ultimate_scepter", 4200, 5, 0.40) == false && BuildRolePolicy.AllowedForPosition("ultimate_scepter", 4200, 5, 0.50) == true, "support Aghanim's Scepter needs >=45% popularity");
        Check(BuildRolePolicy.AllowedForPosition("pipe", 3725, 5, 0.30) == true && BuildRolePolicy.AllowedForPosition("pipe", 3725, 5, 0.10) == false, "support expensive team item needs >=30%");
        Check(BuildRolePolicy.AllowedForPosition("glimmer_cape", 2150, 5, 0.05) == true && BuildRolePolicy.AllowedForPosition("glimmer_cape", 2150, 1, 0.05) == false, "Glimmer allowed for support, not for carry at 5%");
        Check(Math.Abs(BuildRolePolicy.FarmTargetMin(4700) - 17.666) < 0.01 && Math.Abs(BuildRolePolicy.FarmTargetMin(3900) - 15.0) < 0.01 && BuildRolePolicy.FarmTargetMin(500) == 8 && BuildRolePolicy.FarmTargetMin(12000) == 22, "farm target timing: Radiance ~18, BF ~15, clamps 8..22");

        // ---------- 2) Abaddon (керри): Radiance — ранний фарм, без Владимирки и раннего Блинка ----------
        DotabuffHeroData dbAb = DotabuffSource.TryLoadCache(DotabuffSource.CacheFile(102));
        Check(dbAb != null && dbAb.HasItems, "Abaddon Dotabuff cache available");
        if (dbAb != null && dbAb.HasItems)
        {
            List<BuildItem> p1 = DotabuffSource.BuildPlan(102, 1, dbAb, out err);
            Console.WriteLine("Abaddon p1 DB: " + Fmt(p1));
            Check(!Has(p1, "vladmir"), "Abaddon carry (Dotabuff): no Vladmir's Offering");
            BuildItem rad = Find(p1, "radiance");
            Check(rad != null && rad.PhaseOrder == 1 && rad.IsFarmItem && rad.TargetMin > 0 && rad.TargetMin <= 19, "Abaddon carry: Radiance is the early farm item (~18 min): " + (rad != null ? rad.PhaseOrder + "/" + rad.TargetLabel : "null"));
            Check(Has(p1, "ultimate_scepter"), "Abaddon carry: Aghanim's Scepter stays in the plan");
            BuildItem bl = Find(p1, "blink");
            Check(bl == null || bl.PhaseOrder >= 3, "Abaddon carry: Blink is not early/mid (late only): " + (bl != null ? bl.PhaseOrder.ToString() : "absent"));
            // фарм-предмет не должен стоять после других дорогих ранних предметов
            int radIdx = p1.IndexOf(rad);
            foreach (BuildItem b in p1)
            {
                if (b == null || b.PhaseOrder != 1 || ReferenceEquals(b, rad)) continue;
                if (OpenDota.BootLineKey(b.Key) > 0) continue;
                if (b.Cost >= 1500 && p1.IndexOf(b) > radIdx) Check(false, "Abaddon carry: farm item should come before other expensive early items, found " + b.Key + " after Radiance");
            }

            List<BuildItem> p3 = DotabuffSource.BuildPlan(102, 3, dbAb, out err);
            Console.WriteLine("Abaddon p3 DB: " + Fmt(p3));
            Check(!Has(p3, "vladmir") && Has(p3, "ultimate_scepter") && Has(p3, "blink"), "Abaddon offlane: no Vladmir's, keeps Aghanim's Scepter and Blink");
            Check(Find(p3, "radiance") == null || Find(p3, "radiance").PhaseOrder >= 2, "Abaddon offlane: Radiance is not forced into early phase");

            foreach (int spos in new int[] { 4, 5 })
            {
                List<BuildItem> ps = DotabuffSource.BuildPlan(102, spos, dbAb, out err);
                Console.WriteLine("Abaddon p" + spos + " DB: " + Fmt(ps));
                Check(FirstKey(ps, BuildRolePolicy.CarryCoreKeys) == null, "Abaddon support p" + spos + ": no carry-core items (Octarine/Ristul's/Radiance/Manta/...)");
                Check(Has(ps, "ward_sentry") && Has(ps, "smoke_of_deceit"), "Abaddon support p" + spos + ": Sentry + Smoke added");
                BuildItem bt = BootOf(ps);
                Check(bt != null && bt.Key == "arcane_boots", "Abaddon support p" + spos + ": Arcane Boots instead of Phase Boots: " + (bt != null ? bt.Key : "none"));
            }
        }

        // ---------- 3) Abaddon OpenDota (керри/саппорт) ----------
        {
            HeroInfo hero;
            List<BuildItem> p1 = OpenDota.BuildPlan(102, 1, out hero, out err);
            Console.WriteLine("Abaddon p1 OD: " + Fmt(p1));
            Check(!Has(p1, "vladmir"), "Abaddon carry (OpenDota): no Vladmir's Offering");
            BuildItem rad = Find(p1, "radiance");
            Check(rad != null && rad.PhaseOrder == 1 && rad.IsFarmItem, "Abaddon carry (OpenDota): Radiance early farm item");
            Check(Has(p1, "ultimate_scepter"), "Abaddon carry (OpenDota): Aghanim's Scepter present");
            BuildItem bl = Find(p1, "blink");
            Check(bl == null || bl.PhaseOrder >= 3, "Abaddon carry (OpenDota): Blink not early/mid");
            List<BuildItem> p4 = OpenDota.BuildPlan(102, 4, out hero, out err);
            Console.WriteLine("Abaddon p4 OD: " + Fmt(p4));
            Check(FirstKey(p4, BuildRolePolicy.CarryCoreKeys) == null, "Abaddon support p4 (OpenDota): no carry-core items");
            Check(Has(p4, "ward_sentry") && Has(p4, "smoke_of_deceit"), "Abaddon support p4 (OpenDota): Sentry + Smoke added");
        }

        // ---------- 4) Другие керри: фарм-предмет в ранней фазе, блинк не в ранней ----------
        DotabuffHeroData dbJugg = DotabuffSource.TryLoadCache(DotabuffSource.CacheFile(8));
        if (dbJugg != null && dbJugg.HasItems)
        {
            List<BuildItem> p = DotabuffSource.BuildPlan(8, 1, dbJugg, out err);
            Console.WriteLine("Juggernaut p1 DB: " + Fmt(p));
            BuildItem bf = Find(p, "bfury");
            Check(bf != null && bf.PhaseOrder == 1 && bf.IsFarmItem, "Juggernaut carry (Dotabuff): Battle Fury early farm item");
            BuildItem bl = Find(p, "blink");
            Check(bl == null || bl.PhaseOrder >= 3, "Juggernaut carry (Dotabuff): Blink late");
            Check(!Has(p, "vladmir"), "Juggernaut carry: no Vladmir's");
        }
        {
            HeroInfo hero;
            List<BuildItem> p = OpenDota.BuildPlan(1, 1, out hero, out err);
            Console.WriteLine("Anti-Mage p1 OD: " + Fmt(p));
            BuildItem bf = Find(p, "bfury");
            Check(bf != null && bf.PhaseOrder == 1 && bf.IsFarmItem, "Anti-Mage carry (OpenDota): Battle Fury early farm item");
            BuildItem dif = Find(p, "diffusal_blade");
            Check(dif == null || dif.PhaseOrder >= 2, "Anti-Mage carry (OpenDota): Diffusal (late popularity bucket) is not placed early");
        }
        {
            HeroInfo hero;
            List<BuildItem> p = OpenDota.BuildPlan(5, 5, out hero, out err);
            Console.WriteLine("Crystal Maiden p5 OD: " + Fmt(p));
            Check(FirstKey(p, BuildRolePolicy.CarryCoreKeys) == null, "Crystal Maiden p5 (OpenDota): no carry-core items");
            Check(Has(p, "ward_sentry") && Has(p, "smoke_of_deceit"), "Crystal Maiden p5 (OpenDota): Sentry + Smoke added");
        }

        // ---------- 5) Все кешированные герои Dotabuff: инварианты роль-политики ----------
        int checkedPlans = 0;
        foreach (int id in CachedDbHeroes())
        {
            DotabuffHeroData db = DotabuffSource.TryLoadCache(DotabuffSource.CacheFile(id));
            if (db == null || !db.HasItems) continue;
            for (int pos = 1; pos <= 5; pos++)
            {
                List<BuildItem> plan = DotabuffSource.BuildPlan(id, pos, db, out err);
                if (plan == null || plan.Count == 0) { Check(false, "empty plan " + id + " p" + pos); continue; }
                checkedPlans++;
                string label = "hero " + id + " p" + pos;
                if (pos == 1 || pos == 2)
                {
                    // Владимирка/командная утилита у коров допустима только при высокой частоте (≥45% от топового предмета);
                    // у эталонных керри-кейсов (Абаддон, Juggernaut) её быть не должно вовсе.
                    if (id == 102 || id == 8) Check(FirstKey(plan, BuildRolePolicy.TeamSupportKeys) == null, label + " carry/mid: no team-support items (" + (FirstKey(plan, BuildRolePolicy.TeamSupportKeys) ?? "none") + ")");
                    foreach (BuildItem b in plan)
                    {
                        if (b == null || b.PhaseOrder == 0 || !b.IsFarmItem) continue;
                        Check(b.PhaseOrder == 1, label + ": farm item " + b.Key + " is early");
                    }
                }
                if (pos == 4 || pos == 5)
                {
                    string core = FirstKey(plan, BuildRolePolicy.CarryCoreKeys);
                    Check(core == null, label + " support: no carry-core items (" + (core ?? "none") + ")");
                    Check(Has(plan, "ward_sentry") && Has(plan, "smoke_of_deceit"), label + " support: Sentry + Smoke present");
                }
                if (pos == 1 || pos == 2)
                {
                    BuildItem bl = Find(plan, "blink");
                    if (bl != null) Check(bl.PhaseOrder >= (pos == 1 ? 3 : 2), label + ": Blink not in early phase (phase " + bl.PhaseOrder + ")");
                }
            }
        }
        Console.WriteLine("checked Dotabuff plans: " + checkedPlans);
        Check(checkedPlans >= 50, "role invariants checked across cached Dotabuff heroes: " + checkedPlans + " plans");

        // ---------- 6) Ситуативные предметы тоже уважают роль ----------
        if (dbAb != null && dbAb.HasItems)
        {
            List<BuildItem> p1 = DotabuffSource.BuildPlan(102, 1, dbAb, out err);
            List<SituationalItem> sit1 = new List<SituationalItem>();
            SituationalItems.CollectDotabuff(dbAb, 1, p1, 6, sit1);
            bool hasVlad = false, hasCore = false;
            foreach (SituationalItem s in sit1) { if (s.Key == "vladmir") hasVlad = true; if (BuildRolePolicy.TeamSupportKeys.Contains(s.Key)) hasCore = true; }
            Check(!hasVlad && !hasCore, "Abaddon carry situational: no Vladmir's/team-support items: " + SituationalItems.OverlayLine(sit1, 8));
            List<BuildItem> p5 = DotabuffSource.BuildPlan(102, 5, dbAb, out err);
            List<SituationalItem> sit5 = new List<SituationalItem>();
            SituationalItems.CollectDotabuff(dbAb, 5, p5, 6, sit5);
            string badCore = null;
            foreach (SituationalItem s in sit5) if (BuildRolePolicy.CarryCoreKeys.Contains(s.Key)) { badCore = s.Key; break; }
            Check(badCore == null, "Abaddon support situational: no carry-core items: " + (badCore ?? "ok") + " / " + SituationalItems.OverlayLine(sit5, 8));
        }

        Console.WriteLine(_fail == 0 ? "ALL BUILD ROLE TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
