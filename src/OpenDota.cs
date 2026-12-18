using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace DotaAssistant
{
    public class MatchInfo
    {
        public long MatchId;
        public int HeroId;
        public string HeroName;
        public bool Win;
        public int Kills;
        public int Deaths;
        public int Assists;
        public int Gpm;
        public int Xpm;
        public int LastHits;
        public int Denies;
        public int Duration;
        public int HeroDamage;
        public int TowerDamage;
        public int HeroHealing;
        public DateTime StartLocal;
        public int GameMode;
        public string GameModeName;

        public double Minutes { get { return Math.Max(1.0, Duration / 60.0); } }
        public double Kda { get { return (Kills + Assists) / (double)Math.Max(1, Deaths); } }
    }

    public class HeroInfo
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string NpcName { get; set; }
        public string[] Roles { get; set; }
        public string PrimaryAttr { get; set; }
        public string AttackType { get; set; }
    }

    public class ItemInfo
    {
        public int Id { get; set; }
        public string Key { get; set; }
        public string Name { get; set; }
        public int Cost { get; set; }
    }

    public class BuildItem
    {
        public int ItemId;
        public string Key = "";
        public string Name = "";
        public int Cost;
        public string PhaseId = "";
        public string Phase = "";
        public int PhaseOrder;
        public int Count;
        public string Frequency = "";
        public double TargetMin;
        public string TargetLabel = "";
    }

    public class ItemPopularity
    {
        public Dictionary<int, int> Start = new Dictionary<int, int>();
        public Dictionary<int, int> Early = new Dictionary<int, int>();
        public Dictionary<int, int> Mid = new Dictionary<int, int>();
        public Dictionary<int, int> Late = new Dictionary<int, int>();

        public bool IsEmpty { get { return Start.Count == 0 && Early.Count == 0 && Mid.Count == 0 && Late.Count == 0; } }
    }

    /// <summary>Загрузка последних матчей с OpenDota и локальный разбор статистики.</summary>
    public static class OpenDota
    {
        private static Dictionary<int, string> _heroes = null;
        private static Dictionary<int, HeroInfo> _heroMeta = null;
        private static Dictionary<int, ItemInfo> _itemsById = null;
        private static Dictionary<string, ItemInfo> _itemsByKey = null;
        private static readonly object _metaLock = new object();

        public static bool TryParseAccountId(string input, out long accountId, out string error)
        {
            accountId = 0;
            error = "";
            string s = (input ?? "").Trim();
            if (s.Length == 0) { error = "Введите SteamID64 или Account ID."; return false; }

            int idx = s.IndexOf("/profiles/", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                string rest = s.Substring(idx + "/profiles/".Length);
                StringBuilder digits = new StringBuilder();
                foreach (char c in rest) { if (char.IsDigit(c)) digits.Append(c); else break; }
                s = digits.ToString();
            }
            else if (s.IndexOf("/id/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                error = "Ссылки вида /id/… не поддерживаются. Откройте профиль в Steam, скопируйте ссылку вида steamcommunity.com/profiles/7656… или укажите Account ID.";
                return false;
            }

            long val;
            if (!long.TryParse(s, out val) || val <= 0)
            {
                error = "Не удалось распознать ID. Нужен SteamID64 (17 цифр, начинается с 7656119…) или Account ID (до 10 цифр).";
                return false;
            }
            const long SteamBase = 76561197960265728L;
            if (val > 4294967295L) // SteamID64 (17 цифр) — переводим в Account ID
            {
                accountId = val - SteamBase;
            }
            else
            {
                accountId = val;
            }
            if (accountId <= 0)
            {
                error = "Не удалось вычислить Account ID из указанного числа.";
                return false;
            }
            return true;
        }

        public static long DetectAccountId()
        {
            try
            {
                string id = Diagnostics.DetectActiveUserDataId();
                long val;
                if (long.TryParse(id, out val) && val > 0) return val;
            }
            catch { }
            return 0;
        }

        private static string HttpGet(string url)
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls | SecurityProtocolType.Tls11; } catch { }
            using (WebClientEx wc = new WebClientEx())
            {
                wc.TimeoutMs = 30000;
                wc.Encoding = Encoding.UTF8;
                wc.Headers[HttpRequestHeader.UserAgent] = "DotaAssistant/1.0";
                wc.Headers[HttpRequestHeader.Accept] = "application/json";
                return wc.DownloadString(url);
            }
        }

        private static Dictionary<int, string> LoadHeroes()
        {
            if (_heroes != null) return _heroes;
            Dictionary<int, string> map = new Dictionary<int, string>();
            try
            {
                if (File.Exists(AppPaths.HeroesCache))
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 16 * 1024 * 1024;
                    Dictionary<string, string> cached = ser.Deserialize<Dictionary<string, string>>(File.ReadAllText(AppPaths.HeroesCache, Encoding.UTF8));
                    if (cached != null)
                    {
                        foreach (KeyValuePair<string, string> kv in cached)
                        {
                            int id;
                            if (int.TryParse(kv.Key, out id)) map[id] = kv.Value;
                        }
                    }
                }
            }
            catch { }
            if (map.Count == 0)
            {
                try
                {
                    string json = HttpGet("https://api.opendota.com/api/constants/heroes");
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 16 * 1024 * 1024;
                    Dictionary<string, object> root = ser.DeserializeObject(json) as Dictionary<string, object>;
                    if (root != null)
                    {
                        Dictionary<string, string> save = new Dictionary<string, string>();
                        foreach (KeyValuePair<string, object> kv in root)
                        {
                            Dictionary<string, object> h = kv.Value as Dictionary<string, object>;
                            if (h == null) continue;
                            object ln;
                            if (h.TryGetValue("localized_name", out ln) && ln is string)
                            {
                                int id;
                                if (int.TryParse(kv.Key, out id)) map[id] = (string)ln;
                                save[kv.Key] = (string)ln;
                            }
                        }
                        if (save.Count > 0)
                        {
                            try { File.WriteAllText(AppPaths.HeroesCache, ser.Serialize(save), new UTF8Encoding(false)); } catch { }
                        }
                    }
                }
                catch { }
            }
            _heroes = map;
            return _heroes;
        }

        public static List<MatchInfo> GetRecentMatches(long accountId, out string error)
        {
            error = "";
            List<MatchInfo> list = new List<MatchInfo>();
            string json;
            try
            {
                json = HttpGet("https://api.opendota.com/api/players/" + accountId.ToString(CultureInfo.InvariantCulture) + "/recentMatches");
            }
            catch (WebException wex)
            {
                error = "Не удалось получить матчи с OpenDota: " + wex.Message;
                return list;
            }
            catch (Exception ex)
            {
                error = "Не удалось получить матчи с OpenDota: " + ex.Message;
                return list;
            }

            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                object parsed = ser.DeserializeObject(json);
                object[] arr = parsed as object[];
                if (arr == null)
                {
                    // OpenDota может вернуть объект с ошибкой
                    error = "OpenDota вернул неожиданный ответ: " + AiClient.Truncate(json, 300);
                    return list;
                }
                Dictionary<int, string> heroes = LoadHeroes();
                foreach (object o in arr)
                {
                    Dictionary<string, object> d = o as Dictionary<string, object>;
                    if (d == null) continue;
                    MatchInfo m = new MatchInfo();
                    m.MatchId = GetLong(d, "match_id");
                    m.HeroId = GetInt(d, "hero_id");
                    m.Kills = GetInt(d, "kills");
                    m.Deaths = GetInt(d, "deaths");
                    m.Assists = GetInt(d, "assists");
                    m.Gpm = GetInt(d, "gold_per_min");
                    m.Xpm = GetInt(d, "xp_per_min");
                    m.LastHits = GetInt(d, "last_hits");
                    m.Denies = GetInt(d, "denies");
                    m.Duration = GetInt(d, "duration");
                    m.HeroDamage = GetInt(d, "hero_damage");
                    m.TowerDamage = GetInt(d, "tower_damage");
                    m.HeroHealing = GetInt(d, "hero_healing");
                    m.GameMode = GetInt(d, "game_mode");
                    m.GameModeName = GameModeName(m.GameMode);
                    m.StartLocal = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(GetLong(d, "start_time")).ToLocalTime();
                    bool radiantWin = GetBool(d, "radiant_win");
                    int slot = GetInt(d, "player_slot");
                    bool playedRadiant = slot < 128;
                    m.Win = (radiantWin == playedRadiant);
                    string hero;
                    if (heroes.TryGetValue(m.HeroId, out hero) && !string.IsNullOrEmpty(hero)) m.HeroName = hero;
                    else m.HeroName = "Герой #" + m.HeroId;
                    list.Add(m);
                }
            }
            catch (Exception ex)
            {
                error = "Ошибка разбора ответа OpenDota: " + ex.Message;
            }
            return list;
        }

        private static int GetInt(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return 0;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { return 0; }
        }

        private static long GetLong(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return 0;
            try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); } catch { return 0; }
        }

        private static bool GetBool(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return false;
            try { return Convert.ToBoolean(v, CultureInfo.InvariantCulture); } catch { return false; }
        }

        private static string GameModeName(int mode)
        {
            switch (mode)
            {
                case 1: return "All Pick";
                case 2: return "Captains Mode";
                case 3: return "Random Draft";
                case 4: return "Single Draft";
                case 5: return "All Random";
                case 11: return "Mid Only";
                case 12: return "Least Played";
                case 16: return "Captains Draft";
                case 18: return "Ability Draft";
                case 19: return "Особый режим";
                case 20: return "All Random Deathmatch";
                case 22: return "All Pick (рейтинг)";
                case 23: return "Turbo";
                default: return "Режим " + mode;
            }
        }

        private class Issue
        {
            public int Priority;
            public string Text;
            public string Tip;
        }

        private static List<Issue> FindIssues(MatchInfo m, out List<string> strengths)
        {
            List<Issue> issues = new List<Issue>();
            strengths = new List<string>();
            double min = m.Minutes;
            double d10 = m.Deaths / min * 10.0;
            double lhmin = m.LastHits / min;
            double hdmin = m.HeroDamage / min;

            if (d10 >= 2.5)
                issues.Add(MakeIssue(100, string.Format(CultureInfo.InvariantCulture, "Очень много смертей: {0} за {1:0} мин ({2:0.0} на 10 мин). Ориентир — до 1,5–2 смертей на 10 минут.", m.Deaths, min, d10),
                    "Смерти: смотри на миникарту каждые 3–5 секунд; не ходи в туман и за реку без вардов и информации о врагах; в драке заходи не первым, а после инициации или контроля; покупай защитные предметы (BKB, Force Staff, Glimmer Cape, Aghanim's Shard, Linken's Sphere) и отходи при низком HP, а не жадничай до последнего удара."));
            else if (d10 > 1.8)
                issues.Add(MakeIssue(70, string.Format(CultureInfo.InvariantCulture, "Многовато смертей: {0} за {1:0} мин ({2:0.0} на 10 мин).", m.Deaths, min, d10),
                    "Смерти: перед каждым выходом на линию или в лес спрашивай себя, где враги; держи в голове кулдауны их станов и не стой на открытом месте без вардов."));

            if (min >= 8)
            {
                if (lhmin < 3)
                    issues.Add(MakeIssue(95, string.Format(CultureInfo.InvariantCulture, "Очень низкий фарм: {0} последних ударов ({1:0.0} в минуту) за {2:0} мин. Для кора/мидера это критично мало.", m.LastHits, lhmin, min),
                        "Фарм (LH): 10 минут в демо-режиме тренируй last hit без предметов (цель — 60–70 LH к 10-й минуте), затем с предметами; в игре добивай волну перед отходом, фарми лагеря по пути между событиями и не бегай по карте без цели."));
                else if (lhmin < 5)
                    issues.Add(MakeIssue(65, string.Format(CultureInfo.InvariantCulture, "Мало последних ударов: {0} ({1:0.0} в минуту). Если ты играл на коре или мидере — стоит подтянуть фарм.", m.LastHits, lhmin),
                        "Фарм (LH): не пропускай волны без причины, забирай джангл между драками и используй способности для быстрого клира; цель — от 6 LH в минуту на коре."));
            }

            if (m.Gpm < 350)
                issues.Add(MakeIssue(85, string.Format(CultureInfo.InvariantCulture, "Низкий GPM: {0}. Для большинства ролей комфортный уровень — от 450–500+.", m.Gpm),
                    "Золото (GPM): каждый маршрут по карте должен заканчиваться фармом (волна или лес); после убийства или драки забирай волну/лагерь; не стой в фонтане и не жди без дела."));
            else if (m.Gpm < 450)
                issues.Add(MakeIssue(50, string.Format(CultureInfo.InvariantCulture, "GPM ниже среднего: {0}. Есть куда расти по доходу.", m.Gpm),
                    "Золото (GPM): после каждой драки забирай ближайшую волну или лагерь; используй Midas/мачете по ситуации и не теряй время на пустые перемещения."));

            if (m.Xpm < 400)
                issues.Add(MakeIssue(55, string.Format(CultureInfo.InvariantCulture, "Низкий XPM: {0} — ты отстаёшь по уровню от темпа игры.", m.Xpm),
                    "Опыт (XPM): не отрывайся от волн и не стой в фонтане; добивай крипов рядом с союзниками, когда линия пустует; участвуй в драках за башни и Рошана."));

            if (min >= 10 && hdmin < 250)
                issues.Add(MakeIssue(60, string.Format(CultureInfo.InvariantCulture, "Мало урона по героям: {0} ({1:0} в минуту). Если ты не саппорт — ты мало влиял на драки.", m.HeroDamage, hdmin),
                    "Урон в драках: используй все активные способности и предметы по кулдауну; собирай предметы под свой урон и обязательно бери BKB/защиту, чтобы доживать до конца драки, а не умирать в начале."));

            if (m.Kills + m.Assists <= 1 && m.Deaths >= 5)
                issues.Add(MakeIssue(90, string.Format(CultureInfo.InvariantCulture, "Почти нет пользы в драках: {0} убийств и {1} помощи при {2} смертях. Ты умирал, ничего не давая команде.", m.Kills, m.Assists, m.Deaths),
                    "Участие в драках: держись рядом с командой перед драками за объекты, используй телепорты и Smoke of Deceit; лучше не умереть зря, чем обменять смерть на ничего. Если твоя роль — саппорт, ставь варды и используй сейвы (Glimmer, Force Staff, Mekansm)."));
            else if (m.Deaths >= 6 && m.Kills + m.Assists < m.Deaths)
                issues.Add(MakeIssue(75, string.Format(CultureInfo.InvariantCulture, "Смертей больше, чем участий в убийствах: {0} смертей против {1} K+A.", m.Deaths, m.Kills + m.Assists),
                    "Размен в драках: не инициируй, если команда не готова; фокусь одну цель с союзниками и отступай, когда способности на кулдауне."));

            issues.Sort(delegate(Issue a, Issue b) { return b.Priority.CompareTo(a.Priority); });

            if (m.Win) strengths.Add("Матч выигран");
            if (d10 <= 1.2 && m.Deaths <= 3) strengths.Add(string.Format(CultureInfo.InvariantCulture, "Хорошая выживаемость: {0} смертей за матч", m.Deaths));
            if (lhmin >= 6) strengths.Add(string.Format(CultureInfo.InvariantCulture, "Хороший фарм: {0:0.0} последних ударов в минуту", lhmin));
            if (m.Gpm >= 550) strengths.Add("Высокий GPM: " + m.Gpm);
            if (hdmin >= 700) strengths.Add(string.Format(CultureInfo.InvariantCulture, "Много урона по героям: {0:0} в минуту", hdmin));
            if (m.Kda >= 5) strengths.Add(string.Format(CultureInfo.InvariantCulture, "Отличная KDA: {0:0.00}", m.Kda));
            if (m.TowerDamage >= 3000) strengths.Add("Хороший урон по строениям: " + m.TowerDamage);
            return issues;
        }

        private static Issue MakeIssue(int priority, string text, string tip)
        {
            Issue i = new Issue();
            i.Priority = priority;
            i.Text = text;
            i.Tip = tip;
            return i;
        }

        public static string AnalyzeMatch(MatchInfo m)
        {
            StringBuilder sb = new StringBuilder();
            double min = m.Minutes;
            double lhmin = m.LastHits / min;
            double hdmin = m.HeroDamage / min;
            sb.AppendLine(m.HeroName + " · " + (m.Win ? "ПОБЕДА" : "ПОРАЖЕНИЕ") + " · " + m.GameModeName + " · " + Math.Round(min) + " мин");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "K/D/A: {0}/{1}/{2} (KDA {3:0.00}) · GPM {4} · XPM {5} · LH/DN {6}/{7} ({8:0.0} LH/мин)",
                m.Kills, m.Deaths, m.Assists, m.Kda, m.Gpm, m.Xpm, m.LastHits, m.Denies, lhmin));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Урон по героям: {0} ({1:0} в мин) · по строениям: {2} · лечение: {3}",
                m.HeroDamage, hdmin, m.TowerDamage, m.HeroHealing));
            sb.AppendLine();

            List<string> strengths;
            List<Issue> issues = FindIssues(m, out strengths);

            sb.AppendLine("--- Что можно улучшить ---");
            if (issues.Count == 0)
            {
                sb.AppendLine("✅ Явных провалов по цифрам нет — статистика ровная. Смотри на сильные стороны и повторяй эту игру.");
            }
            else
            {
                int n = 1;
                foreach (Issue i in issues)
                {
                    string mark = i.Priority >= 85 ? "❗" : "⚠";
                    sb.AppendLine(mark + " " + n + ". " + i.Text);
                    n++;
                }
            }
            sb.AppendLine();

            if (strengths.Count > 0)
            {
                sb.AppendLine("--- Сильные стороны ---");
                foreach (string s in strengths) sb.AppendLine("✅ " + s);
                sb.AppendLine();
            }

            sb.AppendLine("--- Как исправить (план тренировки) ---");
            if (issues.Count == 0)
            {
                sb.AppendLine("Продолжай в том же духе: сохраняй темп фарма, следи за миникартой и не теряй концентрацию к концу матча.");
            }
            else
            {
                int shown = 0;
                HashSet<string> used = new HashSet<string>();
                foreach (Issue i in issues)
                {
                    if (shown >= 4) break;
                    if (used.Contains(i.Tip)) continue;
                    used.Add(i.Tip);
                    sb.AppendLine("• " + i.Tip);
                    shown++;
                }
            }
            if (min < 15)
            {
                sb.AppendLine();
                sb.AppendLine("ℹ Матч был коротким (меньше 15 минут) — часть выводов может быть неточной.");
            }
            sb.AppendLine();
            if (issues.Count > 0)
                sb.AppendLine("Главный приоритет: " + issues[0].Text);
            else
                sb.AppendLine("Главный приоритет: закреплять хорошие привычки и играть так же стабильно.");
            return sb.ToString();
        }

        /// <summary>Короткая сводка по последним матчам для строки статуса.</summary>
        public static string AnalyzeSummary(List<MatchInfo> matches)
        {
            if (matches == null || matches.Count == 0) return "";
            int n = Math.Min(5, matches.Count);
            int wins = 0, deaths = 0;
            double kda = 0, gpm = 0, d10 = 0, lhmin = 0;
            for (int i = 0; i < n; i++)
            {
                MatchInfo m = matches[i];
                if (m.Win) wins++;
                kda += m.Kda;
                gpm += m.Gpm;
                deaths += m.Deaths;
                d10 += m.Deaths / m.Minutes * 10.0;
                lhmin += m.LastHits / m.Minutes;
            }
            string s = string.Format(CultureInfo.InvariantCulture,
                "Последние {0} матчей: побед {1} из {2} ({3:0}%). Средние: KDA {4:0.00} · GPM {5:0} · смертей/10 мин {6:0.0} · LH/мин {7:0.0}",
                n, wins, n, wins * 100.0 / n, kda / n, gpm / n, d10 / n, lhmin / n);
            // зоны роста по последним матчам
            int deathIssue = 0, farmIssue = 0, gpmIssue = 0;
            for (int i = 0; i < n; i++)
            {
                MatchInfo m = matches[i];
                if (m.Deaths / m.Minutes * 10.0 > 1.8) deathIssue++;
                if (m.Minutes >= 8 && m.LastHits / m.Minutes < 5) farmIssue++;
                if (m.Gpm < 450) gpmIssue++;
            }
            List<string> zones = new List<string>();
            if (deathIssue >= 2) zones.Add("смерти (" + deathIssue + " из " + n + " матчей)");
            if (farmIssue >= 2) zones.Add("фарм/LH (" + farmIssue + " из " + n + " матчей)");
            if (gpmIssue >= 2) zones.Add("доход/GPM (" + gpmIssue + " из " + n + " матчей)");
            if (zones.Count > 0) s += "\nГлавные зоны роста: " + string.Join(", ", zones.ToArray()) + ".";
            else s += "\nЯвных системных провалов в последних матчах нет.";
            return s;
        }

        // ============================ БИЛДЫ И ТАЙМИНГИ ПРЕДМЕТОВ ============================

        /// <summary>Фоновая загрузка справочников героев и предметов (кэшируются в папке cache).</summary>
        public static void WarmupCaches()
        {
            try { GetHeroesMeta(); } catch { }
            try { EnsureItems(); } catch { }
        }

        public static Dictionary<int, HeroInfo> GetHeroesMeta()
        {
            if (_heroMeta != null) return _heroMeta;
            lock (_metaLock)
            {
                if (_heroMeta != null) return _heroMeta;
                Dictionary<int, HeroInfo> map = new Dictionary<int, HeroInfo>();
                try
                {
                    if (File.Exists(AppPaths.HeroesMetaFile))
                    {
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        ser.MaxJsonLength = 16 * 1024 * 1024;
                        List<HeroInfo> list = ser.Deserialize<List<HeroInfo>>(File.ReadAllText(AppPaths.HeroesMetaFile, Encoding.UTF8));
                        if (list != null)
                        {
                            foreach (HeroInfo h in list)
                                if (h != null && h.Id > 0 && !string.IsNullOrEmpty(h.Name)) map[h.Id] = h;
                        }
                    }
                }
                catch { }

                if (map.Count == 0)
                {
                    try
                    {
                        string json = HttpGet("https://api.opendota.com/api/constants/heroes");
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        ser.MaxJsonLength = 16 * 1024 * 1024;
                        Dictionary<string, object> root = ser.DeserializeObject(json) as Dictionary<string, object>;
                        if (root != null)
                        {
                            foreach (KeyValuePair<string, object> kv in root)
                            {
                                Dictionary<string, object> h = kv.Value as Dictionary<string, object>;
                                if (h == null) continue;
                                HeroInfo info = new HeroInfo();
                                object o;
                                if (h.TryGetValue("id", out o) && o != null) { try { info.Id = Convert.ToInt32(o, CultureInfo.InvariantCulture); } catch { } }
                                info.Name = h.TryGetValue("localized_name", out o) && o != null ? o.ToString() : "";
                                info.NpcName = h.TryGetValue("name", out o) && o != null ? o.ToString() : "";
                                info.PrimaryAttr = h.TryGetValue("primary_attr", out o) && o != null ? o.ToString() : "";
                                info.AttackType = h.TryGetValue("attack_type", out o) && o != null ? o.ToString() : "";
                                List<string> roles = new List<string>();
                                object ro;
                                if (h.TryGetValue("roles", out ro) && ro is object[])
                                    foreach (object r in (object[])ro) if (r != null) roles.Add(r.ToString());
                                info.Roles = roles.ToArray();
                                if (info.Id > 0 && info.Name.Length > 0) map[info.Id] = info;
                            }
                            if (map.Count > 0)
                            {
                                List<HeroInfo> list = new List<HeroInfo>(map.Values);
                                list.Sort(delegate(HeroInfo a, HeroInfo b) { return a.Id.CompareTo(b.Id); });
                                try { File.WriteAllText(AppPaths.HeroesMetaFile, ser.Serialize(list), new UTF8Encoding(false)); } catch { }
                            }
                        }
                    }
                    catch { }
                }

                if (map.Count == 0)
                {
                    try
                    {
                        Dictionary<int, string> names = LoadHeroes();
                        foreach (KeyValuePair<int, string> kv in names)
                        {
                            HeroInfo info = new HeroInfo();
                            info.Id = kv.Key;
                            info.Name = kv.Value;
                            info.Roles = new string[0];
                            map[kv.Key] = info;
                        }
                    }
                    catch { }
                }
                _heroMeta = map;
                return _heroMeta;
            }
        }

        private static void EnsureItems()
        {
            if (_itemsById != null) return;
            lock (_metaLock)
            {
                if (_itemsById != null) return;
                Dictionary<int, ItemInfo> byId = new Dictionary<int, ItemInfo>();
                Dictionary<string, ItemInfo> byKey = new Dictionary<string, ItemInfo>(StringComparer.OrdinalIgnoreCase);
                List<ItemInfo> loaded = null;
                try
                {
                    if (File.Exists(AppPaths.ItemsCacheFile))
                    {
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        ser.MaxJsonLength = 16 * 1024 * 1024;
                        loaded = ser.Deserialize<List<ItemInfo>>(File.ReadAllText(AppPaths.ItemsCacheFile, Encoding.UTF8));
                    }
                }
                catch { loaded = null; }

                if (loaded == null || loaded.Count == 0)
                {
                    try
                    {
                        string json = HttpGet("https://api.opendota.com/api/constants/items");
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        ser.MaxJsonLength = 16 * 1024 * 1024;
                        Dictionary<string, object> root = ser.DeserializeObject(json) as Dictionary<string, object>;
                        loaded = new List<ItemInfo>();
                        if (root != null)
                        {
                            foreach (KeyValuePair<string, object> kv in root)
                            {
                                Dictionary<string, object> it = kv.Value as Dictionary<string, object>;
                                if (it == null) continue;
                                ItemInfo info = new ItemInfo();
                                info.Key = kv.Key;
                                object o;
                                if (it.TryGetValue("id", out o) && o != null) { try { info.Id = Convert.ToInt32(o, CultureInfo.InvariantCulture); } catch { } }
                                info.Name = it.TryGetValue("dname", out o) && o != null ? o.ToString() : "";
                                if (it.TryGetValue("cost", out o) && o != null) { try { info.Cost = Convert.ToInt32(o, CultureInfo.InvariantCulture); } catch { } }
                                if (info.Id > 0 && info.Name.Length > 0) loaded.Add(info);
                            }
                            try { File.WriteAllText(AppPaths.ItemsCacheFile, ser.Serialize(loaded), new UTF8Encoding(false)); } catch { }
                        }
                    }
                    catch { loaded = null; }
                }

                if (loaded != null)
                {
                    foreach (ItemInfo info in loaded)
                    {
                        if (info == null || info.Id <= 0) continue;
                        byId[info.Id] = info;
                        if (!string.IsNullOrEmpty(info.Key)) byKey[info.Key] = info;
                    }
                }
                _itemsById = byId;
                _itemsByKey = byKey;
            }
        }

        public static ItemInfo FindItem(int id)
        {
            EnsureItems();
            ItemInfo info;
            if (_itemsById.TryGetValue(id, out info)) return info;
            return null;
        }

        public static ItemInfo FindItemByKey(string key)
        {
            EnsureItems();
            if (string.IsNullOrEmpty(key)) return null;
            if (key.StartsWith("item_")) key = key.Substring(5);
            ItemInfo info;
            if (_itemsByKey.TryGetValue(key, out info)) return info;
            return null;
        }

        public static string HeroDisplayName(int heroId)
        {
            Dictionary<int, HeroInfo> m = GetHeroesMeta();
            HeroInfo h;
            if (m.TryGetValue(heroId, out h) && !string.IsNullOrEmpty(h.Name)) return h.Name;
            return "Герой #" + heroId;
        }

        public static ItemPopularity GetHeroPopularity(int heroId, out string error)
        {
            error = "";
            ItemPopularity pop = new ItemPopularity();
            string cache = AppPaths.BuildCacheFile(heroId);
            bool cacheFresh = false;
            try { cacheFresh = File.Exists(cache) && (DateTime.Now - File.GetLastWriteTime(cache)).TotalDays < 3; } catch { }
            if (cacheFresh)
            {
                if (TryLoadPopularityCache(cache, pop)) return pop;
            }
            string json;
            try
            {
                json = HttpGet("https://api.opendota.com/api/heroes/" + heroId.ToString(CultureInfo.InvariantCulture) + "/itemPopularity");
            }
            catch (Exception ex)
            {
                if (TryLoadPopularityCache(cache, pop)) return pop;
                error = ex.Message;
                return pop;
            }
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                Dictionary<string, object> root = ser.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) { error = "Пустой ответ OpenDota"; return pop; }
                pop.Start = ParseCounts(root, "start_game_items");
                pop.Early = ParseCounts(root, "early_game_items");
                pop.Mid = ParseCounts(root, "mid_game_items");
                pop.Late = ParseCounts(root, "late_game_items");
                try
                {
                    Dictionary<string, Dictionary<string, int>> save = new Dictionary<string, Dictionary<string, int>>();
                    save["start_game_items"] = CountsToCache(pop.Start);
                    save["early_game_items"] = CountsToCache(pop.Early);
                    save["mid_game_items"] = CountsToCache(pop.Mid);
                    save["late_game_items"] = CountsToCache(pop.Late);
                    File.WriteAllText(cache, ser.Serialize(save), new UTF8Encoding(false));
                }
                catch { }
            }
            catch (Exception ex)
            {
                error = "Ошибка разбора билда: " + ex.Message;
            }
            return pop;
        }

        private static Dictionary<string, int> CountsToCache(Dictionary<int, int> counts)
        {
            Dictionary<string, int> d = new Dictionary<string, int>();
            foreach (KeyValuePair<int, int> kv in counts) d[kv.Key.ToString(CultureInfo.InvariantCulture)] = kv.Value;
            return d;
        }

        private static Dictionary<int, int> ParseCounts(Dictionary<string, object> root, string phaseKey)
        {
            Dictionary<int, int> res = new Dictionary<int, int>();
            object o;
            if (!root.TryGetValue(phaseKey, out o)) return res;
            Dictionary<string, object> d = o as Dictionary<string, object>;
            if (d == null) return res;
            foreach (KeyValuePair<string, object> kv in d)
            {
                int id;
                if (!int.TryParse(kv.Key, out id) || id <= 0) continue;
                try { res[id] = Convert.ToInt32(kv.Value, CultureInfo.InvariantCulture); } catch { }
            }
            return res;
        }

        private static bool TryLoadPopularityCache(string cache, ItemPopularity pop)
        {
            try
            {
                if (!File.Exists(cache)) return false;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                Dictionary<string, Dictionary<string, int>> data = ser.Deserialize<Dictionary<string, Dictionary<string, int>>>(File.ReadAllText(cache, Encoding.UTF8));
                if (data == null) return false;
                pop.Start = CacheToCounts(data, "start_game_items");
                pop.Early = CacheToCounts(data, "early_game_items");
                pop.Mid = CacheToCounts(data, "mid_game_items");
                pop.Late = CacheToCounts(data, "late_game_items");
                return !pop.IsEmpty;
            }
            catch { return false; }
        }

        private static Dictionary<int, int> CacheToCounts(Dictionary<string, Dictionary<string, int>> data, string key)
        {
            Dictionary<int, int> res = new Dictionary<int, int>();
            Dictionary<string, int> d;
            if (!data.TryGetValue(key, out d) || d == null) return res;
            foreach (KeyValuePair<string, int> kv in d)
            {
                int id;
                if (int.TryParse(kv.Key, out id) && id > 0) res[id] = kv.Value;
            }
            return res;
        }

        /// <summary>
        /// Строит план покупок для героя по данным OpenDota (itemPopularity):
        /// стартовые предметы, ранняя/средняя/поздняя игра + ориентировочное время покупки.
        /// </summary>
        public static List<BuildItem> BuildPlan(int heroId, out HeroInfo hero, out string error)
        {
            hero = null;
            try
            {
                Dictionary<int, HeroInfo> hm = GetHeroesMeta();
                hm.TryGetValue(heroId, out hero);
            }
            catch { }
            List<BuildItem> result = new List<BuildItem>();
            ItemPopularity pop = GetHeroPopularity(heroId, out error);
            if (pop.IsEmpty)
            {
                if (error == null || error.Length == 0) error = "Нет данных о билде для этого героя.";
                return result;
            }
            AddPhase(result, pop.Start, "start", "Старт", 0, 7);
            AddPhase(result, pop.Early, "early", "Ранняя игра", 1, 6);
            AddPhase(result, pop.Mid, "mid", "Середина", 2, 8);
            AddPhase(result, pop.Late, "late", "Поздняя игра", 3, 6);
            return result;
        }

        private static void AddPhase(List<BuildItem> result, Dictionary<int, int> counts, string phaseId, string phaseName, int phaseOrder, int maxItems)
        {
            if (counts == null || counts.Count == 0) return;
            List<KeyValuePair<int, int>> list = new List<KeyValuePair<int, int>>(counts);
            list.Sort(delegate(KeyValuePair<int, int> a, KeyValuePair<int, int> b)
            {
                int c = b.Value.CompareTo(a.Value);
                if (c != 0) return c;
                return a.Key.CompareTo(b.Key);
            });
            int top = list[0].Value;
            int n = 0;
            foreach (KeyValuePair<int, int> kv in list)
            {
                if (n >= maxItems) break;
                ItemInfo info = FindItem(kv.Key);
                BuildItem b = new BuildItem();
                b.ItemId = kv.Key;
                b.Count = kv.Value;
                b.PhaseId = phaseId;
                b.Phase = phaseName;
                b.PhaseOrder = phaseOrder;
                if (info != null) { b.Key = info.Key ?? ""; b.Name = info.Name; b.Cost = info.Cost; }
                else { b.Key = ""; b.Name = "Предмет #" + kv.Key; b.Cost = 0; }
                double ratio = top > 0 ? kv.Value / (double)top : 0;
                b.Frequency = ratio >= 0.5 ? "очень часто" : (ratio >= 0.2 ? "часто" : "иногда");
                if (phaseOrder == 0)
                {
                    b.TargetMin = 0;
                    b.TargetLabel = "старт (0:00)";
                }
                else
                {
                    double cost = Math.Max(0, b.Cost);
                    double tm;
                    if (phaseOrder == 1)
                    {
                        tm = cost / 250.0 + 2.0;
                        if (tm < 4) tm = 4;
                        if (tm > 12) tm = 12;
                    }
                    else if (phaseOrder == 2)
                    {
                        tm = 12.0 + cost / 450.0;
                        if (tm < 14) tm = 14;
                        if (tm > 28) tm = 28;
                    }
                    else
                    {
                        tm = 22.0 + cost / 300.0;
                        if (tm < 28) tm = 28;
                        if (tm > 55) tm = 55;
                    }
                    b.TargetMin = tm;
                    b.TargetLabel = "~" + ((int)Math.Round(tm)).ToString(CultureInfo.InvariantCulture) + " мин";
                }
                result.Add(b);
                n++;
            }
        }

        public static string BuildMatchesPrompt(List<MatchInfo> matches, int count)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Проанализируй мои последние матчи в Dota 2 и помоги исправить ошибки. Вот статистика (OpenDota):");
            int n = Math.Min(count, matches.Count);
            for (int i = 0; i < n; i++)
            {
                MatchInfo m = matches[i];
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0}. {1} | {2} | {3} | {4} мин | K/D/A {5}/{6}/{7} | GPM {8} | XPM {9} | LH/DN {10}/{11} | урон героям {12} | по строениям {13}",
                    i + 1, m.StartLocal.ToString("dd.MM HH:mm"), m.HeroName, m.Win ? "победа" : "поражение", Math.Round(m.Minutes),
                    m.Kills, m.Deaths, m.Assists, m.Gpm, m.Xpm, m.LastHits, m.Denies, m.HeroDamage, m.TowerDamage));
            }
            sb.AppendLine();
            sb.AppendLine("Что нужно: 1) выдели 3–5 главных ошибок, которые повторяются из матча в матч (смерти, фарм, участие в драках, предметы, влияние на карту); 2) для каждой ошибки дай конкретное упражнение или правило на следующую игру; 3) в конце — короткий план на 3 следующих матча. Учти, что роль игрока в матчах могла отличаться (кор/мид/саппорт), поэтому делай поправку на роль. Пиши по-русски, структурированно и без воды.");
            return sb.ToString();
        }
    }
}
