using System;
using System.Collections.Generic;
using System.Text;

namespace DotaAssistant
{
    /// <summary>Ситуативный контр-предмет против вражеского пика (отдельная ветка билда и оверлея).</summary>
    public class CounterSuggestion
    {
        public int ItemId;
        public string Key = "";
        public string Name = "";
        public int Cost;
        public string Tag = "";
        public string Reason = "";
        public string Against = "";
        public string ShortLine = "";
        public double Score;
        public readonly List<string> Also = new List<string>();
        public readonly List<string> Categories = new List<string>();
    }

    /// <summary>
    /// Контр- и ситуативные предметы против вражеских пиков, актуальные для патча 7.42:
    /// новые/изменённые предметы (Consecrated Wraps, Heaven's Halberd 2400, Bloodthorn без Pierce,
    /// MKB 5000, Abyssal Blade через Dragon Lance, Crimson Guard через Buckler и т.д.).
    /// </summary>
    public static class CounterItems
    {
        private class Rule
        {
            public string Key;
            public string Tag;
            public string Reason;
            public double Weight;
            public Rule(string key, string tag, string reason, double weight) { Key = key; Tag = tag; Reason = reason; Weight = weight; }
        }

        private static readonly Dictionary<string, Rule[]> Rules = new Dictionary<string, Rule[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "magic", new Rule[] {
                new Rule("black_king_bar", "BKB от магии/контроля", "BKB — иммунитет к магии и контролю на 9с", 5.0),
                new Rule("pipe", "Pipe — барьер от магии", "Pipe of Insight — барьер 425 и +8% сопр. магии команде", 3.2),
                new Rule("glimmer_cape", "Glimmer — барьер от магии", "Glimmer Cape — барьер 375 и невидимость от магии", 3.0),
                new Rule("lotus_orb", "Lotus — отражение заклинаний", "Lotus Orb — Echo Shell отражает таргетные заклинания", 2.6),
                new Rule("consecrated_wraps", "Consecrated Wraps (7.42)", "Consecrated Wraps (7.42) — +12% сопр. магии и барьер 120 за заряд", 2.7)
            } },
            { "invis", new Rule[] {
                new Rule("ward_sentry", "Sentry — детект", "Sentry Ward — детект невидимок в зоне (на линию и перед дракой)", 4.2),
                new Rule("dust", "Dust — детект и замедление", "Dust of Appearance — детект и замедление, чтобы догнать и убить", 3.6),
                new Rule("gem", "Gem — постоянный детект", "Gem of True Sight — постоянный детект вокруг носителя", 2.4)
            } },
            { "phys", new Rule[] {
                new Rule("ghost", "Ghost — защита от физики", "Ghost Scepter — неуязвимость к физическому урону на 4с", 3.6),
                new Rule("heavens_halberd", "Halberd — disarm (7.42: 2400)", "Heaven's Halberd — disarm на 3с (7.42: 2400 зол., собирается из Ogre Axe и Helm of Iron Will)", 3.3),
                new Rule("blade_mail", "Blade Mail — возврат урона", "Blade Mail — возврат урона и +7 брони (7.42: 2350 зол.)", 3.1),
                new Rule("solar_crest", "Solar Crest — броня/щит", "Solar Crest — броня и щит союзнику или дебафф врагу", 2.7),
                new Rule("consecrated_wraps", "Consecrated Wraps (7.42)", "Consecrated Wraps (7.42) — барьер и +250 HP для размена", 2.2),
                new Rule("skypiercer", "Skypiercer (7.42)", "Skypiercer (7.42) — апгрейд Halberd: disarm 3с и 25% уклонения", 1.8)
            } },
            { "heal", new Rule[] {
                new Rule("spirit_vessel", "Vessel — против хила", "Spirit Vessel — режет лечение на 45% и жжёт по % здоровья", 4.6),
                new Rule("skadi", "Skadi — против хила", "Eye of Skadi — замедляет и снижает лечение на 40%", 3.0)
            } },
            { "illusions", new Rule[] {
                new Rule("mjollnir", "Mjollnir — против иллюзий", "Mjollnir — цепные молнии и Static Charge чистят иллюзии", 4.2),
                new Rule("battle_fury", "Battle Fury — против иллюзий", "Battle Fury — клив быстро убивает иллюзии", 3.4),
                new Rule("gleipnir", "Gleipnir — AoE-рут", "Gleipnir — AoE-рут и магический урон по толпе", 2.5)
            } },
            { "summons", new Rule[] {
                new Rule("mjollnir", "Mjollnir — против саммонов", "Mjollnir — молнии чистят саммонов и иллюзии", 4.2),
                new Rule("crimson_guard", "Crimson — блок по площади", "Crimson Guard — блок 75/50 урона по площади (7.42: собирается через Buckler)", 3.6),
                new Rule("battle_fury", "Battle Fury — против саммонов", "Battle Fury — клив по саммонам и крипам", 3.2),
                new Rule("gleipnir", "Gleipnir — AoE-рут", "Gleipnir — рут и урон по группе", 2.6),
                new Rule("starforge", "Starforge (7.42)", "Starforge (7.42) — усиленный Meteor Hammer по площади", 2.0)
            } },
            { "evasion", new Rule[] {
                new Rule("monkey_king_bar", "MKB — против уклонения", "Monkey King Bar — Pierce 80% пробивает уклонение (7.42: 5000 зол.; Bloodthorn больше не пробивает уклонение)", 5.0)
            } },
            { "mobility", new Rule[] {
                new Rule("orchid", "Orchid — сайленс", "Orchid Malevolence — сайленс на 5с ловит мобильных героев", 3.3),
                new Rule("abyssal_blade", "Abyssal — стан", "Abyssal Blade — стан сквозь BKB (7.42: собирается через Dragon Lance)", 3.2),
                new Rule("rod_of_atos", "Atos — рут", "Rod of Atos — рут на дистанции, чтобы поймать после блинка/прыжка", 2.9),
                new Rule("sheepstick", "Hex — не даёт уйти", "Scythe of Vyse — хекс, не даёт мобильному герою уйти", 2.8),
                new Rule("gleipnir", "Gleipnir — AoE-рут", "Gleipnir — AoE-рут по площади", 2.4),
                new Rule("nullifier", "Nullifier — снимает баффы", "Nullifier — снимает баффы (в т.ч. Ghost/эскейпы) и замедляет", 2.2)
            } },
            { "burst", new Rule[] {
                new Rule("black_king_bar", "BKB от бурста", "Black King Bar — пережить бурст и контроль", 4.4),
                new Rule("aeon_disk", "Aeon Disk — барьер", "Aeon Disk — барьер при HP<70% и 75% статус-резиста на 2.5с", 4.2),
                new Rule("glimmer_cape", "Glimmer — барьер", "Glimmer Cape — барьер 375 и невидимость", 3.0),
                new Rule("linkens_sphere", "Linken's — блок таргетного спелла", "Linken's Sphere — блок одного таргетного заклинания", 2.9),
                new Rule("consecrated_wraps", "Consecrated Wraps (7.42)", "Consecrated Wraps (7.42) — барьер от магии и бурста", 2.8),
                new Rule("force_staff", "Force Staff — вытолкнуть из-под удара", "Force Staff — вытолкнуть себя или союзника из-под бурста", 2.6)
            } }
        };

