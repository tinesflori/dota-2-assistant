using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class OwnedTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static void SetField(object o, string n, object v) { o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, v); }
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(o, args); }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        HeroInfo hero; string err;
        List<BuildItem> plan = OpenDota.BuildPlan(8, 1, out hero, out err);
        MainForm f = new MainForm(true);
        IntPtr h = f.Handle;
        SetField(f, "_buildHeroId", 8);
        SetField(f, "_buildPosition", 1);
        SetField(f, "_buildItems", plan);
        HashSet<int> empty = new HashSet<int>();

        // 1) upgrade coverage: Power Treads covers Boots of Speed / Gloves of Haste / Belt of Strength
        ItemInfo pt = OpenDota.FindItemByKey("power_treads");
        ItemInfo boots = OpenDota.FindItemByKey("boots");
        ItemInfo gloves = OpenDota.FindItemByKey("gloves");
        ItemInfo bkb = OpenDota.FindItemByKey("black_king_bar");
        ItemInfo ogre = OpenDota.FindItemByKey("ogre_axe");
        HashSet<int> owned = new HashSet<int>(); owned.Add(pt.Id);
        Check((bool)Call(f, "IsItemOwnedEx", owned, boots.Id), "Power Treads covers Boots of Speed");
        Check((bool)Call(f, "IsItemOwnedEx", owned, gloves.Id), "Power Treads covers Gloves of Haste");
        Check(!(bool)Call(f, "IsItemOwnedEx", owned, bkb.Id), "Power Treads does not cover BKB");
        HashSet<int> owned2 = new HashSet<int>(); owned2.Add(bkb.Id);
        Check((bool)Call(f, "IsItemOwnedEx", owned2, ogre.Id), "BKB covers Ogre Axe component");

        // 2) next item skips covered components: owns Power Treads -> next is not Boots / Power Treads
        string json = "{\"provider\":{\"appid\":570},\"map\":{\"matchid\":\"777\",\"clock_time\":520,\"game_state\":\"DOTA_GAMERULES_STATE_GAME_IN_PROGRESS\"},\"player\":{\"accountid\":\"1265515258\",\"activity\":\"playing\",\"gold\":100,\"gpm\":400,\"xpm\":400,\"team_name\":\"radiant\"},\"hero\":{\"id\":8,\"name\":\"npc_dota_hero_juggernaut\",\"level\":6,\"alive\":true,\"health\":900,\"max_health\":1000},\"items\":{\"slot0\":{\"id\":63,\"name\":\"item_power_treads\",\"count\":1}}}";
        GsiState st = GsiServer.Parse(json);
        BuildItem next = (BuildItem)Call(f, "FindNextBuildItem", st);
        Console.WriteLine("next after owning Power Treads: " + (next != null ? next.Name : "null"));
        Check(next != null && next.ItemId != pt.Id && next.ItemId != boots.Id && next.ItemId != gloves.Id, "next item skips Power Treads and its covered components");

        // 3) manual 'I bought it' mark: adding BKB to _manualOwned removes it from next candidates & context
        HashSet<int> manual = new HashSet<int>();
        manual.Add(bkb.Id);
        SetField(f, "_manualOwned", manual);
        BuildItem next2 = (BuildItem)Call(f, "FindNextBuildItem", st);
        Check(next2 != null && next2.ItemId != bkb.Id, "manual mark skips BKB: next=" + (next2 != null ? next2.Name : "null"));
        // mark ALL remaining non-start build items -> next becomes null
        HashSet<int> all = new HashSet<int>();
        foreach (BuildItem b in plan) if (b.PhaseOrder > 0) all.Add(b.ItemId);
        SetField(f, "_manualOwned", all);
        BuildItem next3 = (BuildItem)Call(f, "FindNextBuildItem", st);
        Check(next3 == null, "all marked -> no next item");
        // context text mentions items and does not list them as 'next'
        SetField(f, "_manualOwned", manual);
        string ctx = (string)Call(f, "BuildContextText", st, true);
        Check(ctx.Contains("отмечено купленным"), "context marks manually owned item: " + ctx.Replace("\r\n", " | ").Substring(0, Math.Min(240, ctx.Length)));

        // 4) components text excludes manually owned component
        BuildItem nextB = null; foreach (BuildItem b in plan) if (b.PhaseOrder > 0) { nextB = b; break; }
        SetField(f, "_manualOwned", new HashSet<int>());
        // reset items empty state so first non-start item is next
        GsiState st0 = GsiServer.Parse(json.Replace("\"id\":63,\"name\":\"item_power_treads\",\"count\":1", "\"id\":0,\"name\":\"empty\""));
        BuildItem first = (BuildItem)Call(f, "FindNextBuildItem", st0);
        SetField(f, "_manualOwned", new HashSet<int>());
        List<ItemInfo> miss;
        string comp1 = (string)Call(f, "BuildComponentsText", st0, first, null);
        // call with out param via reflection requires args array mutation
        object[] args = new object[] { st0, first, null };
        comp1 = (string)f.GetType().GetMethod("BuildComponentsText", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, args);
        Console.WriteLine("components before mark (" + first.Name + "): " + comp1);
        // mark root item manually -> components empty (item already owned)
        SetField(f, "_manualOwned", new HashSet<int> { first.ItemId });
        object[] args2 = new object[] { st0, first, null };
        string comp2 = (string)f.GetType().GetMethod("BuildComponentsText", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, args2);
        Check(comp1.Length > 0 && comp2.Length == 0, "components text empty when item manually owned");

        try { f.Close(); f.Dispose(); } catch { }
        Console.WriteLine(_fail == 0 ? "ALL OWNED TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
