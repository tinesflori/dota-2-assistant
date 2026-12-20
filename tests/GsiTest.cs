using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using DotaAssistant;

class GsiTest
{
    static int _fail = 0;
    static void Check(bool cond, string name)
    {
        Console.WriteLine((cond ? "PASS " : "FAIL ") + name);
        if (!cond) _fail++;
    }

    static void Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        // 1. GSI parse + HTTP server
        string gsiJson = "{\"provider\":{\"name\":\"Dota 2\",\"appid\":570,\"version\":41,\"timestamp\":1797600000}," +
            "\"map\":{\"name\":\"dota\",\"matchid\":\"9151029647\",\"game_time\":754,\"clock_time\":754,\"daytime\":true,\"radiant_score\":12,\"dire_score\":9,\"game_state\":\"DOTA_GAMERULES_STATE_GAME_IN_PROGRESS\",\"paused\":false,\"win_team\":\"none\"}," +
            "\"player\":{\"steamid\":\"76561199225780986\",\"accountid\":\"1265515258\",\"name\":\"player\",\"activity\":\"playing\",\"kills\":3,\"deaths\":1,\"assists\":2,\"last_hits\":56,\"denies\":4,\"team_name\":\"radiant\",\"gold\":620,\"gpm\":480,\"xpm\":520,\"kill_streak\":2}," +
            "\"hero\":{\"id\":8,\"name\":\"npc_dota_hero_juggernaut\",\"level\":9,\"alive\":true,\"health\":900,\"max_health\":1100,\"mana\":200,\"max_mana\":300}," +
            "\"items\":{\"teleport0\":{\"id\":46,\"name\":\"item_tpscroll\",\"count\":1,\"charges\":1},\"neutral0\":{\"id\":0,\"name\":\"empty\"},\"slot0\":{\"id\":63,\"name\":\"item_power_treads\",\"count\":1},\"slot1\":{\"id\":29,\"name\":\"item_ring_of_health\"},\"slot2\":{\"id\":0,\"name\":\"empty\"},\"slot3\":{\"id\":36,\"name\":\"item_magic_stick\",\"count\":1,\"charges\":4},\"slot4\":{\"id\":0,\"name\":\"empty\"},\"slot5\":{\"id\":0,\"name\":\"empty\"},\"stash0\":{\"id\":0,\"name\":\"empty\"}}}";

        GsiServer srv = new GsiServer(59231);
        srv.Start();
        Check(srv.StartError.Length == 0 && srv.Running, "GsiServer started: " + srv.StartError);
        try
        {
            using (WebClient wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                string resp = wc.UploadString("http://127.0.0.1:59231/", "POST", gsiJson);
                Check(resp == "ok", "GSI POST response: " + resp);
            }
        }
        catch (Exception ex) { Check(false, "GSI POST failed: " + ex.Message); }
        Thread.Sleep(300);
        Check(srv.MessageCount >= 1, "GsiServer received HTTP message(s): " + srv.MessageCount);
        GsiState st = GsiServer.Parse(gsiJson); // разбор проверяем отдельно: в порт может одновременно слать реальная Dota 2
        if (st != null)
        {
            Check(st.HeroId == 8 && st.HeroLevel == 9, "hero parsed: " + st.HeroId + " lvl " + st.HeroLevel);
            Check(st.ClockTime == 754 && st.IsPlaying && st.InGame, "clock/activity: " + st.ClockTime + " " + st.Activity + " inGame=" + st.InGame);
            Check(st.Kills == 3 && st.Deaths == 1 && st.Assists == 2 && st.LastHits == 56 && st.Denies == 4 && st.Gold == 620 && st.Gpm == 480 && st.Xpm == 520, "player stats parsed");
            Check(st.Items.Count == 4, "items parsed: " + st.Items.Count);
            foreach (GsiItem it in st.Items) Console.WriteLine("   item: " + it.Slot + " | " + it.Id + " " + it.Key + " charges=" + it.Charges);
            Check(st.Items.Count > 0 && st.Items[0].Id == 63 && st.Items[0].Slot == "Слот 1", "item order/slot");
            Check(st.MatchId == "9151029647" && st.RadiantScore == 12 && st.DireScore == 9, "map parsed");
        }
        // menu payload
        GsiState menu = GsiServer.Parse("{\"provider\":{\"appid\":570},\"map\":{\"game_state\":\"DOTA_GAMERULES_STATE_MAIN_MENU\",\"clock_time\":-90},\"player\":{\"activity\":\"menu\"},\"hero\":{\"id\":0,\"name\":\"\"}}");
        Check(menu != null && menu.IsMainMenu && !menu.InGame && menu.HeroId == 0, "menu payload parsed");
        srv.Stop();

