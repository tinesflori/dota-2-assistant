using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ ВРАГИ ИЗ ДРАФТА, КОМПОНЕНТЫ ПРЕДМЕТОВ ============================

        /// <summary>
        /// Делит драфт (текущий GSI или сохранённый) на союзников и врагов.
        /// Главный якорь — наш герой в одной из команд (защита от путаницы «свои = враги»),
        /// запасной — team_name: radiant → team2, dire → team3. Драфт хранится в каноническом виде
        /// (team2 = Radiant, team3 = Dire), поэтому смена стороны игрока не переворачивает команды.
        /// </summary>
        private void ResolveDraftSides(GsiState st, out List<int> allies, out List<int> enemies)
        {
            allies = new List<int>();
            enemies = new List<int>();
            if (st == null) return;
            List<int> team2 = (st.DraftTeam2 != null && st.DraftTeam2.Count > 0) ? st.DraftTeam2 : _savedDraftTeam2;
            List<int> team3 = (st.DraftTeam3 != null && st.DraftTeam3.Count > 0) ? st.DraftTeam3 : _savedDraftTeam3;
            if (team2 == null) team2 = new List<int>();
            if (team3 == null) team3 = new List<int>();
            int heroId = st.HeroId;
            if (team2.Count == 0 && team3.Count == 0)
            {
                if (heroId > 0) allies.Add(heroId);
                return;
            }
            List<int> own = null, opp = null;
            if (heroId > 0)
            {
                bool in2 = team2.Contains(heroId), in3 = team3.Contains(heroId);
                if (in2 && !in3) { own = team2; opp = team3; }
                else if (in3 && !in2) { own = team3; opp = team2; }
            }
            if (own == null)
            {
                if (st.TeamName == "radiant") { own = team2; opp = team3; }
                else if (st.TeamName == "dire") { own = team3; opp = team2; }
            }
            if (own == null)
            {
                if (heroId > 0) allies.Add(heroId);
                return;
            }
            foreach (int id in own) if (id > 0 && id != heroId && !allies.Contains(id)) allies.Add(id);
            foreach (int id in opp) if (id > 0 && id != heroId && !enemies.Contains(id)) enemies.Add(id);
            if (heroId > 0 && !allies.Contains(heroId)) allies.Insert(0, heroId);
        }

        /// <summary>Вражеские герои из драфта (GSI/экран).</summary>
        private List<int> GetEnemyHeroIds(GsiState st)
        {
            List<int> allies, enemies;
            ResolveDraftSides(st, out allies, out enemies);
            return enemies;
        }

        private void UpdateEnemiesFromGsi(GsiState st)
        {
            if (st != null)
            {
                bool hasDraft = (st.DraftTeam2 != null && st.DraftTeam2.Count > 0) || (st.DraftTeam3 != null && st.DraftTeam3.Count > 0);
                if (hasDraft)
                {
                    string mid = st.MatchId ?? "";
                    if (mid == "0") mid = "";
                    string savedMid = _savedDraftMatchId ?? "";
                    if (savedMid == "0") savedMid = "";
                    // GSI-драфт другого (прошлого) матча — забываем старые команды перед записью новых.
                    if (savedMid.Length > 0 && savedMid != mid)
                    {
                        _savedDraftTeam2.Clear();
                        _savedDraftTeam3.Clear();
                        _savedDraftOwnHero = 0;
                        _savedDraftMyTeam = "";
                        _savedDraftMatchId = "";
                    }
                    if (mid.Length > 0) _savedDraftMatchId = mid;
                    if (st.DraftTeam2 != null && st.DraftTeam2.Count > 0) _savedDraftTeam2 = new List<int>(st.DraftTeam2);
                    if (st.DraftTeam3 != null && st.DraftTeam3.Count > 0) _savedDraftTeam3 = new List<int>(st.DraftTeam3);
                    if (st.HeroId > 0) _savedDraftOwnHero = st.HeroId;
                    if (st.TeamName == "radiant" || st.TeamName == "dire") _savedDraftMyTeam = st.TeamName;
                    _savedDraftAtUtc = DateTime.UtcNow;
                }
            }
            List<int> ids = GetEnemyHeroIds(st);
            bool changed = ids.Count != _enemyHeroIds.Count;
            if (!changed)
            {
                for (int i = 0; i < ids.Count; i++) if (ids[i] != _enemyHeroIds[i]) { changed = true; break; }
            }
            if (!changed) return;
            _enemyHeroIds = ids;
            _matchups = new Dictionary<int, double>();
            _matchupsHeroId = 0;
            try { UpdateCounterItemsText(); } catch { }
            if (ids.Count > 0 && st != null && st.HeroId > 0) LoadMatchupsAsync(st.HeroId);
        }

        private void LoadMatchupsAsync(int heroId)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err;
                Dictionary<int, double> m = OpenDota.GetHeroMatchups(heroId, out err);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (_lastGsiHeroId != heroId && _buildHeroId != heroId) return;
                        _matchups = m ?? new Dictionary<int, double>();
                        _matchupsHeroId = heroId;
                        GsiState cur = LiveState();
                        UpdateAdviceContext(cur);
                        if (_overlay != null && _overlay.Visible) TryUpdateOverlay(cur);
                    });
                }
                catch { }
            });
        }

        private static string ShortCounterName(string cat)
        {
            switch (cat)
            {
                case "magic": return "BKB/Pipe от магии";
                case "invis": return "детект (Sentry/Dust/Gem)";
                case "phys": return "броня / Ghost Scepter / Halberd";
                case "heal": return "Vessel / Skadi против хила";
                case "illusions": return "Mjollnir / Battle Fury";
                case "summons": return "Crimson / Mjollnir / BF";
                case "evasion": return "MKB / Bloodthorn";
                case "mobility": return "Orchid / Abyssal / Atos";
                case "burst": return "BKB / Aeon Disk";
                default: return "";
            }
        }

        /// <summary>Враги из драфта (GSI) + винрейт героя против них (OpenDota) + короткие контр-меры.</summary>
        private string EnemiesLine(int heroId)
        {
            if (_enemyHeroIds == null || _enemyHeroIds.Count == 0) return "";
            List<string> names = new List<string>();
            foreach (int id in _enemyHeroIds)
            {
                string part = OpenDota.HeroDisplayName(id);
                double pct;
                if (_matchupsHeroId == heroId && _matchups.TryGetValue(id, out pct)) part += " (" + ((int)Math.Round(pct)) + "%)";
                names.Add(part);
            }
            string s = "Враги (из драфта): " + string.Join(", ", names.ToArray());
            string counters = EnemyCountersShort();
            if (counters.Length > 0) s += " · Контр-меры: " + counters;
            return s;
        }

        private string EnemyCountersShort()
        {
            List<string> cats = GetEnemyCounterCategories();
            List<string> parts = new List<string>();
            foreach (string c in cats)
            {
                string s = ShortCounterName(c);
                if (s.Length > 0 && !parts.Contains(s)) parts.Add(s);
                if (parts.Count >= 3) break;
            }
            return string.Join("; ", parts.ToArray());
        }

        private List<string> GetEnemyCounterCategories()
        {
            List<string> res = new List<string>();
            if (_enemyHeroIds == null) return res;
            foreach (int id in _enemyHeroIds)
            {
                string name = (OpenDota.HeroDisplayName(id) ?? "").ToLowerInvariant();
                if (name.Length == 0 || name.StartsWith("герой #")) continue;
                foreach (string[] group in HeroAliasGroups)
                {
                    string cat = group[0];
                    for (int i = 1; i < group.Length; i++)
                    {
                        string alias = group[i].ToLowerInvariant();
                        if (name.IndexOf(alias, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (!res.Contains(cat)) res.Add(cat);
                            break;
                        }
                    }
                }
            }
            return res;
        }

        // ----- компоненты предметов -----

        /// <summary>
        /// Разбирает следующий предмет на компоненты: что уже есть в инвентаре, а что докупить.
        /// missingLeaves — список базовых предметов, которые нужно купить.
        /// </summary>
        private string BuildComponentsText(GsiState st, BuildItem nextItem, out List<ItemInfo> missingLeaves)
        {
            missingLeaves = new List<ItemInfo>();
            if (st == null || nextItem == null) return "";
            ItemInfo root = OpenDota.FindItem(nextItem.ItemId);
            if (root == null || root.Components == null || root.Components.Length == 0) return "";
            Dictionary<int, int> owned = new Dictionary<int, int>();
            foreach (GsiItem it in st.Items)
            {
                int c;
                owned.TryGetValue(it.Id, out c);
                owned[it.Id] = c + 1;
            }
            foreach (int mid in _manualOwned)
            {
                int c;
                owned.TryGetValue(mid, out c);
                owned[mid] = c + 1;
            }
            int ro;
            if (owned.TryGetValue(root.Id, out ro) && ro > 0) return "";
            Dictionary<int, int> need = new Dictionary<int, int>();
            List<string> have = new List<string>();
            CollectLeaves(root, owned, need, have, 0);
            if (need.Count == 0 && have.Count == 0) return "";
            StringBuilder sb = new StringBuilder();
            sb.Append("Компоненты " + root.Name + ": ");
            bool first = true;
            int total = 0;
            foreach (KeyValuePair<int, int> kv in need)
            {
                ItemInfo ci = OpenDota.FindItem(kv.Key);
                if (ci == null) continue;
                if (!first) sb.Append(" · ");
                sb.Append(ci.Name + (kv.Value > 1 ? " x" + kv.Value : "") + " (" + ci.Cost + ")");
                total += ci.Cost * kv.Value;
                missingLeaves.Add(ci);
                first = false;
            }
            if (!first) sb.Append(" — докупить на " + total + " зол.");
            else sb.Append("всё уже есть — собирай предмет!");
            if (have.Count > 0) sb.Append(" · уже есть: " + string.Join(", ", have.ToArray()));
            return sb.ToString();
        }

        private void CollectLeaves(ItemInfo item, Dictionary<int, int> owned, Dictionary<int, int> need, List<string> have, int depth)
        {
            if (item == null) return;
            int c;
            if (owned.TryGetValue(item.Id, out c) && c > 0)
            {
                owned[item.Id] = c - 1;
                if (depth > 0 && !have.Contains(item.Name)) have.Add(item.Name);
                return;
            }
            if (item.Components != null && item.Components.Length > 0)
            {
                foreach (string k in item.Components)
                {
                    ItemInfo sub = OpenDota.FindItemByKey(k);
                    if (sub != null) CollectLeaves(sub, owned, need, have, depth + 1);
                }
            }
            else
            {
                int n;
                need.TryGetValue(item.Id, out n);
                need[item.Id] = n + 1;
            }
        }

        // ----- «Я купил предмет»: ручная отметка и учёт улучшений -----

        private static bool ItemContainsComponent(int rootItemId, int compId, int depth)
        {
            if (depth > 6) return false;
            ItemInfo root = OpenDota.FindItem(rootItemId);
            if (root == null || root.Components == null || root.Components.Length == 0) return false;
            foreach (string k in root.Components)
            {
                ItemInfo sub = OpenDota.FindItemByKey(k);
                if (sub == null) continue;
                if (sub.Id == compId) return true;
                if (ItemContainsComponent(sub.Id, compId, depth + 1)) return true;
            }
            return false;
        }

        /// <summary>
        /// Считается ли предмет «уже купленным»: он в инвентаре/рюкзаке/тайнике, отмечен вручную
        /// или входит в состав уже собранного улучшенного предмета (например, Boots of Speed при собранных Power Treads).
        /// </summary>
        private static int GetBootLineByItemId(int itemId)
        {
            try
            {
                ItemInfo info = OpenDota.FindItem(itemId);
                if (info != null) return OpenDota.BootLineKey(info.Key);
            }
            catch { }
            return 0;
        }

        private bool IsItemOwnedEx(HashSet<int> ownedIds, int itemId)
        {
            if (ownedIds != null && ownedIds.Contains(itemId)) return true;
            if (_manualOwned.Contains(itemId)) return true;
            // правило ботинок: одновременно может быть только одна линия обуви
            int itemLine = GetBootLineByItemId(itemId);
            if (itemLine >= 1)
            {
                if (ownedIds != null)
                {
                    foreach (int oid in ownedIds)
                    {
                        int ol = GetBootLineByItemId(oid);
                        if (ol >= 2 && (itemLine == 1 || ol != itemLine)) return true;
                    }
                }
                foreach (int mid in _manualOwned)
                {
                    int ol = GetBootLineByItemId(mid);
                    if (ol >= 2 && (itemLine == 1 || ol != itemLine)) return true;
                }
            }
            if (ownedIds != null)
            {
                foreach (int oid in ownedIds)
                    if (ItemContainsComponent(oid, itemId, 0)) return true;
            }
            foreach (int mid in _manualOwned)
                if (ItemContainsComponent(mid, itemId, 0)) return true;
            return false;
        }

        /// <summary>Если предмет — ботинки другой линии, возвращает название уже имеющейся обуви (для подсказки «уже: …»).</summary>
        private string GetConflictingBootName(HashSet<int> ownedIds, int itemId)
        {
            int itemLine = GetBootLineByItemId(itemId);
            if (itemLine < 1) return null;
            HashSet<int> all = CurrentOwnedSet(null);
            if (ownedIds != null) foreach (int id in ownedIds) all.Add(id);
            foreach (int oid in all)
            {
                if (oid == itemId) continue;
                int ol = GetBootLineByItemId(oid);
                if (ol >= 2 && (itemLine == 1 || ol != itemLine))
                {
                    ItemInfo info = OpenDota.FindItem(oid);
                    return info != null && !string.IsNullOrEmpty(info.Name) ? info.Name : ("предмет #" + oid);
                }
            }
            return null;
        }

        private HashSet<int> CurrentOwnedSet(GsiState st)
        {
            HashSet<int> owned = new HashSet<int>();
            if (st != null) foreach (GsiItem it in st.Items) owned.Add(it.Id);
            foreach (int mid in _manualOwned) owned.Add(mid);
            return owned;
        }

        private BuildItem SelectedBuildRow()
        {
            if (lvBuild == null || lvBuild.SelectedItems.Count == 0) return null;
            return lvBuild.SelectedItems[0].Tag as BuildItem;
        }

        private void RefreshAfterOwnershipChange(string footText)
        {
            GsiState st = LiveState();
            try { UpdateBuildOwnership(st); } catch { }
            try { UpdateFarmAdvice(st); } catch { }
            try { UpdateAdviceContext(st); } catch { }
            if (_overlay != null && _overlay.Visible) TryUpdateOverlay(st);
            if (footText != null) SetFoot(footText);
        }

        /// <summary>Кнопка «Я купил предмет»: вручную отметить выбранный в списке билда предмет как купленный.</summary>
        private void OnMarkBoughtClick()
        {
            BuildItem bi = SelectedBuildRow();
            if (bi == null)
            {
                MessageBox.Show(this, "Выбери предмет в таблице билда (кликни по строке) и нажми «✅ Я купил предмет» — программа перестанет его советовать и сразу покажет следующую цель.", "Я купил предмет", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _manualOwned.Add(bi.ItemId);
            RefreshAfterOwnershipChange("Отмечено: " + bi.Name + " куплен — цель и подсказки обновлены");
        }

        /// <summary>Снять ручную отметку «куплено» с выбранного предмета.</summary>
        private void OnUnmarkBoughtClick()
        {
            BuildItem bi = SelectedBuildRow();
            if (bi == null)
            {
                MessageBox.Show(this, "Выбери предмет в таблице билда, с которого нужно снять отметку.", "Снять отметку", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (_manualOwned.Remove(bi.ItemId))
                RefreshAfterOwnershipChange("Отметка снята: " + bi.Name);
            else
                SetFoot("«" + bi.Name + "» не был отмечен вручную");
        }

    }
}
