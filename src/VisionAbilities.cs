using System;
using System.Collections.Generic;
using System.Text;

namespace DotaAssistant
{
    /// <summary>
    /// Справочник способностей обзора/вижена (vision): Track, Amplify Damage, Thundergod's Wrath, Haunt и др.
    /// Нужен, чтобы тренер замечал их применение по данным способностей GSI и сообщал кулдаун.
    /// </summary>
    public static class VisionAbilityCatalog
    {
        // Внутреннее имя способности (как в GSI) → понятное название.
        private static readonly string[,] Known = new string[,]
        {
            { "bounty_hunter_track", "Track" },
            { "slardar_amplify_damage", "Amplify Damage" },
            { "slardar_corrosive_haze", "Corrosive Haze" },
            { "zuus_thundergods_wrath", "Thundergod's Wrath" },
            { "spectre_haunt", "Haunt" },
            { "templar_assassin_psionic_trap", "Psionic Trap" },
            { "templar_assassin_trap", "Psionic Trap" },
            { "treant_eyes_in_the_forest", "Eyes in the Forest" },
            { "batrider_firefly", "Firefly" },
            { "winter_wyvern_arctic_burn", "Arctic Burn" },
            { "vengefulspirit_wave_of_terror", "Wave of Terror" },
            { "rattletrap_rocket_flare", "Rocket Flare" },
            { "puck_illusory_orb", "Illusory Orb" },
            { "arc_warden_spark_wraith", "Spark Wraith" },
            { "beastmaster_call_of_the_wild", "Call of the Wild" },
            { "beastmaster_wild_axes", "Wild Axes" },
            { "venomancer_plague_ward", "Plague Ward" },
            { "keeper_of_the_light_illuminate", "Illuminate" },
            { "ancient_apparition_ice_blast", "Ice Blast" },
            { "disruptor_thunder_strike", "Thunder Strike" },
            { "sniper_shrapnel", "Shrapnel" },
            { "furion_wrath_of_nature", "Wrath of Nature" },
            { "night_stalker_dark_ascension", "Dark Ascension" },
            { "broodmother_spin_web", "Spin Web" },
            { "shadow_shaman_serpent_ward", "Serpent Ward" },
            { "techies_proximity_mines", "Proximity Mines" },
            { "techies_remote_mines", "Remote Mines" }
        };

        // Ключевые слова для новых/переименованных способностей обзора и разведки.
        private static readonly string[] Keywords = new string[]
        {
            "track", "haunt", "thundergod", "amplify_damage", "corrosive_haze",
            "psionic_trap", "templar_assassin_trap", "eyes_in_the_forest", "firefly",
            "arctic_burn", "wave_of_terror", "rocket_flare", "illusory_orb",
            "spark_wraith", "call_of_the_wild", "wild_axes", "plague_ward",
            "illuminate", "ice_blast", "thunder_strike", "shrapnel",
            "wrath_of_nature", "dark_ascension", "spin_web", "serpent_ward",
            "proximity_mines", "remote_mines", "vision", "reveal", "detect",
            "observer_ward", "sentry_ward", "scan"
        };

        private static string PrettyName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string[] parts = raw.Split(new char[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                string p = parts[i];
                if (p.Length > 0) sb.Append(char.ToUpperInvariant(p[0]) + p.Substring(1));
            }
            return sb.ToString();
        }

        /// <summary>Является ли способность обзорной/раскрывающей (vision). Возвращает понятное имя.</summary>
        public static bool IsVisionAbility(string name, out string display)
        {
            display = "";
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.Trim().ToLowerInvariant();
            if (n.StartsWith("item_")) return false;
            for (int i = 0; i < Known.GetLength(0); i++)
            {
                string key = Known[i, 0];
                if (n == key || n.EndsWith(key, StringComparison.Ordinal) || n.IndexOf(key, StringComparison.Ordinal) >= 0)
                {
                    display = Known[i, 1];
                    return true;
                }
            }
            for (int i = 0; i < Keywords.Length; i++)
            {
                if (n.IndexOf(Keywords[i], StringComparison.Ordinal) >= 0)
                {
                    display = PrettyName(n);
                    return true;
                }
            }
            return false;
        }
    }

    public partial class MainForm
    {
        // ============================ СПОСОБНОСТИ ОБЗОРА (VISION): КД И ГОТОВНОСТЬ ============================

        private class AbilityTrackState
        {
            public string Name = "";
            public int Level;
            public double Cooldown;
            public int Charges;
            public int MaxCharges;
            public bool Active;
            public bool Passive;
        }

        private readonly Dictionary<string, AbilityTrackState> _abilityStates = new Dictionary<string, AbilityTrackState>();
        private int _abilitiesHeroId = 0;

