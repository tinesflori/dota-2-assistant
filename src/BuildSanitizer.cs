using System;
using System.Collections.Generic;
using System.Text;

namespace DotaAssistant
{
    /// <summary>
    /// Чистит и упорядочивает основной билд героя (не старт-бай):
    /// убирает «сырые» компоненты, промежуточные предметы, расходники и дубли,
    /// оставляет один лучший ботинок, сортирует по фазам (цена/время) и ограничивает
    /// набор 8–9 понятными предметами, чтобы сборка читалась как план, а не как каша.
    /// </summary>
    public static class BuildSanitizer
    {
        private static readonly object _lock = new object();
        private static HashSet<string> _componentKeys = null;

        // Расходники/вижн/прочее — им не место в основном билде (старт-бай и ситуативные подсказки отдельно)
        private static readonly HashSet<string> ExcludedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "tango", "flask", "clarity", "enchanted_mango", "faerie_fire", "blood_grenade",
            "ward_observer", "ward_sentry", "ward_dispenser", "smoke_of_deceit", "dust", "gem",
            "tpscroll", "aegis", "cheese", "aghanims_blessing", "ultimate_scepter_2", "ultimate_scepter_roshan",
            "aghanims_shard_roshan", "recipe_ultimate_scepter_2", "magic_stick", "quelling_blade", "wind_lace",
            "wraith_band", "bracer", "null_talisman", "orb_of_venom", "blight_stone",
            "infused_raindrop", "fluffy_hat", "ring_of_protection", "sobi_mask", "circlet",
            "slippers", "gauntlets", "mantle", "branches", "diadem", "crown", "belt_of_strength",
            "band_of_elvenskin", "robe_of_the_magi", "blades_of_attack", "gloves",
            "recipe_bloodslinger", "recipe_wraith_pact",
            // сырые компоненты/реликвии (в т.ч. вышедшие из рецептов после 7.42, как Javelin)
            "javelin", "quarterstaff", "blitz_knuckles", "broadsword", "claymore", "ogre_axe",
            "mithril_hammer", "demon_edge", "eaglesong", "reaver", "sacred_relic", "relic",
            "mystic_staff", "hyperstone", "ultimate_orb", "point_booster", "vitality_booster",
            "energy_booster", "ring_of_health", "void_stone", "ring_of_tarrasque", "soul_booster",
            "pers", "talisman_of_evasion", "platemail", "chainmail", "helm_of_iron_will", "splintmail",
            "voodoo_mask", "shawl", "chasm_stone", "buckler", "orb_of_frost", "ring_of_tarrasque"
        };

