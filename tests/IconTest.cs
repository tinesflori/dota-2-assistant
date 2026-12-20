using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using DotaAssistant;

class IconTest
{
    static int _fail = 0;
    static void Check(bool cond, string name) { Console.WriteLine((cond ? "PASS " : "FAIL ") + name); if (!cond) _fail++; }

    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        AppPaths.EnsureDirs();
        OpenDota.WarmupCaches();
        ItemInfo bkb = OpenDota.FindItemByKey("black_king_bar");
        Check(bkb != null && !string.IsNullOrEmpty(bkb.Img), "BKB Img loaded: " + (bkb != null ? bkb.Img : "null"));
        Check(ItemImages.IconUrl("black_king_bar", bkb).StartsWith("https://cdn.cloudflare.steamstatic.com/apps/dota2/images/"), "icon URL: " + ItemImages.IconUrl("black_king_bar", bkb));

        string[] keys = new string[] { "power_treads", "black_king_bar", "mithril_hammer", "ogre_axe", "boots", "gloves", "belt_of_strength", "blink", "ward_observer", "aghanims_shard" };
        int ready = 0;
        object lk = new object();
        foreach (string k in keys)
        {
            ItemImages.EnsureAsync(k, delegate(string key) { lock (lk) { ready++; } });
        }
        DateTime end = DateTime.Now.AddSeconds(25);
        while (DateTime.Now < end)
        {
            int ok = 0;
            foreach (string k in keys) if (ItemImages.GetCached(k) != null) ok++;
            if (ok == keys.Length) break;
            Thread.Sleep(200);
        }
        foreach (string k in keys)
        {
            System.Drawing.Image img = ItemImages.GetCached(k);
            Console.WriteLine("  " + k + " -> " + (img != null ? img.Width + "x" + img.Height : "MISSING"));
            if (img != null) { img.Dispose(); ready++; }
        }
        int cached = 0;
        foreach (string k in keys) if (ItemImages.GetCached(k) != null) cached++;
        Check(cached == keys.Length, "all " + keys.Length + " icons cached (" + cached + "), dir=" + ItemImages.CacheDir);

        // REGRESSION: EnsureAsync for an already cached icon MUST NOT invoke callback (иначе бесконечный цикл BeginInvoke и зависание UI)
        int cbCount = 0;
        ItemImages.EnsureAsync("black_king_bar", delegate(string k) { Interlocked.Increment(ref cbCount); });
        Thread.Sleep(300);
        Check(cbCount == 0, "EnsureAsync(cached) does not fire callback (count=" + cbCount + ")");

        // new uncached icon downloads and fires callback exactly once (временно прячем уже закэшированную копию)
        string newKey = "ultimate_scepter";
        string newPath = ItemImages.PathFor(newKey);
        byte[] newBackup = File.Exists(newPath) ? File.ReadAllBytes(newPath) : null;
        try
        {
            if (File.Exists(newPath)) File.Delete(newPath);
            int cb2 = 0;
            ItemImages.EnsureAsync(newKey, delegate(string k) { Interlocked.Increment(ref cb2); });
            DateTime end2 = DateTime.Now.AddSeconds(15);
            while (DateTime.Now < end2 && ItemImages.GetCached(newKey) == null) Thread.Sleep(150);
            Thread.Sleep(300);
            Check(ItemImages.GetCached(newKey) != null && cb2 == 1, "EnsureAsync(new) downloads and fires callback once (cb=" + cb2 + ")");
        }
        finally
        {
            try { if (newBackup != null) File.WriteAllBytes(newPath, newBackup); } catch { }
        }

        // unknown key must fail gracefully (no infinite loop, callback not fired)
        int cb3 = 0;
        ItemImages.EnsureAsync("definitely_not_an_item_xyz", delegate(string k) { Interlocked.Increment(ref cb3); });
        Thread.Sleep(1500);
        Check(ItemImages.GetCached("definitely_not_an_item_xyz") == null && cb3 == 0, "unknown item icon returns null, no callback");

        Console.WriteLine(_fail == 0 ? "ALL ICON TESTS PASSED" : ("FAILED: " + _fail));
        return _fail == 0 ? 0 : 1;
    }
}
