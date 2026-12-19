using System;
using System.Collections.Generic;

namespace DotaAssistant
{
    /// <summary>Справочник шагов комбо Invoker: 10 вызванных способностей + Eul's Scepter и Refresher Orb.</summary>
    public static class InvokerComboCatalog
    {
        public const string ItemEul = "item_eul";
        public const string ItemRefresher = "item_refresher";

        public class SpellDef
        {
            public string Key = "";
            public string Display = "";
            public string Recipe = "";   // Q/W/E
            public string Abbrev = "";
        }

        private static readonly Dictionary<string, SpellDef> Spells = Build();

        private static Dictionary<string, SpellDef> Build()
        {
            Dictionary<string, SpellDef> d = new Dictionary<string, SpellDef>(StringComparer.OrdinalIgnoreCase);
            Add(d, "invoker_cold_snap", "Cold Snap", "QQQ", "CS");
            Add(d, "invoker_ghost_walk", "Ghost Walk", "QQW", "GW");
            Add(d, "invoker_tornado", "Tornado", "QWW", "TOR");
            Add(d, "invoker_emp", "EMP", "WWW", "EMP");
            Add(d, "invoker_alacrity", "Alacrity", "WWE", "ALA");
            Add(d, "invoker_chaos_meteor", "Chaos Meteor", "WEE", "MET");
            Add(d, "invoker_sun_strike", "Sun Strike", "EEE", "SUN");
            Add(d, "invoker_forge_spirit", "Forge Spirit", "EEQ", "FOR");
            Add(d, "invoker_ice_wall", "Ice Wall", "QQE", "IW");
            Add(d, "invoker_deafening_blast", "Deafening Blast", "QWE", "DB");
            return d;
        }

        private static void Add(Dictionary<string, SpellDef> d, string key, string display, string recipe, string abbrev)
        {
            SpellDef s = new SpellDef();
            s.Key = key; s.Display = display; s.Recipe = recipe; s.Abbrev = abbrev;
            d[key] = s;
        }

