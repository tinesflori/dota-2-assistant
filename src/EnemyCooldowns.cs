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

    /// <summary>Результат распознавания применения вражеской способности на скриншоте.</summary>
    public class EnemyCastInfo
    {
        public string EnemyHero = "";
        public string Ability = "";
        public int CooldownSeconds;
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

    /// <summary>Разбор ответа локальной vision-модели о применении вражеской способности обзора.</summary>
    public static class EnemyCooldownParser
    {
        private static string Normalize(string s)
        {
            if (s == null) return "";
            return Regex.Replace(s.Trim().ToLowerInvariant(), "\\s+", " ");
        }

        private static string MatchEnemy(string rawHero, List<string> enemyNames)
        {
            string raw = (rawHero ?? "").Trim().Trim('"', '\'', '.', '-', ' ');
            if (enemyNames == null || enemyNames.Count == 0) return raw;
            if (raw.Length == 0) return "";
            string r = Normalize(raw);
            foreach (string e in enemyNames)
            {
                if (string.IsNullOrEmpty(e)) continue;
                string n = Normalize(e);
                if (n.Length == 0) continue;
                if (r == n || r.IndexOf(n, StringComparison.Ordinal) >= 0 || n.IndexOf(r, StringComparison.Ordinal) >= 0) return e;
            }
            return "";
        }

        private static void AddCast(List<EnemyCastInfo> res, string heroRaw, string abilityRaw, List<string> enemyNames)
        {
            EnemyVisionAbility ab;
            if (!EnemyVisionCatalog.TryMatch(abilityRaw, out ab)) return;
            bool hasHero = !string.IsNullOrWhiteSpace(heroRaw);
            string enemy = hasHero ? MatchEnemy(heroRaw, enemyNames) : "";
            if (enemy.Length == 0 && !hasHero) enemy = MatchEnemy(ab.OwnerHero, enemyNames);
            if (enemy.Length == 0)
            {
                // если список врагов неизвестен — берём героя из ответа или владельца способности
                if (enemyNames == null || enemyNames.Count == 0)
                    enemy = hasHero ? heroRaw.Trim() : ab.OwnerHero;
                else
                    return;
            }
            foreach (EnemyCastInfo c in res)
                if (string.Equals(c.EnemyHero, enemy, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(c.Ability, ab.Display, StringComparison.OrdinalIgnoreCase)) return;
            EnemyCastInfo info = new EnemyCastInfo();
            info.EnemyHero = enemy;
            info.Ability = ab.Display;
            info.CooldownSeconds = ab.Cooldown;
            res.Add(info);
        }

        /// <summary>
        /// Разбирает ответ модели вида «CAST: Bounty Hunter | Track» (несколько строк) или NONE.
        /// enemyNames — список вражеских героев из драфта (если известен); чужие/союзные герои игнорируются.
        /// </summary>
        public static List<EnemyCastInfo> Parse(string response, List<string> enemyNames)
        {
            List<EnemyCastInfo> res = new List<EnemyCastInfo>();
            if (string.IsNullOrWhiteSpace(response)) return res;
            string text = response.Trim();
            if (text.StartsWith("NONE", StringComparison.OrdinalIgnoreCase)) return res;
            MatchCollection ms = Regex.Matches(text, @"CAST\s*:\s*([^|\r\n]+?)\s*\|\s*([^\r\n]+)", RegexOptions.IgnoreCase);
            foreach (Match m in ms)
            {
                string heroRaw = m.Groups[1].Value.Trim();
                string abRaw = m.Groups[2].Value.Trim();
                // обрезаем возможные хвосты после способности (скобки, пояснения)
                int cut = abRaw.IndexOfAny(new char[] { '(', '[', '—', ';' });
                if (cut > 0) abRaw = abRaw.Substring(0, cut).Trim();
                AddCast(res, heroRaw, abRaw, enemyNames);
            }
            if (ms.Count == 0)
            {
                // мягкий разбор: модель назвала способность без формата CAST
                string lower = text.ToLowerInvariant();
                foreach (EnemyVisionAbility ab in EnemyVisionCatalog.All)
                {
                    string disp = ab.Display.ToLowerInvariant();
                    bool mentioned = lower.IndexOf(disp, StringComparison.Ordinal) >= 0;
                    if (!mentioned)
                    {
                        foreach (string al in ab.Aliases)
                            if (al.Length >= 4 && lower.IndexOf(al, StringComparison.Ordinal) >= 0) { mentioned = true; break; }
                    }
                    if (!mentioned) continue;
                    string enemy = MatchEnemy(ab.OwnerHero, enemyNames);
                    if (enemy.Length == 0) continue;
                    AddCast(res, enemy, ab.Display, enemyNames);
                }
            }
            return res;
        }
    }

    public partial class MainForm
    {
        // ============================ КД СПОСОБНОСТЕЙ ВРАГОВ (ПО ЭКРАНУ / ЛОКАЛЬНЫЙ ИИ) ============================

        private class EnemyCooldownEntry
        {
            public string Hero = "";
            public string Ability = "";
            public int Cooldown;
            public DateTime CastAtUtc;
            public bool Ultimate;
        }

        private readonly Dictionary<string, EnemyCooldownEntry> _enemyCooldownEntries = new Dictionary<string, EnemyCooldownEntry>();
        private bool _enemyScanBusy = false;
        private DateTime _enemyScanLastStart = DateTime.MinValue;
        private DateTime _enemyScanLastDone = DateTime.MinValue;
        private string _enemyScanError = "";
        private int _enemyScanEpoch = 0;

        private void ResetEnemyCooldownTracker()
        {
            _enemyCooldownEntries.Clear();
            _enemyScanError = "";
            _enemyScanEpoch++;
            _enemyScanBusy = false;
            _enemyScanLastStart = DateTime.MinValue;
        }

        private string BuildEnemyScanPrompt(List<string> enemyNames)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Ты — анализатор скриншота Dota 2. Определи, применил ли ВРАЖЕСКИЙ герой прямо сейчас способность обзора/вижена (vision/reveal).");
            sb.AppendLine("Примеры таких способностей: Track (Bounty Hunter), Amplify Damage / Corrosive Haze (Slardar), Thundergod's Wrath (Zeus), Haunt (Spectre), Psionic Trap (Templar Assassin), Firefly (Batrider), Arctic Burn (Winter Wyvern), Wave of Terror (Vengeful Spirit), Rocket Flare (Clockwerk), Illusory Orb (Puck), Spark Wraith (Arc Warden), Plague Ward (Venomancer), Shrapnel (Sniper), Illuminate (Keeper of the Light), Ice Blast (Ancient Apparition), Thunder Strike (Disruptor), Call of the Wild / Wild Axes (Beastmaster), Wrath of Nature (Nature's Prophet), Spin Web (Broodmother), Serpent Ward (Shadow Shaman), Dark Ascension (Night Stalker), Eyes in the Forest (Treant Protector), Proximity Mines / Remote Mines (Techies).");
            if (enemyNames != null && enemyNames.Count > 0)
                sb.AppendLine("Враги в этом матче: " + string.Join(", ", enemyNames.ToArray()) + ". Если способность применил НЕ враг из этого списка (союзник или сам игрок) — ответь NONE.");
            else
                sb.AppendLine("Список врагов неизвестен — ориентируйся по экрану: способность должен применить вражеский герой (не твой герой и не союзник).");
            sb.AppendLine("Если на экране явно видно применение такой способности врагом — ответь ОДНОЙ строкой строго в формате:");
            sb.AppendLine("CAST: <Enemy Hero> | <Ability>");
            sb.AppendLine("Если применения не видно или ты не уверен — ответь строго: NONE");
            sb.AppendLine("Без пояснений и markdown.");
            return sb.ToString();
        }

        /// <summary>Запускает фоновое сканирование экрана локальным ИИ (не чаще раза в ~12 сек), если идёт матч Dota 2.</summary>
        private void EnemyScanTick(GsiState st)
        {
            if (_settings == null || !_settings.EnemyCooldownPanelEnabled || !_settings.EnemyAiScanEnabled) return;
            if (_enemyScanBusy) return;
            if (_busy || _screenAiBusy) return;
            if (!SteamLocator.IsDotaRunning()) return;
            if (st != null && (!st.IsPlaying || st.IsMenuState || st.ClockTime < 0)) return;
            if (!AiClient.IsConfigured(_settings)) return;
            if ((DateTime.Now - _enemyScanLastStart).TotalSeconds < 12) return;

            List<int> ids = new List<int>();
            if (st != null)
            {
                HashSet<int> seen = new HashSet<int>();
                foreach (int id in GetEnemyHeroIds(st)) if (id > 0 && seen.Add(id)) ids.Add(id);
            }
            if (ids.Count == 0 && _enemyHeroIds != null)
            {
                HashSet<int> seen = new HashSet<int>();
                foreach (int id in _enemyHeroIds) if (id > 0 && seen.Add(id)) ids.Add(id);
            }
            List<string> enemyNames = new List<string>();
            foreach (int id in ids)
            {
                string n = OpenDota.HeroDisplayName(id);
                if (!string.IsNullOrEmpty(n) && !n.StartsWith("Герой #") && !enemyNames.Contains(n)) enemyNames.Add(n);
            }

            _enemyScanBusy = true;
            _enemyScanLastStart = DateTime.Now;
            int epoch = ++_enemyScanEpoch;
            string prompt = BuildEnemyScanPrompt(enemyNames);
            AppSettings snapshot = _settings;
            List<string> namesSnapshot = new List<string>(enemyNames);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string result = null;
                string error = null;
                byte[] jpeg = null;
                try
                {
                    Bitmap bmp = ScreenCapture.CaptureAll();
                    try { jpeg = ScreenCapture.ToJpeg(bmp, 1280, 75); }
                    finally { bmp.Dispose(); }
                }
                catch (Exception ex) { error = ex.Message; }
                if (error == null)
                {
                    try { result = AiClient.Chat(snapshot, prompt, jpeg); }
                    catch (Exception ex) { error = ex.Message; }
                }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        OnEnemyScanDone(epoch, result, error, namesSnapshot);
                    });
                }
                catch { }
            });
        }

        private void OnEnemyScanDone(int epoch, string result, string error, List<string> enemyNames)
        {
            _enemyScanBusy = false;
            _enemyScanLastDone = DateTime.Now;
            if (epoch != _enemyScanEpoch) return;
            if (error != null)
            {
                _enemyScanError = error ?? "";
                UpdateCooldownPanel(LiveState());
                return;
            }
            _enemyScanError = "";
            try
            {
                List<EnemyCastInfo> casts = EnemyCooldownParser.Parse(result, enemyNames);
                if (casts.Count > 0) ApplyEnemyCasts(casts);
            }
            catch { }
            try { UpdateCooldownPanel(LiveState()); } catch { }
        }

        /// <summary>Применяет распознанные вражеские касты: ставит КД, озвучивает и обновляет отдельное окно.</summary>
        private void ApplyEnemyCasts(List<EnemyCastInfo> casts)
        {
            if (casts == null || casts.Count == 0) return;
            DateTime now = DateTime.UtcNow;
            int announced = 0;
            foreach (EnemyCastInfo c in casts)
            {
                if (c == null || string.IsNullOrEmpty(c.EnemyHero) || string.IsNullOrEmpty(c.Ability)) continue;
                string key = c.EnemyHero + "|" + c.Ability;
                EnemyCooldownEntry e = new EnemyCooldownEntry();
                e.Hero = c.EnemyHero;
                e.Ability = c.Ability;
                e.Cooldown = Math.Max(2, c.CooldownSeconds);
                e.CastAtUtc = now;
                e.Ultimate = e.Cooldown >= 45;
                _enemyCooldownEntries[key] = e;
                if (announced < 2)
                {
                    PushCoachEvent("Враг " + e.Hero + " применил " + e.Ability + " — КД примерно " + e.Cooldown + " сек.");
                    announced++;
                }
            }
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
            // Готовые вижн-способности врагов из драфта: видны сразу, клик по строке = враг применил (без задержки и без ИИ).
            if (_enemyHeroIds != null && _enemyHeroIds.Count > 0)
            {
                HashSet<string> seenHeroes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (int id in _enemyHeroIds)
                {
                    if (id <= 0) continue;
                    string hero = OpenDota.HeroDisplayName(id);
                    if (string.IsNullOrEmpty(hero) || hero.StartsWith("Герой #")) continue;
                    if (!seenHeroes.Add(hero)) continue;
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
            return rows;
        }

        /// <summary>Нажатие по строке окна «КД врагов»: мгновенно запускает кулдаун выбранной вражеской способности.</summary>
        private void OnCooldownRowClicked(string key)
        {
            try
            {
                if (string.IsNullOrEmpty(key)) return;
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
                _enemyScanError = "";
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
            if (!inMatch) return "Ожидание матча Dota 2";
            bool hasEnemyVision = false;
            if (_enemyHeroIds != null)
            {
                foreach (int id in _enemyHeroIds)
                {
                    if (id <= 0) continue;
                    string hero = OpenDota.HeroDisplayName(id);
                    if (EnemyVisionCatalog.PrimaryForHero(hero) != null) { hasEnemyVision = true; break; }
                }
            }
            if (!hasEnemyVision) return "Ожидание драфта врагов";
            if (_settings.EnemyAiScanEnabled)
            {
                if (!AiClient.IsConfigured(_settings)) return "Нужен ИИ (Ollama) или ручной клик";
                if (_enemyScanBusy) return "Сканирую экран…";
                if (!string.IsNullOrEmpty(_enemyScanError)) return "ИИ: " + AiClient.Truncate(_enemyScanError, 24);
            }
            return "Нажми на строку при касте врага";
        }
    }
}
