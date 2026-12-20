using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DotaAssistant
{
    /// <summary>Один приоритет «Умного закупа»: что купить сейчас и почему.</summary>
    public class BuyPriority
    {
        public int ItemId;
        public string Key = "";
        public string Name = "";
        public string Tag = "";
        public int Cost;
        public double Score;
        public string Reason = "";
        /// <summary>build — предмет основного билда, counter — контр-предмет против врагов, build+counter — совпало.</summary>
        public string Source = "";
        public bool FromBuild;
        public double TargetMin;
        /// <summary>Статус по золоту: «золота хватает…» / «не хватает N зол. (≈ M мин)».</summary>
        public string Status = "";
        /// <summary>Личная статистика: «обычно берёшь на 24:10 (цель ~21 мин), винрейт 67%».</summary>
        public string TimingNote = "";
    }

    public class SmartBuyContext
    {
        public int HeroId;
        public int Position;
        public bool InGame;
        public int ClockSeconds;
        public int Gold;
        public int Gpm;
        public int Kills;
        public int Deaths;
        public int Assists;
        public int RadiantScore;
        public int DireScore;
        public string TeamName = "";
        public List<int> EnemyHeroIds = new List<int>();
        public List<int> AllyHeroIds = new List<int>();
        public HashSet<int> Owned = new HashSet<int>();
        public List<BuildItem> BuildItems = new List<BuildItem>();
        public List<SituationalItem> Situational = new List<SituationalItem>();
        public PurchaseStats Personal = null;
    }

    public class SmartBuyResult
    {
        public List<BuyPriority> Priorities = new List<BuyPriority>();
        public List<string> Lines = new List<string>();
        public List<string> PersonalLines = new List<string>();
        public int ScoreDiff;
        public bool Behind;
        public bool Ahead;
        public string TempoLabel = "";
        public string TempoLine = "";
        public string ThreatLine = "";
        public string TeamGapLine = "";
        public string OverlayLine = "";
    }

    /// <summary>
    /// «Умный закуп»: без ИИ и без интернета пересматривает, что покупать дальше, с учётом
    /// состава врагов (магия/физ/контроль/лечение/невидимость/…), нехватки ролей в своей команде,
    /// темпа матча (позади/впереди), золота и личной истории покупок игрока.
    /// Все правила прозрачные: у каждого приоритета есть причина, которую видит игрок.
    /// </summary>
    public static class SmartBuy
    {
        private static readonly string[] ThreatOrder = new string[] { "magic", "phys", "burst", "invis", "heal", "illusions", "summons", "evasion", "mobility" };

        // Защитные/анти-бурстовые предметы: в матче, где команда позади, получают приоритет выше.
        private static readonly HashSet<string> DefensiveKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "black_king_bar", "pipe", "glimmer_cape", "lotus_orb", "consecrated_wraps", "ghost", "heavens_halberd",
            "blade_mail", "solar_crest", "skypiercer", "aeon_disk", "linkens_sphere", "sphere", "force_staff",
            "crimson_guard", "spirit_vessel", "skadi", "ward_sentry", "dust", "gem", "sheepstick", "abyssal_blade",
            "orchid", "rod_of_atos", "gleipnir", "nullifier", "monkey_king_bar", "hurricane_pike", "cyclone", "manta"
        };

        // Темповые/давящие предметы: когда команда впереди, они становятся чуть важнее.
        private static readonly HashSet<string> TempoKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "desolator", "assault", "shivas_guard", "vladmir", "radiance", "orchid", "sheepstick", "abyssal_blade",
            "nullifier", "bloodthorn", "greater_crit", "butterfly", "satanic", "hand_of_midas", "manta", "skadi",
            "hurricane_pike", "cyclone"
        };

        // Роли героев для анализа своей команды (алиасы — англ. и рус. имена, как в CounterItems).
        private static readonly string[][] TeamRoleAliases = new string[][]
        {
            new string[] { "control", "earthshaker", "sven", "tidehunter", "enigma", "magnus", "axe", "lion", "shadow shaman", "witch doctor", "wraith king", "ogre magi", "slardar", "spirit breaker", "beastmaster", "batrider", "sand king", "kunkka", "tiny", "centaur", "doom", "primal beast", "legion commander", "pudge", "venomancer", "grimstroke", "treant", "nyx", "rubick", "invoker", "faceless void", "elder titan", "snapfire", "mars", "dark willow", "pangolier", "brewmaster", "shadow fiend", "queen of pain", "lina", "leshrac", "storm", "puck", "tusk", "earth spirit", "terrorblade", "templar assassin", "dragon knight", "night stalker", "chaos knight", "jakiro", "crystal maiden", "disruptor", "keeper of the light", "silencer", "skywrath", "zuus", "zeus", "anubarak", "nyx assasin", "largo" },
            new string[] { "save", "dazzle", "oracle", "omniknight", "abaddon", "io", "winter wyvern", "shadow demon", "vengeful spirit", "tusk", "earth spirit", "bane", "disruptor", "treant" },
            new string[] { "detect", "bounty hunter", "slardar", "zeus", "zuus", "bloodseeker", "spirit breaker" }
        };

        private static readonly Dictionary<string, string> TeamRoleTitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "control", "контроля/инициации (Orchid, Atos, Hex, Abyssal или герои со станом)" },
            { "save", "сейва для союзников (Force Staff, Glimmer Cape, Lotus Orb, Greaves)" },
            { "detect", "детекта невидимок (Sentry, Dust, Gem)" }
        };

        private static bool NameHasAlias(string displayName, string alias)
        {
            string n = " " + (displayName ?? "").ToLowerInvariant() + " ";
            string a = " " + (alias ?? "").ToLowerInvariant() + " ";
            return a.Length > 2 && n.IndexOf(a, StringComparison.Ordinal) >= 0;
        }

        private static int TeamRoleCount(IList<int> heroIds, string role)
        {
            int count = 0;
            if (heroIds == null) return 0;
            foreach (int id in heroIds)
            {
                if (id <= 0) continue;
                string name = OpenDota.HeroDisplayName(id);
                if (string.IsNullOrEmpty(name)) continue;
                foreach (string[] group in TeamRoleAliases)
                {
                    if (!string.Equals(group[0], role, StringComparison.OrdinalIgnoreCase)) continue;
                    for (int i = 1; i < group.Length; i++)
                    {
                        if (NameHasAlias(name, group[i])) { count++; break; }
                    }
                    break;
                }
            }
            return count;
        }

        private static string Plural(int n, string one, string few, string many)
        {
            int m10 = n % 10, m100 = n % 100;
            if (m10 == 1 && m100 != 11) return one;
            if (m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) return few;
            return many;
        }

        private static string KeyOf(BuildItem bi)
        {
            if (bi == null) return "";
            return !string.IsNullOrEmpty(bi.Key) ? bi.Key : ("id:" + bi.ItemId.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Недостающие предметы основного билда в порядке приоритета (старт-бай → текущая фаза → следующие фазы).</summary>
        public static List<BuildItem> OrderedBuildCandidates(SmartBuyContext c)
        {
            List<BuildItem> res = new List<BuildItem>();
            if (c == null || c.BuildItems == null) return res;
            HashSet<int> owned = c.Owned ?? new HashSet<int>();
            if (c.InGame && c.ClockSeconds >= 0 && c.ClockSeconds < OpenDota.StartPhaseSeconds)
            {
                bool earlyOwned = false;
                foreach (BuildItem bi in c.BuildItems) if (bi != null && bi.PhaseOrder == 1 && owned.Contains(bi.ItemId)) { earlyOwned = true; break; }
                if (!earlyOwned)
                {
                    HashSet<int> seenStart = new HashSet<int>();
                    foreach (BuildItem bi in c.BuildItems)
                    {
                        if (bi == null || bi.PhaseOrder != 0 || owned.Contains(bi.ItemId)) continue;
                        if (!seenStart.Add(bi.ItemId)) continue;
                        res.Add(bi);
                    }
                    if (res.Count > 0) return res;
                }
            }
            int curOrder = 1;
            if (c.InGame) curOrder = c.ClockSeconds < 8 * 60 ? 1 : (c.ClockSeconds < 22 * 60 ? 2 : 3);
            List<KeyValuePair<BuildItem, int>> tmp = new List<KeyValuePair<BuildItem, int>>();
            HashSet<int> used = new HashSet<int>();
            int idx = 0;
            foreach (BuildItem bi in c.BuildItems)
            {
                int my = idx++;
                if (bi == null || bi.PhaseOrder == 0 || owned.Contains(bi.ItemId)) continue;
                if (!used.Add(bi.ItemId)) continue;
                if (c.InGame)
                {
                    double unlockMin;
                    if (OpenDota.IsItemLockedNow(bi, c.ClockSeconds, out unlockMin)) continue; // закрыт в магазине (Shard до 15:00) — не цель на сейчас
                }
                tmp.Add(new KeyValuePair<BuildItem, int>(bi, my));
            }
            tmp.Sort(delegate(KeyValuePair<BuildItem, int> a, KeyValuePair<BuildItem, int> b)
            {
                int pa = c.InGame ? (a.Key.PhaseOrder <= curOrder ? 0 : 1) : 0;
                int pb = c.InGame ? (b.Key.PhaseOrder <= curOrder ? 0 : 1) : 0;
                if (pa != pb) return pa.CompareTo(pb);
                if (a.Key.PhaseOrder != b.Key.PhaseOrder) return a.Key.PhaseOrder.CompareTo(b.Key.PhaseOrder);
                return a.Value.CompareTo(b.Value);
            });
            foreach (KeyValuePair<BuildItem, int> kv in tmp) res.Add(kv.Key);
            return res;
        }

        public static string PriorityLine(BuyPriority p, int index)
        {
            if (p == null) return "";
            StringBuilder sb = new StringBuilder();
            sb.Append(index).Append(") ").Append(p.Name);
            if (p.Cost > 0) sb.Append(" — ").Append(p.Cost.ToString(CultureInfo.InvariantCulture)).Append(" зол.");
            if (p.Reason.Length > 0) sb.Append(" · ").Append(p.Reason);
            if (p.Status.Length > 0) sb.Append(" · ").Append(p.Status);
            if (p.TimingNote.Length > 0) sb.Append(" · ").Append(p.TimingNote);
            return sb.ToString();
        }

        public static SmartBuyResult Analyze(SmartBuyContext c)
        {
            SmartBuyResult r = new SmartBuyResult();
            if (c == null) return r;
            int pos = c.Position > 0 ? c.Position : 1;
            List<int> enemies = c.EnemyHeroIds ?? new List<int>();
            List<int> allies = c.AllyHeroIds ?? new List<int>();

            // ----- темп матча -----
            int diff = c.TeamName == "dire" ? c.DireScore - c.RadiantScore : c.RadiantScore - c.DireScore;
            r.ScoreDiff = diff;
            bool lowFarm = c.InGame && c.ClockSeconds >= 10 * 60 && c.Gpm > 0 && c.Gpm < 320;
            r.Behind = c.InGame && (diff <= -6 || lowFarm);
            r.Ahead = c.InGame && diff >= 6 && !lowFarm;
            if (c.InGame)
            {
                string score = c.RadiantScore + ":" + c.DireScore;
                if (r.Behind)
                {
                    string why = diff <= -6 ? ("счёт " + score + ", отставание " + Math.Abs(diff)) : ("GPM " + c.Gpm + " ниже нормы");
                    r.TempoLabel = "позади";
                    r.TempoLine = "Темп: вы позади (" + why + ") — приоритет защитным предметам и компонентам, без рискованных дорогих закупов.";
                }
                else if (r.Ahead)
                {
                    r.TempoLabel = "впереди";
                    r.TempoLine = "Темп: вы впереди (счёт " + score + ", +" + diff + ") — можно брать темповые предметы и давить.";
                }
                else
                {
                    r.TempoLabel = "ровно";
                    r.TempoLine = "Темп: ровный (счёт " + score + ") — идём по билду и закрываем угрозы врагов.";
                }
            }

            // ----- угрозы врагов -----
            Dictionary<string, List<string>> byCat = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (int id in enemies)
            {
                if (id <= 0) continue;
                string name = OpenDota.HeroDisplayName(id);
                if (string.IsNullOrEmpty(name) || name.StartsWith("Герой #")) continue;
                List<string> cats = CounterItems.CategoriesForHeroName(name);
                foreach (string cat in cats)
                {
                    List<string> list;
                    if (!byCat.TryGetValue(cat, out list)) { list = new List<string>(); byCat[cat] = list; }
                    if (!list.Contains(name)) list.Add(name);
                }
            }
            List<string> threatParts = new List<string>();
            foreach (string cat in ThreatOrder)
            {
                List<string> list;
                if (byCat.TryGetValue(cat, out list) && list.Count > 0)
                    threatParts.Add(CounterItems.CategoryTitle(cat) + " — " + string.Join(", ", list.ToArray()));
            }
            if (threatParts.Count > 0) r.ThreatLine = "Угрозы врагов: " + string.Join("; ", threatParts.ToArray()) + ".";
            else r.ThreatLine = "Угрозы врагов: драфт ещё не определён — контр-предметы появятся, когда станут известны враги.";

            // ----- своя команда: чего не хватает -----
            if (allies.Count >= 2)
            {
                List<string> gaps = new List<string>();
                if (TeamRoleCount(allies, "control") == 0) gaps.Add(TeamRoleTitles["control"]);
                if (TeamRoleCount(allies, "save") == 0) gaps.Add(TeamRoleTitles["save"]);
                List<string> invisNames;
                if (byCat.TryGetValue("invis", out invisNames) && invisNames.Count > 0 && TeamRoleCount(allies, "detect") == 0)
                    gaps.Add(TeamRoleTitles["detect"] + " — враги: " + string.Join(", ", invisNames.ToArray()));
                if (gaps.Count > 0) r.TeamGapLine = "В команде не хватает: " + string.Join("; ", gaps.ToArray()) + ".";
                else r.TeamGapLine = "Команда: контроль, сейв и детект закрыты — можно спокойно собирать свой билд.";
            }

            // ----- кандидаты: билд + контр-предметы -----
            Dictionary<string, BuyPriority> map = new Dictionary<string, BuyPriority>(StringComparer.OrdinalIgnoreCase);
            List<BuildItem> buildCand = OrderedBuildCandidates(c);
            int[] baseScores = new int[] { 70, 60, 52, 46, 42, 40 };
            for (int i = 0; i < buildCand.Count && i < 6; i++)
            {
                BuildItem bi = buildCand[i];
                string key = KeyOf(bi);
                BuyPriority p = new BuyPriority();
                p.ItemId = bi.ItemId;
                p.Key = key;
                p.Name = bi.Name;
                p.Cost = Math.Max(0, bi.Cost);
                p.FromBuild = true;
                p.Source = "build";
                p.TargetMin = bi.TargetMin;
                p.Score = baseScores[i];
                if (bi.PhaseOrder == 0) { p.Reason = "стартовый закуп по билду"; p.Tag = "старт-бай"; }
                else if (i == 0) { p.Reason = "следующий предмет по билду"; p.Tag = "следующий по билду"; }
                else
                {
                    p.Reason = "предмет по билду (" + ((bi.Phase ?? "").Length > 0 ? bi.Phase.ToLowerInvariant() : "план") + (bi.TargetLabel.Length > 0 ? ", цель " + bi.TargetLabel : "") + ")";
                    p.Tag = "по билду";
                }
                map[key] = p;
            }
            List<CounterSuggestion> counters = null;
            try { counters = CounterItems.Suggest(enemies, pos, delegate(int id) { return c.Owned != null && c.Owned.Contains(id); }); }
            catch { counters = null; }
            int added = 0;
            if (counters != null)
            {
                foreach (CounterSuggestion s in counters)
                {
                    if (s == null || string.IsNullOrEmpty(s.Key)) continue;
                    if (c.Owned != null && c.Owned.Contains(s.ItemId)) continue;
                    double sc = 40.0 + Math.Max(0.0, s.Score) * 4.0;
                    string tag = (s.Tag ?? "").Trim();
                    string reason = tag;
                    if (!string.IsNullOrEmpty(s.Against)) reason += (reason.Length > 0 ? " (против: " : "против: ") + s.Against + (reason.Length > 0 ? ")" : "");
                    BuyPriority exist;
                    if (map.TryGetValue(s.Key, out exist))
                    {
                        exist.Score = exist.Score + sc * 0.45;
                        if (reason.Length > 0) exist.Reason = exist.Reason + " · " + reason;
                        exist.Source = "build+counter";
                        if (exist.Tag.Length == 0 || exist.Tag == "по билду" || exist.Tag == "следующий по билду") exist.Tag = tag;
                        exist.Cost = Math.Max(exist.Cost, s.Cost);
                    }
                    else if (added < 8)
                    {
                        BuyPriority p = new BuyPriority();
                        p.ItemId = s.ItemId;
                        p.Key = s.Key;
                        p.Name = s.Name;
                        p.Cost = s.Cost;
                        p.FromBuild = false;
                        p.Source = "counter";
                        p.Score = sc;
                        p.Tag = tag;
                        p.Reason = reason;
                        map[s.Key] = p;
                        added++;
                    }
                }
            }

            // ----- корректировки: темп, золото, личная статистика -----
            foreach (BuyPriority p in map.Values)
            {
                if (r.Behind)
                {
                    if (DefensiveKeys.Contains(p.Key)) p.Score *= 1.18;
                    else if (p.Cost >= 4200) p.Score *= 0.86;
                }
                if (r.Ahead && TempoKeys.Contains(p.Key)) p.Score *= 1.14;
                if (c.InGame && p.Cost > 0)
                {
                    if (c.Gold >= p.Cost) p.Score *= 1.16;
                    else if (p.Cost - c.Gold <= 450) p.Score *= 1.07;
                }
                ItemPersonalStat ps = c.Personal != null ? c.Personal.Find(p.ItemId) : null;
                if (ps != null && ps.Bought >= 2 && ps.Decided >= 3 && ps.WinRatePercent >= 60) p.Score *= 1.05;

                // статус по золоту
                if (c.InGame && p.Cost > 0)
                {
                    if (p.Cost <= 150) p.Status = "расходник — золота хватает";
                    else if (c.Gold >= p.Cost) p.Status = "золота хватает — бери при первой возможности";
                    else
                    {
                        int need = p.Cost - c.Gold;
                        int gpm = Math.Max(150, c.Gpm);
                        p.Status = "не хватает " + need + " зол. (≈ " + ((int)Math.Ceiling(need / (double)gpm)) + " мин при твоём GPM)";
                    }
                }
                // личная статистика по предмету
                if (ps != null && ps.Bought >= 2)
                {
                    StringBuilder tb = new StringBuilder();
                    tb.Append("обычно берёшь на ").Append(BuyHistory.FormatMinute(ps.AvgMin));
                    if (p.TargetMin > 0)
                    {
                        double diffMin = ps.AvgMin - p.TargetMin;
                        if (diffMin >= 1.5) tb.Append(" (цель ~").Append(((int)Math.Round(p.TargetMin)).ToString(CultureInfo.InvariantCulture)).Append(" мин — позже на ").Append(((int)Math.Round(diffMin)).ToString(CultureInfo.InvariantCulture)).Append(" мин)");
                        else if (diffMin <= -1.5) tb.Append(" (цель ~").Append(((int)Math.Round(p.TargetMin)).ToString(CultureInfo.InvariantCulture)).Append(" мин — раньше на ").Append(((int)Math.Round(-diffMin)).ToString(CultureInfo.InvariantCulture)).Append(" мин)");
                        else tb.Append(" (цель ~").Append(((int)Math.Round(p.TargetMin)).ToString(CultureInfo.InvariantCulture)).Append(" мин)");
                    }
                    if (ps.Decided >= 2) tb.Append(", винрейт ").Append(ps.WinRatePercent).Append("% (").Append(ps.WinsWith).Append("–").Append(ps.LossesWith).Append(")");
                    p.TimingNote = tb.ToString();
                }
            }

            List<BuyPriority> all = new List<BuyPriority>(map.Values);
            all.Sort(delegate(BuyPriority a, BuyPriority b)
            {
                int cmp = b.Score.CompareTo(a.Score);
                if (cmp != 0) return cmp;
                cmp = a.Cost.CompareTo(b.Cost);
                if (cmp != 0) return cmp;
                return string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
            });
            for (int i = 0; i < all.Count && i < 3; i++) r.Priorities.Add(all[i]);

            // ----- строки для вкладки билда -----
            if (r.TempoLine.Length > 0) r.Lines.Add("• " + r.TempoLine);
            r.Lines.Add("• " + r.ThreatLine);
            if (r.TeamGapLine.Length > 0) r.Lines.Add("• " + r.TeamGapLine);
            if (r.Priorities.Count > 0)
            {
                r.Lines.Add("Приоритет сейчас:");
                for (int i = 0; i < r.Priorities.Count; i++) r.Lines.Add("  " + PriorityLine(r.Priorities[i], i + 1));
            }
            else
            {
                r.Lines.Add("• Ключевые предметы билда уже собраны — смотри ситуативные предметы и контр-пики ниже.");
            }

            // ----- личная статистика -----
            if (c.Personal != null && c.Personal.Matches > 0)
            {
                StringBuilder pb = new StringBuilder();
                pb.Append("📊 Твоя статистика: ").Append(c.Personal.Matches).Append(' ').Append(Plural(c.Personal.Matches, "матч", "матча", "матчей"));
                if (c.Personal.Decided > 0) pb.Append(", побед ").Append(c.Personal.WinRatePercent).Append("% (").Append(c.Personal.Wins).Append("–").Append(c.Personal.Losses).Append(')');
                pb.Append('.');
                r.PersonalLines.Add(pb.ToString());
                List<ItemPersonalStat> top = c.Personal.TopItems(3);
                foreach (ItemPersonalStat ps in top)
                {
                    StringBuilder sb = new StringBuilder();
                    sb.Append("• ").Append(ps.Name).Append(" — обычно на ").Append(BuyHistory.FormatMinute(ps.AvgMin));
                    sb.Append(" (").Append(ps.Bought).Append(' ').Append(Plural(ps.Bought, "матч", "матча", "матчей")).Append(')');
                    double target = 0;
                    if (c.BuildItems != null) foreach (BuildItem bi in c.BuildItems) if (bi != null && bi.ItemId == ps.ItemId) { target = bi.TargetMin; break; }
                    if (target > 0)
                    {
                        double d = ps.AvgMin - target;
                        if (d >= 1.5) sb.Append(" — позже цели ~").Append(((int)Math.Round(target)).ToString(CultureInfo.InvariantCulture)).Append(" мин на ").Append(((int)Math.Round(d)).ToString(CultureInfo.InvariantCulture)).Append(" мин");
                        else if (d <= -1.5) sb.Append(" — раньше цели ~").Append(((int)Math.Round(target)).ToString(CultureInfo.InvariantCulture)).Append(" мин на ").Append(((int)Math.Round(-d)).ToString(CultureInfo.InvariantCulture)).Append(" мин");
                    }
                    if (ps.Decided >= 2) sb.Append(", винрейт ").Append(ps.WinRatePercent).Append('%');
                    r.PersonalLines.Add(sb.ToString());
                }
            }

            // ----- короткая строка для оверлея -----
            if (r.Priorities.Count > 0)
            {
                BuyPriority top = r.Priorities[0];
                r.OverlayLine = "🧠 Сейчас: " + top.Name + (top.Tag.Length > 0 ? " (" + top.Tag + ")" : "");
                if (r.Ahead && top.Tag.Length == 0) r.OverlayLine += " — темп в вашу пользу";
            }
            return r;
        }
    }
}
