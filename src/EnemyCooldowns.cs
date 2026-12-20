using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>Описание вражеской способности обзора/вижена: владелец и ориентировочный кулдаун (сек).</summary>
    public class EnemyVisionAbility
    {
        public string Display = "";
        public string OwnerHero = "";
        public int Cooldown;
        public string[] Aliases = new string[0];
    }

    /// <summary>Справочник вражеских способностей обзора/вижена с ориентировочными кулдаунами.</summary>
    public static class EnemyVisionCatalog
    {
        private static readonly List<EnemyVisionAbility> Items = Build();

        private static EnemyVisionAbility Add(string display, string owner, int cd, params string[] aliases)
        {
            EnemyVisionAbility a = new EnemyVisionAbility();
            a.Display = display;
            a.OwnerHero = owner;
            a.Cooldown = cd;
            a.Aliases = aliases ?? new string[0];
            return a;
        }

        private static List<EnemyVisionAbility> Build()
        {
            List<EnemyVisionAbility> l = new List<EnemyVisionAbility>();
            l.Add(Add("Track", "Bounty Hunter", 5, "track", "bounty track"));
            l.Add(Add("Amplify Damage", "Slardar", 5, "amplify", "amplify damage"));
            l.Add(Add("Corrosive Haze", "Slardar", 5, "corrosive", "corrosive haze"));
            l.Add(Add("Thundergod's Wrath", "Zeus", 90, "thundergod", "wrath", "zeus ult", "thundergods wrath"));
            l.Add(Add("Haunt", "Spectre", 140, "haunt"));
            l.Add(Add("Psionic Trap", "Templar Assassin", 15, "psionic", "psionic trap", "trap"));
            l.Add(Add("Eyes in the Forest", "Treant Protector", 10, "eyes in the forest"));
            l.Add(Add("Firefly", "Batrider", 30, "firefly"));
            l.Add(Add("Arctic Burn", "Winter Wyvern", 30, "arctic burn"));
            l.Add(Add("Wave of Terror", "Vengeful Spirit", 10, "wave of terror"));
            l.Add(Add("Rocket Flare", "Clockwerk", 20, "rocket flare"));
            l.Add(Add("Illusory Orb", "Puck", 12, "illusory orb"));
            l.Add(Add("Spark Wraith", "Arc Warden", 4, "spark wraith"));
            l.Add(Add("Call of the Wild", "Beastmaster", 30, "call of the wild"));
            l.Add(Add("Wild Axes", "Beastmaster", 16, "wild axes"));
            l.Add(Add("Plague Ward", "Venomancer", 5, "plague ward"));
            l.Add(Add("Illuminate", "Keeper of the Light", 10, "illuminate"));
            l.Add(Add("Ice Blast", "Ancient Apparition", 60, "ice blast"));
            l.Add(Add("Thunder Strike", "Disruptor", 16, "thunder strike"));
            l.Add(Add("Shrapnel", "Sniper", 15, "shrapnel"));
            l.Add(Add("Wrath of Nature", "Nature's Prophet", 60, "wrath of nature"));
            l.Add(Add("Dark Ascension", "Night Stalker", 50, "dark ascension"));
            l.Add(Add("Spin Web", "Broodmother", 20, "spin web"));
            l.Add(Add("Serpent Ward", "Shadow Shaman", 30, "serpent ward"));
            l.Add(Add("Proximity Mines", "Techies", 10, "proximity mines"));
            l.Add(Add("Remote Mines", "Techies", 10, "remote mines"));
            return l;
        }

        public static List<EnemyVisionAbility> All { get { return Items; } }

        public static EnemyVisionAbility FindByDisplay(string display)
        {
            if (string.IsNullOrEmpty(display)) return null;
            foreach (EnemyVisionAbility a in Items)
                if (string.Equals(a.Display, display.Trim(), StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        private static Dictionary<string, EnemyVisionAbility> _byHero = null;

        /// <summary>Основная вижн-способность героя (одна на героя, например Slardar → Amplify Damage).</summary>
        public static EnemyVisionAbility PrimaryForHero(string heroName)
        {
            if (string.IsNullOrWhiteSpace(heroName)) return null;
            if (_byHero == null)
            {
                Dictionary<string, EnemyVisionAbility> d = new Dictionary<string, EnemyVisionAbility>(StringComparer.OrdinalIgnoreCase);
                foreach (EnemyVisionAbility a in Items)
                    if (!string.IsNullOrEmpty(a.OwnerHero) && !d.ContainsKey(a.OwnerHero)) d[a.OwnerHero] = a;
                _byHero = d;
            }
            EnemyVisionAbility res;
            if (_byHero.TryGetValue(heroName.Trim(), out res)) return res;
            return null;
        }

        /// <summary>Ищет способность обзора/вижена по тексту (название, внутреннее имя GSI, алиас).</summary>
        public static bool TryMatch(string text, out EnemyVisionAbility info)
        {
            info = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim().ToLowerInvariant();
            // внутреннее имя из GSI (например, bounty_hunter_track)
            string vis;
            if (t.IndexOf('_') >= 0 && VisionAbilityCatalog.IsVisionAbility(t, out vis))
            {
                EnemyVisionAbility byDisp = FindByDisplay(vis);
                if (byDisp != null) { info = byDisp; return true; }
            }
            foreach (EnemyVisionAbility a in Items)
            {
                string d = a.Display.ToLowerInvariant();
                if (t == d || t.IndexOf(d, StringComparison.Ordinal) >= 0) { info = a; return true; }
                foreach (string al in a.Aliases)
                {
                    if (al.Length < 3) continue;
                    if (t == al || t.IndexOf(al, StringComparison.Ordinal) >= 0) { info = a; return true; }
                }
            }
            return false;
        }
    }

    public partial class MainForm
    {
        // ============================ КД СПОСОБНОСТЕЙ ВРАГОВ (РУЧНАЯ ОТМЕТКА КАСТОВ) ============================

        private class EnemyCooldownEntry
        {
            public string Hero = "";
            public string Ability = "";
            public int Cooldown;
            public DateTime CastAtUtc;
            public bool Ultimate;
        }

        private readonly Dictionary<string, EnemyCooldownEntry> _enemyCooldownEntries = new Dictionary<string, EnemyCooldownEntry>();

        private void ResetEnemyCooldownTracker()
        {
            _enemyCooldownEntries.Clear();
        }

        /// <summary>Актуальные враги для окна КД: ручной выбор из настроек (если задан) или враги из драфта GSI.</summary>
        private void RefreshEnemyPanelNames(GsiState st)
        {
            List<string> names = new List<string>();
            string manual = _settings != null ? (_settings.EnemyManualHeroes ?? "") : "";
            List<string> manualNames = new List<string>();
            if (manual.Trim().Length > 0)
            {
                foreach (string part in manual.Split(','))
                {
                    string h = part.Trim();
                    if (h.Length == 0) continue;
                    if (EnemyVisionCatalog.PrimaryForHero(h) == null) continue;
                    bool dup = false;
                    foreach (string x in manualNames) if (string.Equals(x, h, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    if (!dup) manualNames.Add(h);
                }
            }
            // Ручной выбор имеет смысл только для конкретных врагов (до 5). Если отмечено больше —
            // это не пик, а «выбрать всех»: игнорируем ручной список и используем автоопределение.
            if (manualNames.Count > 0 && manualNames.Count <= 5)
            {
                names = manualNames;
            }
            else if (st != null && !st.IsMainMenu && _enemyHeroIds != null && _enemyHeroIds.Count > 0)
            {
                foreach (int id in _enemyHeroIds)
                {
                    if (id <= 0) continue;
                    string h = OpenDota.HeroDisplayName(id);
                    if (string.IsNullOrEmpty(h) || h.StartsWith("Герой #")) continue;
                    bool dup = false;
                    foreach (string x in names) if (string.Equals(x, h, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    if (!dup) names.Add(h);
                }
            }
            _enemyPanelNames = names;
            _enemyPanelInMatch = st != null && st.IsPlaying && st.ClockTime >= 0 && st.HeroId > 0 && !st.IsMenuState;
        }

        private List<CooldownForm.CooldownRow> GetEnemyCooldownRows()
        {
            List<CooldownForm.CooldownRow> rows = new List<CooldownForm.CooldownRow>();
            DateTime now = DateTime.UtcNow;
            List<string> expired = new List<string>();
            List<KeyValuePair<string, EnemyCooldownEntry>> active = new List<KeyValuePair<string, EnemyCooldownEntry>>();
            foreach (KeyValuePair<string, EnemyCooldownEntry> kv in _enemyCooldownEntries)
            {
                EnemyCooldownEntry e = kv.Value;
                double rem = e.Cooldown - (now - e.CastAtUtc).TotalSeconds;
                if (rem <= 0.05) { expired.Add(kv.Key); continue; }
                active.Add(kv);
            }
            foreach (string k in expired) _enemyCooldownEntries.Remove(k);
            active.Sort(delegate(KeyValuePair<string, EnemyCooldownEntry> a, KeyValuePair<string, EnemyCooldownEntry> b)
            {
                double ra = a.Value.Cooldown - (now - a.Value.CastAtUtc).TotalSeconds;
                double rb = b.Value.Cooldown - (now - b.Value.CastAtUtc).TotalSeconds;
                return ra.CompareTo(rb);
            });
            HashSet<string> shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < active.Count && i < 7; i++)
            {
                EnemyCooldownEntry e = active[i].Value;
                CooldownForm.CooldownRow r = new CooldownForm.CooldownRow();
                r.Key = active[i].Key;
                r.Name = e.Hero + " — " + e.Ability;
                r.Remaining = Math.Max(0.05, e.Cooldown - (now - e.CastAtUtc).TotalSeconds);
                r.Total = e.Cooldown;
                r.Ultimate = e.Ultimate;
                r.Approx = true;
                rows.Add(r);
                shown.Add(active[i].Key);
            }
            // Готовые вижн-способности врагов (ручной выбор или драфт GSI): клик по строке = враг применил.
            HashSet<string> seenHeroes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_enemyPanelNames != null)
            {
                foreach (string hero0 in _enemyPanelNames)
                {
                    string hero = (hero0 ?? "").Trim();
                    if (hero.Length == 0 || !seenHeroes.Add(hero)) continue;
                    EnemyVisionAbility ab = EnemyVisionCatalog.PrimaryForHero(hero);
                    if (ab == null) continue;
                    string key = hero + "|" + ab.Display;
                    if (shown.Contains(key)) continue;
                    if (rows.Count >= 8) break;
                    CooldownForm.CooldownRow r = new CooldownForm.CooldownRow();
                    r.Key = key;
                    r.Name = hero + " — " + ab.Display;
                    r.Remaining = 0;
                    r.Total = ab.Cooldown;
                    r.Ultimate = ab.Cooldown >= 45;
                    r.Approx = true;
                    rows.Add(r);
                    shown.Add(key);
                }
            }
            // В матче враги ещё неизвестны (draft не пришёл) — вместо бесконечного ожидания даём строку ручного выбора.
            if (rows.Count == 0 && _enemyPanelInMatch)
            {
                CooldownForm.CooldownRow pick = new CooldownForm.CooldownRow();
                pick.Key = "__pick__";
                pick.Name = "Выбрать врагов вручную";
                pick.Remaining = 0;
                pick.Total = 0;
                pick.CustomRight = "выбрать";
                rows.Add(pick);
            }
            return rows;
        }

        /// <summary>Нажатие по строке окна «КД врагов»: мгновенно запускает кулдаун выбранной вражеской способности.</summary>
        private void OnCooldownRowClicked(string key)
        {
            try
            {
                if (string.IsNullOrEmpty(key)) return;
                if (key == "__pick__") { OnPickEnemyHeroes(); return; }
                int p = key.IndexOf('|');
                if (p <= 0 || p >= key.Length - 1) return;
                string hero = key.Substring(0, p).Trim();
                string ability = key.Substring(p + 1).Trim();
                EnemyVisionAbility info = EnemyVisionCatalog.FindByDisplay(ability);
                if (info == null) info = EnemyVisionCatalog.PrimaryForHero(hero);
                if (info == null) return;
                EnemyCooldownEntry e = new EnemyCooldownEntry();
                e.Hero = hero;
                e.Ability = info.Display;
                e.Cooldown = Math.Max(2, info.Cooldown);
                e.CastAtUtc = DateTime.UtcNow;
                e.Ultimate = e.Cooldown >= 45;
                _enemyCooldownEntries[hero + "|" + info.Display] = e;
                PushCoachEvent("Враг " + hero + " применил " + info.Display + " — КД примерно " + e.Cooldown + " сек.");
                UpdateCooldownPanel(LiveState());
            }
            catch { }
        }

        private string GetEnemyCooldownTip()
        {
            List<CooldownForm.CooldownRow> rows = new List<CooldownForm.CooldownRow>();
            foreach (CooldownForm.CooldownRow r in GetEnemyCooldownRows())
                if (r.Remaining > 0.05) rows.Add(r);
            if (rows.Count == 0) return "";
            List<string> parts = new List<string>();
            for (int i = 0; i < rows.Count && i < 2; i++)
                parts.Add(rows[i].Name + " — ≈" + ((int)Math.Ceiling(rows[i].Remaining)) + " сек");
            return "КД врагов: " + string.Join("; ", parts.ToArray()) + ".";
        }

        private string GetEnemyPanelEmptyText(GsiState st)
        {
            bool dota = SteamLocator.IsDotaRunning();
            bool inMatch = st != null && st.IsPlaying && st.ClockTime >= 0 && st.HeroId > 0 && !st.IsMenuState;
            if (!dota) return "Dota 2 не запущена";
            if (!inMatch)
            {
                if (st != null && IsDraftPregameState(st.GameState)) return "Определяю пик врагов…";
                return "Ожидание матча Dota 2";
            }
            if (_enemyPanelNames == null || _enemyPanelNames.Count == 0) return "Выбери врагов вручную";
            return "Нажми на строку при касте врага";
        }

        /// <summary>Ручной выбор врагов для окна КД (если драфт GSI не пришёл или нужно переопределить).</summary>
        private void OnPickEnemyHeroes()
        {
            try
            {
                using (EnemyPickerForm pf = new EnemyPickerForm(_settings != null ? _settings.EnemyManualHeroes : ""))
                {
                    if (pf.ShowDialog(this) == DialogResult.OK)
                    {
                        _settings.EnemyManualHeroes = pf.SelectedCsv;
                        _settings.Save();
                        UpdateCooldownPanel(LiveState());
                        SetFoot(_settings.EnemyManualHeroes.Length > 0
                            ? "Враги для окна КД выбраны вручную: " + _settings.EnemyManualHeroes.Replace(",", ", ")
                            : "Враги для окна КД снова берутся из драфта GSI");
                    }
                }
            }
            catch (Exception ex)
            {
                SetFoot("Не удалось открыть выбор врагов: " + ex.Message);
            }
        }
    }
}
