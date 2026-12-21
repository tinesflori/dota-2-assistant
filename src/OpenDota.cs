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
        /// <summary>Позиция (1–5), если известна на момент разбора/записи в профиль (0 — неизвестна).</summary>
        public int Position;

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
        public string[] Components { get; set; }
        public string Img { get; set; }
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
        public double Score;
        // Роль-политика (только в памяти, не сохраняется): принудительная фаза, флаг фарм-предмета и свой ориентир.
        public int ForcedPhase;
        public double TargetOverrideMin;
        public bool IsFarmItem;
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

        /// <summary>Подмена HTTP для автотестов/CI: если задана, HttpGet возвращает результат делегата без сети.</summary>
        public static Func<string, string> HttpGetOverride = null;

        private static string HttpGet(string url)
        {
            Func<string, string> ov = HttpGetOverride;
            if (ov != null) return ov(url) ?? "";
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
                    error = "OpenDota вернул неожиданный ответ: " + TextUtil.Truncate(json, 300);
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
                issues.Add(MakeIssue(100, string.Format(CultureInfo.InvariantCulture, Loc.T("Очень много смертей: {0} за {1:0} мин ({2:0.0} на 10 мин). Ориентир — до 1,5–2 смертей на 10 минут."), m.Deaths, min, d10),
                    "Смерти: смотри на миникарту каждые 3–5 секунд; не ходи в туман и за реку без вардов и информации о врагах; в драке заходи не первым, а после инициации или контроля; покупай защитные предметы (BKB, Force Staff, Glimmer Cape, Aghanim's Shard, Linken's Sphere) и отходи при низком HP, а не жадничай до последнего удара."));
            else if (d10 > 1.8)
                issues.Add(MakeIssue(70, string.Format(CultureInfo.InvariantCulture, Loc.T("Многовато смертей: {0} за {1:0} мин ({2:0.0} на 10 мин)."), m.Deaths, min, d10),
                    "Смерти: перед каждым выходом на линию или в лес спрашивай себя, где враги; держи в голове кулдауны их станов и не стой на открытом месте без вардов."));

            if (min >= 8)
            {
                if (lhmin < 3)
                    issues.Add(MakeIssue(95, string.Format(CultureInfo.InvariantCulture, Loc.T("Очень низкий фарм: {0} последних ударов ({1:0.0} в минуту) за {2:0} мин. Для кора/мидера это критично мало."), m.LastHits, lhmin, min),
                        "Фарм (LH): 10 минут в демо-режиме тренируй last hit без предметов (цель — 60–70 LH к 10-й минуте), затем с предметами; в игре добивай волну перед отходом, фарми лагеря по пути между событиями и не бегай по карте без цели."));
                else if (lhmin < 5)
                    issues.Add(MakeIssue(65, string.Format(CultureInfo.InvariantCulture, Loc.T("Мало последних ударов: {0} ({1:0.0} в минуту). Если ты играл на коре или мидере — стоит подтянуть фарм."), m.LastHits, lhmin),
                        "Фарм (LH): не пропускай волны без причины, забирай джангл между драками и используй способности для быстрого клира; цель — от 6 LH в минуту на коре."));
            }

            if (m.Gpm < 350)
                issues.Add(MakeIssue(85, string.Format(CultureInfo.InvariantCulture, Loc.T("Низкий GPM: {0}. Для большинства ролей комфортный уровень — от 450–500+."), m.Gpm),
                    "Золото (GPM): каждый маршрут по карте должен заканчиваться фармом (волна или лес); после убийства или драки забирай волну/лагерь; не стой в фонтане и не жди без дела."));
            else if (m.Gpm < 450)
                issues.Add(MakeIssue(50, string.Format(CultureInfo.InvariantCulture, Loc.T("GPM ниже среднего: {0}. Есть куда расти по доходу."), m.Gpm),
                    "Золото (GPM): после каждой драки забирай ближайшую волну или лагерь; используй Midas/мачете по ситуации и не теряй время на пустые перемещения."));

            if (m.Xpm < 400)
                issues.Add(MakeIssue(55, string.Format(CultureInfo.InvariantCulture, Loc.T("Низкий XPM: {0} — ты отстаёшь по уровню от темпа игры."), m.Xpm),
                    "Опыт (XPM): не отрывайся от волн и не стой в фонтане; добивай крипов рядом с союзниками, когда линия пустует; участвуй в драках за башни и Рошана."));

            if (min >= 10 && hdmin < 250)
                issues.Add(MakeIssue(60, string.Format(CultureInfo.InvariantCulture, Loc.T("Мало урона по героям: {0} ({1:0} в минуту). Если ты не саппорт — ты мало влиял на драки."), m.HeroDamage, hdmin),
                    "Урон в драках: используй все активные способности и предметы по кулдауну; собирай предметы под свой урон и обязательно бери BKB/защиту, чтобы доживать до конца драки, а не умирать в начале."));

            if (m.Kills + m.Assists <= 1 && m.Deaths >= 5)
                issues.Add(MakeIssue(90, string.Format(CultureInfo.InvariantCulture, Loc.T("Почти нет пользы в драках: {0} убийств и {1} помощи при {2} смертях. Ты умирал, ничего не давая команде."), m.Kills, m.Assists, m.Deaths),
                    "Участие в драках: держись рядом с командой перед драками за объекты, используй телепорты и Smoke of Deceit; лучше не умереть зря, чем обменять смерть на ничего. Если твоя роль — саппорт, ставь варды и используй сейвы (Glimmer, Force Staff, Mekansm)."));
            else if (m.Deaths >= 6 && m.Kills + m.Assists < m.Deaths)
                issues.Add(MakeIssue(75, string.Format(CultureInfo.InvariantCulture, Loc.T("Смертей больше, чем участий в убийствах: {0} смертей против {1} K+A."), m.Deaths, m.Kills + m.Assists),
                    "Размен в драках: не инициируй, если команда не готова; фокусь одну цель с союзниками и отступай, когда способности на кулдауне."));

            issues.Sort(delegate(Issue a, Issue b) { return b.Priority.CompareTo(a.Priority); });

            if (m.Win) strengths.Add("Матч выигран");
            if (d10 <= 1.2 && m.Deaths <= 3) strengths.Add(string.Format(CultureInfo.InvariantCulture, Loc.T("Хорошая выживаемость: {0} смертей за матч"), m.Deaths));
            if (lhmin >= 6) strengths.Add(string.Format(CultureInfo.InvariantCulture, Loc.T("Хороший фарм: {0:0.0} последних ударов в минуту"), lhmin));
            if (m.Gpm >= 550) strengths.Add("Высокий GPM: " + m.Gpm);
            if (hdmin >= 700) strengths.Add(string.Format(CultureInfo.InvariantCulture, Loc.T("Много урона по героям: {0:0} в минуту"), hdmin));
            if (m.Kda >= 5) strengths.Add(string.Format(CultureInfo.InvariantCulture, Loc.T("Отличная KDA: {0:0.00}"), m.Kda));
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
            return AnalyzeMatch(m, null);
        }

        /// <summary>Разбор матча + динамика за 7 дней относительно своего среднего + персональные цели на следующую игру.</summary>
        public static string AnalyzeMatch(MatchInfo m, List<MatchInfo> history)
        {
            StringBuilder sb = new StringBuilder();
            double min = m.Minutes;
            double lhmin = m.LastHits / min;
            double hdmin = m.HeroDamage / min;
            sb.AppendLine(m.HeroName + " · " + (m.Win ? "ПОБЕДА" : "ПОРАЖЕНИЕ") + " · " + m.GameModeName + " · " + Math.Round(min) + " мин");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, Loc.T("K/D/A: {0}/{1}/{2} (KDA {3:0.00}) · GPM {4} · XPM {5} · LH/DN {6}/{7} ({8:0.0} LH/мин)"),
                m.Kills, m.Deaths, m.Assists, m.Kda, m.Gpm, m.Xpm, m.LastHits, m.Denies, lhmin));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, Loc.T("Урон по героям: {0} ({1:0} в мин) · по строениям: {2} · лечение: {3}"),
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

            if (history != null && history.Count > 0)
            {
                string weekly = MatchGoals.WeeklyLine(m, history);
                if (weekly.Length > 0)
                {
                    sb.AppendLine("--- Динамика за 7 дней ---");
                    sb.AppendLine(weekly);
                    sb.AppendLine();
                }
            }
                List<MatchGoal> goals = MatchGoals.BuildGoals(m, history);
                if (goals.Count > 0)
                {
                    sb.AppendLine("--- Цели на следующую игру ---");
                    sb.AppendLine(MatchGoals.GoalsLine(goals));
                    sb.AppendLine();
                }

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
                Loc.T("Последние {0} матчей: побед {1} из {2} ({3:0}%). Средние: KDA {4:0.00} · GPM {5:0} · смертей/10 мин {6:0.0} · LH/мин {7:0.0}"),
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
            string week = MatchGoals.WeeklyOverview(matches);
            if (week.Length > 0) s += "\n" + week;
            return s;
        }

        /// <summary>Публичная статистика героя (винрейт/пики в пабе) из OpenDota /heroStats, кэш 1 день.</summary>
        public class HeroPubStat
        {
            public int HeroId;
            public double WinRate;
            public int Picks;
        }

        private static Dictionary<int, HeroPubStat> _pubStats = null;
        private static readonly object _pubStatsLock = new object();

        public static Dictionary<int, HeroPubStat> GetHeroPubStats(out string error)
        {
            error = "";
            lock (_pubStatsLock)
            {
                if (_pubStats != null) return _pubStats;
            }
            Dictionary<int, HeroPubStat> res = new Dictionary<int, HeroPubStat>();
            string cache = Path.Combine(AppPaths.CacheDir, "hero_stats.json");
            bool fresh = false;
            try { fresh = File.Exists(cache) && (DateTime.Now - File.GetLastWriteTime(cache)).TotalDays < 1; } catch { }
            if (fresh)
            {
                try
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 16 * 1024 * 1024;
                    List<HeroPubStat> saved = ser.Deserialize<List<HeroPubStat>>(File.ReadAllText(cache, Encoding.UTF8));
                    if (saved != null)
                    {
                        foreach (HeroPubStat h in saved)
                            if (h != null && h.HeroId > 0 && h.WinRate > 0) res[h.HeroId] = h;
                        if (res.Count > 0) { lock (_pubStatsLock) { _pubStats = res; } return res; }
                    }
                }
                catch { }
            }
            try
            {
                string json = HttpGet("https://api.opendota.com/api/heroStats");
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                object[] arr = ser.DeserializeObject(json) as object[];
                if (arr != null)
                {
                    foreach (object o in arr)
                    {
                        Dictionary<string, object> d = o as Dictionary<string, object>;
                        if (d == null) continue;
                        int id = GetInt(d, "id");
                        int pubPick = GetInt(d, "pub_pick");
                        int pubWin = GetInt(d, "pub_win");
                        if (id <= 0 || pubPick <= 0 || pubWin <= 0) continue;
                        HeroPubStat st = new HeroPubStat();
                        st.HeroId = id;
                        st.Picks = pubPick;
                        st.WinRate = 100.0 * pubWin / pubPick;
                        res[id] = st;
                    }
                    if (res.Count > 0)
                    {
                        try
                        {
                            List<HeroPubStat> list = new List<HeroPubStat>(res.Values);
                            list.Sort(delegate(HeroPubStat a, HeroPubStat b) { return a.HeroId.CompareTo(b.HeroId); });
                            File.WriteAllText(cache, ser.Serialize(list), new UTF8Encoding(false));
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex) { error = ex.Message; }
            if (res.Count == 0)
            {
                // Сеть недоступна — пробуем устаревший кэш (лучше, чем ничего).
                try
                {
                    if (File.Exists(cache))
                    {
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        ser.MaxJsonLength = 16 * 1024 * 1024;
                        List<HeroPubStat> saved = ser.Deserialize<List<HeroPubStat>>(File.ReadAllText(cache, Encoding.UTF8));
                        if (saved != null) foreach (HeroPubStat h in saved) if (h != null && h.HeroId > 0 && h.WinRate > 0) res[h.HeroId] = h;
                    }
                }
                catch { }
            }
            if (res.Count > 0) { lock (_pubStatsLock) { _pubStats = res; } }
            return res;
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

                // старая версия кэша без состава предметов (Components) — перекачиваем справочник
                if (loaded != null && loaded.Count > 0)
                {
                    foreach (ItemInfo x in loaded)
                    {
                        if (x != null && string.Equals(x.Key, "power_treads", StringComparison.OrdinalIgnoreCase))
                        {
                            if (x.Components == null || x.Img == null) loaded = null;
                            break;
                        }
                    }
                }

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
                                List<string> comps = new List<string>();
                                object co;
                                if (it.TryGetValue("components", out co) && co is object[])
                                {
                                    foreach (object c in (object[])co) if (c != null) comps.Add(c.ToString());
                                }
                                info.Components = comps.ToArray();
                                info.Img = it.TryGetValue("img", out o) && o != null ? o.ToString() : "";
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

        /// <summary>Справочник всех покупных предметов (для редактора сборок), отсортирован по имени.</summary>
        public static List<ItemInfo> GetAllItems()
        {
            EnsureItems();
            List<ItemInfo> list = new List<ItemInfo>();
            foreach (ItemInfo info in _itemsById.Values)
            {
                if (info == null || info.Id <= 0 || string.IsNullOrEmpty(info.Name)) continue;
                if (info.Cost <= 0 && info.Key != "ward_observer") continue;
                if (!string.IsNullOrEmpty(info.Key) && (info.Key.IndexOf("recipe", StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                list.Add(info);
            }
            list.Sort(delegate(ItemInfo a, ItemInfo b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return list;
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

        /// <summary>Название позиции (1–5) для интерфейса.</summary>
        public static string PositionName(int pos)
        {
            switch (pos)
            {
                case 1: return "Поз. 1 · Керри";
                case 2: return "Поз. 2 · Мидер";
                case 3: return "Поз. 3 · Оффлейн";
                case 4: return "Поз. 4 · Софт саппорт";
                case 5: return "Поз. 5 · Хард саппорт";
                default: return "Авто";
            }
        }

        /// <summary>Если позиция не выбрана (0) — определяем по ролям героя из OpenDota.</summary>
        public static int ResolvePosition(int preferred, HeroInfo hero)
        {
            if (preferred >= 1 && preferred <= 5) return preferred;
            try
            {
                if (hero != null && hero.Roles != null)
                {
                    bool carry = false, support = false, durable = false, initiator = false, nuker = false;
                    foreach (string r in hero.Roles)
                    {
                        if (string.Equals(r, "Carry", StringComparison.OrdinalIgnoreCase)) carry = true;
                        else if (string.Equals(r, "Support", StringComparison.OrdinalIgnoreCase)) support = true;
                        else if (string.Equals(r, "Durable", StringComparison.OrdinalIgnoreCase)) durable = true;
                        else if (string.Equals(r, "Initiator", StringComparison.OrdinalIgnoreCase)) initiator = true;
                        else if (string.Equals(r, "Nuker", StringComparison.OrdinalIgnoreCase)) nuker = true;
                    }
                    if (support && !carry) return 5;
                    if (carry) return 1;
                    if (initiator || durable) return 3;
                    if (nuker) return 2;
                }
            }
            catch { }
            return 1;
        }

        private static readonly HashSet<string> SupportKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ward_observer","ward_sentry","smoke_of_deceit","dust","gem","tpscroll","clarity","tango","enchanted_mango","blood_grenade",
            "magic_stick","magic_wand","boots","arcane_boots","tranquil_boots","guardian_greaves","boots_of_bearing","wind_lace",
            "glimmer_cape","force_staff","ghost","solar_crest","urn_of_shadows","spirit_vessel","headdress","mekansm","pipe",
            "crimson_guard","lotus_orb","aeon_disk","aether_lens","blink","aghanims_shard","ultimate_scepter","holy_locket","pavise","vladmir",
            "ring_of_basilius","fluffy_hat","faerie_fire","branches","circlet","crown","diadem","orb_of_venom","infused_raindrop"
        };

        private static readonly HashSet<string> TankKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "blink","blade_mail","vanguard","crimson_guard","pipe","black_king_bar","shivas_guard","assault","heart","sange",
            "sange_and_yasha","heavens_halberd","lotus_orb","eternal_shroud","manta","ultimate_scepter","aghanims_shard",
            "phase_boots","power_treads","arcane_boots","hood_of_defiance","soul_ring","bracer","diadem","belt_of_strength",
            "ogre_axe","vitality_booster","ring_of_tarrasque","reaver","titan_sliver","magic_wand","magic_stick","wind_lace","boots",
            "chainmail","helm_of_iron_will","ring_of_health","void_stone","stout_shield","quelling_blade","infused_raindrop"
        };

        private static readonly HashSet<string> CoreKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "power_treads","phase_boots","bfury","manta","diffusal_blade","diffusal_blade_2","disperser","butterfly","satanic","abyssal_blade",
            "desolator","moon_shard","sphere","greater_crit","lesser_crit","monkey_king_bar","skadi","sange_and_yasha","yasha","maelstrom","mjollnir","gungir",
            "hurricane_pike","dragon_lance","black_king_bar","ultimate_scepter","aghanims_shard","blink","swift_blink","silver_edge",
            "invis_sword","mask_of_madness","basher","sange","kaya","yasha_and_kaya","kaya_and_sange","orchid","bloodthorn",
            "nullifier","hand_of_midas","radiance","octarine_core","sheepstick","refresher","cyclone","wind_waker","bottle",
            "null_talisman","wraith_band","bracer","diadem","crown","gloves","belt_of_strength","band_of_elvenskin","robe",
            "blades_of_attack","broadsword","claymore","mithril_hammer","demon_edge","eaglesong","reaver","sacred_relic",
            "hyperstone","mystic_staff","ultimate_orb","point_booster","ogre_axe","blade_of_alacrity","staff_of_wizardry",
            "ring_of_health","void_stone","pers","quelling_blade","stout_shield","magic_wand","magic_stick","boots","wind_lace",
            "tpscroll","fluffy_hat"
        };

        private static double RoleWeight(string key, int pos)
        {
            if (string.IsNullOrEmpty(key)) return 0.3;
            if (pos == 4 || pos == 5)
            {
                if (key == "ward_observer" || key == "ward_sentry" || key == "smoke_of_deceit" || key == "dust") return 2.6;
                if (SupportKeys.Contains(key)) return pos == 5 ? 2.0 : 1.6;
                if (CoreKeys.Contains(key)) return 0.35;
                return 0.55;
            }
            if (pos == 3)
            {
                if (TankKeys.Contains(key)) return 2.0;
                if (key == "ward_observer" || key == "ward_sentry" || key == "smoke_of_deceit" || key == "clarity" || key == "tango") return 0.25;
                if (SupportKeys.Contains(key)) return 0.7;
                return 0.8;
            }
            // поз. 1 / 2 — кор-роли: кор-предметы (включая Блинк, Scepter, Shard) важнее саппортских
            if (key == "ward_observer" || key == "ward_sentry" || key == "smoke_of_deceit" || key == "dust" || key == "clarity" || key == "tango" || key == "enchanted_mango") return 0.2;
            if (CoreKeys.Contains(key)) return 1.2;
            if (SupportKeys.Contains(key)) return 0.55;
            return 0.8;
        }

        /// <summary>Совместимость со старым вызовом: позиция определяется автоматически по ролям героя.</summary>
        public static List<BuildItem> BuildPlan(int heroId, out HeroInfo hero, out string error)
        {
            return BuildPlan(heroId, 0, out hero, out error);
        }

        /// <summary>
        /// Строит план покупок для героя с учётом позиции (1–5; 0 — авто по ролям героя):
        /// популярные предметы OpenDota фильтруются и ранжируются под роль, добавляются базовые саппорт-предметы.
        /// </summary>
        public static List<BuildItem> BuildPlan(int heroId, int preferredPosition, out HeroInfo hero, out string error)
        {
            hero = null;
            try
            {
                Dictionary<int, HeroInfo> hm = GetHeroesMeta();
                hm.TryGetValue(heroId, out hero);
            }
            catch { }
            int pos = ResolvePosition(preferredPosition, hero);
            List<BuildItem> result = new List<BuildItem>();
            ItemPopularity pop = GetHeroPopularity(heroId, out error);
            if (pop.IsEmpty)
            {
                if (error == null || error.Length == 0) error = "Нет данных о билде для этого героя.";
                return result;
            }
            bool support = pos == 4 || pos == 5;
            // Стартовый закуп: набор предметов на стартовые 600 зол. по статистике OpenDota (start_game_items)
            // под роль игрока — вместо случайных/всегда одних и тех же сапогов.
            AddStartBuy(result, pop.Start, pos);
            // Суммарная популярность предмета по всем фазам (для честного веса), а фаза покупки — из корзины OpenDota
            // (early/mid/late), а не только по цене: например, Diffusal у Anti-Mage в late-корзине не станет «ранним».
            Dictionary<int, int> totals = new Dictionary<int, int>();
            foreach (Dictionary<int, int> bucket in new Dictionary<int, int>[] { pop.Early, pop.Mid, pop.Late })
            {
                if (bucket == null) continue;
                foreach (KeyValuePair<int, int> kv in bucket)
                {
                    if (kv.Key <= 0 || kv.Value <= 0) continue;
                    int cur; totals.TryGetValue(kv.Key, out cur);
                    totals[kv.Key] = cur + kv.Value;
                }
            }
            // Берём с запасом: роль-политика отбросит неподходящие позиции предметы, а FinalizeMain ограничит набор.
            AddPhaseRole(result, pop.Early, "early", "Ранняя игра", 1, support ? 7 : 10, pos, totals);
            AddPhaseRole(result, pop.Mid, "mid", "Середина", 2, support ? 9 : 12, pos, totals);
            AddPhaseRole(result, pop.Late, "late", "Поздняя игра", 3, support ? 7 : 10, pos, totals);
            try { BuildRolePolicy.Apply(result, pos); } catch { }
            BuildSanitizer.FinalizeMain(result, pos);
            ApplySupportExtras(result, pos);
            DeduplicateBootLines(result);
            return result;
        }

        /// <summary>Для саппортов добавляет обязательные Sentry Ward и Smoke of Deceit (если их ещё нет) и сортирует план.</summary>
        public static void ApplySupportExtras(List<BuildItem> result, int pos)
        {
            if (result == null) return;
            if (pos != 4 && pos != 5) return;
            EnsureSupportExtras(result, pos);
            BuildSanitizer.SortMainOnly(result);
        }

        /// <summary>Стартовый бюджет Dota 2 (золото на старте матча).</summary>
        public const int StartBudget = 600;
        /// <summary>Сколько секунд от начала матча оверлей предлагает стартовый закуп (потом — обычная сборка).</summary>
        public const int StartPhaseSeconds = 180;

        private class StartUnit
        {
            public int ItemId;
            public ItemInfo Info;
            public int Cost;
            public double Value;
            public int CopyIndex;
        }

        /// <summary>Разрешённые предметы стартового закупа и максимальное количество копий (≈ в одних руках на старте).</summary>
        private static int StartMaxQty(string key)
        {
            if (string.IsNullOrEmpty(key)) return 0;
            switch (key)
            {
                case "branches": return 2;
                case "ward_sentry": return 2;
                case "tango": case "clarity": case "flask": case "enchanted_mango": case "faerie_fire": case "blood_grenade":
                case "ward_observer": case "ward_dispenser": case "smoke_of_deceit": case "dust":
                case "circlet": case "slippers": case "gauntlets": case "mantle": case "sobi_mask": case "ring_of_protection":
                case "stout_shield": case "quelling_blade": case "orb_of_venom": case "magic_stick": case "magic_wand":
                case "wind_lace": case "blight_stone": case "gloves": case "blades_of_attack": case "crown": case "fluffy_hat":
                case "infused_raindrop":
                    return 1;
                default: return 0; // сапоги и дорогие предметы на старте не берём — они в ранней/средней фазе
            }
        }

        private static double StartRoleWeight(string key, int pos)
        {
            bool support = pos == 4 || pos == 5;
            bool core = pos == 1 || pos == 2;
            switch (key)
            {
                case "ward_observer": case "ward_sentry": case "ward_dispenser": case "smoke_of_deceit": case "dust":
                    if (support) return 2.4;
                    if (pos == 3) return (key == "ward_sentry" || key == "dust") ? 0.5 : 0.0;
                    return 0.0; // корам/мидерам бесплатные обзоры и смоки на старте не навязываем
                case "tango": return support ? 1.25 : 1.2;
                case "flask": return support ? 1.2 : 1.1;
                case "clarity": return support ? 1.1 : 0.8;
                case "blood_grenade": return support ? 1.3 : 0.9;
                case "enchanted_mango": return support ? 1.0 : 0.9;
                case "faerie_fire": return core ? 1.15 : 0.9;
                case "quelling_blade": return core ? 1.3 : (pos == 3 ? 1.1 : 0.5);
                case "branches": return core ? 1.25 : 1.0;
                case "circlet": case "slippers": case "gauntlets": case "mantle": return core ? 1.15 : (pos == 3 ? 1.1 : 0.9);
                case "sobi_mask": case "ring_of_protection": case "stout_shield": case "fluffy_hat": case "infused_raindrop":
                    return support ? 1.1 : 1.15;
                case "orb_of_venom": return core ? 1.15 : 0.8;
                case "magic_stick": case "magic_wand": return 1.1;
                case "wind_lace": return support ? 1.2 : 0.85;
                case "blight_stone": return core ? 1.0 : 0.7;
                case "gloves": case "blades_of_attack": case "crown": return core ? 1.0 : 0.7;
                default: return 0.8;
            }
        }

        private static int StartDisplayOrder(string key)
        {
            switch (key)
            {
                case "tango": return 0;
                case "flask": return 1;
                case "blood_grenade": return 2;
                case "clarity": return 3;
                case "enchanted_mango": return 4;
                case "faerie_fire": return 5;
                case "ward_observer": return 6;
                case "ward_sentry": return 7;
                case "ward_dispenser": return 8;
                case "smoke_of_deceit": return 9;
                case "dust": return 10;
                case "branches": return 11;
                case "circlet": case "slippers": case "gauntlets": case "mantle": return 12;
                case "sobi_mask": case "ring_of_protection": case "stout_shield": case "fluffy_hat": case "infused_raindrop": return 13;
                case "quelling_blade": return 14;
                case "orb_of_venom": return 15;
                case "magic_stick": case "magic_wand": return 16;
                case "wind_lace": return 17;
                case "blight_stone": return 18;
                default: return 19;
            }
        }

        private static void AddStartBuyItem(List<BuildItem> result, ItemInfo info, int qty, string frequency)
        {
            if (info == null) return;
            BuildItem b = new BuildItem();
            b.ItemId = info.Id;
            b.Key = info.Key ?? "";
            b.Name = info.Name;
            b.Cost = info.Cost;
            b.Count = Math.Max(1, qty);
            b.PhaseId = "start";
            b.Phase = "Старт";
            b.PhaseOrder = 0;
            b.TargetMin = 0;
            b.TargetLabel = "старт (0:00)";
            b.Frequency = frequency ?? "старт-бай";
            result.Add(b);
        }

        /// <summary>
        /// Стартовый закуп под роль: из популярных стартовых предметов героя (OpenDota start_game_items)
        /// рюкзачным выбором (бюджет 600 зол.) набирается набор с максимальной популярностью.
        /// Сапоги и дорогие предметы на старте не предлагаются; расходники/варды/статы — по роли.
        /// </summary>
        private static void AddStartBuy(List<BuildItem> result, Dictionary<int, int> counts, int pos)
        {
            List<StartUnit> units = new List<StartUnit>();
            if (counts != null)
            {
                foreach (KeyValuePair<int, int> kv in counts)
                {
                    ItemInfo info = FindItem(kv.Key);
                    if (info == null || string.IsNullOrEmpty(info.Key)) continue;
                    int maxQty = StartMaxQty(info.Key);
                    if (maxQty <= 0) continue;
                    int cost = Math.Max(0, info.Cost);
                    if (cost > StartBudget) continue;
                    double val = kv.Value * StartRoleWeight(info.Key, pos);
                    if (val <= 1e-9) continue;
                    for (int copy = 0; copy < maxQty; copy++)
                    {
                        StartUnit su = new StartUnit();
                        su.ItemId = info.Id;
                        su.Info = info;
                        su.Cost = cost;
                        su.Value = val * (copy == 0 ? 1.0 : 0.65);
                        su.CopyIndex = copy;
                        units.Add(su);
                    }
                }
            }
            List<StartUnit> chosen = new List<StartUnit>();
            if (units.Count > 0)
            {
                int n = units.Count;
                int B = StartBudget;
                double[,] dp = new double[n + 1, B + 1];
                int[,] take = new int[n + 1, B + 1];
                for (int i = 1; i <= n; i++)
                {
                    StartUnit u = units[i - 1];
                    for (int b = 0; b <= B; b++)
                    {
                        double best = dp[i - 1, b];
                        int tk = 0;
                        if (u.Cost <= b)
                        {
                            double cand = dp[i - 1, b - u.Cost] + u.Value;
                            if (cand > best + 1e-9) { best = cand; tk = 1; }
                        }
                        dp[i, b] = best;
                        take[i, b] = tk;
                    }
                }
                int rem = B;
                for (int i = n; i >= 1; i--)
                {
                    if (take[i, rem] == 1)
                    {
                        StartUnit u = units[i - 1];
                        chosen.Add(u);
                        rem -= u.Cost;
                    }
                }
            }
            if (chosen.Count == 0)
            {
                AddDefaultStartBuy(result, pos);
                return;
            }
            Dictionary<int, int> qty = new Dictionary<int, int>();
            Dictionary<int, StartUnit> meta = new Dictionary<int, StartUnit>();
            Dictionary<int, double> itemVal = new Dictionary<int, double>();
            foreach (StartUnit u in chosen)
            {
                int q;
                qty.TryGetValue(u.ItemId, out q);
                qty[u.ItemId] = q + 1;
                if (!meta.ContainsKey(u.ItemId)) meta[u.ItemId] = u;
                double v;
                itemVal.TryGetValue(u.ItemId, out v);
                itemVal[u.ItemId] = v + u.Value;
            }
            List<StartUnit> ordered = new List<StartUnit>();
            foreach (KeyValuePair<int, int> kv in qty) ordered.Add(meta[kv.Key]);
            // Не больше 6 разных предметов на старте — чтобы список был компактным и читаемым.
            while (ordered.Count > 6)
            {
                int drop = 0;
                for (int i = 1; i < ordered.Count; i++)
                    if (itemVal[ordered[i].ItemId] < itemVal[ordered[drop].ItemId]) drop = i;
                ordered.RemoveAt(drop);
            }
            ordered.Sort(delegate(StartUnit a, StartUnit b)
            {
                int oa = StartDisplayOrder(a.Info.Key ?? "");
                int ob = StartDisplayOrder(b.Info.Key ?? "");
                if (oa != ob) return oa.CompareTo(ob);
                return b.Value.CompareTo(a.Value);
            });
            foreach (StartUnit u in ordered)
            {
                int q;
                qty.TryGetValue(u.ItemId, out q);
                AddStartBuyItem(result, u.Info, q, "старт-бай");
            }
        }

        private static void AddDefaultStartBuy(List<BuildItem> result, int pos)
        {
            string[] keys;
            int[] qtys;
            if (pos == 4 || pos == 5)
            {
                keys = new string[] { "tango", "blood_grenade", "ward_observer", "ward_sentry", "branches", "clarity", "wind_lace" };
                qtys = new int[] { 1, 1, 1, 1, 2, 1, 1 };
            }
            else if (pos == 3)
            {
                keys = new string[] { "tango", "flask", "quelling_blade", "branches", "circlet", "faerie_fire" };
                qtys = new int[] { 1, 1, 1, 2, 1, 1 };
            }
            else
            {
                keys = new string[] { "tango", "flask", "blood_grenade", "branches", "circlet", "faerie_fire" };
                qtys = new int[] { 1, 1, 1, 2, 1, 1 };
            }
            int budget = StartBudget;
            for (int i = 0; i < keys.Length; i++)
            {
                ItemInfo info = FindItemByKey(keys[i]);
                if (info == null) continue;
                int cost = Math.Max(0, info.Cost) * qtys[i];
                if (cost > budget) continue;
                budget -= cost;
                AddStartBuyItem(result, info, qtys[i], "базовый старт");
            }
        }

        /// <summary>
        /// Линия ботинок: 0 — не ботинки, 1 — базовые Boots of Speed, 2 — Power Treads, 3 — Phase Boots,
        /// 4 — Arcane Boots / Guardian Greaves, 5 — Tranquil Boots / Boots of Bearing, 6 — Boots of Travel.
        /// </summary>
        public static int BootLineKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return 0;
            switch (key.ToLowerInvariant())
            {
                case "boots": return 1;
                case "power_treads": return 2;
                case "phase_boots": case "berserkers_sabatons": return 3;
                case "arcane_boots": case "guardian_greaves": return 4;
                case "tranquil_boots": case "boots_of_bearing": return 5;
                case "travel_boots": case "travel_boots_2": return 6;
                default: return 0;
            }
        }

        /// <summary>
        /// Оставляет в сборке только одну линию ботинок (самую приоритетную по весу/фазе) и убирает
        /// альтернативные ботинки и их улучшения — чтобы программа никогда не советовала «вторые ботинки».
        /// </summary>
        public static void DeduplicateBootLines(List<BuildItem> result)
        {
            if (result == null || result.Count == 0) return;
            int chosen = 0;
            foreach (BuildItem b in result)
            {
                int line = BootLineKey(b.Key);
                if (line >= 2) { chosen = line; break; }
            }
            if (chosen == 0) return;
            result.RemoveAll(delegate(BuildItem b)
            {
                int line = BootLineKey(b.Key);
                return line >= 2 && line != chosen;
            });
        }

        /// <summary>Публичная обёртка старт-бая для альтернативных источников билда (Dotabuff).</summary>
        public static void AddStartBuyItems(List<BuildItem> result, Dictionary<int, int> startCounts, int pos)
        {
            AddStartBuy(result, startCounts, pos);
        }

        /// <summary>Подходит ли предмет под позицию (для фильтрации альтернативных источников билда).</summary>
        public static bool RoleAllowsItem(string key, int cost, int pos)
        {
            if (pos >= 4 && pos <= 5 && !string.IsNullOrEmpty(key))
            {
                if (CoreKeys.Contains(key) && !SupportKeys.Contains(key) && cost >= 500) return false;
                // саппортам не предлагаем дорогие кор-предметы (включая новые/альтернативные ключи вроде diffusal_blade_2, sphere, moon_shard)
                if (cost >= 2800 && !SupportKeys.Contains(key)) return false;
            }
            return true;
        }

        /// <summary>Проставляет фазовые поля и ориентир времени для предмета альтернативного источника.</summary>
        public static void ApplyPhaseMeta(BuildItem b, string phaseId, string phaseName, int phaseOrder, string frequency)
        {
            if (b == null) return;
            b.PhaseId = phaseId ?? "";
            b.Phase = phaseName ?? "";
            b.PhaseOrder = phaseOrder;
            b.Frequency = frequency ?? "";
            SetTargetTiming(b);
        }

        /// <summary>Винрейт героя против каждого врага (heroId врага → % побед героя), кэш 7 дней.</summary>
        public static Dictionary<int, double> GetHeroMatchups(int heroId, out string error)
        {
            error = "";
            Dictionary<int, double> res = new Dictionary<int, double>();
            string cache = Path.Combine(AppPaths.CacheDir, "matchups_" + heroId.ToString(CultureInfo.InvariantCulture) + ".json");
            bool fresh = false;
            try { fresh = File.Exists(cache) && (DateTime.Now - File.GetLastWriteTime(cache)).TotalDays < 7; } catch { }
            try
            {
                if (fresh)
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 16 * 1024 * 1024;
                    Dictionary<string, double> saved = ser.Deserialize<Dictionary<string, double>>(File.ReadAllText(cache, Encoding.UTF8));
                    if (saved != null && saved.Count > 0)
                    {
                        foreach (KeyValuePair<string, double> kv in saved)
                        {
                            int id;
                            if (int.TryParse(kv.Key, out id)) res[id] = kv.Value;
                        }
                        return res;
                    }
                }
            }
            catch { }
            try
            {
                string json = HttpGet("https://api.opendota.com/api/heroes/" + heroId.ToString(CultureInfo.InvariantCulture) + "/matchups");
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 16 * 1024 * 1024;
                object[] arr = ser.DeserializeObject(json) as object[];
                if (arr == null) { error = "Пустой ответ OpenDota (matchups)"; return res; }
                Dictionary<string, double> save = new Dictionary<string, double>();
                foreach (object o in arr)
                {
                    Dictionary<string, object> d = o as Dictionary<string, object>;
                    if (d == null) continue;
                    int opp = 0, games = 0, wins = 0;
                    object v;
                    if (d.TryGetValue("hero_id", out v) && v != null) { try { opp = Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { } }
                    if (d.TryGetValue("games_played", out v) && v != null) { try { games = Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { } }
                    if (d.TryGetValue("wins", out v) && v != null) { try { wins = Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { } }
                    if (opp > 0 && games > 0)
                    {
                        double pct = wins * 100.0 / games;
                        res[opp] = pct;
                        save[opp.ToString(CultureInfo.InvariantCulture)] = pct;
                    }
                }
                try { File.WriteAllText(cache, ser.Serialize(save), new UTF8Encoding(false)); } catch { }
            }
            catch (Exception ex) { error = ex.Message; }
            return res;
        }

        private static bool PlanContainsKey(List<BuildItem> plan, string key)
        {
            foreach (BuildItem b in plan) if (string.Equals(b.Key, key, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void EnsureSupportExtras(List<BuildItem> result, int pos)
        {
            string[][] extras = new string[][] {
                new string[] { "early", "ward_sentry" },
                new string[] { "early", "smoke_of_deceit" } };
            foreach (string[] e in extras)
            {
                string phaseId = e[0];
                string key = e[1];
                if (PlanContainsKey(result, key)) continue;
                ItemInfo info = FindItemByKey(key);
                if (info == null) continue;
                BuildItem b = new BuildItem();
                b.ItemId = info.Id;
                b.Key = info.Key ?? key;
                b.Name = info.Name;
                b.Cost = info.Cost;
                b.PhaseId = phaseId;
                b.Count = 1;
                b.Frequency = "часто (саппорт)";
                if (phaseId == "start") { b.Phase = "Старт"; b.PhaseOrder = 0; }
                else if (phaseId == "early") { b.Phase = "Ранняя игра"; b.PhaseOrder = 1; }
                else if (phaseId == "mid") { b.Phase = "Середина"; b.PhaseOrder = 2; }
                else { b.Phase = "Поздняя игра"; b.PhaseOrder = 3; }
                SetTargetTiming(b);
                int insertAt = result.Count;
                for (int i = result.Count - 1; i >= 0; i--)
                {
                    if (result[i].PhaseOrder == b.PhaseOrder) { insertAt = i + 1; break; }
                    if (result[i].PhaseOrder < b.PhaseOrder) { insertAt = i + 1; break; }
                    insertAt = i;
                }
                if (insertAt < 0) insertAt = 0;
                if (insertAt > result.Count) insertAt = result.Count;
                result.Insert(insertAt, b);
            }
        }

        /// <summary>Время появления Aghanim's Shard в магазине (обычный матч, патч 7.31+ / 7.42).</summary>
        public const double AghanimShardShopMin = 15.0;
        /// <summary>Время появления Aghanim's Shard в магазине в Turbo-режиме.</summary>
        public const double AghanimShardTurboShopMin = 7.5;

        public static bool IsAghanimShardKey(string key)
        {
            string k = (key ?? "").Trim();
            if (k.StartsWith("item_", StringComparison.OrdinalIgnoreCase)) k = k.Substring(5);
            return string.Equals(k, "aghanims_shard", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Минута, раньше которой предмет нельзя купить в магазине (0 — без ограничения).</summary>
        public static double ItemShopMinute(string key)
        {
            return IsAghanimShardKey(key) ? AghanimShardShopMin : 0.0;
        }

        /// <summary>Фаза предмета: Shard появляется на 15:00, поэтому относится к середине игры, а не к ранней.</summary>
        public static int PhaseOrderForItem(string key, int cost)
        {
            if (IsAghanimShardKey(key)) return 2;
            if (cost <= 2600) return 1;
            if (cost <= 4800) return 2;
            return 3;
        }

        /// <summary>Закрыт ли предмет в магазине в данный момент (например, Aghanim's Shard до 15:00).</summary>
        public static bool IsItemLockedNow(BuildItem b, int clockSeconds, out double unlockMinute)
        {
            unlockMinute = b != null ? ItemShopMinute(b.Key) : 0.0;
            if (unlockMinute <= 0) return false;
            double nowMin = clockSeconds >= 0 ? clockSeconds / 60.0 : 0.0;
            return nowMin + 0.0001 < unlockMinute;
        }

        public static string FormatShopMinute(double minute)
        {
            int total = (int)Math.Round(Math.Max(0.0, minute) * 60.0);
            int mm = total / 60, ss = total % 60;
            return mm.ToString("00", CultureInfo.InvariantCulture) + ":" + ss.ToString("00", CultureInfo.InvariantCulture);
        }

        public static void SetTargetTiming(BuildItem b)
        {
            if (b == null) return;
            if (b.PhaseOrder == 0) { b.TargetMin = 0; b.TargetLabel = "старт (0:00)"; return; }
            if (b.TargetOverrideMin > 0)
            {
                b.TargetMin = b.TargetOverrideMin;
                b.TargetLabel = "~" + ((int)Math.Round(b.TargetOverrideMin)).ToString(CultureInfo.InvariantCulture) + " мин";
                return;
            }
            double cost = Math.Max(0, b.Cost);
            double tm;
            if (b.PhaseOrder == 1) { tm = cost / 250.0 + 2.0; if (tm < 4) tm = 4; if (tm > 12) tm = 12; }
            else if (b.PhaseOrder == 2) { tm = 12.0 + cost / 450.0; if (tm < 14) tm = 14; if (tm > 28) tm = 28; }
            else { tm = 22.0 + cost / 300.0; if (tm < 28) tm = 28; if (tm > 55) tm = 55; }
            double shopGate = ItemShopMinute(b.Key);
            if (shopGate > 0 && tm < shopGate) tm = shopGate;
            b.TargetMin = tm;
            b.TargetLabel = "~" + ((int)Math.Round(tm)).ToString(CultureInfo.InvariantCulture) + " мин";
        }

        private static void AddPhaseRole(List<BuildItem> result, Dictionary<int, int> counts, string phaseId, string phaseName, int phaseOrder, int maxItems, int pos, Dictionary<int, int> totals = null)
        {
            if (counts == null || counts.Count == 0) return;
            List<KeyValuePair<int, double>> scored = new List<KeyValuePair<int, double>>();
            foreach (KeyValuePair<int, int> kv in counts)
            {
                ItemInfo info = FindItem(kv.Key);
                string key = info != null ? (info.Key ?? "") : "";
                // сырые компоненты, рецепты и расходники в основной билд не берём — только готовые предметы
                if (info == null || string.IsNullOrEmpty(key) || !BuildSanitizer.IsMainCandidate(info)) continue;
                // саппортам не предлагаем дорогие кор-предметы (кроме саппорт-предметов)
                if (!RoleAllowsItem(key, info.Cost, pos)) continue;
                double w = RoleWeight(key, pos);
                int totalCnt = kv.Value;
                if (totals != null) { int tt; if (totals.TryGetValue(kv.Key, out tt) && tt > 0) totalCnt = tt; }
                scored.Add(new KeyValuePair<int, double>(kv.Key, totalCnt * w));
            }
            if (scored.Count == 0) return;
            scored.Sort(delegate(KeyValuePair<int, double> a, KeyValuePair<int, double> b)
            {
                int c = b.Value.CompareTo(a.Value);
                if (c != 0) return c;
                return a.Key.CompareTo(b.Key);
            });
            double top = scored[0].Value;
            int n = 0;
            foreach (KeyValuePair<int, double> kv in scored)
            {
                if (n >= maxItems) break;
                int itemId = kv.Key;
                int cnt = counts.ContainsKey(itemId) ? counts[itemId] : 0;
                ItemInfo info = FindItem(itemId);
                BuildItem b = new BuildItem();
                b.ItemId = itemId;
                b.Count = cnt;
                b.Score = kv.Value;
                b.PhaseId = phaseId;
                b.Phase = phaseName;
                b.PhaseOrder = phaseOrder;
                if (info != null) { b.Key = info.Key ?? ""; b.Name = info.Name; b.Cost = info.Cost; }
                else { b.Key = ""; b.Name = "Предмет #" + itemId; b.Cost = 0; }
                // Фаза покупки из корзины OpenDota (когда игроки реально покупают предмет).
                // Исключение — Aghanim's Shard: он всегда «Середина ~15 мин» (появляется в магазине на 15:00).
                if (info != null && !IsAghanimShardKey(b.Key)) b.ForcedPhase = phaseOrder;
                double ratio = top > 0 ? kv.Value / top : 0;
                b.Frequency = ratio >= 0.5 ? "очень часто" : (ratio >= 0.2 ? "часто" : "иногда");
                SetTargetTiming(b);
                result.Add(b);
                n++;
            }
        }

    }
}
