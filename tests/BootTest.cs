using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class BootTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static void SetField(object o, string n, object v) { o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, v); }
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(o, args); }

    static BuildItem BI(string key, int phaseOrder, int count)
    {
        ItemInfo info = OpenDota.FindItemByKey(key);
        BuildItem b = new BuildItem();
        b.Key = key; b.ItemId = info != null ? info.Id : 0; b.Name = info != null ? info.Name : key; b.Cost = info != null ? info.Cost : 0;
        b.PhaseOrder = phaseOrder; b.Count = count; b.Phase = "p" + phaseOrder;
        return b;
    }

    static string Names(List<BuildItem> list)
    {
        List<string> n = new List<string>();
        foreach (BuildItem b in list) n.Add(b.Key);
        return string.Join(",", n.ToArray());
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();

        // 1) DeduplicateBootLines: only one boot line stays
        List<BuildItem> plan = new List<BuildItem>();
        plan.Add(BI("branches", 0, 100));
        plan.Add(BI("boots", 1, 200));
        plan.Add(BI("power_treads", 1, 120));
        plan.Add(BI("phase_boots", 1, 100));
        plan.Add(BI("arcane_boots", 2, 80));
        plan.Add(BI("guardian_greaves", 3, 50));
        plan.Add(BI("tranquil_boots", 2, 70));
        plan.Add(BI("boots_of_bearing", 3, 30));
        plan.Add(BI("travel_boots", 3, 40));
        plan.Add(BI("black_king_bar", 2, 90));
        OpenDota.DeduplicateBootLines(plan);
        string names = Names(plan);
        Console.WriteLine("dedupe (power first): " + names);
        Check(names.Contains("power_treads") && names.Contains("boots") && names.Contains("black_king_bar") && !names.Contains("phase_boots") && !names.Contains("arcane_boots") && !names.Contains("guardian_greaves") && !names.Contains("tranquil_boots") && !names.Contains("boots_of_bearing") && !names.Contains("travel_boots"), "only Power Treads line kept");

        List<BuildItem> plan2 = new List<BuildItem>();
        plan2.Add(BI("arcane_boots", 1, 150));
        plan2.Add(BI("guardian_greaves", 3, 80));
        plan2.Add(BI("power_treads", 1, 140));
        plan2.Add(BI("tranquil_boots", 2, 60));
        OpenDota.DeduplicateBootLines(plan2);
        string names2 = Names(plan2);
        Console.WriteLine("dedupe (arcane first): " + names2);
        Check(names2.Contains("arcane_boots") && names2.Contains("guardian_greaves") && !names2.Contains("power_treads") && !names2.Contains("tranquil_boots"), "Arcane line keeps Guardian Greaves upgrade, removes other boots");

        // 2) ownership/conflict logic
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        HashSet<int> empty = new HashSet<int>();
        int idPower = OpenDota.FindItemByKey("power_treads").Id, idPhase = OpenDota.FindItemByKey("phase_boots").Id, idBoots = OpenDota.FindItemByKey("boots").Id;
        int idArcane = OpenDota.FindItemByKey("arcane_boots").Id, idGreaves = OpenDota.FindItemByKey("guardian_greaves").Id, idTranquil = OpenDota.FindItemByKey("tranquil_boots").Id, idBearing = OpenDota.FindItemByKey("boots_of_bearing").Id, idBkb = OpenDota.FindItemByKey("black_king_bar").Id;

        HashSet<int> ownPower = new HashSet<int> { idPower };
        Check((bool)Call(f, "IsItemOwnedEx", ownPower, idPower), "own Power -> Power owned");
        Check((bool)Call(f, "IsItemOwnedEx", ownPower, idBoots), "own Power -> base Boots covered");
        Check((bool)Call(f, "IsItemOwnedEx", ownPower, idPhase), "own Power -> Phase Boots conflict (not offered)");
        Check((bool)Call(f, "IsItemOwnedEx", ownPower, idArcane), "own Power -> Arcane Boots conflict");
        Check((bool)Call(f, "IsItemOwnedEx", ownPower, idGreaves), "own Power -> Guardian Greaves conflict");
        Check(!(bool)Call(f, "IsItemOwnedEx", ownPower, idBkb), "own Power -> BKB still needed");
        Check((string)Call(f, "GetConflictingBootName", ownPower, idPhase) == "Power Treads", "conflict label for Phase = Power Treads");
        Check(Call(f, "GetConflictingBootName", ownPower, idPower) == null && Call(f, "GetConflictingBootName", ownPower, idBkb) == null, "no conflict label for own boots / non-boots");

        HashSet<int> ownBoots = new HashSet<int> { idBoots };
        Check(!(bool)Call(f, "IsItemOwnedEx", ownBoots, idPower) && !(bool)Call(f, "IsItemOwnedEx", ownBoots, idPhase), "own base Boots -> upgrading to Power/Phase allowed");
        Check((bool)Call(f, "IsItemOwnedEx", ownBoots, idBoots), "own base Boots -> Boots owned");

        HashSet<int> ownArcane = new HashSet<int> { idArcane };
        Check(!(bool)Call(f, "IsItemOwnedEx", ownArcane, idGreaves), "own Arcane -> Guardian Greaves upgrade allowed");
        Check((bool)Call(f, "IsItemOwnedEx", ownArcane, idPower) && (bool)Call(f, "IsItemOwnedEx", ownArcane, idPhase), "own Arcane -> Power/Phase conflict");
        Check((bool)Call(f, "IsItemOwnedEx", ownArcane, idBoots), "own Arcane -> base Boots covered");

        HashSet<int> ownTranquil = new HashSet<int> { idTranquil };
        Check(!(bool)Call(f, "IsItemOwnedEx", ownTranquil, idBearing) && (bool)Call(f, "IsItemOwnedEx", ownTranquil, idPower), "own Tranquil -> Bearing allowed, Power conflict");

        // manual mark: own nothing, mark Phase Boots bought in UI -> Power Treads conflict
        SetField(f, "_manualOwned", new HashSet<int> { idPhase });
        Check((bool)Call(f, "IsItemOwnedEx", empty, idPower) && !(bool)Call(f, "IsItemOwnedEx", empty, idBkb), "manual Phase mark -> Power conflict");
        SetField(f, "_manualOwned", new HashSet<int>());

        // 3) next item & upcoming list skip second boots line
        SetField(f, "_buildHeroId", 8);
        List<BuildItem> syn = new List<BuildItem>();
        syn.Add(BI("power_treads", 1, 100));
        syn.Add(BI("phase_boots", 1, 90));
        syn.Add(BI("black_king_bar", 2, 80));
        syn.Add(BI("manta", 2, 70));
        SetField(f, "_buildItems", syn);
        string json = "{\"provider\":{\"appid\":570},\"map\":{\"matchid\":\"777\",\"clock_time\":520,\"game_state\":\"DOTA_GAMERULES_STATE_GAME_IN_PROGRESS\"},\"player\":{\"accountid\":\"1265515258\",\"activity\":\"playing\",\"gold\":100,\"gpm\":400,\"xpm\":400,\"team_name\":\"radiant\"},\"hero\":{\"id\":8,\"name\":\"npc_dota_hero_juggernaut\",\"level\":6,\"alive\":true,\"health\":900,\"max_health\":1000},\"items\":{\"slot0\":{\"id\":0,\"name\":\"empty\"}}}";
        // own Phase Boots -> next must be BKB (Power conflict, Phase owned)
        string jsonPhase = json.Replace("\"id\":0,\"name\":\"empty\"", "\"id\":" + idPhase + ",\"name\":\"item_phase_boots\"");
        GsiState stPhase = GsiServer.Parse(jsonPhase);
        BuildItem next = (BuildItem)Call(f, "FindNextBuildItem", stPhase);
        Console.WriteLine("own Phase Boots -> next: " + (next != null ? next.Key : "null"));
        Check(next != null && next.Key == "black_king_bar", "own Phase Boots: next = BKB (not Power Treads)");
        List<BuildItem> upc = (List<BuildItem>)Call(f, "GetMissingBuildCandidates", stPhase);
        string upcNames = Names(upc);
        Check(upcNames == "black_king_bar,manta", "upcoming list skips conflicting Power Treads: " + upcNames);

        // own base Boots -> Power Treads allowed as next (upgrade)
        string jsonBoots = json.Replace("\"id\":0,\"name\":\"empty\"", "\"id\":" + idBoots + ",\"name\":\"item_boots\"");
        GsiState stBoots = GsiServer.Parse(jsonBoots);
        BuildItem nextB = (BuildItem)Call(f, "FindNextBuildItem", stBoots);
        Check(nextB != null && nextB.Key == "power_treads", "own base Boots -> next = Power Treads (upgrade)");

        // own Power Treads -> upcoming BKB, Manta (no Phase)
        string jsonPower = json.Replace("\"id\":0,\"name\":\"empty\"", "\"id\":" + idPower + ",\"name\":\"item_power_treads\"");
        GsiState stPower = GsiServer.Parse(jsonPower);
        BuildItem nextP = (BuildItem)Call(f, "FindNextBuildItem", stPower);
        Check(nextP != null && nextP.Key == "black_king_bar", "own Power Treads -> next = BKB");

        try { f.Close(); f.Dispose(); } catch { }
        Console.WriteLine(_fail == 0 ? "ALL BOOT TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
