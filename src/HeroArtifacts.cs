using System;
using System.Collections.Generic;
using System.Globalization;

namespace DotaAssistant
{
    /// <summary>Рекомендация по артефакту (нейтральному предмету) и чарам для одного разряда 7.42.</summary>
    public class HeroArtifactPick
    {
        public int Tier;            // 1..4
        public int UnlockMinute;    // 0, 15, 30, 50
        public string ArtifactKey = "";
        public string ArtifactName = "";
        public string EnchantmentKey = "";
        public string EnchantmentName = "";
        public long ArtifactMatches;
        public long EnchantmentMatches;
        public bool ArtifactFromStats;
        public bool EnchantmentFromStats;

        public string TierLabel
        {
            get
            {
                int m = UnlockMinute;
                return "Разряд " + Tier + " (" + m.ToString(CultureInfo.InvariantCulture) + ":00)";
            }
        }
    }

    /// <summary>
    /// Артефакты (нейтральные предметы) и чары патча 7.42: 4 разряда (0:00 / 15:00 / 30:00 / 50:00),
    /// в каждом разряде 4 пула по 3 артефакта. Рекомендации для героя строятся по его фактической
    /// статистике Dotabuff (если кэш/данные есть), иначе — по позиции и основному атрибуту героя.
    /// </summary>
    public static class HeroArtifacts
    {
        private class ArtDef
        {
            public string Key;
            public int Tier;
            public int Pool;
            public ArtDef(string key, int tier, int pool) { Key = key; Tier = tier; Pool = pool; }
        }

        // 48 артефактов 7.42: 4 разряда × 12 (4 пула по 3). Ключи совпадают с items.json OpenDota.
        private static readonly ArtDef[] Artifacts = new ArtDef[]
        {
            // Разряд 1 (0:00)
            new ArtDef("chipped_vest", 1, 1), new ArtDef("ash_legion_shield", 1, 1), new ArtDef("possessed_mask", 1, 1),
            new ArtDef("dormant_curio", 1, 2), new ArtDef("red_ledger", 1, 2), new ArtDef("weighted_dice", 1, 2),
            new ArtDef("polliwog_charm", 1, 3), new ArtDef("seeds_of_serenity", 1, 3), new ArtDef("foragers_kit", 1, 3),
            new ArtDef("kobold_cup", 1, 4), new ArtDef("stonefeather_satchel", 1, 4), new ArtDef("pogo_stick", 1, 4),
            // Разряд 2 (15:00)
            new ArtDef("psychic_headband", 2, 1), new ArtDef("safety_bubble", 2, 1), new ArtDef("metamorphic_mandible", 2, 1),
            new ArtDef("jidi_pollen_bag", 2, 2), new ArtDef("brick", 2, 2), new ArtDef("crippling_crossbow", 2, 2),
            new ArtDef("imp_claw", 2, 3), new ArtDef("gunpowder_gauntlets", 2, 3), new ArtDef("defiant_shell", 2, 3),
            new ArtDef("partisans_brand", 2, 4), new ArtDef("spellslinger", 2, 4), new ArtDef("mana_draught", 2, 4),
            // Разряд 3 (30:00)
            new ArtDef("prophets_pendulum", 3, 1), new ArtDef("dandelion_amulet", 3, 1), new ArtDef("idol_of_screeauk", 3, 1),
            new ArtDef("balmhook", 3, 2), new ArtDef("rattlecage", 3, 2), new ArtDef("stormcrafter", 3, 2),
            new ArtDef("enchanters_bauble", 3, 3), new ArtDef("ceremonial_robe", 3, 3), new ArtDef("harmonizer", 3, 3),
            new ArtDef("vile_phial", 3, 4), new ArtDef("serrated_shiv", 3, 4), new ArtDef("revenants_brooch", 3, 4),
            // Разряд 4 (50:00)
            new ArtDef("fallen_sky", 4, 1), new ArtDef("flicker", 4, 1), new ArtDef("minotaur_horn", 4, 1),
            new ArtDef("mind_breaker", 4, 2), new ArtDef("divine_regalia", 4, 2), new ArtDef("heavy_blade", 4, 2),
            new ArtDef("helm_of_the_hivemind", 4, 3), new ArtDef("dezun_bloodrite", 4, 3), new ArtDef("conjurers_catalyst", 4, 3),
            new ArtDef("giants_ring", 4, 4), new ArtDef("demonicon", 4, 4), new ArtDef("riftshadow_prism", 4, 4)
        };