        private void ResetVisionAbilityTracking()
        {
            _abilityStates.Clear();
            _abilityMaxCooldown.Clear();
            _abilitiesHeroId = 0;
        }

        private static AbilityTrackState SnapshotAbility(GsiAbility ab)
        {
            AbilityTrackState s = new AbilityTrackState();
            s.Name = ab.Name ?? "";
            s.Level = ab.Level;
            s.Cooldown = ab.Cooldown;
            s.Charges = ab.Charges;
            s.MaxCharges = ab.MaxCharges;
            s.Active = ab.AbilityActive;
            s.Passive = ab.Passive;
            return s;
        }

        /// <summary>
        /// Отслеживает применение способностей обзора/вижена (Track, Amplify Damage, Haunt, Thundergod's Wrath и др.
        /// по данным блока abilities из GSI): при использовании озвучивает и показывает КД, при восстановлении — готовность.
        /// </summary>
        private void EvaluateVisionAbilities(GsiState st)
        {
            if (st == null || st.HeroId <= 0 || !st.IsPlaying) return;
            if (_abilitiesHeroId != st.HeroId)
            {
                _abilityStates.Clear();
                _abilitiesHeroId = st.HeroId;
            }
            if (st.Abilities == null || st.Abilities.Count == 0) return;

            foreach (GsiAbility ab in st.Abilities)
            {
                if (ab == null || string.IsNullOrEmpty(ab.Slot) || string.IsNullOrEmpty(ab.Name)) continue;
                AbilityTrackState prev;
                if (!_abilityStates.TryGetValue(ab.Slot, out prev) || prev == null || !string.Equals(prev.Name, ab.Name, StringComparison.OrdinalIgnoreCase))
                {
                    _abilityStates[ab.Slot] = SnapshotAbility(ab);
                    continue;
                }
                string disp;
                bool isVision = VisionAbilityCatalog.IsVisionAbility(ab.Name, out disp);
                bool learned = ab.Level > 0 && prev.Level > 0 && !ab.Passive && !prev.Passive;
                if (isVision && learned)
                {
                    bool cdJump = ab.Cooldown > prev.Cooldown + 0.35 && ab.Cooldown > 0.2;
                    bool chargesUsed = ab.MaxCharges > 0 && prev.MaxCharges > 0 && ab.Charges < prev.Charges;
                    bool activeStarted = ab.AbilityActive && !prev.Active && ab.Cooldown > 0.2;
                    bool cast = cdJump || chargesUsed || activeStarted;
                    if (cast)
                    {
                        int cdSec = (int)Math.Ceiling(ab.Cooldown);
                        string text;
                        if (ab.MaxCharges > 0)
                        {
                            if (cdSec > 0) text = disp + " использован — КД " + cdSec + " сек, осталось зарядов: " + Math.Max(0, ab.Charges) + ".";
                            else text = disp + " использован — осталось зарядов: " + Math.Max(0, ab.Charges) + ".";
                        }
                        else if (cdSec > 0) text = disp + " использован — КД " + cdSec + " сек.";
                        else text = disp + " использован.";
                        PushCoachEvent(text);
                    }
                    else
                    {
                        if (ab.MaxCharges > 0 && prev.MaxCharges > 0 && ab.Charges > prev.Charges)
                        {
                            PushCoachEvent(disp + ": заряд восстановлен (" + ab.Charges + " из " + ab.MaxCharges + ").");
                        }
                        else if (ab.MaxCharges <= 0 && prev.Cooldown > 0.5 && ab.Cooldown <= 0.05 && ab.Level > 0)
                        {
                            PushCoachEvent("Способность " + disp + " снова доступна!");
                        }
                    }
                }
                _abilityStates[ab.Slot] = SnapshotAbility(ab);
            }
        }

        /// <summary>Строка для советов оверлея: текущий КД способностей обзора/вижена (или заряды).</summary>
        private string GetVisionCooldownTip(GsiState st)
        {
            if (st == null || st.Abilities == null || st.Abilities.Count == 0) return "";
            List<string> parts = new List<string>();
            foreach (GsiAbility ab in st.Abilities)
            {
                if (ab == null || string.IsNullOrEmpty(ab.Name) || ab.Level <= 0 || ab.Passive) continue;
                string disp;
                if (!VisionAbilityCatalog.IsVisionAbility(ab.Name, out disp)) continue;
                if (ab.Cooldown > 0.5)
                    parts.Add(disp + " — КД " + ((int)Math.Ceiling(ab.Cooldown)) + " сек");
                else if (ab.MaxCharges > 0 && ab.Charges < ab.MaxCharges)
                    parts.Add(disp + " — заряды " + ab.Charges + "/" + ab.MaxCharges);
                if (parts.Count >= 2) break;
            }
            if (parts.Count == 0) return "";
            return "КД способности: " + string.Join("; ", parts.ToArray()) + ".";
        }
    }
}
