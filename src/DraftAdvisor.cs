using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DotaAssistant
{
    public class PickSuggestion
    {
        public int HeroId;
        public string Name = "";
        public double CounterWinRate;
        public double PubWinRate;
        public double Score;
        public int Position;
        public int PositionBonus;
    }

    /// <summary>
    /// Драфт-помощник (локальные правила + кэш OpenDota):
    /// кого опасаться, кого взять в ответ по матчапам, синергия с союзниками и винрейт героя.
    /// </summary>
    public static class DraftAdvisor
    {
        private static string HeroName(int id)
        {
            return OpenDota.HeroDisplayName(id) ?? ("Герой #" + id);
        }

        private static bool IsRealName(string name)
        {
            return !string.IsNullOrEmpty(name) && !name.StartsWith("Герой #", StringComparison.Ordinal);
        }

        private static string SafeDisplayName(string name)
        {
            // В русском UI часть имён приходит в локализации OpenDota (латиница) — оставляем как есть.
            return name ?? "";
        }

        public static int TypicalPosition(HeroInfo hero)
        {
            if (hero != null && hero.Roles != null && hero.Roles.Length > 0)
            {
                // Первая роль в OpenDota — основная: Support → 5, Initiator/Durable → 3, Nuker → 2, Carry → 1.
                string first = (hero.Roles[0] ?? "").ToLowerInvariant();
                if (first == "support") return 5;
                if (first == "initiator" || first == "durable") return 3;
                if (first == "nuker") return 2;
                if (first == "carry") return 1;
            }
            return OpenDota.ResolvePosition(0, hero);
        }

        /// <summary>Строка «кого опасаться»: враг + его категории угроз (магия/невидимость/физ. урон/…).</summary>
        public static string ThreatsLine(IList<int> enemyIds)
        {
            if (enemyIds == null || enemyIds.Count == 0) return "🛡 Опасаться: враги ещё не известны.";
            List<string> parts = new List<string>();
            HashSet<string> mentioned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (int id in enemyIds)
            {
                if (id <= 0) continue;
                string name = HeroName(id);
                if (!IsRealName(name)) continue;
                List<string> cats = CounterItems.CategoriesForHeroName(name);
                List<string> titles = new List<string>();
                foreach (string c in cats)
                {
                    string t = CounterItems.CategoryTitle(c);
                    if (t.Length > 0 && !titles.Contains(t)) titles.Add(t);
                    if (titles.Count >= 2) break;
                }
                string line = name + (titles.Count > 0 ? " (" + string.Join(", ", titles.ToArray()) + ")" : "");
                if (mentioned.Add(line)) parts.Add(line);
                if (parts.Count >= 5) break;
            }
            if (parts.Count == 0) return "🛡 Опасаться: враги ещё не известны.";
            return "🛡 Опасаться: " + string.Join(" · ", parts.ToArray());
        }

        private static void RoleFlags(HeroInfo h, out bool carry, out bool support, out bool control, out bool durable, out bool nuker)
        {
            carry = support = control = durable = nuker = false;
            if (h == null || h.Roles == null) return;
            foreach (string r in h.Roles)
            {
                if (string.Equals(r, "Carry", StringComparison.OrdinalIgnoreCase)) carry = true;
                else if (string.Equals(r, "Support", StringComparison.OrdinalIgnoreCase)) support = true;
                else if (string.Equals(r, "Initiator", StringComparison.OrdinalIgnoreCase) || string.Equals(r, "Disabler", StringComparison.OrdinalIgnoreCase)) control = true;
                else if (string.Equals(r, "Durable", StringComparison.OrdinalIgnoreCase)) durable = true;
                else if (string.Equals(r, "Nuker", StringComparison.OrdinalIgnoreCase)) nuker = true;
            }
        }

        private static string HeroRoleLabel(HeroInfo h)
        {
            if (h == null) return "";
            bool carry, support, control, durable, nuker;
            RoleFlags(h, out carry, out support, out control, out durable, out nuker);
            List<string> tags = new List<string>();
            if (control && durable) tags.Add("инициатор/танк");
            else if (control) tags.Add("контроль/инициация");
            if (support) tags.Add("поддержка");
            else if (carry) tags.Add("керри");
            if (nuker) tags.Add("урон по площади");
            if (durable && !tags.Contains("инициатор/танк")) tags.Add("танк");
            if (tags.Count == 0) tags.Add("универсал");
            return string.Join("/", tags.ToArray());
        }

        /// <summary>Синергия с союзниками по ролям героев (кто даёт контроль, урон, сейв).</summary>
        public static string SynergyLine(int ownHeroId, IList<int> allyIds)
        {
            Dictionary<int, HeroInfo> meta = OpenDota.GetHeroesMeta();
            List<string> allyParts = new List<string>();
            bool allyCarry = false, allySupport = false, allyControl = false, allyNuker = false;
            if (allyIds != null)
            {
                foreach (int id in allyIds)
                {
                    if (id <= 0 || id == ownHeroId) continue;
                    HeroInfo h = null;
                    meta.TryGetValue(id, out h);
                    string nm = HeroName(id);
                    if (!IsRealName(nm)) continue;
                    string role = HeroRoleLabel(h);
                    allyParts.Add(nm + (role.Length > 0 ? " (" + role + ")" : ""));
                    bool c, s, ctl, d, n;
                    RoleFlags(h, out c, out s, out ctl, out d, out n);
                    if (c) allyCarry = true;
                    if (s) allySupport = true;
                    if (ctl) allyControl = true;
                    if (d) allyControl = true;
                    if (n) allyNuker = true;
                    if (allyParts.Count >= 3) break;
                }
            }
            string alliesText = allyParts.Count > 0 ? "Союзники: " + string.Join(", ", allyParts.ToArray()) + ". " : "Союзники пока не выбраны. ";
            if (ownHeroId <= 0)
                return "🤝 " + alliesText + "Ждём твой пик — подберу контр-пиков и подскажу, кого опасаться.";

            HeroInfo own = null;
            meta.TryGetValue(ownHeroId, out own);
            bool oc, os, octl, od, on;
            RoleFlags(own, out oc, out os, out octl, out od, out on);
            string advice;
            if (os && !oc)
            {
                if (allyCarry || allyNuker) advice = "есть керри/урон — усиливай его, ставь варды и сейвь; твой вклад — контроль и детект.";
                else advice = "в команде мало явного урона — бери контроль/инициацию и не оставайся один.";
            }
            else if (oc)
            {
                if (allyControl || allySupport) advice = "есть контроль/поддержка — фарми под прикрытием, в драке заходи после инициации союзников.";
                else advice = "в команде мало контроля — играй осторожнее, проси варды и не заходи в драку первым.";
            }
            else if (octl || od)
            {
                if (allyNuker || allyCarry) advice = "ты даёшь инициацию/танкуешь — союзники добивают уроном; заходи первым только с командой.";
                else advice = "не хватает урона — играйте от контроля и ловите врагов по одному.";
            }
            else
            {
                if (allyControl) advice = "союзники дают контроль — тебе проще попадать по цели уроном; играй рядом с инициатором.";
                else advice = "контроля мало — держись с командой и не выходи один на открытую линию.";
            }
            return "🤝 " + alliesText + advice;
        }

        private static bool PositionMatches(HeroInfo hero, int typical, int preferred)
        {
            if (preferred < 1 || preferred > 5) return true;
            if (preferred == 1) return typical == 1;
            if (preferred == 2) return typical == 1 || typical == 2;
            if (preferred == 3)
            {
                if (typical == 3) return true;
                // Керри-инициаторы (например, Faceless Void) тоже часто играют на оффлейне.
                if (hero != null && hero.Roles != null)
                    foreach (string r in hero.Roles)
                        if (string.Equals(r, "Initiator", StringComparison.OrdinalIgnoreCase) || string.Equals(r, "Durable", StringComparison.OrdinalIgnoreCase)) return typical == 1;
                return false;
            }
            if (preferred == 4 || preferred == 5) return typical == 5;
            return true;
        }

        /// <summary>
        /// Кого взять в ответ: для каждого героя-кандидата усредняем его винрейт против врагов
        /// (по матчапам врагов из OpenDota: 100 − винрейт врага против кандидата) и смешиваем с паб-винрейтом.
        /// </summary>
        public static List<PickSuggestion> RankCounterPicks(int ownHeroId, IList<int> allyIds, IList<int> enemyIds,
            IDictionary<int, Dictionary<int, double>> enemyMatchups, IDictionary<int, OpenDota.HeroPubStat> pubStats,
            int preferredPos, int max)
        {
            List<PickSuggestion> result = new List<PickSuggestion>();
            if (enemyIds == null || enemyIds.Count == 0 || enemyMatchups == null || enemyMatchups.Count == 0 || pubStats == null) return result;
            if (max <= 0) max = 3;
            HashSet<int> draft = new HashSet<int>();
            if (ownHeroId > 0) draft.Add(ownHeroId);
            if (allyIds != null) foreach (int id in allyIds) if (id > 0) draft.Add(id);
            foreach (int id in enemyIds) if (id > 0) draft.Add(id);
            List<int> enemies = new List<int>();
            foreach (int id in enemyIds)
            {
                Dictionary<int, double> map;
                if (id > 0 && enemyMatchups.TryGetValue(id, out map) && map != null && map.Count > 0) enemies.Add(id);
            }
            if (enemies.Count == 0) return result;
            int needCount = Math.Min(enemies.Count, 2);
            Dictionary<int, HeroInfo> meta = OpenDota.GetHeroesMeta();
            foreach (KeyValuePair<int, OpenDota.HeroPubStat> kv in pubStats)
            {
                int cid = kv.Key;
                if (cid <= 0 || draft.Contains(cid)) continue;
                HeroInfo hero = null;
                if (!meta.TryGetValue(cid, out hero) || hero == null) continue;
                double sum = 0;
                int cnt = 0;
                foreach (int eid in enemies)
                {
                    double enemyWr;
                    if (enemyMatchups[eid].TryGetValue(cid, out enemyWr) && enemyWr > 0)
                    {
                        sum += (100.0 - enemyWr);
                        cnt++;
                    }
                }
                if (cnt < needCount) continue;
                double avg = sum / cnt;
                double metaWr = kv.Value != null && kv.Value.WinRate > 0 ? kv.Value.WinRate : 50.0;
                int typ = TypicalPosition(hero);
                bool matchPos = PositionMatches(hero, typ, preferredPos);
                PickSuggestion p = new PickSuggestion();
                p.HeroId = cid;
                p.Name = SafeDisplayName(hero.Name);
                p.CounterWinRate = avg;
                p.PubWinRate = metaWr;
                p.Position = typ;
                p.PositionBonus = preferredPos >= 1 && preferredPos <= 5 ? (matchPos ? 4 : -3) : 0;
                p.Score = avg * 0.72 + metaWr * 0.28 + p.PositionBonus;
                result.Add(p);
            }
            result.Sort(delegate(PickSuggestion a, PickSuggestion b)
            {
                int r = b.Score.CompareTo(a.Score);
                if (r != 0) return r;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            if (result.Count > max) result.RemoveRange(max, result.Count - max);
            return result;
        }

        public static string PicksLine(IList<PickSuggestion> picks, bool loading)
        {
            if (picks == null || picks.Count == 0)
                return loading ? "🎯 Взять в ответ: подбираю по матчапам…" : "🎯 Взять в ответ: данных по матчапам пока нет — смотри на контроль и детект.";
            List<string> parts = new List<string>();
            foreach (PickSuggestion p in picks)
            {
                if (p == null) continue;
                string s = p.Name;
                List<string> details = new List<string>();
                details.Add("поз. " + p.Position);
                if (p.PubWinRate > 0) details.Add("винрейт " + p.PubWinRate.ToString("0", CultureInfo.InvariantCulture) + "%");
                if (p.CounterWinRate > 0) details.Add("против врагов " + p.CounterWinRate.ToString("0", CultureInfo.InvariantCulture) + "%");
                s += " (" + string.Join(" · ", details.ToArray()) + ")" + PlayerProfile.HeroDraftSuffix(p.HeroId, p.Position);
                parts.Add(s);
            }
            return "🎯 Взять в ответ: " + string.Join("; ", parts.ToArray()) + ".";
        }

        /// <summary>Строка о выбранном герое: позиция, паб-винрейт и винрейт против врагов по матчапам.</summary>
        public static string OwnHeroLine(int ownHeroId, int preferredPos, IList<int> enemyIds,
            IDictionary<int, Dictionary<int, double>> enemyMatchups, IDictionary<int, OpenDota.HeroPubStat> pubStats)
        {
            if (ownHeroId <= 0) return "📊 Твой герой: ещё не выбран.";
            HeroInfo hero = null;
            OpenDota.GetHeroesMeta().TryGetValue(ownHeroId, out hero);
            int typ = preferredPos >= 1 && preferredPos <= 5 ? preferredPos : TypicalPosition(hero);
            string name = HeroName(ownHeroId);
            List<string> parts = new List<string>();
            parts.Add("поз. " + typ);
            OpenDota.HeroPubStat ps = null;
            if (pubStats != null) pubStats.TryGetValue(ownHeroId, out ps);
            if (ps != null && ps.WinRate > 0) parts.Add("винрейт в пабе " + ps.WinRate.ToString("0", CultureInfo.InvariantCulture) + "%");
            if (enemyIds != null && enemyMatchups != null)
            {
                double sum = 0;
                int cnt = 0;
                foreach (int eid in enemyIds)
                {
                    Dictionary<int, double> map;
                    if (eid > 0 && enemyMatchups.TryGetValue(eid, out map) && map != null)
                    {
                        double enemyWr;
                        if (map.TryGetValue(ownHeroId, out enemyWr) && enemyWr > 0) { sum += 100.0 - enemyWr; cnt++; }
                    }
                }
                if (cnt > 0) parts.Add("против врагов " + (sum / cnt).ToString("0", CultureInfo.InvariantCulture) + "%");
            }
            int ownPos = preferredPos >= 1 && preferredPos <= 5 ? preferredPos : typ;
            string ownNote = PlayerProfile.HeroOwnNote(ownHeroId, ownPos);
            if (ownNote.Length > 0) parts.Add(ownNote);
            return "📊 Твой герой: " + name + " (" + string.Join(" · ", parts.ToArray()) + ").";
        }

        /// <summary>Винрейты героев по позициям (по ролям OpenDota): топ популярных по винрейту для подсказки на драфте.</summary>
        public static List<string> BestByPosition(IDictionary<int, OpenDota.HeroPubStat> pubStats, int pos, IList<int> exclude, int max)
        {
            List<string> res = new List<string>();
            if (pubStats == null || max <= 0) return res;
            HashSet<int> skip = new HashSet<int>();
            if (exclude != null) foreach (int id in exclude) skip.Add(id);
            Dictionary<int, HeroInfo> meta = OpenDota.GetHeroesMeta();
            List<PickSuggestion> list = new List<PickSuggestion>();
            foreach (KeyValuePair<int, OpenDota.HeroPubStat> kv in pubStats)
            {
                if (kv.Key <= 0 || skip.Contains(kv.Key) || kv.Value == null || kv.Value.WinRate <= 0) continue;
                HeroInfo hero = null;
                if (!meta.TryGetValue(kv.Key, out hero) || hero == null) continue;
                int typ = TypicalPosition(hero);
                if (!PositionMatches(hero, typ, pos)) continue;
                if (kv.Value.Picks < 1000) continue;
                PickSuggestion p = new PickSuggestion();
                p.HeroId = kv.Key;
                p.Name = hero.Name ?? ("Герой #" + kv.Key);
                p.PubWinRate = kv.Value.WinRate;
                p.Position = typ;
                p.Score = kv.Value.WinRate;
                list.Add(p);
            }
            list.Sort(delegate(PickSuggestion a, PickSuggestion b)
            {
                int r = b.Score.CompareTo(a.Score);
                if (r != 0) return r;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            foreach (PickSuggestion p in list)
            {
                res.Add(p.Name + " (" + p.PubWinRate.ToString("0", CultureInfo.InvariantCulture) + "%)");
                if (res.Count >= max) break;
            }
            return res;
        }
    }
}