        // Чары 7.42 по разрядам (ключи enhancement_* из items.json).
        private static readonly string[][] EnchantTiers = new string[][]
        {
            new string[] { "enhancement_quickened", "enhancement_vital", "enhancement_brawny", "enhancement_tough", "enhancement_mystical", "enhancement_alert" },
            new string[] { "enhancement_quickened", "enhancement_vital", "enhancement_brawny", "enhancement_tough", "enhancement_mystical", "enhancement_alert", "enhancement_crude", "enhancement_keen_eyed", "enhancement_nimble", "enhancement_titanic" },
            new string[] { "enhancement_quickened", "enhancement_brawny", "enhancement_tough", "enhancement_mystical", "enhancement_alert", "enhancement_crude", "enhancement_keen_eyed", "enhancement_nimble", "enhancement_titanic", "enhancement_greedy" },
            new string[] { "enhancement_evolved", "enhancement_timeless", "enhancement_audacious", "enhancement_feverish", "enhancement_fleetfooted", "enhancement_hulking", "enhancement_manic", "enhancement_vampiric" }
        };

        public static readonly int[] TierUnlockMinutes = new int[] { 0, 15, 30, 50 };

        private static readonly Dictionary<string, ArtDef> ArtByKey = BuildArtMap();
        private static readonly Dictionary<string, ItemInfo> ItemByNormName = new Dictionary<string, ItemInfo>(StringComparer.OrdinalIgnoreCase);
        private static readonly object _nameLock = new object();
        private static bool _namesBuilt = false;

        private static Dictionary<string, ArtDef> BuildArtMap()
        {
            Dictionary<string, ArtDef> d = new Dictionary<string, ArtDef>(StringComparer.OrdinalIgnoreCase);
            foreach (ArtDef a in Artifacts) d[a.Key] = a;
            return d;
        }

        public static int TotalArtifacts { get { return Artifacts.Length; } }

        public static int TotalEnchantments
        {
            get
            {
                HashSet<string> all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string[] tier in EnchantTiers) foreach (string k in tier) all.Add(k);
                return all.Count;
            }
        }

        public static List<string> ArtifactKeysForTier(int tier)
        {
            List<string> list = new List<string>();
            foreach (ArtDef a in Artifacts) if (a.Tier == tier) list.Add(a.Key);
            return list;
        }

        public static List<string> EnchantmentKeysForTier(int tier)
        {
            List<string> list = new List<string>();
            if (tier >= 1 && tier <= EnchantTiers.Length)
                foreach (string k in EnchantTiers[tier - 1]) list.Add(k);
            return list;
        }

        public static bool IsArtifactKey(string key)
        {
            return !string.IsNullOrEmpty(key) && ArtByKey.ContainsKey(key.Trim());
        }

        public static int TierOfArtifact(string key)
        {
            ArtDef d;
            if (!string.IsNullOrEmpty(key) && ArtByKey.TryGetValue(key.Trim(), out d)) return d.Tier;
            return 0;
        }

        public static int PoolOfArtifact(string key)
        {
            ArtDef d;
            if (!string.IsNullOrEmpty(key) && ArtByKey.TryGetValue(key.Trim(), out d)) return d.Pool;
            return 0;
        }

        private static string DisplayName(string key)
        {
            ItemInfo info = OpenDota.FindItemByKey(key);
            if (info != null && !string.IsNullOrEmpty(info.Name)) return info.Name;
            // запасные названия на случай отсутствия items.json
            switch ((key ?? "").ToLowerInvariant())
            {
                case "heavy_blade": return "Witchbane";
                case "demonicon": return "Book of the Dead";
                case "pogo_stick": return "Tumbler's Toy";
                case "gunpowder_gauntlets": return "Gunpowder Gauntlet";
                default: return key ?? "";
            }
        }

        private static void EnsureNameMap()
        {
            if (_namesBuilt) return;
            lock (_nameLock)
            {
                if (_namesBuilt) return;
                foreach (ItemInfo it in OpenDota.GetAllItems())
                {
                    if (it == null || string.IsNullOrEmpty(it.Name)) continue;
                    string norm = DotabuffSource.NormalizeItemName(it.Name);
                    if (norm.Length > 0 && !ItemByNormName.ContainsKey(norm)) ItemByNormName[norm] = it;
                }
                // нейтральные предметы и чары имеют cost=0 и не попадают в GetAllItems — добавляем по ключам
                foreach (ArtDef a in Artifacts) AddZeroCost(a.Key);
                foreach (string[] tier in EnchantTiers) foreach (string k in tier) AddZeroCost(k);
                _namesBuilt = true;
            }
        }

