using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class StartBuyTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static void SetField(object o, string n, object v) { o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, v); }
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args); }

    static GsiState State(int heroId, int clock, string itemsJson)
    {
        string items = string.IsNullOrEmpty(itemsJson) ? "{\"slot0\":{\"id\":0,\"name\":\"empty\"}}" : itemsJson;
        string json = "{\"provider\":{\"appid\":570},\"map\":{\"matchid\":\"777\",\"clock_time\":" + clock + ",\"game_state\":\"DOTA_GAMERULES_STATE_GAME_IN_PROGRESS\"},\"player\":{\"accountid\":\"1265515258\",\"activity\":\"playing\",\"gold\":600,\"gpm\":400,\"xpm\":400,\"team_name\":\"radiant\"},\"hero\":{\"id\":" + heroId + ",\"name\":\"npc_dota_hero_test\",\"level\":1,\"alive\":true,\"health\":600,\"max_health\":600},\"items\":" + items + "}";
        return GsiServer.Parse(json);
    }

    static List<BuildItem> StartItems(List<BuildItem> plan)
    {
        List<BuildItem> res = new List<BuildItem>();
        foreach (BuildItem b in plan) if (b.PhaseOrder == 0) res.Add(b);
        return res;
    }

    static int StartCost(List<BuildItem> plan)
    {
        int cost = 0;
        foreach (BuildItem b in plan) if (b.PhaseOrder == 0) cost += Math.Max(0, b.Cost) * Math.Max(1, b.Count);
        return cost;
    }

    static bool HasKey(List<BuildItem> list, string key)
    {
        foreach (BuildItem b in list) if (string.Equals(b.Key, key, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    static string Keys(List<BuildItem> list)
    {
        List<string> k = new List<string>();
        foreach (BuildItem b in list) k.Add(b.Key + "x" + b.Count);
        return string.Join(",", k.ToArray());
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();

        // 1) Lycan pos 2: старт-бай по данным OpenDota (не сапоги), в пределах 600 зол., с количеством
        HeroInfo hero; string err;
        List<BuildItem> lycan = OpenDota.BuildPlan(77, 2, out hero, out err);
        List<BuildItem> lycanStart = StartItems(lycan);
        int lycanCost = StartCost(lycan);
        Console.WriteLine("Lycan start: " + Keys(lycanStart) + " cost=" + lycanCost);
        Check(lycanStart.Count >= 4 && lycanStart.Count <= 6, "Lycan start buy has 4..6 item types: " + lycanStart.Count);
        Check(lycanCost <= OpenDota.StartBudget && lycanCost >= 400, "Lycan start buy fits 600 gold budget: " + lycanCost);
        Check(!HasKey(lycanStart, "boots") && !HasKey(lycanStart, "power_treads") && !HasKey(lycanStart, "phase_boots"), "Lycan start buy has no boots");
        Check(HasKey(lycanStart, "quelling_blade") && HasKey(lycanStart, "tango") && HasKey(lycanStart, "branches") && HasKey(lycanStart, "sobi_mask"), "Lycan start buy matches hero data (quelling, tango, branches, sage's mask)");
        bool branchesQty = false; foreach (BuildItem b in lycanStart) if (b.Key == "branches" && b.Count == 2) branchesQty = true;
        Check(branchesQty, "Iron Branch has quantity 2 in start buy");
        BuildItem firstEarly = null; foreach (BuildItem b in lycan) if (b.PhaseOrder == 1) { firstEarly = b; break; }
        Check(firstEarly != null && firstEarly.Key != "boots", "early phase of Lycan build exists and is not only boots: " + (firstEarly != null ? firstEarly.Key : "null"));

        // 2) Crystal Maiden pos 5: саппортский старт (варды/гренка/танго), без сапогов, ≤600
        HeroInfo h2; List<BuildItem> cm = OpenDota.BuildPlan(5, 5, out h2, out err);
        List<BuildItem> cmStart = StartItems(cm);
        int cmCost = StartCost(cm);
        Console.WriteLine("CM pos5 start: " + Keys(cmStart) + " cost=" + cmCost);
        Check(cmStart.Count >= 4 && cmStart.Count <= 6, "CM support start buy has 4..6 item types: " + cmStart.Count);
        Check(cmCost <= OpenDota.StartBudget, "CM support start buy fits 600 gold budget: " + cmCost);
        Check(!HasKey(cmStart, "boots"), "CM support start buy has no boots");
        Check(HasKey(cmStart, "ward_sentry") || HasKey(cmStart, "ward_dispenser"), "CM support start buy includes sentry/observer-sentry wards");
        Check(HasKey(cmStart, "tango") && HasKey(cmStart, "blood_grenade"), "CM support start buy includes tango and blood grenade");

        // 3) Разные герои/роли — разные старт-баи
        Check(Keys(lycanStart) != Keys(cmStart), "start buy differs between Lycan core and CM support");

        // 4) Несколько героев/позиций: бюджет, отсутствие сапогов, разумное число предметов
        bool allOk = true; string bad = "";
        int[] heroes = new int[] { 77, 10, 1, 5, 74, 131, 8 };
        int[] positions = new int[] { 1, 3, 5 };
        foreach (int hid in heroes)
        {
            foreach (int pos in positions)
            {
                HeroInfo hh; string ee;
                List<BuildItem> p = OpenDota.BuildPlan(hid, pos, out hh, out ee);
                List<BuildItem> st = StartItems(p);
                int cost = StartCost(p);
                bool ok = st.Count >= 3 && st.Count <= 6 && cost <= OpenDota.StartBudget && !HasKey(st, "boots") && !HasKey(st, "phase_boots") && !HasKey(st, "power_treads");
                if (!ok) { allOk = false; bad += hid + "p" + pos + "[n=" + st.Count + ",cost=" + cost + "," + Keys(st) + "] "; }
            }
        }
        Check(allOk, "all tested hero/position start buys: 3..6 types, <=600 gold, no boots" + (allOk ? "" : " | " + bad));

        // 5) Запасной старт-бай (если нет данных OpenDota) — по роли, без сапогов
        bool fbOk = true;
        foreach (int pos in new int[] { 1, 3, 4 })
        {
            List<BuildItem> fb = new List<BuildItem>();
            MethodInfo m = typeof(OpenDota).GetMethod("AddDefaultStartBuy", BindingFlags.NonPublic | BindingFlags.Static);
            m.Invoke(null, new object[] { fb, pos });
            int c = 0; foreach (BuildItem b in fb) c += Math.Max(0, b.Cost) * Math.Max(1, b.Count);
            if (fb.Count < 3 || c > OpenDota.StartBudget || HasKey(fb, "boots")) { fbOk = false; Console.WriteLine("  fallback pos " + pos + " bad: " + Keys(fb) + " cost=" + c); }
            else Console.WriteLine("fallback pos " + pos + ": " + Keys(fb) + " cost=" + c);
        }
        Check(fbOk, "default fallback start buy by role: 3+ items, <=600 gold, no boots");

        // 6) MainForm: в начале матча цель — стартовый закуп, а не сапог
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        try { System.Windows.Forms.Timer lt = GetField(f, "_liveTimer") as System.Windows.Forms.Timer; if (lt != null) lt.Stop(); } catch { }
        try { System.Windows.Forms.Timer mt = GetField(f, "_minimapTimer") as System.Windows.Forms.Timer; if (mt != null) mt.Stop(); } catch { }
        try
        {
            SetField(f, "_buildHeroId", 77);
            SetField(f, "_buildPosition", 2);
            SetField(f, "_buildItems", lycan);
            SetField(f, "_manualOwned", new HashSet<int>());
            SetField(f, "_seenStartItems", new HashSet<int>());

            GsiState stEarly = State(77, 30, null);
            List<BuildItem> cand = (List<BuildItem>)Call(f, "GetMissingBuildCandidates", stEarly);
            bool allStart = cand.Count == lycanStart.Count; foreach (BuildItem b in cand) if (b.PhaseOrder != 0) allStart = false;
            Check(allStart && cand.Count > 0, "MainForm at 0:30: next candidates are start-buy items (" + cand.Count + "): " + Keys(cand));
            BuildItem next = (BuildItem)Call(f, "FindNextBuildItem", stEarly);
            Check(next != null && next.PhaseOrder == 0 && next.Key == "tango", "FindNextBuildItem at start returns start-buy item, not Boots: " + (next != null ? next.Key : "null"));

            // Текст оверлея: «Старт-бай: ... (N зол.)» + «Купить: ...», а не «Цель: Boots of Speed»
            object[] oa = new object[] { cand, null, null, null, null };
            bool okStart = (bool)f.GetType().GetMethod("TryBuildStartBuyOverlay", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, oa);
            string nextText = (string)oa[1], compText = (string)oa[2], itemName = (string)oa[3], iconKey = (string)oa[4];
            Console.WriteLine("overlay next: " + nextText.Replace("\r\n", " | "));
            Console.WriteLine("overlay comp: " + compText);
            Console.WriteLine("overlay buy name: " + itemName + " icon=" + iconKey);
            Check(okStart && nextText.Contains("Старт-бай") && nextText.Contains("Tango") && nextText.Contains("Iron Branch ×2") && nextText.Contains("Купить:") && nextText.Contains("зол."), "overlay start-buy text shows hero's start buy + remaining items");
            Check(!nextText.Contains("Boots of Speed"), "overlay start-buy text does not show Boots of Speed");
            Check(itemName == "Tango" && iconKey == "tango", "overlay buy button targets first start item: " + itemName);
            Check(compText.Contains("докупить") && compText.Contains("Tango"), "overlay components line details start-buy missing items");

            // Ручная отметка «Я купил» первого стартового предмета сдвигает старт-бай
            HashSet<int> manual = (HashSet<int>)GetField(f, "_manualOwned");
            manual.Add(next.ItemId);
            List<BuildItem> cand2 = (List<BuildItem>)Call(f, "GetMissingBuildCandidates", stEarly);
            Check(cand2.Count == lycanStart.Count - 1 && !HasKey(cand2, "tango") && cand2[0].Key == "faerie_fire", "manual buy of Tango advances start-buy to next item: " + Keys(cand2));

            // Предметы старта уже в инвентаре (и потом потрачены) — не показываем их снова
            SetField(f, "_manualOwned", new HashSet<int>());
            SetField(f, "_seenStartItems", new HashSet<int>());
            string inv = "{\"slot0\":{\"id\":44,\"name\":\"item_tango\",\"count\":1,\"charges\":3},\"slot1\":{\"id\":16,\"name\":\"item_branches\",\"count\":2}}";
            GsiState stWith = State(77, 40, inv);
            List<BuildItem> cand3 = (List<BuildItem>)Call(f, "GetMissingBuildCandidates", stWith);
            Check(!HasKey(cand3, "tango") && !HasKey(cand3, "branches") && cand3.Count == lycanStart.Count - 2, "owned start items excluded from start-buy list: " + Keys(cand3));
            GsiState stEmptyLater = State(77, 45, null);
            List<BuildItem> cand4 = (List<BuildItem>)Call(f, "GetMissingBuildCandidates", stEmptyLater);
            Check(!HasKey(cand4, "tango") && !HasKey(cand4, "branches"), "consumed start items are remembered (not re-requested): " + Keys(cand4));

            // Через 3 минуты старт-фаза заканчивается -> обычная сборка (не стартовые предметы)
            SetField(f, "_seenStartItems", new HashSet<int>());
            SetField(f, "_manualOwned", new HashSet<int>());
            GsiState stLater = State(77, 200, null);
            List<BuildItem> cand5 = (List<BuildItem>)Call(f, "GetMissingBuildCandidates", stLater);
            bool noStart = cand5.Count > 0; foreach (BuildItem b in cand5) if (b.PhaseOrder == 0) noStart = false;
            Check(noStart, "after start phase (3:20) candidates switch to regular build: " + (cand5.Count > 0 ? cand5[0].Key : "empty"));
            object[] ob = new object[] { cand5, null, null, null, null };
            bool regular = (bool)f.GetType().GetMethod("TryBuildStartBuyOverlay", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, ob);
            Check(!regular, "after start phase overlay does not use start-buy block");
        }
        finally
        {
            try { f.Close(); f.Dispose(); } catch { }
        }

        Console.WriteLine(_fail == 0 ? "ALL START BUY TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
