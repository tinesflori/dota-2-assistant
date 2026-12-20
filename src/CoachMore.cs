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
        // ============================ ВРАГИ ИЗ ДРАФТА, КОМПОНЕНТЫ ПРЕДМЕТОВ, ИИ-ВЗГЛЯД НА ЭКРАН ============================

        /// <summary>
        /// Вражеские герои из драфта (GSI). Dota 2 присылает блок draft обычно только во время драфта/стратегии,
        /// поэтому последние полученные составы запоминаются на матч и используются, когда draft в GSI уже пропал.
        /// </summary>
        private List<int> GetEnemyHeroIds(GsiState st)
        {
            List<int> res = new List<int>();
            if (st == null) return res;
            List<int> team2 = (st.DraftTeam2 != null && st.DraftTeam2.Count > 0) ? st.DraftTeam2 : _savedDraftTeam2;
            List<int> team3 = (st.DraftTeam3 != null && st.DraftTeam3.Count > 0) ? st.DraftTeam3 : _savedDraftTeam3;
            bool? iAmRadiant = null;
            if (st.TeamName == "radiant") iAmRadiant = true;
            else if (st.TeamName == "dire") iAmRadiant = false;
            else if (st.HeroId > 0)
            {
                if (team2 != null && team2.Contains(st.HeroId)) iAmRadiant = true;
                else if (team3 != null && team3.Contains(st.HeroId)) iAmRadiant = false;
            }
            List<int> src = null;
            if (iAmRadiant == true) src = team3;
            else if (iAmRadiant == false) src = team2;
            if (src != null)
            {
                foreach (int id in src)
                    if (id > 0 && id != st.HeroId && !res.Contains(id)) res.Add(id);
            }
            return res;
        }

        private void UpdateEnemiesFromGsi(GsiState st)
        {
            if (st != null)
            {
                bool hasDraft = (st.DraftTeam2 != null && st.DraftTeam2.Count > 0) || (st.DraftTeam3 != null && st.DraftTeam3.Count > 0);
                if (hasDraft)
                {
                    string mid = st.MatchId ?? "";
                    if (_savedDraftMatchId.Length > 0 && mid.Length > 0 && _savedDraftMatchId != mid)
                    {
                        _savedDraftTeam2.Clear();
                        _savedDraftTeam3.Clear();
                    }
                    if (mid.Length > 0) _savedDraftMatchId = mid;
                    if (st.DraftTeam2 != null && st.DraftTeam2.Count > 0) _savedDraftTeam2 = new List<int>(st.DraftTeam2);
                    if (st.DraftTeam3 != null && st.DraftTeam3.Count > 0) _savedDraftTeam3 = new List<int>(st.DraftTeam3);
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
            ScheduleOverlayAiRefresh(1);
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
            RefreshAfterOwnershipChange("Отмечено: " + bi.Name + " куплен — цель и совет ИИ обновлены");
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

        // ----- локальное определение состояния экрана -----

        private static string DetectScreenState(GsiState st)
        {
            if (st == null) return "нет данных GSI";
            string gs = st.GameState ?? "";
            if (gs == "DOTA_GAMERULES_STATE_HERO_SELECTION") return "выбор героя";
            if (gs == "DOTA_GAMERULES_STATE_STRATEGY_TIME") return "стадия стратегии (закуп и план)";
            if (gs == "DOTA_GAMERULES_STATE_WAIT_FOR_PLAYERS_TO_LOAD") return "загрузка матча";
            if (st.IsMainMenu) return "главное меню";
            if (st.IsPlaying && st.ClockTime >= 0)
            {
                bool alive = st.HeroAlive && !(st.HeroMaxHealth > 0 && st.HeroHealth <= 0);
                if (!alive) return "герой мёртв (экран смерти)";
                if (st.Paused) return "игра на паузе";
                return "идёт матч";
            }
            if (st.Activity == "spectating") return "наблюдение за матчем";
            return gs.Length > 0 ? gs.Replace("DOTA_GAMERULES_STATE_", "") : "не в игре";
        }

        // ----- ИИ-взгляд на экран -----

        private void OnScreenAiHotkey()
        {
            if (_overlay == null || !_overlay.Visible) ShowOverlay();
            AskScreenAi(false);
        }

        private void ScreenAutoAiTick(GsiState st)
        {
            if (st == null || !st.InGame) return;
            if (!_settings.ScreenAutoAi || !AiClient.IsConfigured(_settings)) return;
            if (!SteamLocator.IsDotaForeground()) return;
            if (_screenAiBusy || _busy || _enemyScanBusy || _overlayAiBusy || AiClient.IsBusy) return;
            if (!AiClient.AutoGapElapsed()) return;
            if ((DateTime.Now - _screenAiAskedAt).TotalSeconds < 30) return;
            if (SystemGuard.AutoPaused("ИИ-взгляд на экран")) return;
            AskScreenAi(true);
        }

        private void AskScreenAi(bool auto)
        {
            if (_screenAiBusy) return;
            if (auto && (_enemyScanBusy || _overlayAiBusy || AiClient.IsBusy || _busy)) return;
            if (!AiClient.IsConfigured(_settings))
            {
                if (!auto)
                {
                    _screenAiText = "ИИ не настроен — бесплатный ИИ: Ollama + gemma3:4b (см. настройки).";
                    TryUpdateOverlay(LiveState());
                }
                return;
            }
            _screenAiBusy = true;
            _screenAiAskedAt = DateTime.Now;
            if (!auto)
            {
                _screenAiText = "⏳ ИИ смотрит на экран...";
                TryUpdateOverlay(LiveState());
            }
            GsiState st = LiveState();
            string ctx = BuildContextText(st, true);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Посмотри на скриншот моего экрана в Dota 2 и коротко скажи: что сейчас происходит на экране (экран смерти / магазин / таблица счёта / драфт / идёт игра / меню / ошибка) и что мне делать дальше.");
            sb.AppendLine("Состояние по данным игры: " + DetectScreenState(st) + ".");
            if (!string.IsNullOrEmpty(ctx)) sb.AppendLine("Контекст игры: " + AiClient.Truncate(ctx, 1200));
            List<string> counters = GetEnemyCounterCategories();
            if (_enemyHeroIds != null && _enemyHeroIds.Count > 0)
            {
                List<string> names = new List<string>();
                foreach (int id in _enemyHeroIds) names.Add(OpenDota.HeroDisplayName(id));
                sb.AppendLine("Враги из драфта: " + string.Join(", ", names.ToArray()) + ".");
            }
            sb.AppendLine("Если на экране таблица счёта или магазин — назови ключевые предметы/героев и что с этим делать. Если экран смерти — что успеть сделать. Если идёт игра — что делать прямо сейчас.");
            sb.AppendLine("Не советуй покупать предметы, которые уже есть у игрока (в инвентаре или отмечены купленными), и не советуй вторые ботинки — только улучшение уже имеющейся обуви.");
            sb.AppendLine("Ответ: максимум 3 пункта, не длиннее 260 символов, без markdown-разметки — он показывается в маленьком оверлее.");
            string prompt = sb.ToString();
            AppSettings snapshot = _settings;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string result = null;
                string error = null;
                byte[] jpeg = null;
                try
                {
                    Bitmap bmp = AppServices.ScreenCapture.CaptureAll();
                    try { jpeg = AppServices.ScreenCapture.ToJpeg(bmp, auto ? 1280 : 1600, auto ? 75 : 80); }
                    finally { bmp.Dispose(); }
                }
                catch (Exception ex) { error = ex.Message; }
                if (error == null)
                {
                    try { result = AiClient.Chat(snapshot, prompt, jpeg); }
                    catch (Exception ex) { error = ex.Message; }
                }
                if (jpeg != null && !auto)
                {
                    try { File.WriteAllBytes(Path.Combine(AppPaths.ReportsDir, "screen_ai_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".jpg"), jpeg); } catch { }
                }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _screenAiBusy = false;
                        if (error != null)
                        {
                            if (!auto) _screenAiText = "⚠ ИИ-взгляд не ответил: " + AiClient.Truncate(error, 90);
                        }
                        else
                        {
                            string clean = CleanAiText(result).Trim();
                            _screenAiText = AiClient.Truncate(clean, 320);
                        }
                        TryUpdateOverlay(LiveState());
                    });
                }
                catch { _screenAiBusy = false; }
            });
        }
    }
}
