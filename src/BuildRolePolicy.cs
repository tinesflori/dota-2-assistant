using System;
using System.Collections.Generic;

namespace DotaAssistant
{
    /// <summary>
    /// Роль-политика сборок (v1.29.2): приводит «средние по герою» предметы Dotabuff/OpenDota к смыслу позиции.
    /// Источники не дают статистику по позициям, поэтому:
    ///  - керри (поз. 1) и мидер (поз. 2): фарм-ускоритель героя (Battle Fury / Maelstrom / Radiance / Midas / ...)
    ///    ставится в раннюю фазу с реалистичным ориентиром; Блинк у керри уходит в позднюю фазу (у мидера — не раньше середины);
    ///    командная утилита (Владимирка, Пайп, Цербер, Глиммер, Лотос, Холик, Урна и т.п.) — только если это реально частый
    ///    предмет героя (≥45% от топового), иначе выбрасывается;
    ///  - оффлейн (поз. 3): та же утилита допускается при частоте ≥25%, фарм-предметы — при ≥20%, Блинк разрешён в ранней;
    ///  - саппорты (поз. 4–5): запрещены керри-предметы (Battle Fury, Manta, Radiance, Octarine, Ristul's, Echo Sabre и т.п.),
    ///    дорогие предметы — только саппортские (Pipe, Crimson, Lotus, Greaves, Aeon, Aghanim's Scepter при частоте ≥45%),
    ///    обувь — поддерживающая (Arcane/Tranquil/Greaves/Bearing), а не Phase/Treads.
    /// Все правила прозрачные и офлайновые; статистика винрейта/частоты остаётся из источника.
    /// </summary>
    public static class BuildRolePolicy
    {
        // Фарм-ускорители: на керри ставятся в раннюю фазу, если есть в статистике героя.
        public static readonly HashSet<string> FarmKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bfury", "maelstrom", "mjollnir", "gungir", "gleipnir", "radiance", "hand_of_midas"
        };