        // Полноценные предметы, которые технически являются компонентом апгрейда,
        // но сами по себе — нормальная цель покупки (билд: Blink → Swift Blink, Orchid → Bloodthorn и т.п.).
        private static readonly HashSet<string> StandaloneWhitelist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "boots", "power_treads", "phase_boots", "arcane_boots", "tranquil_boots", "travel_boots",
            "guardian_greaves", "boots_of_bearing", "berserkers_sabatons",
            "blink", "super_blink", "orchid", "basher", "vanguard", "maelstrom", "mjollnir", "gleipnir",
            "dragon_lance", "hurricane_pike", "echo_sabre", "harpoon", "force_staff", "aether_lens",
            "ghost", "urn_of_shadows", "spirit_vessel", "vladmir", "ristuls_devotion", "rod_of_atos",
            "heavens_halberd", "skypiercer", "shadow_blade", "invis_sword", "silver_edge",
            "diffusal_blade", "disperser", "cyclone", "wind_waker", "meteor_hammer", "starforge",
            "soul_ring", "ring_of_basilius", "magic_wand", "aghanims_shard", "ultimate_scepter",
            "bottle", "mekansm", "pipe", "crimson_guard", "solar_crest", "glimmer_cape", "lotus_orb",
            "hood_of_defiance", "eternal_shroud", "blade_mail", "armlet", "mask_of_madness",
            "hand_of_midas", "black_king_bar", "linkens_sphere", "aeon_disk", "shivas_guard",
            "assault", "heart", "skadi", "satanic", "bfury", "radiance", "manta", "butterfly",
            "greater_crit", "lesser_crit", "monkey_king_bar", "abyssal_blade", "bloodthorn",
            "sheepstick", "refresher", "octarine_core", "nullifier", "mage_slayer", "phylactery",
            "wind_waker", "consecrated_wraps", "ghost", "black_king_bar", "travel_boots_2"
        };

        private static HashSet<string> GetComponentKeys()
        {
            if (_componentKeys != null) return _componentKeys;
            lock (_lock)
            {
                if (_componentKeys != null) return _componentKeys;
                HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    foreach (ItemInfo it in OpenDota.GetAllItems())
                    {
                        if (it == null || it.Components == null) continue;
                        foreach (string c in it.Components)
                            if (!string.IsNullOrEmpty(c)) set.Add(c);
                    }
                }
                catch { }
                _componentKeys = set;
                return _componentKeys;
            }
        }

        /// <summary>Является ли componentKey (прямо или вложенно) компонентом предмета parentKey.</summary>
        public static bool IsComponentOf(string componentKey, string parentKey)
        {
            if (string.IsNullOrEmpty(componentKey) || string.IsNullOrEmpty(parentKey)) return false;
            if (string.Equals(componentKey, parentKey, StringComparison.OrdinalIgnoreCase)) return false;
            ItemInfo parent = OpenDota.FindItemByKey(parentKey);
            return ContainsComponent(parent, componentKey, 0);
        }

        private static bool ContainsComponent(ItemInfo item, string key, int depth)
        {
            if (item == null || depth > 6 || item.Components == null) return false;
            foreach (string c in item.Components)
            {
                if (string.IsNullOrEmpty(c)) continue;
                if (string.Equals(c, key, StringComparison.OrdinalIgnoreCase)) return true;
                ItemInfo sub = OpenDota.FindItemByKey(c);
                if (sub != null && ContainsComponent(sub, key, depth + 1)) return true;
            }
            return false;
        }

        public static bool IsMainCandidate(ItemInfo info)
        {
            if (info == null) return false;
            string key = info.Key ?? "";
            if (key.Length == 0 || info.Cost <= 0) return false;
            if (key.IndexOf("recipe", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (ExcludedKeys.Contains(key)) return false;
            HashSet<string> comps = GetComponentKeys();
            if (comps.Contains(key) && !StandaloneWhitelist.Contains(key)) return false;
            return true;
        }

        private static string PhaseId(int order) { return order == 1 ? "early" : (order == 2 ? "mid" : "late"); }
        private static string PhaseName(int order) { return order == 1 ? "Ранняя игра" : (order == 2 ? "Середина" : "Поздняя игра"); }
        /// <summary>Фаза предмета: принудительная от роль-политики или по цене/времени Shard.</summary>
        public static int PhaseOf(BuildItem b)
        {
            if (b == null) return 1;
            if (b.ForcedPhase >= 1 && b.ForcedPhase <= 3) return b.ForcedPhase;
            return OpenDota.PhaseOrderForItem(b.Key, b.Cost);
        }

        /// <summary>
        /// Приводит список к виду: старт-бай (PhaseOrder 0) + до 9 основных предметов,
        /// сгруппированных по фазам и отсортированных по цене (ранняя → середина → поздняя).
        /// </summary>
        public static void FinalizeMain(List<BuildItem> plan, int pos)
        {
            if (plan == null || plan.Count == 0) return;
            List<BuildItem> starts = new List<BuildItem>();
            List<BuildItem> candidates = new List<BuildItem>();
            foreach (BuildItem b in plan)
            {
                if (b == null) continue;
                if (b.PhaseOrder == 0) { starts.Add(b); continue; }
                candidates.Add(b);
            }
            HashSet<int> startIds = new HashSet<int>();
            foreach (BuildItem b in starts) startIds.Add(b.ItemId);

            bool support = pos == 4 || pos == 5;
            HashSet<int> seen = new HashSet<int>();
            List<BuildItem> eligible = new List<BuildItem>();
            BuildItem chosenBoot = null;
            double bestBootPri = double.MinValue;
            foreach (BuildItem b in candidates)
            {
                ItemInfo info = b.ItemId > 0 ? OpenDota.FindItem(b.ItemId) : null;
                if (info == null && !string.IsNullOrEmpty(b.Key)) info = OpenDota.FindItemByKey(b.Key);
                if (info == null) continue;
                if (!string.IsNullOrEmpty(info.Key)) b.Key = info.Key;
                if (!string.IsNullOrEmpty(info.Name)) b.Name = info.Name;
                b.ItemId = info.Id;
                b.Cost = info.Cost;
                if (!IsMainCandidate(info)) continue;
                if (startIds.Contains(b.ItemId)) continue;
                if (!seen.Add(b.ItemId)) continue;

                int line = OpenDota.BootLineKey(b.Key);
                if (line > 0)
                {
                    double pri = (line >= 2 ? 1000000.0 : 0.0) + b.Score;
                    if (chosenBoot == null || pri > bestBootPri || (Math.Abs(pri - bestBootPri) < 1e-9 && b.Cost > chosenBoot.Cost))
                    {
                        chosenBoot = b;
                        bestBootPri = pri;
                    }
                    continue;
                }
                eligible.Add(b);
            }

            if (chosenBoot != null) eligible.Add(chosenBoot);

            eligible.Sort(delegate(BuildItem a, BuildItem b)
            {
                int c = b.Score.CompareTo(a.Score);
                if (c != 0) return c;
                c = b.Cost.CompareTo(a.Cost);
                if (c != 0) return c;
                return string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
            });

            // Фарм-предмет керри/мидера (роль-политика пометила IsFarmItem): гарантированно попадает в раннюю фазу
            // сразу после ботинок, даже если по популярности чуть уступает другому раннему предмету.
            BuildItem farm = null;
            foreach (BuildItem b in eligible)
                if (b.IsFarmItem && !ReferenceEquals(b, chosenBoot) && (farm == null || b.Score > farm.Score)) farm = b;
            if (farm != null) eligible.Remove(farm);

            int maxEarly = support ? 4 : 3;
            int maxMid = 4;
            int maxLate = 3;
            // саппортам оставляем место под обязательные Sentry Ward и Smoke of Deceit (добавляются после чистки)
            int maxTotal = support ? 7 : 9;
            List<BuildItem> selected = new List<BuildItem>();
            int e = 0, m = 0, l = 0;
            // Ботинки идут в раннюю фазу первым приоритетом (если есть)
            if (chosenBoot != null)
            {
                selected.Add(chosenBoot);
                e = 1;
            }
            if (farm != null && selected.Count < maxTotal)
            {
                selected.Add(farm);
                e++;
            }
            foreach (BuildItem b in eligible)
            {
                if (selected.Count >= maxTotal) break;
                if (ReferenceEquals(b, chosenBoot)) continue;
                int ph = PhaseOf(b);
                if (ph == 1 && e >= maxEarly) continue;
                if (ph == 2 && m >= maxMid) continue;
                if (ph == 3 && l >= maxLate) continue;
                if (selected.Contains(b)) continue;
                selected.Add(b);
                if (ph == 1) e++; else if (ph == 2) m++; else l++;
            }

            // Фаза по предмету/цене (или принудительная фаза от роль-политики) и порядок: дешевле → дороже внутри фазы
            foreach (BuildItem b in selected)
            {
                int ph = PhaseOf(b);
                b.PhaseOrder = ph;
                b.PhaseId = PhaseId(ph);
                b.Phase = PhaseName(ph);
            }
            selected.Sort(delegate(BuildItem a, BuildItem b)
            {
                int c = a.PhaseOrder.CompareTo(b.PhaseOrder);
                if (c != 0) return c;
                c = a.Cost.CompareTo(b.Cost);
                if (c != 0) return c;
                c = b.Score.CompareTo(a.Score);
                if (c != 0) return c;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            foreach (BuildItem b in selected)
                OpenDota.ApplyPhaseMeta(b, b.PhaseId, b.Phase, b.PhaseOrder, b.Frequency);

            plan.Clear();
            plan.AddRange(starts);
            plan.AddRange(selected);
        }

        /// <summary>Сортирует основные предметы (PhaseOrder &gt; 0) по фазе и цене, не отбрасывая добавленные служебные строки саппорта.</summary>
        public static void SortMainOnly(List<BuildItem> plan)
        {
            if (plan == null || plan.Count == 0) return;
            List<BuildItem> starts = new List<BuildItem>();
            List<BuildItem> main = new List<BuildItem>();
            foreach (BuildItem b in plan)
            {
                if (b == null) continue;
                if (b.PhaseOrder == 0) starts.Add(b); else main.Add(b);
            }
            main.Sort(delegate(BuildItem a, BuildItem b)
            {
                int c = a.PhaseOrder.CompareTo(b.PhaseOrder);
                if (c != 0) return c;
                c = a.Cost.CompareTo(b.Cost);
                if (c != 0) return c;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            plan.Clear();
            plan.AddRange(starts);
            plan.AddRange(main);
        }
    }
}