        private static readonly Dictionary<string, string> CategoryTitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "magic", "магия" }, { "invis", "невидимость" }, { "phys", "физ. урон" }, { "heal", "лечение" },
            { "illusions", "иллюзии" }, { "summons", "саммоны" }, { "evasion", "уклонение" },
            { "mobility", "мобильность" }, { "burst", "бурст" }
        };

        // Группы алиасов героев (англ. и рус. имена) — такие же, как в советах, плюс новые герои.
        private static readonly string[][] HeroAliasGroups = new string[][]
        {
            new string[] { "magic", "zeus", "зевс", "lina", "лина", "invoker", "инвокер", "вокер", "leshrac", "лешрак", "леш", "skywrath", "скай", "скайрат", "storm", "шторм", "timbersaw", "тимбер", "тимберсо", "puck", "пак", "queen of pain", "квопа", "qop", "tinker", "тинкер", "necrophos", "некрофос", "некр", "pugna", "пугна", "lion", "лион", "jakiro", "джакиро", "warlock", "варлок", "death prophet", "дп", "muerta", "муэрта", "grimstroke", "гримстрок", "outworld", "аутворлд", "ringmaster", "муэрто" },
            new string[] { "invis", "riki", "рики", "bounty hunter", "бх", "баунти", "clinkz", "клинкз", "slark", "сларк", "nyx", "никс", "weaver", "вивер", "ringmaster", "teg" },
            new string[] { "phys", "phantom assassin", "мортра", "па", "ursa", "урса", "troll", "тролль", "troll warlord", "juggernaut", "джаггер", "jugg", "bloodseeker", "блудсикер", "сикер", "legion commander", "легион", "sven", "свен", "wraith king", "рейст", "drow", "дров", "drow ranger", "sniper", "снайпер", "templar assassin", "ланая", "faceless void", "войд", "luna", "луна", "terrorblade", "тб", "monkey king", "мк", "lifestealer", "нааикс", "лайфстил", "chaos knight", "цк", "kez", "кез", "largo" },
            new string[] { "heal", "huskar", "хускар", "oracle", "оракул", "dazzle", "дазл", "io", "ио", "висп", "omniknight", "омник", "enchantress", "энча", "abaddon", "абаддон", "treant", "трент", "necrolyte", "necro" },
            new string[] { "illusions", "phantom lancer", "плансер", "пл", "naga", "нага", "naga siren", "arc warden", "арк", "meepo", "мипо", "terrorblade", "тб", "chaos knight", "цк" },
            new string[] { "summons", "nature's prophet", "фурион", "пророк", "beastmaster", "бист", "enigma", "энигма", "broodmother", "бруда", "брудка", "lycan", "ликан", "visage", "визаж", "lone druid", "друид", "ringmaster" },
            new string[] { "evasion", "phantom assassin", "мортра", "па", "windranger", "виндра", "brewmaster", "брюмастер", "kez", "кез" },
            new string[] { "mobility", "anti-mage", "антимаг", "ам", "ember", "эмбер", "void spirit", "войд спирит", "morphling", "морф", "weaver", "вивер", "storm", "шторм", "slark", "сларк", "queen of pain", "квопа", "kez", "кез" },
            new string[] { "burst", "tiny", "тини", "night stalker", "найт", "spirit breaker", "барафи", "clinkz", "клинкз", "lion", "лион", "lina", "лина", "primal beast", "праймал" }
        };

        private static readonly HashSet<string> SupportFriendly = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ward_sentry", "dust", "gem", "glimmer_cape", "force_staff", "spirit_vessel", "solar_crest", "ghost",
            "lotus_orb", "aeon_disk", "pipe", "crimson_guard", "consecrated_wraps", "heavens_halberd"
        };

        public static string NormalizeCategory(string cat)
        {
            return string.IsNullOrEmpty(cat) ? "" : cat.ToLowerInvariant();
        }

        /// <summary>Русское название категории угрозы («магия», «физ. урон», «лечение»…).</summary>
        public static string CategoryTitle(string cat)
        {
            string t;
            if (cat != null && CategoryTitles.TryGetValue(cat, out t)) return t;
            return cat ?? "";
        }

        /// <summary>Категории угроз для героя по его отображаемому имени (англ./рус.).</summary>
        public static List<string> CategoriesForHeroName(string heroName)
        {
            List<string> res = new List<string>();
            string name = (heroName ?? "").ToLowerInvariant();
            if (name.Length == 0 || name.StartsWith("герой #")) return res;
            foreach (string[] group in HeroAliasGroups)
            {
                string cat = group[0];
                for (int i = 1; i < group.Length; i++)
                {
                    if (name.IndexOf(group[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (!res.Contains(cat)) res.Add(cat);
                        break;
                    }
                }
            }
            return res;
        }

        /// <summary>
        /// Подбирает ситуативные контр-предметы против вражеских героев.
        /// isOwned — необязательная проверка «предмет уже есть» (тогда он не предлагается).
        /// </summary>
        public static List<CounterSuggestion> Suggest(IList<int> enemyHeroIds, int pos, Predicate<int> isOwned)
        {
            List<CounterSuggestion> result = new List<CounterSuggestion>();
            if (enemyHeroIds == null || enemyHeroIds.Count == 0) return result;

            Dictionary<string, List<string>> namesByCat = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (int id in enemyHeroIds)
            {
                if (id <= 0) continue;
                string name = OpenDota.HeroDisplayName(id);
                if (string.IsNullOrEmpty(name) || name.StartsWith("Герой #")) continue;
                List<string> cats = CategoriesForHeroName(name);
                foreach (string cat in cats)
                {
                    List<string> list;
                    if (!namesByCat.TryGetValue(cat, out list)) { list = new List<string>(); namesByCat[cat] = list; }
                    if (!list.Contains(name)) list.Add(name);
                }
            }
            if (namesByCat.Count == 0) return result;

            bool support = pos == 4 || pos == 5;
            Dictionary<string, CounterSuggestion> byKey = new Dictionary<string, CounterSuggestion>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, List<string>> catKv in namesByCat)
            {
                Rule[] rules;
                if (!Rules.TryGetValue(catKv.Key, out rules)) continue;
                foreach (Rule r in rules)
                {
                    ItemInfo item = OpenDota.FindItemByKey(r.Key);
                    if (item == null || item.Cost <= 0) continue;
                    if (isOwned != null && isOwned(item.Id)) continue;
                    double roleFactor;
                    if (support) roleFactor = SupportFriendly.Contains(r.Key) ? 1.15 : (item.Cost >= 3800 ? 0.55 : 0.75);
                    else roleFactor = (r.Key == "ward_sentry" || r.Key == "dust" || r.Key == "gem") ? 0.8 : (item.Cost <= 2600 ? 0.95 : 1.0);
                    double sc = r.Weight * roleFactor * (1.0 + 0.15 * Math.Min(4, catKv.Value.Count - 1));

                    CounterSuggestion s;
                    if (byKey.TryGetValue(r.Key, out s))
                    {
                        // предмет полезен против нескольких категорий врагов
                        s.Score += sc * 0.85;
                        if (!s.Categories.Contains(catKv.Key)) s.Categories.Add(catKv.Key);
                        bool hasReason = s.Reason == r.Reason || s.Also.Contains(r.Reason);
                        if (!hasReason && !string.Equals(s.Reason, r.Reason, StringComparison.OrdinalIgnoreCase)) s.Also.Add(r.Reason);
                    }
                    else
                    {
                        s = new CounterSuggestion();
                        s.ItemId = item.Id;
                        s.Key = item.Key ?? r.Key;
                        s.Name = string.IsNullOrEmpty(item.Name) ? r.Key : item.Name;
                        s.Cost = item.Cost;
                        s.Tag = r.Tag;
                        s.Reason = r.Reason;
                        s.Score = sc;
                        s.Categories.Add(catKv.Key);
                        byKey[r.Key] = s;
                        result.Add(s);
                    }
                    foreach (string n in catKv.Value)
                        if (!s.Against.Contains(n)) s.Against = s.Against.Length == 0 ? n : s.Against + ", " + n;
                }
            }

            foreach (CounterSuggestion s in result)
            {
                // при нескольких категориях берём более высокий тег/причину для краткой строки
                StringBuilder sb = new StringBuilder();
                sb.Append(s.Name);
                if (s.Cost > 0) sb.Append(" (").Append(s.Cost).Append(" зол.)");
                sb.Append(" — ").Append(s.Reason);
                foreach (string r in s.Also)
                {
                    sb.Append("; ").Append(r);
                }
                if (s.Against.Length > 0) sb.Append(" · против: ").Append(s.Against);
                s.ShortLine = sb.ToString();
            }
            result.Sort(delegate(CounterSuggestion a, CounterSuggestion b)
            {
                int c = b.Score.CompareTo(a.Score);
                if (c != 0) return c;
                c = a.Cost.CompareTo(b.Cost);
                if (c != 0) return c;
                return string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
            });
            return result;
        }

        /// <summary>Короткая строка для оверлея: «Black King Bar (BKB от магии/контроля) · Sentry Ward (Sentry — детект)…»</summary>
        public static string OverlayText(IList<CounterSuggestion> list, int maxItems)
        {
            if (list == null || list.Count == 0) return "";
            List<string> parts = new List<string>();
            for (int i = 0; i < list.Count && i < Math.Max(1, maxItems); i++)
            {
                CounterSuggestion s = list[i];
                if (s == null) continue;
                parts.Add(s.Name + (string.IsNullOrEmpty(s.Tag) ? "" : " (" + s.Tag + ")"));
            }
            return string.Join(" · ", parts.ToArray());
        }

        /// <summary>Заголовок ветки оверлея со списком врагов.</summary>
        public static string OverlayTitle(IList<int> enemyHeroIds)
        {
            List<string> names = new List<string>();
            if (enemyHeroIds != null)
            {
                foreach (int id in enemyHeroIds)
                {
                    string n = OpenDota.HeroDisplayName(id);
                    if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
                }
            }
            return names.Count == 0 ? "" : "🛡 По ситуации против врагов (" + string.Join(", ", names.ToArray()) + "):";
        }
    }
}
