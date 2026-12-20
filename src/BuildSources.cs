using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace DotaAssistant
{
    // ============================ МОДЕЛЬ СКИЛЛ-БИЛДА И ТАЛАНТОВ ============================

    public class SkillBuildStep
    {
        public int Level { get; set; }
        public string Name { get; set; }
        public string Key { get; set; }
        public bool IsTalent { get; set; }
        public SkillBuildStep() { Name = ""; Key = ""; }
    }

    public class TalentOption
    {
        public string Name { get; set; }
        public double PickRate { get; set; }
        public double WinRate { get; set; }
        public TalentOption() { Name = ""; }
    }

    public class TalentTier
    {
        public int Level { get; set; }
        public TalentOption Left { get; set; }
        public TalentOption Right { get; set; }
        /// <summary>0 — левый талант, 1 — правый, -1 — нет данных о выборе.</summary>
        public int Picked { get; set; }
        public TalentTier()
        {
            Left = new TalentOption();
            Right = new TalentOption();
            Picked = -1;
        }
    }

    public class HeroBuildExtras
    {
        public string Source { get; set; }
        public List<SkillBuildStep> Steps { get; set; }
        public List<TalentTier> Talents { get; set; }
        public string Note { get; set; }
        public HeroBuildExtras()
        {
            Source = "";
            Steps = new List<SkillBuildStep>();
            Talents = new List<TalentTier>();
            Note = "";
        }
        public bool HasSkills { get { return (Steps != null && Steps.Count > 0) || (Talents != null && Talents.Count > 0); } }
    }

    public class HeroBuildData
    {
        public string Source { get; set; }
        public List<BuildItem> Items { get; set; }
        public HeroBuildExtras Extras { get; set; }
        public bool IsCustom { get; set; }
        public int ResolvedPosition { get; set; }
        public string Note { get; set; }
        public string Error { get; set; }
        public List<SituationalItem> Situational { get; set; }
        public List<HeroArtifactPick> Artifacts { get; set; }
        public HeroBuildData()
        {
            Source = "opendota";
            Items = new List<BuildItem>();
            Extras = new HeroBuildExtras();
            Situational = new List<SituationalItem>();
            Artifacts = new List<HeroArtifactPick>();
            Note = "";
            Error = "";
        }
    }

    // ============================ DOTABUFF (через r.jina.ai, с кэшем) ============================

    public class DotabuffItemStat
    {
        public string Name { get; set; }
        public long Matches { get; set; }
        public double WinRate { get; set; }
        public DotabuffItemStat() { Name = ""; }
    }

    public class DbTalentOption
    {
        public string Name { get; set; }
        public double PickRate { get; set; }
        public double WinRate { get; set; }
        public DbTalentOption() { Name = ""; }
    }

    public class DbTalentTier
    {
        public int Level { get; set; }
        public List<DbTalentOption> Options { get; set; }
        public DbTalentTier() { Options = new List<DbTalentOption>(); }
        public double BestPickRate
        {
            get
            {
                double best = 0;
                if (Options != null) foreach (DbTalentOption o in Options) if (o != null && o.PickRate > best) best = o.PickRate;
                return best;
            }
        }
    }

    public class DbSkillPick
    {
        public int Level { get; set; }
        public string Name { get; set; }
        public string Key { get; set; }
        public bool IsTalent { get; set; }
        public DbSkillPick() { Name = ""; Key = ""; }
    }

    public class DotabuffHeroData
    {
        public DateTime FetchedUtc { get; set; }
        public string Slug { get; set; }
        public List<DotabuffItemStat> Items { get; set; }
        public List<DbTalentTier> Talents { get; set; }
        public List<DbSkillPick> SkillPicks { get; set; }
        public DotabuffHeroData()
        {
            Slug = "";
            Items = new List<DotabuffItemStat>();
            Talents = new List<DbTalentTier>();
            SkillPicks = new List<DbSkillPick>();
        }
        public bool HasItems { get { return Items != null && Items.Count > 0; } }
        public bool HasBuilds { get { return (Talents != null && Talents.Count > 0) || (SkillPicks != null && SkillPicks.Count > 0); } }
        public bool IsFresh(double hours)
        {
            return FetchedUtc != DateTime.MinValue && (DateTime.UtcNow - FetchedUtc.ToUniversalTime()).TotalHours < hours;
        }
    }

    public static class DotabuffSource
    {
        public const double CacheHours = 72;

        public static string CacheFile(int heroId)
        {
            return Path.Combine(AppPaths.CacheDir, "dotabuff_" + heroId.ToString(CultureInfo.InvariantCulture) + ".json");
        }

        /// <summary>Slug героя для Dotabuff из отображаемого имени: Nature's Prophet → natures-prophet.</summary>
        public static string HeroSlug(HeroInfo hero)
        {
            string name = hero != null && !string.IsNullOrEmpty(hero.Name) ? hero.Name : "";
            if (name.Length == 0) return "";
            string norm;
            try { norm = name.Normalize(NormalizationForm.FormD); }
            catch { norm = name; }
            StringBuilder sb = new StringBuilder();
            bool lastDash = false;
            foreach (char raw in norm)
            {
                char c = raw;
                try
                {
                    if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                }
                catch { }
                c = char.ToLowerInvariant(c);
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    sb.Append(c);
                    lastDash = false;
                }
                else if (c == '\'' || c == '\u2019' || c == '.' || c == ':')
                {
                    // апострофы и точки в slug Dotabuff опускаются
                }
                else if (c == ' ' || c == '-' || c == '_' || c == '/')
                {
                    if (sb.Length > 0 && !lastDash) { sb.Append('-'); lastDash = true; }
                }
            }
            return sb.ToString().Trim('-');
        }

        public static DotabuffHeroData Load(int heroId, HeroInfo hero, bool forceRefresh, out string error)
        {
            error = "";
            string slug = HeroSlug(hero);
            if (slug.Length == 0)
            {
                error = "Не удалось определить имя героя для Dotabuff.";
                return null;
            }
            string cache = CacheFile(heroId);
            DotabuffHeroData cached = TryLoadCache(cache);
            if (cached != null && !string.Equals(cached.Slug, slug, StringComparison.OrdinalIgnoreCase)) cached = null;
            bool fresh = !forceRefresh && cached != null && cached.IsFresh(CacheHours);
            if (fresh && cached.HasItems && cached.HasBuilds) return cached;

            DotabuffHeroData data = new DotabuffHeroData();
            data.Slug = slug;
            data.FetchedUtc = DateTime.UtcNow;
            if (cached != null)
            {
                if (cached.Items != null) data.Items = cached.Items;
                if (cached.Talents != null) data.Talents = cached.Talents;
                if (cached.SkillPicks != null) data.SkillPicks = cached.SkillPicks;
            }
            bool needItems = forceRefresh || data.Items.Count == 0 || (cached != null && !fresh);
            bool needBuilds = forceRefresh || (data.SkillPicks.Count == 0 && data.Talents.Count == 0) || (cached != null && !fresh);
            bool gotNew = false;
            List<string> errs = new List<string>();

            if (needItems)
            {
                string md = FetchWithRetry("https://r.jina.ai/https://www.dotabuff.com/heroes/" + slug + "/items", null, 2);
                if (md != null)
                {
                    List<DotabuffItemStat> items = ParseItemsMarkdown(md);
                    if (items.Count > 0) { data.Items = items; gotNew = true; }
                    else errs.Add("не удалось разобрать список предметов Dotabuff");
                }
                else errs.Add("Dotabuff/r.jina.ai не ответил по предметам");
            }
            if (needBuilds)
            {
                string html = FetchWithRetry("https://r.jina.ai/https://www.dotabuff.com/heroes/" + slug + "/builds", "html", 2);
                if (html != null)
                {
                    DotabuffHeroData parsed = ParseBuildsHtml(html);
                    if (parsed.SkillPicks.Count > 0) data.SkillPicks = parsed.SkillPicks;
                    if (parsed.Talents.Count > 0) data.Talents = parsed.Talents;
                    if (parsed.SkillPicks.Count > 0 || parsed.Talents.Count > 0) gotNew = true;
                    else errs.Add("не удалось разобрать скилл-билд Dotabuff");
                }
                else errs.Add("Dotabuff/r.jina.ai не ответил по скилл-билду");
            }
            if (gotNew || (fresh && cached != null))
            {
                try { SaveCache(cache, data); } catch { }
            }
            if (data.Items.Count == 0 && data.SkillPicks.Count == 0 && data.Talents.Count == 0)
            {
                error = errs.Count > 0 ? string.Join("; ", errs.ToArray()) : "Dotabuff недоступен";
                return data;
            }
            // частичное предупреждение (например, навыки не обновились, но кэш/предметы есть)
            error = errs.Count > 0 ? string.Join("; ", errs.ToArray()) : "";
            return data;
        }

        public static DotabuffHeroData TryLoadCache(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                DotabuffHeroData d = ser.Deserialize<DotabuffHeroData>(File.ReadAllText(file, Encoding.UTF8));
                if (d == null) return null;
                if (d.Items == null) d.Items = new List<DotabuffItemStat>();
                if (d.Talents == null) d.Talents = new List<DbTalentTier>();
                if (d.SkillPicks == null) d.SkillPicks = new List<DbSkillPick>();
                return d;
            }
            catch { return null; }
        }

        public static void SaveCache(string file, DotabuffHeroData data)
        {
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                File.WriteAllText(file, ser.Serialize(data), new UTF8Encoding(false));
            }
            catch { }
        }

        private static bool IsBlocked(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length < 300) return true;
            if (s.IndexOf("Just a moment", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (s.IndexOf("Enable JavaScript and cookies", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (s.IndexOf("Target URL returned error 403", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (s.IndexOf("Target URL returned error 5", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static string FetchWithRetry(string url, string returnFormat, int attempts)
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls | SecurityProtocolType.Tls11; } catch { }
            if (attempts > 2) attempts = 2;
            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "GET";
                    req.Timeout = 11000;
                    req.ReadWriteTimeout = 11000;
                    req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) DotaAssistant/1.0";
                    req.Accept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
                    req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                    if (!string.IsNullOrEmpty(returnFormat)) req.Headers["x-return-format"] = returnFormat;
                    if (i > 0) req.Headers["x-no-cache"] = "true";
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (Stream stream = resp.GetResponseStream())
                    using (StreamReader sr = new StreamReader(stream, Encoding.UTF8))
                    {
                        string body = sr.ReadToEnd();
                        if (!IsBlocked(body)) return body;
                    }
                }
                catch { }
                if (i < attempts - 1)
                {
                    try { Thread.Sleep(700); } catch { }
                }
            }
            return null;
        }

        private static string CleanText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, "\\s+", " ").Trim();
            return s;
        }

        private static double ParsePercent(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            double v;
            if (double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return 0;
        }

        /// <summary>Разбор HTML страницы /builds (через r.jina.ai с x-return-format: html).</summary>
        public static DotabuffHeroData ParseBuildsHtml(string html)
        {
            DotabuffHeroData data = new DotabuffHeroData();
            data.FetchedUtc = DateTime.UtcNow;
            if (string.IsNullOrEmpty(html)) return data;

            // --- Таланты: 4 строки (уровни 25/20/15/10), в каждой 2 ячейки + уровень
            try
            {
                MatchCollection rows = Regex.Matches(html, "<tr[^>]*class=\"[^\"]*talent-data-row[^\"]*\"[^>]*>([\\s\\S]*?)</tr>");
                foreach (Match row in rows)
                {
                    string r = row.Groups[1].Value;
                    Match lm = Regex.Match(r, "talent-level[^>]*>\\s*<div>\\s*(\\d+)\\s*</div>");
                    int level = 0;
                    if (lm.Success) int.TryParse(lm.Groups[1].Value, out level);
                    if (level <= 0) continue;
                    DbTalentTier tier = new DbTalentTier();
                    tier.Level = level;
                    MatchCollection cells = Regex.Matches(r, "<td[^>]*class=\"[^\"]*talent-cell[^\"]*\"[^>]*>([\\s\\S]*?)</td>");
                    foreach (Match cell in cells)
                    {
                        string c = cell.Groups[1].Value;
                        Match nm = Regex.Match(c, "talent-name-inner[^>]*>([^<]+)<");
                        string name = nm.Success ? CleanText(nm.Groups[1].Value) : "";
                        if (name.Length == 0) continue;
                        DbTalentOption opt = new DbTalentOption();
                        opt.Name = name;
                        Match pm = Regex.Match(c, "talent-pick-rate[^>]*>\\s*([0-9]+(?:[.,][0-9]+)?)\\s*%");
                        if (pm.Success) opt.PickRate = ParsePercent(pm.Groups[1].Value);
                        Match wm = Regex.Match(c, "Win Rate:\\s*([0-9]+(?:[.,][0-9]+)?)\\s*%");
                        if (wm.Success) opt.WinRate = ParsePercent(wm.Groups[1].Value);
                        tier.Options.Add(opt);
                    }
                    if (tier.Options.Count > 0) data.Talents.Add(tier);
                }
                data.Talents.Sort(delegate(DbTalentTier a, DbTalentTier b) { return a.Level.CompareTo(b.Level); });
            }
            catch { }

            // --- Скилл-билд: первый блок «Most Popular Builds» → <div class="build">…<div class="skill">…
            try
            {
                int mp = html.IndexOf("Most Popular Builds", StringComparison.OrdinalIgnoreCase);
                int from = mp >= 0 ? mp : 0;
                int buildStart = html.IndexOf("<div class=\"build\"", from, StringComparison.OrdinalIgnoreCase);
                if (buildStart < 0) buildStart = html.IndexOf("<div class='build'", from, StringComparison.OrdinalIgnoreCase);
                if (buildStart >= 0)
                {
                    int buildEnd = html.IndexOf("<div class=\"build\"", buildStart + 12, StringComparison.OrdinalIgnoreCase);
                    if (buildEnd < 0) buildEnd = html.IndexOf("<div class='build'", buildStart + 12, StringComparison.OrdinalIgnoreCase);
                    if (buildEnd < 0) buildEnd = Math.Min(html.Length, buildStart + 40000);
                    string chunk = html.Substring(buildStart, buildEnd - buildStart);
                    string[] parts = Regex.Split(chunk, "<div\\s+class=\"skill\"[^>]*>");
                    Dictionary<int, DbSkillPick> byLevel = new Dictionary<int, DbSkillPick>();
                    for (int i = 1; i < parts.Length; i++)
                    {
                        string part = parts[i];
                        Match am = Regex.Match(part, "alt=\"([^\"]+)\"");
                        if (!am.Success) continue;
                        string alt = CleanText(am.Groups[1].Value);
                        if (alt.Length == 0) continue;
                        bool isTalent = false;
                        string name = alt;
                        string key = "";
                        if (alt.StartsWith("Talent:", StringComparison.OrdinalIgnoreCase))
                        {
                            isTalent = true;
                            name = alt.Substring(7).Trim();
                            key = "★";
                        }
                        else
                        {
                            Match km = Regex.Match(part, "tw-text-\\[10px\\][^>]*>\\s*([^<]+?)\\s*<");
                            if (km.Success) key = CleanText(km.Groups[1].Value);
                        }
                        int infoIdx = part.IndexOf("<div class=\"info\"", StringComparison.OrdinalIgnoreCase);
                        if (infoIdx > 0) part = part.Substring(0, infoIdx);
                        MatchCollection choices = Regex.Matches(part, "<div\\s+class=\"entry choice\"[^>]*>\\s*(\\d+)\\s*</div>");
                        foreach (Match ch in choices)
                        {
                            int lvl;
                            if (!int.TryParse(ch.Groups[1].Value, out lvl)) continue;
                            if (lvl < 1 || lvl > 25 || byLevel.ContainsKey(lvl)) continue;
                            DbSkillPick pick = new DbSkillPick();
                            pick.Level = lvl;
                            pick.Name = name;
                            pick.Key = key;
                            pick.IsTalent = isTalent;
                            byLevel[lvl] = pick;
                        }
                    }
                    List<int> levels = new List<int>(byLevel.Keys);
                    levels.Sort();
                    foreach (int lvl in levels) data.SkillPicks.Add(byLevel[lvl]);
                }
            }
            catch { }
            return data;
        }

        /// <summary>Разбор markdown-таблицы «Most Used Items» со страницы /items (r.jina.ai).</summary>
        public static List<DotabuffItemStat> ParseItemsMarkdown(string md)
        {
            List<DotabuffItemStat> list = new List<DotabuffItemStat>();
            if (string.IsNullOrEmpty(md)) return list;
            string[] lines = md.Replace("\r", "").Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length < 8 || line[0] != '|') continue;
                if (line.IndexOf("Matches Played", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (line.IndexOf("---", StringComparison.Ordinal) >= 0) continue;
                string[] cells = line.Split('|');
                if (cells.Length < 5) continue;
                // cells[0] — пусто до первой |, cells[1] — иконка, cells[2] — имя, cells[3] — матчи, cells[4] — винрейт
                string nameCell = cells[2].Trim();
                string matchCell = cells[3].Trim();
                string winCell = cells[4].Trim();
                string name = "";
                Match lm = Regex.Match(nameCell, "\\[([^\\]]+)\\]\\([^)]*\\)");
                if (lm.Success) name = lm.Groups[1].Value;
                else name = Regex.Replace(nameCell, "<[^>]+>", "").Trim();
                name = CleanText(name);
                if (name.Length == 0 || name.IndexOf("Recipe", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                Match mm = Regex.Match(matchCell, "([0-9][0-9, ]*)");
                if (!mm.Success) continue;
                long matches = 0;
                string mtxt = mm.Groups[1].Value.Replace(",", "").Replace(" ", "");
                if (!long.TryParse(mtxt, NumberStyles.Integer, CultureInfo.InvariantCulture, out matches) || matches <= 0) continue;
                Match wm = Regex.Match(winCell, "([0-9]+(?:[.,][0-9]+)?)\\s*%");
                double win = wm.Success ? ParsePercent(wm.Groups[1].Value) : 0;
                DotabuffItemStat st = new DotabuffItemStat();
                st.Name = name;
                st.Matches = matches;
                st.WinRate = win;
                list.Add(st);
            }
            return list;
        }

        /// <summary>Собирает план предметов из статистики Dotabuff (старт-бай — по OpenDota/запасной).</summary>
        public static List<BuildItem> BuildPlan(int heroId, int pos, DotabuffHeroData data, out string error)
        {
            error = "";
            List<BuildItem> result = new List<BuildItem>();
            if (data == null || data.Items == null || data.Items.Count == 0)
            {
                error = "Нет списка предметов Dotabuff.";
                return result;
            }
            // Стартовый закуп — по данным OpenDota start_game_items (или запасной по роли)
            try
            {
                string perr;
                ItemPopularity pop = OpenDota.GetHeroPopularity(heroId, out perr);
                OpenDota.AddStartBuyItems(result, pop != null ? pop.Start : null, pos);
            }
            catch
            {
                OpenDota.AddStartBuyItems(result, null, pos);
            }

            // Справочник имя→предмет из актуального кэша OpenDota (патч 7.42)
            Dictionary<string, ItemInfo> byName = BuildNameMap();

            HashSet<string> skipKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tpscroll", "aegis", "bloodstone_drop", "gem_drop" };
            HashSet<string> usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Топ по «настоящим» предметам выборки (без чар/расходников/мусора): от него считаем частоту и роль-пороги.
            long topMatches = 0;
            foreach (DotabuffItemStat st in data.Items)
            {
                if (st == null || string.IsNullOrEmpty(st.Name) || st.Matches <= 0) continue;
                ItemInfo it;
                if (!byName.TryGetValue(NormalizeItemName(st.Name), out it) || it == null || it.Cost <= 0) continue;
                string k = it.Key ?? "";
                if (k.Length == 0 || skipKeys.Contains(k)) continue;
                if (!BuildSanitizer.IsMainCandidate(it)) continue;
                if (!OpenDota.RoleAllowsItem(k, it.Cost, pos)) continue;
                if (st.Matches > topMatches) topMatches = st.Matches;
            }
            List<BuildItem> mainItems = new List<BuildItem>();
            foreach (DotabuffItemStat st in data.Items)
            {
                if (st == null || string.IsNullOrEmpty(st.Name)) continue;
                string norm = NormalizeItemName(st.Name);
                ItemInfo item;
                if (!byName.TryGetValue(norm, out item) || item == null) continue;
                string key = item.Key ?? "";
                if (key.Length == 0) continue;
                if (key.IndexOf("recipe", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (skipKeys.Contains(key)) continue;
                if (!BuildSanitizer.IsMainCandidate(item)) continue;
                if (!OpenDota.RoleAllowsItem(key, item.Cost, pos)) continue;
                if (!usedKeys.Add(key)) continue;
                double ratio = topMatches > 0 ? st.Matches / (double)topMatches : 0;
                string freq;
                if (ratio >= 0.5) freq = "оч. часто";
                else if (ratio >= 0.2) freq = "часто";
                else freq = "иногда";
                int order = OpenDota.PhaseOrderForItem(key, item.Cost);
                string phaseId = order == 1 ? "early" : (order == 2 ? "mid" : "late");
                string phaseName = order == 1 ? "Ранняя игра" : (order == 2 ? "Середина" : "Поздняя игра");
                BuildItem b = new BuildItem();
                b.ItemId = item.Id;
                b.Key = key;
                b.Name = item.Name;
                b.Cost = item.Cost;
                b.Count = 1;
                b.Score = st.Matches;
                OpenDota.ApplyPhaseMeta(b, phaseId, phaseName, order, freq + " · Dotabuff " + st.WinRate.ToString("0.#", CultureInfo.InvariantCulture) + "% WR");
                mainItems.Add(b);
            }
            result.AddRange(mainItems);
            // Роль-политика: керри получает фарм-предмет в раннюю фазу и без Владимирки/раннего Блинка,
            // саппорты — без керри-предметов и с поддерживающей обувью.
            try { BuildRolePolicy.Apply(result, pos); } catch { }
            // Чистим и упорядочиваем: без сырых компонентов/расходников, один ботинок, ≤9 предметов по фазам и цене
            BuildSanitizer.FinalizeMain(result, pos);
            try { OpenDota.ApplySupportExtras(result, pos); } catch { }
            try { OpenDota.DeduplicateBootLines(result); } catch { }
            int mainCount = 0;
            foreach (BuildItem b in result) if (b != null && b.PhaseOrder > 0) mainCount++;
            if (mainCount == 0) error = "Dotabuff: не найдено ни одного подходящего предмета для позиции.";
            return result;
        }

        /// <summary>Справочник «нормализованное имя предмета → ItemInfo» из актуального кэша OpenDota.</summary>
        public static Dictionary<string, ItemInfo> BuildNameMap()
        {
            Dictionary<string, ItemInfo> byName = new Dictionary<string, ItemInfo>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (ItemInfo it in OpenDota.GetAllItems())
                {
                    if (it == null || string.IsNullOrEmpty(it.Name) || it.Cost <= 0) continue;
                    string n = NormalizeItemName(it.Name);
                    if (n.Length == 0) continue;
                    ItemInfo prev;
                    // при дублях имени (например, diffusal_blade / diffusal_blade_2) берём канонический ключ без _2
                    if (!byName.TryGetValue(n, out prev)) byName[n] = it;
                    else if ((prev.Key ?? "").IndexOf("_2", StringComparison.Ordinal) >= 0 && (it.Key ?? "").IndexOf("_2", StringComparison.Ordinal) < 0) byName[n] = it;
                }
            }
            catch { }
            return byName;
        }

        public static string NormalizeItemName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace('\u2019', '\'').ToLowerInvariant();
            s = s.Replace("'", "").Replace(".", "").Replace(":", "");
            s = Regex.Replace(s, "\\s+", " ").Trim();
            return s;
        }

        /// <summary>Преобразует данные Dotabuff в скилл-билд (уровни 1–18) и дерево талантов.</summary>
        public static HeroBuildExtras ToExtras(DotabuffHeroData data)
        {
            HeroBuildExtras ex = new HeroBuildExtras();
            ex.Source = "Dotabuff";
            if (data == null) return ex;
            Dictionary<int, DbSkillPick> byLevel = new Dictionary<int, DbSkillPick>();
            if (data.SkillPicks != null)
                foreach (DbSkillPick p in data.SkillPicks)
                    if (p != null && p.Level >= 1 && p.Level <= 18 && !byLevel.ContainsKey(p.Level)) byLevel[p.Level] = p;
            for (int lvl = 1; lvl <= 18; lvl++)
            {
                DbSkillPick p;
                SkillBuildStep step = new SkillBuildStep();
                step.Level = lvl;
                if (byLevel.TryGetValue(lvl, out p))
                {
                    step.Name = p.Name ?? "";
                    step.Key = p.Key ?? "";
                    step.IsTalent = p.IsTalent;
                }
                else
                {
                    step.Name = "Атрибут (+2 ко всем характеристикам)";
                    step.Key = "+";
                    step.IsTalent = false;
                }
                ex.Steps.Add(step);
            }
            if (data.Talents != null)
            {
                List<DbTalentTier> tiers = new List<DbTalentTier>(data.Talents);
                tiers.Sort(delegate(DbTalentTier a, DbTalentTier b) { return a.Level.CompareTo(b.Level); });
                foreach (DbTalentTier dt in tiers)
                {
                    if (dt == null || dt.Options == null || dt.Options.Count == 0) continue;
                    TalentTier t = new TalentTier();
                    t.Level = dt.Level;
                    if (dt.Options.Count > 0) t.Left = new TalentOption { Name = dt.Options[0].Name ?? "", PickRate = dt.Options[0].PickRate, WinRate = dt.Options[0].WinRate };
                    if (dt.Options.Count > 1) t.Right = new TalentOption { Name = dt.Options[1].Name ?? "", PickRate = dt.Options[1].PickRate, WinRate = dt.Options[1].WinRate };
                    if (t.Left.PickRate == 0 && t.Right.PickRate == 0) t.Picked = -1;
                    else t.Picked = t.Left.PickRate >= t.Right.PickRate ? 0 : 1;
                    ex.Talents.Add(t);
                }
            }
            if (ex.Steps.Count == 0 && ex.Talents.Count == 0) ex.Note = "Dotabuff не вернул скилл-билд и таланты.";
            return ex;
        }

        /// <summary>Есть ли в плане хоть один предмет не из старт-бая.</summary>
        public static bool HasMainItems(List<BuildItem> plan)
        {
            if (plan == null) return false;
            foreach (BuildItem b in plan) if (b != null && b.PhaseOrder > 0) return true;
            return false;
        }
    }

    // ============================ OPENDOTA: СКИЛЛ-БИЛД И ТАЛАНТЫ ============================

    /// <summary>
    /// Скилл-билд и дерево талантов из OpenDota:
    /// справочники hero_abilities / ability_ids / abilities (кэш), популярные выборы способностей — через explorer
    /// (последние ~100 матчей героя). При недоступности explorer остаётся дерево талантов из hero_abilities.
    /// </summary>
    public static class OpenDotaExtrasSource
    {
        private static readonly object _lock = new object();
        private static Dictionary<string, string> _abilityNames = null;
        private static Dictionary<string, string> _abilityIds = null;
        private static Dictionary<string, object> _heroAbilities = null;

        public static string CacheFile(int heroId)
        {
            return Path.Combine(AppPaths.CacheDir, "opendota_extras_" + heroId.ToString(CultureInfo.InvariantCulture) + ".json");
        }

        private static string HttpGetText(string url, int timeoutMs)
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls | SecurityProtocolType.Tls11; } catch { }
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.UserAgent = "DotaAssistant/1.0";
            req.Accept = "application/json";
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                return sr.ReadToEnd();
        }

        private static string LoadCachedText(string file, string url, double maxAgeHours, int timeoutMs)
        {
            try
            {
                if (File.Exists(file) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalHours < maxAgeHours)
                {
                    string t = File.ReadAllText(file, Encoding.UTF8);
                    if (t.Length > 20) return t;
                }
            }
            catch { }
            try
            {
                string body = HttpGetText(url, timeoutMs);
                if (!string.IsNullOrEmpty(body) && body.Length > 20)
                {
                    try { File.WriteAllText(file, body, new UTF8Encoding(false)); } catch { }
                    return body;
                }
            }
            catch { }
            try { if (File.Exists(file)) return File.ReadAllText(file, Encoding.UTF8); } catch { }
            return null;
        }

        private static Dictionary<string, string> EnsureAbilityNames()
        {
            lock (_lock)
            {
                if (_abilityNames != null) return _abilityNames;
                Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string namesFile = Path.Combine(AppPaths.CacheDir, "abilities_names.json");
                try
                {
                    if (File.Exists(namesFile) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(namesFile)).TotalHours < 168)
                    {
                        JavaScriptSerializer ser0 = new JavaScriptSerializer();
                        ser0.MaxJsonLength = 16 * 1024 * 1024;
                        Dictionary<string, string> saved = ser0.Deserialize<Dictionary<string, string>>(File.ReadAllText(namesFile, Encoding.UTF8));
                        if (saved != null && saved.Count > 100)
                            map = new Dictionary<string, string>(saved, StringComparer.OrdinalIgnoreCase);
                    }
                }
                catch { }
                if (map.Count <= 100)
                {
                    try
                    {
                        string raw = LoadCachedText(Path.Combine(AppPaths.CacheDir, "abilities_const.json"), "https://api.opendota.com/api/constants/abilities", 168, 25000);
                        if (!string.IsNullOrEmpty(raw))
                        {
                            JavaScriptSerializer ser = new JavaScriptSerializer();
                            ser.MaxJsonLength = 16 * 1024 * 1024;
                            Dictionary<string, object> root = ser.DeserializeObject(raw) as Dictionary<string, object>;
                            if (root != null)
                            {
                                foreach (KeyValuePair<string, object> kv in root)
                                {
                                    Dictionary<string, object> d = kv.Value as Dictionary<string, object>;
                                    if (d == null) continue;
                                    object o;
                                    if (d.TryGetValue("dname", out o) && o != null)
                                    {
                                        string dn = o.ToString();
                                        if (dn.Length > 0) map[kv.Key] = dn;
                                    }
                                }
                                if (map.Count > 100)
                                {
                                    try { File.WriteAllText(namesFile, ser.Serialize(map), new UTF8Encoding(false)); } catch { }
                                }
                            }
                        }
                    }
                    catch { }
                }
                _abilityNames = map;
                return _abilityNames;
            }
        }

        private static Dictionary<string, string> EnsureAbilityIds()
        {
            lock (_lock)
            {
                if (_abilityIds != null) return _abilityIds;
                Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    string raw = LoadCachedText(Path.Combine(AppPaths.CacheDir, "ability_ids.json"), "https://api.opendota.com/api/constants/ability_ids", 168, 20000);
                    if (!string.IsNullOrEmpty(raw))
                    {
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        ser.MaxJsonLength = 16 * 1024 * 1024;
                        Dictionary<string, string> saved = ser.Deserialize<Dictionary<string, string>>(raw);
                        if (saved != null) map = new Dictionary<string, string>(saved, StringComparer.OrdinalIgnoreCase);
                    }
                }
                catch { }
                _abilityIds = map;
                return _abilityIds;
            }
        }

        private static Dictionary<string, object> EnsureHeroAbilities()
        {
            lock (_lock)
            {
                if (_heroAbilities != null) return _heroAbilities;
                Dictionary<string, object> map = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    string raw = LoadCachedText(Path.Combine(AppPaths.CacheDir, "hero_abilities.json"), "https://api.opendota.com/api/constants/hero_abilities", 168, 20000);
                    if (!string.IsNullOrEmpty(raw))
                    {
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        ser.MaxJsonLength = 16 * 1024 * 1024;
                        Dictionary<string, object> saved = ser.DeserializeObject(raw) as Dictionary<string, object>;
                        if (saved != null) map = new Dictionary<string, object>(saved, StringComparer.OrdinalIgnoreCase);
                    }
                }
                catch { }
                _heroAbilities = map;
                return _heroAbilities;
            }
        }

        private static string AbilityDisplay(string name, Dictionary<string, string> names)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string dn;
            if (names != null && names.TryGetValue(name, out dn) && !string.IsNullOrEmpty(dn)) return dn;
            string s = name;
            if (s.StartsWith("special_bonus_", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring("special_bonus_".Length);
                if (s.StartsWith("unique_", StringComparison.OrdinalIgnoreCase)) s = s.Substring("unique_".Length);
            }
            int us = s.LastIndexOf('_');
            if (us >= 0 && us < s.Length - 1) s = s.Substring(us + 1);
            s = s.Replace('_', ' ').Trim();
            if (s.Length == 0) return name;
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        private static int TalentGameLevel(int level)
        {
            if (level == 1) return 10;
            if (level == 2) return 15;
            if (level == 3) return 20;
            if (level == 4) return 25;
            return 10 + (level - 1) * 5;
        }

        private static HeroBuildExtras FetchExtras(int heroId, HeroInfo hero)
        {
            HeroBuildExtras ex = new HeroBuildExtras();
            ex.Source = "OpenDota";
            Dictionary<string, string> names = EnsureAbilityNames();
            Dictionary<string, object> root = EnsureHeroAbilities();
            string npc = hero != null ? hero.NpcName : null;
            if (string.IsNullOrEmpty(npc))
            {
                ex.Note = "Не удалось определить NPC-имя героя для OpenDota.";
                return ex;
            }
            object haObj;
            if (root == null || !root.TryGetValue(npc, out haObj))
            {
                ex.Note = "OpenDota hero_abilities: нет данных для " + npc + ".";
                return ex;
            }
            Dictionary<string, object> ha = haObj as Dictionary<string, object>;
            if (ha == null) { ex.Note = "OpenDota hero_abilities: пустой ответ."; return ex; }

            List<string> abilityOrder = new List<string>();
            HashSet<string> heroAbilities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            object o;
            if (ha.TryGetValue("abilities", out o) && o is object[])
            {
                foreach (object a in (object[])o)
                {
                    string nm = a != null ? a.ToString() : "";
                    if (nm.Length == 0 || nm.Equals("generic_hidden", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!heroAbilities.Contains(nm)) { heroAbilities.Add(nm); abilityOrder.Add(nm); }
                }
            }
            Dictionary<string, string> keyByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < abilityOrder.Count; i++)
            {
                string k;
                if (i == 0) k = "Q";
                else if (i == 1) k = "W";
                else if (i == 2) k = "E";
                else if (i == abilityOrder.Count - 1 && abilityOrder.Count > 3) k = "R";
                else k = "•";
                keyByName[abilityOrder[i]] = k;
            }

            // Таланты: пары по уровням 1..4 (10/15/20/25)
            Dictionary<int, List<string>> talentGroups = new Dictionary<int, List<string>>();
            if (ha.TryGetValue("talents", out o) && o is object[])
            {
                foreach (object t in (object[])o)
                {
                    Dictionary<string, object> td = t as Dictionary<string, object>;
                    if (td == null) continue;
                    string nm = "";
                    int lvl = 0;
                    object v;
                    if (td.TryGetValue("name", out v) && v != null) nm = v.ToString();
                    if (td.TryGetValue("level", out v) && v != null) { try { lvl = Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { } }
                    if (nm.Length == 0 || lvl <= 0) continue;
                    List<string> grp;
                    if (!talentGroups.TryGetValue(lvl, out grp)) { grp = new List<string>(); talentGroups[lvl] = grp; }
                    if (!grp.Contains(nm)) grp.Add(nm);
                }
            }

            // Explorer: последние матчи героя → популярные выборы способностей
            object[] rows = null;
            int rowsCount = 0;
            string explorerErr = "";
            try
            {
                string sql = "SELECT ability_upgrades_arr FROM player_matches WHERE hero_id = " + heroId.ToString(CultureInfo.InvariantCulture) +
                             " AND ability_upgrades_arr IS NOT NULL ORDER BY match_id DESC LIMIT 100";
                string url = "https://api.opendota.com/api/explorer?sql=" + Uri.EscapeDataString(sql);
                string json = HttpGetText(url, 25000);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                Dictionary<string, object> resp = ser.DeserializeObject(json) as Dictionary<string, object>;
                if (resp != null && resp.ContainsKey("rows")) rows = resp["rows"] as object[];
            }
            catch (Exception e) { explorerErr = e.Message; }

            Dictionary<string, string> abilityIds = rows != null ? EnsureAbilityIds() : null;
            List<string[]> decodedRows = new List<string[]>();
            if (rows != null)
            {
                foreach (object ro in rows)
                {
                    Dictionary<string, object> rd = ro as Dictionary<string, object>;
                    if (rd == null) continue;
                    object ao;
                    if (!rd.TryGetValue("ability_upgrades_arr", out ao)) continue;
                    object[] arr = ao as object[];
                    if (arr == null || arr.Length == 0) continue;
                    string[] namesArr = new string[arr.Length];
                    for (int i = 0; i < arr.Length; i++)
                    {
                        string id = arr[i] != null ? arr[i].ToString() : "";
                        string an;
                        if (abilityIds != null && abilityIds.TryGetValue(id, out an)) namesArr[i] = an;
                        else namesArr[i] = "";
                    }
                    decodedRows.Add(namesArr);
                }
                rowsCount = decodedRows.Count;
            }

            // Скилл-билд: модальный выбор на каждую позицию массива (1..18)
            if (rowsCount > 0)
            {
                int minCount = Math.Max(2, rowsCount / 10);
                for (int idx = 0; idx < 18; idx++)
                {
                    Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (string[] arr in decodedRows)
                    {
                        if (idx >= arr.Length) continue;
                        string nm = arr[idx];
                        if (nm.Length == 0 || !heroAbilities.Contains(nm)) continue;
                        int c;
                        counts.TryGetValue(nm, out c);
                        counts[nm] = c + 1;
                    }
                    string best = "";
                    int bestCount = 0;
                    foreach (KeyValuePair<string, int> kv in counts)
                    {
                        if (kv.Value > bestCount || (kv.Value == bestCount && string.Compare(kv.Key, best, StringComparison.OrdinalIgnoreCase) < 0))
                        {
                            best = kv.Key; bestCount = kv.Value;
                        }
                    }
                    if (bestCount < minCount || best.Length == 0) continue;
                    SkillBuildStep step = new SkillBuildStep();
                    step.Level = idx + 1;
                    step.Name = AbilityDisplay(best, names);
                    step.Key = keyByName.ContainsKey(best) ? keyByName[best] : "";
                    step.IsTalent = false;
                    ex.Steps.Add(step);
                }
                // Пропущенные уровни (модальный выбор не набрал порог) — обычно атрибут/ситуативный пик
                HashSet<int> haveLevels = new HashSet<int>();
                foreach (SkillBuildStep st in ex.Steps) haveLevels.Add(st.Level);
                for (int lvl = 1; lvl <= 18; lvl++)
                {
                    if (haveLevels.Contains(lvl)) continue;
                    SkillBuildStep fill = new SkillBuildStep();
                    fill.Level = lvl;
                    fill.Name = "Атрибут (+2 ко всем)";
                    fill.Key = "+";
                    fill.IsTalent = false;
                    ex.Steps.Add(fill);
                }
                ex.Steps.Sort(delegate(SkillBuildStep a, SkillBuildStep b) { return a.Level.CompareTo(b.Level); });
            }

            // Таланты: имена из hero_abilities + популярность выбора из explorer
            List<int> tlevels = new List<int>(talentGroups.Keys);
            tlevels.Sort();
            foreach (int tl in tlevels)
            {
                List<string> grp = talentGroups[tl];
                TalentTier tier = new TalentTier();
                tier.Level = TalentGameLevel(tl);
                if (grp.Count > 0) tier.Left.Name = AbilityDisplay(grp[0], names);
                if (grp.Count > 1) tier.Right.Name = AbilityDisplay(grp[1], names);
                if (rowsCount > 0)
                {
                    int lc = 0, rc = 0;
                    foreach (string[] arr in decodedRows)
                    {
                        bool hasL = false, hasR = false;
                        foreach (string nm in arr)
                        {
                            if (grp.Count > 0 && string.Equals(nm, grp[0], StringComparison.OrdinalIgnoreCase)) hasL = true;
                            if (grp.Count > 1 && string.Equals(nm, grp[1], StringComparison.OrdinalIgnoreCase)) hasR = true;
                        }
                        if (hasL) lc++;
                        if (hasR) rc++;
                    }
                    double lp = Math.Round(lc * 100.0 / rowsCount, 1);
                    double rp = Math.Round(rc * 100.0 / rowsCount, 1);
                    if (lc + rc > rowsCount && lc + rc > 0)
                    {
                        // в редких матчах встречаются оба варианта — показываем долю в пределах 100%
                        lp = Math.Round(lc * 100.0 / (lc + rc), 1);
                        rp = Math.Round(rc * 100.0 / (lc + rc), 1);
                    }
                    tier.Left.PickRate = lp;
                    tier.Right.PickRate = rp;
                    if (lc == 0 && rc == 0) tier.Picked = -1;
                    else tier.Picked = lc >= rc ? 0 : 1;
                }
                else
                {
                    tier.Picked = -1;
                }
                ex.Talents.Add(tier);
            }
            if (ex.Steps.Count == 0 && ex.Talents.Count == 0)
                ex.Note = explorerErr.Length > 0 ? "OpenDota explorer недоступен: " + explorerErr : "OpenDota не вернул скилл-билд.";
            else if (rowsCount == 0 && explorerErr.Length > 0)
                ex.Note = "Популярность прокачки недоступна (OpenDota explorer: " + explorerErr + ") — показано дерево талантов.";
            else if (rowsCount == 0)
                ex.Note = "OpenDota explorer не вернул матчей — показано дерево талантов без популярности.";
            return ex;
        }

        public static HeroBuildExtras Get(int heroId, HeroInfo hero, bool forceRefresh)
        {
            string cache = CacheFile(heroId);
            HeroBuildExtras cached = null;
            bool fresh = false;
            try
            {
                if (File.Exists(cache))
                {
                    fresh = !forceRefresh && (DateTime.UtcNow - File.GetLastWriteTimeUtc(cache)).TotalHours < 72;
                    if (fresh)
                    {
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        ser.MaxJsonLength = 8 * 1024 * 1024;
                        cached = ser.Deserialize<HeroBuildExtras>(File.ReadAllText(cache, Encoding.UTF8));
                        if (cached != null && cached.HasSkills && cached.Steps.Count > 0) return cached;
                    }
                }
            }
            catch { }
            HeroBuildExtras ex = null;
            try { ex = FetchExtras(heroId, hero); } catch (Exception e) { ex = new HeroBuildExtras(); ex.Source = "OpenDota"; ex.Note = "Ошибка данных прокачки OpenDota: " + e.Message; }
            if (ex != null && ex.HasSkills)
            {
                try
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 8 * 1024 * 1024;
                    File.WriteAllText(cache, ser.Serialize(ex), new UTF8Encoding(false));
                }
                catch { }
                return ex;
            }
            // запасной вариант — старый кэш
            try
            {
                if (File.Exists(cache))
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 8 * 1024 * 1024;
                    HeroBuildExtras stale = ser.Deserialize<HeroBuildExtras>(File.ReadAllText(cache, Encoding.UTF8));
                    if (stale != null && stale.HasSkills) return stale;
                }
            }
            catch { }
            return ex ?? new HeroBuildExtras();
        }
    }

    // ============================ ЕДИНАЯ ЗАГРУЗКА БИЛДА ============================

    public static class HeroBuildService
    {
        public static string NormalizeSource(string source)
        {
            return string.Equals(source, "dotabuff", StringComparison.OrdinalIgnoreCase) ? "dotabuff" : "opendota";
        }

        public static void DeleteCaches(int heroId)
        {
            try
            {
                string cf = AppPaths.BuildCacheFile(heroId);
                if (File.Exists(cf)) File.Delete(cf);
            }
            catch { }
            try { string df = DotabuffSource.CacheFile(heroId); if (File.Exists(df)) File.Delete(df); } catch { }
            try { string ef = OpenDotaExtrasSource.CacheFile(heroId); if (File.Exists(ef)) File.Delete(ef); } catch { }
        }

        private static HeroBuildExtras DotabuffExtras(int heroId, HeroInfo hero, bool forceRefresh)
        {
            try
            {
                string err;
                DotabuffHeroData db = DotabuffSource.Load(heroId, hero, forceRefresh, out err);
                if (db != null && db.HasBuilds) return DotabuffSource.ToExtras(db);
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Загружает билд героя с учётом позиции, источника (OpenDota/Dotabuff) и своих сборок.
        /// Своя сборка имеет приоритет над источником; скилл-билд и таланты показываются всегда, когда доступны.
        /// </summary>
        public static HeroBuildData Load(int heroId, int preferredPosition, string source, bool forceRefresh, out HeroInfo hero, out string error)
        {
            error = "";
            HeroBuildData res = new HeroBuildData();
            res.Source = NormalizeSource(source);
            hero = null;
            try
            {
                Dictionary<int, HeroInfo> meta = OpenDota.GetHeroesMeta();
                meta.TryGetValue(heroId, out hero);
            }
            catch { }
            int resolvedPos = OpenDota.ResolvePosition(preferredPosition, hero);
            res.ResolvedPosition = resolvedPos;
            if (forceRefresh) DeleteCaches(heroId);
            DotabuffHeroData dbCached = null;
            try
            {
                string cslug = DotabuffSource.HeroSlug(hero);
                if (cslug.Length > 0)
                {
                    DotabuffHeroData c = DotabuffSource.TryLoadCache(DotabuffSource.CacheFile(heroId));
                    if (c != null && string.Equals(c.Slug, cslug, StringComparison.OrdinalIgnoreCase)) dbCached = c;
                }
            }
            catch { dbCached = null; }

            // 1) Своя сборка (custom_builds.json)
            CustomBuild cb = null;
            try
            {
                cb = BuildStore.Find(heroId, resolvedPos);
                if (cb == null && preferredPosition == 0)
                {
                    CustomBuild any = BuildStore.FindAnyForHero(heroId);
                    if (any != null) { cb = any; resolvedPos = any.Position; res.ResolvedPosition = any.Position; }
                }
            }
            catch { cb = null; }
            if (cb != null)
            {
                try { res.Items = BuildStore.ToBuildItems(cb); } catch { res.Items = new List<BuildItem>(); }
                if (res.Items.Count > 0)
                {
                    res.IsCustom = true;
                    res.Source = "custom";
                    HeroBuildExtras cex = null;
                    if (res.Source == "custom")
                    {
                        // для своей сборки прокачку берём из выбранного источника (Dotabuff → OpenDota)
                        if (NormalizeSource(source) == "dotabuff") cex = DotabuffExtras(heroId, hero, forceRefresh);
                        if (cex == null || !cex.HasSkills)
                        {
                            try { cex = OpenDotaExtrasSource.Get(heroId, hero, forceRefresh); } catch { cex = null; }
                        }
                    }
                    res.Extras = cex ?? new HeroBuildExtras();
                    try { res.Artifacts = HeroArtifacts.Recommend(heroId, hero, resolvedPos, dbCached); } catch { res.Artifacts = new List<HeroArtifactPick>(); }
                    return res;
                }
            }

            // 2) Dotabuff
            if (res.Source == "dotabuff")
            {
                string derr = "";
                DotabuffHeroData db = null;
                try { db = DotabuffSource.Load(heroId, hero, forceRefresh, out derr); } catch (Exception ex) { derr = ex.Message; }
                if (db != null && db.HasItems)
                {
                    string perr = "";
                    List<BuildItem> plan = null;
                    try { plan = DotabuffSource.BuildPlan(heroId, resolvedPos, db, out perr); } catch (Exception ex) { perr = ex.Message; plan = null; }
                    if (plan != null && DotabuffSource.HasMainItems(plan))
                    {
                        res.Items = plan;
                        try { SituationalItems.CollectDotabuff(db, resolvedPos, plan, 6, res.Situational); } catch { }
                        res.Extras = db.HasBuilds ? DotabuffSource.ToExtras(db) : new HeroBuildExtras();
                        if (!res.Extras.HasSkills)
                        {
                            HeroBuildExtras oe = null;
                            try { oe = OpenDotaExtrasSource.Get(heroId, hero, forceRefresh); } catch { }
                            if (oe != null && oe.HasSkills) res.Extras = oe;
                        }
                        res.Note = "";
                        try { res.Artifacts = HeroArtifacts.Recommend(heroId, hero, resolvedPos, db != null && db.HasItems ? db : dbCached); } catch { res.Artifacts = new List<HeroArtifactPick>(); }
                        return res;
                    }
                    if (perr != null && perr.Length > 0) derr = derr.Length > 0 ? derr + "; " + perr : perr;
                }
                // Dotabuff недоступен → сборка OpenDota, но прокачку показываем из кэша/эфира Dotabuff, если есть
                string oerr = "";
                try { res.Items = OpenDota.BuildPlan(heroId, resolvedPos, out hero, out oerr); }
                catch (Exception ex) { oerr = ex.Message; res.Items = new List<BuildItem>(); }
                res.Source = "opendota";
                try { SituationalItems.CollectOpenDota(heroId, resolvedPos, res.Items, 6, res.Situational); } catch { }
                if (db != null && db.HasBuilds) res.Extras = DotabuffSource.ToExtras(db);
                if (!res.Extras.HasSkills)
                {
                    try { res.Extras = OpenDotaExtrasSource.Get(heroId, hero, forceRefresh); } catch { res.Extras = new HeroBuildExtras(); }
                }
                res.Note = "Dotabuff временно недоступен" + (derr.Length > 0 ? " (" + ShortError(derr) + ")" : "") + " — показана сборка OpenDota";
                try { res.Artifacts = HeroArtifacts.Recommend(heroId, hero, resolvedPos, db != null && db.HasItems ? db : dbCached); } catch { res.Artifacts = new List<HeroArtifactPick>(); }
                if (res.Items.Count == 0 && oerr != null && oerr.Length > 0) error = oerr;
                return res;
            }

            // 3) OpenDota (обычный режим)
            {
                string oerr = "";
                try { res.Items = OpenDota.BuildPlan(heroId, resolvedPos, out hero, out oerr); }
                catch (Exception ex) { oerr = ex.Message; res.Items = new List<BuildItem>(); }
                try { SituationalItems.CollectOpenDota(heroId, resolvedPos, res.Items, 6, res.Situational); } catch { }
                try { res.Extras = OpenDotaExtrasSource.Get(heroId, hero, forceRefresh); } catch { res.Extras = new HeroBuildExtras(); }
                try { res.Artifacts = HeroArtifacts.Recommend(heroId, hero, resolvedPos, dbCached); } catch { res.Artifacts = new List<HeroArtifactPick>(); }
                if (res.Items.Count == 0 && oerr != null && oerr.Length > 0) error = oerr;
                return res;
            }
        }

        private static string ShortError(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, "\\s+", " ").Trim();
            return s.Length > 80 ? s.Substring(0, 80) + "…" : s;
        }
    }
}