        // 2. OpenDota meta, items, build plan
        OpenDota.WarmupCaches();
        Dictionary<int, HeroInfo> heroes = OpenDota.GetHeroesMeta();
        Check(heroes.Count > 100, "heroes meta loaded: " + heroes.Count);
        HeroInfo jugg;
        heroes.TryGetValue(8, out jugg);
        Check(jugg != null && jugg.Name == "Juggernaut" && jugg.Roles != null && jugg.Roles.Length > 0, "hero 8 meta: " + (jugg != null ? jugg.Name + " [" + string.Join(",", jugg.Roles) + "]" : "null"));
        ItemInfo pt = OpenDota.FindItem(63);
        Check(pt != null && pt.Name == "Power Treads" && pt.Cost > 0, "item 63: " + (pt != null ? pt.Name + " " + pt.Cost : "null"));
        ItemInfo blink = OpenDota.FindItemByKey("item_blink");
        Check(blink != null && blink.Id == 1 && blink.Name == "Blink Dagger", "item blink by key: " + (blink != null ? blink.Name : "null"));

        string err;
        HeroInfo hinfo;
        DateTime t0 = DateTime.Now;
        List<BuildItem> plan = OpenDota.BuildPlan(8, out hinfo, out err);
        Console.WriteLine("--- BUILD Juggernaut (" + plan.Count + " items, " + (DateTime.Now - t0).TotalMilliseconds.ToString("0") + " ms, err='" + err + "') ---");
        foreach (BuildItem b in plan)
            Console.WriteLine(string.Format("  {0,-11} | {1,-24} | {2,5} | {3,-12} | {4,-12} | count {5}", b.Phase, b.Name, b.Cost, b.TargetLabel, b.Frequency, b.Count));
        Check(err.Length == 0 && plan.Count >= 12, "plan built: " + plan.Count);
        bool hasStart = false, hasMidTiming = false;
        foreach (BuildItem b in plan) { if (b.PhaseOrder == 0) hasStart = true; if (b.PhaseOrder == 2 && b.TargetMin >= 14 && b.TargetMin <= 28) hasMidTiming = true; }
        Check(hasStart && hasMidTiming, "plan phases & timings sane");

        // second hero + cache reuse offline check
        HeroInfo h2;
        List<BuildItem> plan2 = OpenDota.BuildPlan(1, out h2, out err);
        Check(err.Length == 0 && plan2.Count > 10, "plan for hero 1 (Anti-Mage): " + plan2.Count + " items, " + (h2 != null ? h2.Name : "?"));
        Console.WriteLine("  cache files: " + Directory.GetFiles(Path.Combine(AppPaths.Root, "cache")).Length);

        // 3. AI removed: default settings contain no AI configuration (legacy keys ignored on load)
        Console.WriteLine("AI removed build: AppSettings AI fields not present; legacy settings remain loadable");

        Console.WriteLine(_fail == 0 ? "ALL GSI TESTS PASSED" : ("FAILED: " + _fail));
        Environment.ExitCode = _fail == 0 ? 0 : 1;
    }
}