        private static void AddZeroCost(string key)
        {
            ItemInfo it = OpenDota.FindItemByKey(key);
            if (it == null || string.IsNullOrEmpty(it.Name)) return;
            string norm = DotabuffSource.NormalizeItemName(it.Name);
            if (norm.Length > 0 && !ItemByNormName.ContainsKey(norm)) ItemByNormName[norm] = it;
        }

        private static Dictionary<string, long> MatchesByName(DotabuffHeroData db)
        {
            Dictionary<string, long> map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (db == null || db.Items == null) return map;
            foreach (DotabuffItemStat st in db.Items)
            {
                if (st == null || string.IsNullOrEmpty(st.Name) || st.Matches <= 0) continue;
                string norm = DotabuffSource.NormalizeItemName(st.Name);
                if (norm.Length == 0) continue;
                long cur;
                map.TryGetValue(norm, out cur);
                map[norm] = cur + st.Matches;
            }
            return map;
        }

        private static long MatchesFor(string key, Dictionary<string, long> byName)
        {
            EnsureNameMap();
            ItemInfo info = OpenDota.FindItemByKey(key);
            string name = info != null && !string.IsNullOrEmpty(info.Name) ? info.Name : DisplayName(key);
            string norm = DotabuffSource.NormalizeItemName(name);
            long m;
            if (byName.TryGetValue(norm, out m)) return m;
            return 0;
        }

