using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using DotaAssistant;

class TestRunner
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
        string root = AppPaths.Root;

        // 1. rules load + regex validation
        string err;
        RuleEngine eng = RuleEngine.Load(Path.Combine(root, "rules.json"), out err);
        Console.WriteLine("rules error: '" + err + "', count: " + eng.Rules.Count);
        Check(err.Length == 0 && eng.Rules.Count >= 18, "rules loaded");

        // validate every regex directly
        JavaScriptSerializer ser = new JavaScriptSerializer();
        ser.MaxJsonLength = 16 * 1024 * 1024;
        Dictionary<string, object> raw = ser.DeserializeObject(File.ReadAllText(Path.Combine(root, "rules.json"), Encoding.UTF8)) as Dictionary<string, object>;
        object[] rarr = raw["rules"] as object[];
        int badRx = 0, totalRx = 0;
        foreach (object ro in rarr)
        {
            Dictionary<string, object> rd = ro as Dictionary<string, object>;
            string id = rd["id"] as string;
            foreach (string key in new string[] { "any", "all", "none" })
            {
                object[] pats = rd.ContainsKey(key) ? rd[key] as object[] : null;
                if (pats == null) continue;
                foreach (object po in pats)
                {
                    totalRx++;
                    try { new Regex((string)po, RegexOptions.IgnoreCase | RegexOptions.Singleline); }
                    catch (Exception ex) { badRx++; Console.WriteLine("BAD REGEX in " + id + ": " + po + " -> " + ex.Message); }
                }
            }
        }
        Console.WriteLine("regex total=" + totalRx + " bad=" + badRx);
        Check(badRx == 0, "all regex valid");

        // 2. matching tests
        string[,] tests = new string[,] {
            { "Dota 2 has crashed\nК сожалению, Dota 2 аварийно завершилась.", "dota_crash" },
            { "Прекращена работа программы dota2.exe", "dota_crash" },
            { "Не удалось подключиться к сети Steam.", "steam_connect" },
            { "Could not connect to Steam network", "steam_connect" },
            { "Нет соединения с координатором игры Dota 2", "gc_unavailable" },
            { "Unable to connect to the Dota 2 game coordinator", "gc_unavailable" },
            { "Вы были отключены от сервера", "server_disconnect" },
            { "Server is not responding", "server_timeout" },
            { "Packet loss: 12% in", "net_quality" },
            { "Похоже, Dota 2 уже запущена.", "already_running" },
            { "VAC was unable to initialize", "vac_error" },
            { "Поиск игры временно недоступен", "account_restricted" },
            { "Steam must be running to play this game", "steam_not_running" },
            { "Unable to load DLL 'xinput1_3.dll'", "dll_error" },
            { "Failed to create D3D11 device", "directx_error" },
            { "Видеодрайвер перестал отвечать и был успешно восстановлен", "directx_error" },
            { "Out of memory", "out_of_memory" },
            { "Недостаточно места на диске", "disk_error" },
            { "Файлы игры повреждены", "corrupt_files" },
            { "Ошибка обновления Dota 2", "update_issue" },
            { "Logon denied", "login_failed" },
            { "Failed to initialize audio device", "audio_error" },
            { "Ошибка загрузки аддона", "addon_error" },
            { "Unable to load profile", "profile_load" },
            { "Steam - Fatal Error", "steam_error_generic" },
            { "Программа не отвечает", "generic_app_error" },
            { "Dota 2 не отвечает", "dota_hang" }
        };
        for (int i = 0; i < tests.GetLength(0); i++)
        {
            List<RuleMatch> ms = eng.Match(tests[i, 0]);
            bool found = false;
            StringBuilder ids = new StringBuilder();
            foreach (RuleMatch m in ms) { if (m.Rule.Id == tests[i, 1]) found = true; ids.Append(m.Rule.Id + " "); }
            Check(found, "match '" + tests[i, 0].Replace("\n", " / ") + "' -> " + ids.ToString().Trim());
        }
        // negative test: gameplay text should not trigger
        List<RuleMatch> neg = eng.Match("TECHIES  Ready  Last Hit: 0.00  DPS  Buy Scepter Shard Wards");
        Check(neg.Count == 0, "gameplay HUD text has no matches (" + neg.Count + ")");

        // 3. OCR test on a realistic screenshot (game frame + error dialog)
        using (Bitmap bmp = new Bitmap(@"C:\Temp\opencode\composite.png"))
        {
            byte[] png = ScreenCapture.ToPng(bmp);
            Dictionary<string, object> d = new Dictionary<string, object>();
            OcrResult ocr = OcrService.Recognize(png, "rus+eng");
            Console.WriteLine("--- OCR (" + ocr.Seconds.ToString("0.00") + " s, err='" + ocr.Error + "') ---");
            Console.WriteLine(ocr.Text);
            Console.WriteLine("--- end OCR ---");
            Check(ocr.Error.Length == 0 && ocr.Text.Length > 20, "OCR returned text");
            List<RuleMatch> ms = eng.Match(ocr.Text);
            StringBuilder ids = new StringBuilder();
            foreach (RuleMatch m in ms) ids.Append(m.Rule.Id + " ");
            Console.WriteLine("matched: " + ids.ToString());
            Check(ids.ToString().Contains("dota_crash") && ids.ToString().Contains("steam_connect") && ids.ToString().Contains("vac_error") && ids.ToString().Contains("already_running") && ids.ToString().Contains("net_quality"), "OCR text matched expected rules");
            byte[] jpeg = ScreenCapture.ToJpeg(bmp, 1600, 80);
            Check(jpeg.Length > 5000 && jpeg.Length < 900000, "JPEG bytes size " + jpeg.Length);
        }

        // 4. Diagnostics
        string diag = Diagnostics.Collect();
        Console.WriteLine("--- DIAG (" + diag.Length + " chars) ---");
        Console.WriteLine(diag);
        File.WriteAllText(@"C:\Temp\opencode\diag_test.txt", diag, new UTF8Encoding(false));
        Check(diag.Contains("Dota 2:") && diag.Contains("Пинг"), "diagnostics collected");

        // 5. OpenDota (без сети: HttpGetOverride возвращает детерминированный мок)
        long acc; string perr;
        bool ok = OpenDota.TryParseAccountId("https://steamcommunity.com/profiles/76561199225780986/", out acc, out perr);
        Check(ok && acc == 1265515258L, "account id parse -> " + acc);
        Console.WriteLine("detected account: " + OpenDota.DetectAccountId());
        long t1 = DateTimeOffset.UtcNow.AddHours(-2).ToUnixTimeSeconds();
        long t2 = DateTimeOffset.UtcNow.AddHours(-5).ToUnixTimeSeconds();
        string mockRecent = "[{\"match_id\":990001,\"hero_id\":8,\"kills\":8,\"deaths\":3,\"assists\":9,\"gold_per_min\":520,\"xp_per_min\":540,\"last_hits\":210,\"denies\":12,\"duration\":2400,\"hero_damage\":25000,\"tower_damage\":4500,\"hero_healing\":0,\"game_mode\":22,\"start_time\":" + t1 + ",\"radiant_win\":true,\"player_slot\":0}," +
            "{\"match_id\":990002,\"hero_id\":5,\"kills\":2,\"deaths\":6,\"assists\":14,\"gold_per_min\":340,\"xp_per_min\":390,\"last_hits\":45,\"denies\":2,\"duration\":2100,\"hero_damage\":9000,\"tower_damage\":500,\"hero_healing\":1200,\"game_mode\":22,\"start_time\":" + t2 + ",\"radiant_win\":false,\"player_slot\":129}]";
        string mockHeroes = "{\"1\":{\"id\":1,\"localized_name\":\"Anti-Mage\"},\"5\":{\"id\":5,\"localized_name\":\"Crystal Maiden\"},\"8\":{\"id\":8,\"localized_name\":\"Juggernaut\"}}";
        OpenDota.HttpGetOverride = delegate(string url)
        {
            if (url.IndexOf("/recentMatches", StringComparison.OrdinalIgnoreCase) >= 0) return mockRecent;
            if (url.IndexOf("/constants/heroes", StringComparison.OrdinalIgnoreCase) >= 0) return mockHeroes;
            return "{}";
        };
        string gerr;
        List<MatchInfo> matches = OpenDota.GetRecentMatches(1265515258L, out gerr);
        OpenDota.HttpGetOverride = null;
        Check(gerr.Length == 0 && matches.Count == 2, "recent matches loaded from OpenDota mock: " + matches.Count + " err=" + gerr);
        if (matches.Count > 0)
        {
            Check(matches[0].MatchId == 990001 && matches[0].HeroId == 8 && matches[0].Gpm == 520 && matches[0].Win && matches[0].Duration == 2400, "OpenDota mock match parsed (id/hero/GPM/win/duration)");
            Console.WriteLine("--- SUMMARY ---");
            Console.WriteLine(OpenDota.AnalyzeSummary(matches));
            Console.WriteLine("--- MATCH 0 ---");
            Console.WriteLine(OpenDota.AnalyzeMatch(matches[0], matches));
            Check(matches[0].HeroName != null && matches[0].HeroName.Length > 0, "hero name resolved: " + matches[0].HeroName);
        }
        else Check(false, "OpenDota mock returned matches");

        Console.WriteLine(_fail == 0 ? "ALL TESTS PASSED" : ("FAILED: " + _fail));
        Environment.ExitCode = _fail == 0 ? 0 : 1;
    }
}