        // Блинк и его апгрейды.
        public static readonly HashSet<string> BlinkKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "blink", "super_blink", "swift_blink", "arcane_blink", "overwhelming_blink"
        };

        // Командная/саппортская утилита: у коров — только если герой реально покупает её часто.
        public static readonly HashSet<string> TeamSupportKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "vladmir", "pipe", "crimson_guard", "mekansm", "guardian_greaves", "boots_of_bearing", "glimmer_cape",
            "lotus_orb", "holy_locket", "urn_of_shadows", "spirit_vessel", "solar_crest", "force_staff", "aether_lens",
            "ghost", "aeon_disk", "pavise", "ring_of_basilius", "headdress", "buckler", "consecrated_wraps",
            "ward_sentry", "ward_observer", "smoke_of_deceit", "dust", "gem"
        };

        // Керри-предметы: саппортам (поз. 4–5) не предлагаются даже в «иногда собирает».
        public static readonly HashSet<string> CarryCoreKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bfury", "maelstrom", "mjollnir", "gungir", "gleipnir", "radiance", "hand_of_midas", "manta",
            "diffusal_blade", "diffusal_blade_2", "disperser", "butterfly", "satanic", "greater_crit", "lesser_crit",
            "monkey_king_bar", "skadi", "sange_and_yasha", "desolator", "abyssal_blade", "nullifier", "bloodthorn",
            "orchid", "echo_sabre", "harpoon", "basher", "armlet", "mask_of_madness", "moon_shard", "silver_edge",
            "invis_sword", "revenants_brooch", "ristuls_devotion", "octarine_core", "refresher", "sheepstick",
            "dagon", "dagon_2", "dagon_3", "dagon_4", "dagon_5", "bloodstone", "kaya", "kaya_and_sange",
            "yasha_and_kaya", "starforge", "skypiercer"
        };

        // Дорогие саппортские предметы: для поз. 4–5 разрешены, если герой покупает их заметно часто.
        public static readonly HashSet<string> SupportExpensiveKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "pipe", "crimson_guard", "lotus_orb", "guardian_greaves", "boots_of_bearing", "aeon_disk"
        };

        private static readonly HashSet<string> SupportBootKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "arcane_boots", "tranquil_boots", "guardian_greaves", "boots_of_bearing"
        };

        private static readonly HashSet<string> CarryBootKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "power_treads", "phase_boots", "berserkers_sabatons"
        };

        // Пороги «реально частый предмет героя» относительно топового предмета выборки.
        public const double CarryUtilityMinRatio = 0.45;
        public const double OffUtilityMinRatio = 0.25;
        public const double OffFarmMinRatio = 0.20;
        public const double MidFarmMinRatio = 0.12;
        public const double CarryFarmMinRatio = 0.05;
        public const double SupportExpensiveMinRatio = 0.30;
        public const double SupportScepterMinRatio = 0.45;
        public const double CoreNoiseMinRatio = 0.05;

        /// <summary>Фарм-предмет для керри/мидера: приоритет в ранней фазе и реалистичный ориентир по времени.</summary>
        public static double FarmTargetMin(int cost)
        {
            double tm = Math.Max(0, cost) / 300.0 + 2.0;
            if (tm < 8) tm = 8;
            if (tm > 22) tm = 22;
            return tm;
        }

        /// <summary>Можно ли предмету вообще быть в основном плане/ситуативных для этой позиции (без учёта фаз).</summary>
        public static bool AllowedForPosition(string key, int cost, int pos, double ratio)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (pos == 4 || pos == 5)
            {
                if (CarryCoreKeys.Contains(key)) return false;
                if (string.Equals(key, "ultimate_scepter", StringComparison.OrdinalIgnoreCase))
                    return ratio >= SupportScepterMinRatio;
                if (cost >= 2800)
                {
                    if (SupportExpensiveKeys.Contains(key)) return ratio >= SupportExpensiveMinRatio;
                    return false;
                }
                return true;
            }
            if (pos == 1 || pos == 2)
            {
                if (TeamSupportKeys.Contains(key))
                    return ratio >= CarryUtilityMinRatio;
                if (pos == 1 && FarmKeys.Contains(key))
                    return ratio >= CarryFarmMinRatio;
                if (pos == 2 && FarmKeys.Contains(key))
                    return ratio >= MidFarmMinRatio;
                return ratio >= CoreNoiseMinRatio;
            }
            // поз. 3 — оффлейн
            if (TeamSupportKeys.Contains(key)) return ratio >= OffUtilityMinRatio;
            if (FarmKeys.Contains(key)) return ratio >= OffFarmMinRatio;
            return ratio >= CoreNoiseMinRatio;
        }

        /// <summary>
        /// Применяет роль-политику к списку предметов основного плана (PhaseOrder &gt; 0) ДО BuildSanitizer.FinalizeMain:
        /// удаляет неподходящие предметы, помечает фарм-предмет керри (ForcedPhase = 1, TargetOverrideMin),
        /// сдвигает Блинк у керри/мидера и выбирает поддерживающую обувь саппортам.
        /// </summary>
        public static void Apply(List<BuildItem> plan, int pos)
        {
            if (plan == null || plan.Count == 0) return;
            if (pos < 1 || pos > 5) return;
            List<BuildItem> main = new List<BuildItem>();
            double top = 0;
            foreach (BuildItem b in plan)
            {
                if (b == null || b.PhaseOrder == 0) continue;
                main.Add(b);
                if (b.Score > top) top = b.Score;
            }
            if (main.Count == 0 || top <= 0) return;
            bool support = pos == 4 || pos == 5;
            bool carry = pos == 1;
            bool mid = pos == 2;
            bool off = pos == 3;

            // 1) Фарм-предмет для керри/мидера — самый популярный из фарм-ускорителей героя.
            BuildItem farm = null;
            if (carry || mid)
            {
                foreach (BuildItem b in main)
                {
                    if (!FarmKeys.Contains(b.Key ?? "")) continue;
                    double ratio = b.Score / top;
                    if (!AllowedForPosition(b.Key, b.Cost, pos, ratio)) continue;
                    if (farm == null || b.Score > farm.Score) farm = b;
                }
            }

            // 2) Фильтрация и ролевые правки.
            for (int i = plan.Count - 1; i >= 0; i--)
            {
                BuildItem b = plan[i];
                if (b == null || b.PhaseOrder == 0) continue;
                string key = b.Key ?? "";
                double ratio = top > 0 ? b.Score / top : 0;
                int bootLine = OpenDota.BootLineKey(key);
                bool remove = !AllowedForPosition(key, b.Cost, pos, ratio);

                if (!remove && support)
                {
                    // Обувь саппорта: поддерживающие ботинки важнее боевых.
                    if (bootLine >= 2 && CarryBootKeys.Contains(key)) b.Score *= 0.25;
                    if (SupportBootKeys.Contains(key)) b.Score *= 2.2;
                }
                if (!remove && !support)
                {
                    if (BlinkKeys.Contains(key))
                    {
                        // Керри не покупает Блинк в ранней фазе (сначала фарм/урон); мидер — не раньше середины.
                        int minPhase = carry ? 3 : (mid ? 2 : 0);
                        if (minPhase > 0) b.ForcedPhase = Math.Max(b.ForcedPhase, minPhase);
                    }
                    // Фарм-ускорители, не выбранные главным (например, Midas vs Radiance), не лезут в раннюю фазу.
                    if (FarmKeys.Contains(key) && !ReferenceEquals(b, farm))
                    {
                        int minPhase = carry ? 2 : (mid ? 2 : 2);
                        b.ForcedPhase = Math.Max(b.ForcedPhase, minPhase);
                    }
                }
                if (remove) plan.RemoveAt(i);
            }

            // 3) Фарм-предмет керри/мидера — в раннюю фазу, с ориентиром «сыграл к 15–16 мин».
            if (farm != null && plan.Contains(farm) && (carry || mid))
            {
                farm.IsFarmItem = true;
                farm.ForcedPhase = 1;
                farm.TargetOverrideMin = FarmTargetMin(farm.Cost);
            }
        }
    }
}