        public static bool IsItem(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return string.Equals(key, ItemEul, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(key, ItemRefresher, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsValidStep(string key)
        {
            if (string.IsNullOrEmpty(key)) return true;
            return IsItem(key) || Spells.ContainsKey(key.Trim());
        }

        public static string NormalizeKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            string k = key.Trim();
            if (string.Equals(k, ItemEul, StringComparison.OrdinalIgnoreCase)) return ItemEul;
            if (string.Equals(k, ItemRefresher, StringComparison.OrdinalIgnoreCase)) return ItemRefresher;
            SpellDef def;
            if (Spells.TryGetValue(k, out def)) return def.Key;
            return "";
        }

        public static string DisplayName(string key)
        {
            string k = NormalizeKey(key);
            if (k == ItemEul) return "Eul's Scepter";
            if (k == ItemRefresher) return "Refresher Orb";
            SpellDef def;
            if (Spells.TryGetValue(k, out def)) return def.Display;
            return "";
        }

        public static string Abbrev(string key)
        {
            string k = NormalizeKey(key);
            if (k == ItemEul) return "EUL";
            if (k == ItemRefresher) return "REFR";
            SpellDef def;
            if (Spells.TryGetValue(k, out def)) return def.Abbrev;
            return "";
        }

        public static string Recipe(string key)
        {
            SpellDef def;
            if (Spells.TryGetValue(NormalizeKey(key), out def)) return def.Recipe;
            return "";
        }

        public static List<SpellDef> AllSpells()
        {
            List<SpellDef> list = new List<SpellDef>();
            foreach (SpellDef s in Spells.Values) list.Add(s);
            list.Sort(delegate(SpellDef a, SpellDef b) { return string.Compare(a.Display, b.Display, StringComparison.Ordinal); });
            return list;
        }

        /// <summary>Порядок способностей для списка и CD-панели (как в игре/привычный порядок QWE).</summary>
        public static List<SpellDef> OrderedSpells()
        {
            string[] keys = {
                "invoker_cold_snap", "invoker_ghost_walk", "invoker_tornado", "invoker_emp", "invoker_alacrity",
                "invoker_chaos_meteor", "invoker_sun_strike", "invoker_forge_spirit", "invoker_ice_wall", "invoker_deafening_blast"
            };
            List<SpellDef> list = new List<SpellDef>();
            for (int i = 0; i < keys.Length; i++)
            {
                SpellDef d;
                if (Spells.TryGetValue(keys[i], out d)) list.Add(d);
            }
            return list;
        }
    }

    /// <summary>
    /// Модель комбо-конструктора Invoker: 6 комбо по 6 шагов, активный слот, выбранное комбо,
    /// авто-переключение шагов по кастам GSI, сериализация в строку настроек.
    /// </summary>
    public class InvokerComboModel
    {
        public const int ComboCount = 6;
        public const int SlotCount = 6;
        private readonly string[,] _steps = new string[ComboCount, SlotCount];
        private bool _autoSwitcher = true;
        private int _selectedCombo = 0;
        private int _activeSlot = 0;

        public bool AutoSwitcher { get { return _autoSwitcher; } set { _autoSwitcher = value; } }
        public int SelectedCombo { get { return _selectedCombo; } }
        public int ActiveSlot { get { return _activeSlot; } }

        public InvokerComboModel()
        {
            LoadDefaults();
        }

        public void LoadDefaults()
        {
            for (int c = 0; c < ComboCount; c++)
                for (int s = 0; s < SlotCount; s++)
                    _steps[c, s] = "";
            string[][] defs = new string[][]
            {
                new string[] { InvokerComboCatalog.ItemEul, "invoker_sun_strike", "invoker_chaos_meteor", "invoker_deafening_blast" },
                new string[] { "invoker_tornado", "invoker_emp", "invoker_chaos_meteor", "invoker_deafening_blast" },
                new string[] { "invoker_cold_snap", "invoker_alacrity", "invoker_forge_spirit" },
                new string[] { "invoker_ghost_walk", "invoker_tornado", "invoker_emp" },
                new string[] { "invoker_chaos_meteor", "invoker_deafening_blast", InvokerComboCatalog.ItemRefresher, "invoker_chaos_meteor", "invoker_deafening_blast" },
                new string[] { "invoker_ice_wall", "invoker_deafening_blast", "invoker_sun_strike" }
            };
            for (int c = 0; c < ComboCount && c < defs.Length; c++)
                for (int s = 0; s < defs[c].Length && s < SlotCount; s++)
                    _steps[c, s] = defs[c][s];
            _autoSwitcher = true;
            _selectedCombo = 0;
            _activeSlot = 0;
        }

        public static InvokerComboModel FromSettings(string serialized, bool autoSwitcher, int selectedCombo)
        {
            InvokerComboModel m = new InvokerComboModel();
            bool parsed = false;
            try { parsed = m.Parse(serialized); } catch { parsed = false; }
            if (!parsed) m.LoadDefaults();
            m._autoSwitcher = autoSwitcher;
            if (selectedCombo < 0 || selectedCombo >= ComboCount) selectedCombo = 0;
            m._selectedCombo = selectedCombo;
            m._activeSlot = 0;
            return m;
        }

        public string GetStep(int combo, int slot)
        {
            if (combo < 0 || combo >= ComboCount || slot < 0 || slot >= SlotCount) return "";
            string k = _steps[combo, slot];
            return k ?? "";
        }

        public int ComboLength(int combo)
        {
            if (combo < 0 || combo >= ComboCount) return 0;
            int n = 0;
            for (int s = 0; s < SlotCount; s++)
            {
                if (string.IsNullOrEmpty(_steps[combo, s])) break;
                n++;
            }
            return n;
        }

        public bool AddStepToActive(string key)
        {
            string k = InvokerComboCatalog.NormalizeKey(key);
            if (k.Length == 0) return false;
            _steps[_selectedCombo, _activeSlot] = k;
            if (_activeSlot < SlotCount - 1) _activeSlot++;
            return true;
        }

        public void SetStep(int combo, int slot, string key)
        {
            if (combo < 0 || combo >= ComboCount || slot < 0 || slot >= SlotCount) return;
            _steps[combo, slot] = InvokerComboCatalog.NormalizeKey(key);
        }

        public void ClearSlot(int combo, int slot)
        {
            if (combo < 0 || combo >= ComboCount || slot < 0 || slot >= SlotCount) return;
            _steps[combo, slot] = "";
        }

        public void ClearSelectedCombo()
        {
            for (int s = 0; s < SlotCount; s++) _steps[_selectedCombo, s] = "";
            _activeSlot = 0;
        }

        public void SelectCombo(int combo)
        {
            if (combo < 0 || combo >= ComboCount) return;
            _selectedCombo = combo;
            _activeSlot = 0;
        }

        public void SelectSlot(int slot)
        {
            if (slot < 0) slot = 0;
            if (slot >= SlotCount) slot = SlotCount - 1;
            _activeSlot = slot;
        }

        /// <summary>
        /// Авто-переключение по касту GSI: если каст совпадает с текущим/следующим шагом (шаги-предметы
        /// Eul/Refresher пропускаются, т.к. их каст GSI не отдаёт), подсветка переходит к следующему шагу;
        /// после последнего шага выбирается следующее комбо. Возвращает true, если состояние изменилось.
        /// </summary>
        public bool OnSpellCast(string key)
        {
            if (!_autoSwitcher) return false;
            string k = InvokerComboCatalog.NormalizeKey(key);
            if (k.Length == 0 || InvokerComboCatalog.IsItem(k)) return false;
            int len = ComboLength(_selectedCombo);
            if (len <= 0) return false;
            if (_activeSlot >= len) return false;
            int maxLook = Math.Min(len - 1, _activeSlot + 2);
            for (int j = _activeSlot; j <= maxLook; j++)
            {
                string st = _steps[_selectedCombo, j];
                if (InvokerComboCatalog.IsItem(st)) continue;
                if (!string.Equals(st, k, StringComparison.OrdinalIgnoreCase)) continue;
                if (j == len - 1)
                {
                    _selectedCombo = (_selectedCombo + 1) % ComboCount;
                    _activeSlot = 0;
                }
                else
                {
                    _activeSlot = j + 1;
                }
                return true;
            }
            return false;
        }

        public string Serialize()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int c = 0; c < ComboCount; c++)
            {
                if (c > 0) sb.Append(';');
                for (int s = 0; s < SlotCount; s++)
                {
                    if (s > 0) sb.Append(',');
                    sb.Append(_steps[c, s] ?? "");
                }
            }
            return sb.ToString();
        }

        private bool Parse(string data)
        {
            if (string.IsNullOrEmpty(data)) return false;
            string[] combos = data.Split(';');
            if (combos.Length < ComboCount) return false;
            for (int c = 0; c < ComboCount; c++)
            {
                string[] parts = combos[c].Split(',');
                for (int s = 0; s < SlotCount; s++)
                {
                    string raw = s < parts.Length ? parts[s].Trim() : "";
                    string k = InvokerComboCatalog.NormalizeKey(raw);
                    _steps[c, s] = k;
                }
            }
            return true;
        }
    }
}