        private static string FormatMatches(long n)
        {
            if (n >= 1000000) return (n / 1000000.0).ToString("0.0", CultureInfo.InvariantCulture) + " млн";
            if (n >= 1000) return (n / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " тыс.";
            return n.ToString(CultureInfo.InvariantCulture);
        }

        private static string DefaultArtifactKey(int pos, int tier, HeroInfo hero)
        {
            string attr = hero != null && !string.IsNullOrEmpty(hero.PrimaryAttr) ? hero.PrimaryAttr.ToLowerInvariant() : "";
            bool intLike = attr == "int" || attr == "all";
            int p = pos >= 1 && pos <= 5 ? pos : 1;
            if (p == 1)
            {
                switch (tier)
                {
                    case 1: return "possessed_mask";
                    case 2: return "imp_claw";
                    case 3: return "serrated_shiv";
                    default: return "divine_regalia";
                }
            }
            if (p == 2)
            {
                if (intLike)
                {
                    switch (tier)
                    {
                        case 1: return "dormant_curio";
                        case 2: return "partisans_brand";
                        case 3: return "ceremonial_robe";
                        default: return "conjurers_catalyst";
                    }
                }
                switch (tier)
                {
                    case 1: return "weighted_dice";
                    case 2: return "imp_claw";
                    case 3: return "revenants_brooch";
                    default: return "fallen_sky";
                }
            }
            if (p == 3)
            {
                switch (tier)
                {
                    case 1: return "chipped_vest";
                    case 2: return "gunpowder_gauntlets";
                    case 3: return "revenants_brooch";
                    default: return "fallen_sky";
                }
            }
            if (p == 4)
            {
                switch (tier)
                {
                    case 1: return "pogo_stick";
                    case 2: return "mana_draught";
                    case 3: return "enchanters_bauble";
                    default: return "flicker";
                }
            }
            switch (tier)
            {
                case 1: return "ash_legion_shield";
                case 2: return "safety_bubble";
                case 3: return "dandelion_amulet";
                default: return "minotaur_horn";
            }
        }

        private static string DefaultEnchantmentKey(int pos, int tier, HeroInfo hero)
        {
            string attr = hero != null && !string.IsNullOrEmpty(hero.PrimaryAttr) ? hero.PrimaryAttr.ToLowerInvariant() : "";
            bool support = pos == 4 || pos == 5;
            if (tier == 1)
            {
                if (support) return "enhancement_quickened";
                if (attr == "str") return "enhancement_brawny";
                if (attr == "agi") return "enhancement_alert";
                return "enhancement_mystical";
            }
            if (tier == 2)
            {
                if (support) return "enhancement_quickened";
                if (attr == "str") return "enhancement_brawny";
                if (attr == "agi") return "enhancement_alert";
                if (attr == "all") return "enhancement_titanic";
                return "enhancement_keen_eyed";
            }
            if (tier == 3)
            {
                if (support) return "enhancement_quickened";
                if (pos == 1) return "enhancement_greedy";
                if (attr == "str") return "enhancement_brawny";
                if (attr == "agi") return "enhancement_alert";
                if (attr == "all") return "enhancement_titanic";
                return "enhancement_mystical";
            }
            if (support) return "enhancement_fleetfooted";
            if (attr == "str") return "enhancement_hulking";
            if (attr == "agi") return "enhancement_audacious";
            if (attr == "int") return "enhancement_feverish";
            return "enhancement_timeless";
        }

        /// <summary>
        /// Рекомендации по 4 разрядам артефактов и чар. Если в Dotabuff-статистике героя есть данные
        /// по артефактам/чарам — берётся самый частый в своём разряде; иначе — база по позиции/атрибуту.
        /// </summary>
        public static List<HeroArtifactPick> Recommend(int heroId, HeroInfo hero, int pos, DotabuffHeroData db)
        {
            try { EnsureNameMap(); } catch { }
            Dictionary<string, long> byName = MatchesByName(db);
            bool hasStats = byName.Count > 0;
            List<HeroArtifactPick> list = new List<HeroArtifactPick>();
            for (int tier = 1; tier <= 4; tier++)
            {
                HeroArtifactPick pick = new HeroArtifactPick();
                pick.Tier = tier;
                pick.UnlockMinute = TierUnlockMinutes[tier - 1];

                string bestArt = null;
                long bestArtMatches = 0;
                foreach (ArtDef a in Artifacts)
                {
                    if (a.Tier != tier) continue;
                    long m = hasStats ? MatchesFor(a.Key, byName) : 0;
                    if (m > bestArtMatches)
                    {
                        bestArtMatches = m;
                        bestArt = a.Key;
                    }
                }
                if (bestArt != null)
                {
                    pick.ArtifactKey = bestArt;
                    pick.ArtifactMatches = bestArtMatches;
                    pick.ArtifactFromStats = true;
                }
                else
                {
                    pick.ArtifactKey = DefaultArtifactKey(pos, tier, hero);
                    pick.ArtifactMatches = 0;
                    pick.ArtifactFromStats = false;
                }
                pick.ArtifactName = DisplayName(pick.ArtifactKey);

                string bestEnch = null;
                long bestEnchMatches = 0;
                if (hasStats)
                {
                    foreach (string key in EnchantTiers[tier - 1])
                    {
                        long m = MatchesFor(key, byName);
                        if (m > bestEnchMatches)
                        {
                            bestEnchMatches = m;
                            bestEnch = key;
                        }
                    }
                }
                if (bestEnch != null)
                {
                    pick.EnchantmentKey = bestEnch;
                    pick.EnchantmentMatches = bestEnchMatches;
                    pick.EnchantmentFromStats = true;
                }
                else
                {
                    pick.EnchantmentKey = DefaultEnchantmentKey(pos, tier, hero);
                    pick.EnchantmentMatches = 0;
                    pick.EnchantmentFromStats = false;
                }
                pick.EnchantmentName = DisplayName(pick.EnchantmentKey);
                list.Add(pick);
            }
            return list;
        }

        /// <summary>Короткая строка для UI: «Dormant Curio · чары Mystical (Dotabuff: 88,7 тыс. матчей)».</summary>
        public static string PickLine(HeroArtifactPick pick)
        {
            if (pick == null) return "";
            string artifact = string.IsNullOrEmpty(pick.ArtifactName) ? pick.ArtifactKey : pick.ArtifactName;
            string ench = string.IsNullOrEmpty(pick.EnchantmentName) ? pick.EnchantmentKey : pick.EnchantmentName;
            string tail;
            if (pick.ArtifactFromStats)
                tail = "Dotabuff: " + FormatMatches(pick.ArtifactMatches) + " матчей";
            else
                tail = "совет по роли/атрибуту (7.42)";
            string s = artifact;
            if (!string.IsNullOrEmpty(ench)) s += " · чары " + ench;
            if (!string.IsNullOrEmpty(tail)) s += " — " + tail;
            return s;
        }

        /// <summary>Текущий разряд по времени матча (0:00 → 1, 15:00 → 2, 30:00 → 3, 50:00 → 4).</summary>
        public static int TierForClock(double clockSeconds)
        {
            double min = clockSeconds / 60.0;
            if (min >= 50) return 4;
            if (min >= 30) return 3;
            if (min >= 15) return 2;
            return 1;
        }

        public static string OverlayCurrentLine(List<HeroArtifactPick> picks, double clockSeconds)
        {
            if (picks == null || picks.Count == 0) return "";
            int tier = TierForClock(clockSeconds);
            HeroArtifactPick pick = null;
            foreach (HeroArtifactPick p in picks) if (p != null && p.Tier == tier) { pick = p; break; }
            if (pick == null) return "";
            string line = "Нейтралка T" + pick.Tier + ": " + pick.ArtifactName;
            if (!string.IsNullOrEmpty(pick.EnchantmentName)) line += " · чары " + pick.EnchantmentName;
            return line;
        }
    }
}
