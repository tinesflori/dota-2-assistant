using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DotaAssistant;

class OverlayBuyTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }
    static object GetField(object o, string n) { return o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o); }
    static void SetField(object o, string n, object v) { o.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, v); }
    static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Invoke(o, args); }

    static GsiState MakeState(string itemsJson)
    {
        string json = "{\"provider\":{\"appid\":570},\"map\":{\"matchid\":\"777\",\"clock_time\":540,\"game_state\":\"DOTA_GAMERULES_STATE_GAME_IN_PROGRESS\"}," +
            "\"player\":{\"accountid\":\"1265515258\",\"activity\":\"playing\",\"gold\":250,\"gpm\":420,\"xpm\":420,\"team_name\":\"radiant\"}," +
            "\"hero\":{\"id\":8,\"name\":\"npc_dota_hero_juggernaut\",\"level\":8,\"alive\":true,\"health\":950,\"max_health\":1000}," +
            "\"items\":{" + itemsJson + "}}";
        return GsiServer.Parse(json);
    }

    static string ItemSlot(int id, string key)
    {
        string k = (key ?? "").StartsWith("item_") ? key : "item_" + key;
        return "\"slot0\":{\"id\":" + id.ToString(CultureInfo.InvariantCulture) + ",\"name\":\"" + k.Replace("\"", "") + "\",\"count\":1}";
    }

    [STAThread]
    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        string settingsPath = AppPaths.SettingsFile;
        byte[] backup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        MainForm mf = null;
        try
        {
            HeroInfo hero; string err;
            List<BuildItem> plan = OpenDota.BuildPlan(8, 1, out hero, out err);
            Check(plan != null && plan.Count > 1, "Juggernaut pos 1 plan loaded: " + (plan != null ? plan.Count : 0));
            mf = new MainForm(true);
            IntPtr h = mf.Handle;
            SetField(mf, "_buildHeroId", 8);
            SetField(mf, "_buildPosition", 1);
            SetField(mf, "_buildItems", plan);
            // reset tracking state like at match start
            Call(mf, "ResetItemTracking");
            GsiState st0 = MakeState("");
            SetField(mf, "_demoState", st0);
            AppSettings s = GetField(mf, "_settings") as AppSettings;
            s.OverlayMode = "full"; s.OverlayScale = 100; s.OverlayShowBar = false; s.OverlayUseCustomPos = false; s.OverlayShowTips = true;
            MethodInfo showOverlay = typeof(MainForm).GetMethod("ShowOverlay", BindingFlags.NonPublic | BindingFlags.Instance);
            showOverlay.Invoke(mf, null);
            Application.DoEvents();
            OverlayService svc = GetField(mf, "_overlayService") as OverlayService;
            OverlayForm ov = svc != null ? svc.Window : null;
            Check(ov != null && ov.Visible, "overlay visible in demo");
            if (ov == null) return 1;
            ov.Location = new Point(-4000, -4000);

            // 1) initial snapshot + overlay content: advice for the first missing item
            Call(mf, "TrackItems", st0);
            Call(mf, "UpdateBuildOwnership", st0);
            Call(mf, "TryUpdateOverlay", st0);
            Application.DoEvents();
            BuildItem advised = (BuildItem)Call(mf, "FindNextBuildItem", st0);
            Check(advised != null, "initial advised next item: " + (advised != null ? advised.Name : "null"));
            if (advised == null) return 1;
            Label lblNext = GetField(ov, "lblNext") as Label;
            Label lblEvent = GetField(ov, "lblEvent") as Label;
            string firstNextText = lblNext != null ? lblNext.Text : "";
            string advisedLabel = (string)Call(mf, "BuildItemLabel", advised);
            Console.WriteLine("  overlay next before purchase: " + firstNextText);
            Check(firstNextText.Contains(advisedLabel), "overlay shows advised item before purchase: " + advised.Name);
            Check((int)GetField(mf, "_advisedNextId") == advised.ItemId, "_advisedNextId = advised item id");

            // 2) player buys exactly the advised item -> GSI inventory now contains it
            string key = advised.Key;
            if (string.IsNullOrEmpty(key))
            {
                ItemInfo ii = OpenDota.FindItem(advised.ItemId);
                key = ii != null ? ii.Key : "";
            }
            GsiState st1 = MakeState(ItemSlot(advised.ItemId, key));
            SetField(mf, "_demoState", st1);
            // simulate the GSI update cycle: item tracking -> ownership -> overlay (as ProcessGsiState/timer do)
            Call(mf, "TrackItems", st1);
            Call(mf, "UpdateBuildOwnership", st1);
            Call(mf, "TryUpdateOverlay", st1);
            Application.DoEvents();

            BuildItem next2 = (BuildItem)Call(mf, "FindNextBuildItem", st1);
            string ev = (string)GetField(mf, "_lastEventText");
            string ovEv = lblEvent != null ? lblEvent.Text : "";
            string nextText = lblNext != null ? lblNext.Text : "";
            string next2Label = next2 != null ? (string)Call(mf, "BuildItemLabel", next2) : "";
            Console.WriteLine("  event: " + ev);
            Console.WriteLine("  overlay event: " + ovEv);
            Console.WriteLine("  overlay next after purchase: " + nextText);
            Check(next2 != null && next2.ItemId != advised.ItemId, "next item changed after buying advised: " + (next2 != null ? next2.Name : "null"));
            Check(ev.Contains("Куплено") || ev.Contains("Bought"), "purchase event created: " + ev);
            Check(ev.Contains(advised.Name) && (next2 == null || ev.Contains(next2.Name)), "event names bought item and next item: " + ev);
            Check(ovEv.Contains("Куплено") || ovEv.Contains("Bought"), "overlay event line shows purchase confirmation: " + ovEv);
            if (next2 != null)
            {
                Check(nextText.Contains(next2Label) && !nextText.Contains(advisedLabel), "overlay immediately shows the next item, not the bought one: " + nextText);
                Check((int)GetField(mf, "_advisedNextId") == next2.ItemId, "_advisedNextId updated to next item");
            }

            // 3) item temporarily disappears from GSI (courier/consumed): overlay must not revert to the bought item
            GsiState st2 = MakeState("");
            SetField(mf, "_demoState", st2);
            Call(mf, "TrackItems", st2);
            Call(mf, "UpdateBuildOwnership", st2);
            Call(mf, "TryUpdateOverlay", st2);
            Application.DoEvents();
            BuildItem next3 = (BuildItem)Call(mf, "FindNextBuildItem", st2);
            string nextText2 = lblNext != null ? lblNext.Text : "";
            Check(next3 != null && next2 != null && next3.ItemId == next2.ItemId, "courier gap: next item stays " + (next2 != null ? next2.Name : "?") + " (got " + (next3 != null ? next3.Name : "null") + ")");
            if (next3 != null) Check(nextText2.Contains(next2Label), "courier gap: overlay keeps next item: " + nextText2);

            // 4) after remembered-item expiry (90 s) the sold/missing item is no longer treated as owned
            Dictionary<int, DateTime> mem = GetField(mf, "_missingOwnedUntil") as Dictionary<int, DateTime>;
            if (mem != null && mem.ContainsKey(advised.ItemId)) mem[advised.ItemId] = DateTime.UtcNow.AddSeconds(-1);
            Call(mf, "TrackItems", st2);
            HashSet<int> owned = (HashSet<int>)Call(mf, "CurrentOwnedSet", st2);
            Check(owned != null && !owned.Contains(advised.ItemId), "remembered item expires after 90 s");
        }
        catch (Exception ex)
        {
            Console.WriteLine("UNHANDLED: " + (ex.InnerException != null ? ex.InnerException.ToString() : ex.ToString()));
            _fail++;
        }
        finally
        {
            try { if (mf != null) { mf.Close(); mf.Dispose(); } } catch { }
            try
            {
                if (backup != null) File.WriteAllBytes(settingsPath, backup);
                else if (File.Exists(settingsPath)) File.Delete(settingsPath);
            }
            catch { }
        }
        Console.WriteLine(_fail == 0 ? "ALL OVERLAY BUY TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
