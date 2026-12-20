using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ ТРЕНЕР: СОБЫТИЯ, ТАЙМЕРЫ, АВТОРАЗБОР ПОСЛЕ МАТЧА ============================

        private HashSet<string> _announced = new HashSet<string>();
        private readonly HashSet<int> _seenStartItems = new HashSet<int>(); // стартовые предметы, которые уже были в инвентаре
        private string _lastEventText = "";
        private DateTime _lastEventAt = DateTime.MinValue;
        private bool _wasAlive = true;

        private bool _wasInMatch = false;
        private string _pendingMatchId = "";
        private string _pendingAccountId = "";
        private DateTime _pendingPostMatchAt = DateTime.MinValue;
        private int _pendingPostMatchTries = 0;
        private bool _postMatchBusy = false;

        private void ResetCoachForNewMatch()
        {
            _announced.Clear();
            _manualOwned.Clear();
            _seenStartItems.Clear();
            _lastEventText = "";
            _lastEventAt = DateTime.MinValue;
            _wasAlive = true;
            _enemyHeroIds.Clear();
            _matchups.Clear();
            _matchupsHeroId = 0;
            ResetSituationalReminders();
            ResetVisionAbilityTracking();
            ResetEnemyCooldownTracker();
            ResetMinimapTracking();
        }

        /// <summary>Название предмета для интерфейса: у стартовых предметов с количеством — «Iron Branch ×2».</summary>
        private static string BuildItemLabel(BuildItem bi)
        {
            if (bi == null) return "";
            if (bi.PhaseOrder == 0 && bi.Count > 1) return bi.Name + " ×" + bi.Count;
            return bi.Name;
        }

        /// <summary>
        /// Текст для оверлея, когда сейчас идёт стартовый закуп: весь старт-бай героя + что осталось купить.
        /// Возвращает false, если следующая цель — не стартовый предмет.
        /// </summary>
        private bool TryBuildStartBuyOverlay(List<BuildItem> upcoming, out string nextText, out string compText, out string itemName, out string iconKey)
        {
            nextText = ""; compText = ""; itemName = ""; iconKey = "";
            BuildItem nextItem = upcoming != null && upcoming.Count > 0 ? upcoming[0] : null;
            if (nextItem == null || nextItem.PhaseOrder != 0) return false;
            List<BuildItem> startAll = new List<BuildItem>();
            List<BuildItem> startMissing = new List<BuildItem>();
            foreach (BuildItem bi in _buildItems) if (bi != null && bi.PhaseOrder == 0) startAll.Add(bi);
            foreach (BuildItem bi in upcoming) if (bi != null && bi.PhaseOrder == 0) startMissing.Add(bi);
            int totalCost = 0;
            List<string> allNames = new List<string>();
            foreach (BuildItem bi in startAll)
            {
                totalCost += Math.Max(0, bi.Cost) * Math.Max(1, bi.Count);
                allNames.Add(BuildItemLabel(bi));
            }
            int missCost = 0;
            List<string> missNames = new List<string>();
            List<string> missParts = new List<string>();
            foreach (BuildItem bi in startMissing)
            {
                int lineCost = Math.Max(0, bi.Cost) * Math.Max(1, bi.Count);
                missCost += lineCost;
                missNames.Add(BuildItemLabel(bi));
                missParts.Add(BuildItemLabel(bi) + " (" + lineCost + ")");
            }
            nextText = "🎒 Старт-бай: " + string.Join(", ", allNames.ToArray()) + " (" + totalCost + " зол.)";
            if (missNames.Count > 0)
            {
                if (startMissing.Count >= startAll.Count)
                    nextText += "\r\nКупить: всё по списку";
                else
                    nextText += "\r\nКупить: " + string.Join(", ", missNames.ToArray()) + " (" + missCost + " зол.)";
            }
            compText = "Стартовый закуп по билду · докупить: " + string.Join(" · ", missParts.ToArray()) + " — " + missCost + " зол.";
            itemName = BuildItemLabel(nextItem);
            iconKey = nextItem.Key ?? "";
            return true;
        }

        /// <summary>Все недостающие предметы по билду в порядке приоритета (первый — следующая цель, далее — «Далее: …»).</summary>
        private List<BuildItem> GetMissingBuildCandidates(GsiState st)
        {
            List<BuildItem> cand = new List<BuildItem>();
            if (st == null || st.HeroId <= 0 || st.HeroId != _buildHeroId || _buildItems.Count == 0) return cand;
            HashSet<int> owned = CurrentOwnedSet(st);
            // Стартовый закуп (фаза 0) — в начале матча (первые ~3 минуты), пока предметы старта не куплены
            // (или пока не куплен первый предмет ранней игры). Расходники после использования считаются «бывшими в деле».
            bool hasStart = false;
            foreach (BuildItem bi in _buildItems) if (bi.PhaseOrder == 0) { hasStart = true; break; }
            if (hasStart && st.ClockTime >= 0 && st.ClockTime < OpenDota.StartPhaseSeconds)
            {
                List<BuildItem> startMissing = new List<BuildItem>();
                HashSet<int> startIds = new HashSet<int>();
                bool earlyOwned = false;
                foreach (BuildItem bi in _buildItems)
                {
                    if (bi.PhaseOrder == 0)
                    {
                        bool have = IsItemOwnedEx(owned, bi.ItemId) || _manualOwned.Contains(bi.ItemId);
                        if (have) _seenStartItems.Add(bi.ItemId);
                        if (have || _seenStartItems.Contains(bi.ItemId)) continue;
                        if (!startIds.Add(bi.ItemId)) continue;
                        startMissing.Add(bi);
                    }
                    else if (bi.PhaseOrder == 1 && IsItemOwnedEx(owned, bi.ItemId)) earlyOwned = true;
                }
                if (startMissing.Count > 0 && !earlyOwned) return startMissing;
            }
            int curOrder = st.ClockTime < 8 * 60 ? 1 : (st.ClockTime < 22 * 60 ? 2 : 3);
            Dictionary<BuildItem, int> order = new Dictionary<BuildItem, int>();
            int idx = 0;
            foreach (BuildItem bi in _buildItems)
            {
                int my = idx++;
                if (bi.PhaseOrder == 0 || IsItemOwnedEx(owned, bi.ItemId)) continue;
                bool dup = false;
                foreach (BuildItem x in cand) if (x.ItemId == bi.ItemId) { dup = true; break; }
                if (dup) continue;
                cand.Add(bi);
                order[bi] = my;
            }
            if (cand.Count == 0) return cand;
            cand.Sort(delegate(BuildItem a, BuildItem b)
            {
                int pa = a.PhaseOrder <= curOrder ? 0 : 1;
                int pb = b.PhaseOrder <= curOrder ? 0 : 1;
                if (pa != pb) return pa.CompareTo(pb);
                if (a.PhaseOrder != b.PhaseOrder) return a.PhaseOrder.CompareTo(b.PhaseOrder);
                return order[a].CompareTo(order[b]);
            });
            return cand;
        }

        /// <summary>Следующий недостающий предмет по билду (с учётом текущей фазы игры).</summary>
        private BuildItem FindNextBuildItem(GsiState st)
        {
            List<BuildItem> cand = GetMissingBuildCandidates(st);
            return cand.Count > 0 ? cand[0] : null;
        }

        /// <summary>Таймеры и события матча: руны, нейтральный предмет, смерть, «хватает золота на предмет».</summary>
        private void EvaluateCoachEvents(GsiState st)
        {
            if (st == null || !st.IsPlaying || st.ClockTime < 0 || st.HeroId <= 0) return;
            int clock = st.ClockTime;

            // Ситуативные напоминания: нет ТП; где фармить; ты один (до базовых событий, чтобы руны/нейтральный предмет имели приоритет в строке события)
            bool aliveNow = st.HeroAlive && !(st.HeroMaxHealth > 0 && st.HeroHealth <= 0);
            try { EvaluateSituationalReminders(st, aliveNow, clock); } catch { }

            // Руны: каждый чётный минутный таймер (2:00, 4:00, ...), напоминание за 30 секунд
            for (int m = 2; m <= 90; m += 2)
            {
                int t = m * 60;
                if (clock >= t - 30 && clock < t - 5)
                {
                    if (_announced.Add("rune_" + m))
                    {
                        if (m >= 6) PushCoachEvent("Скоро руна на " + m + ":00 (через " + (t - clock) + " сек) — займи позицию или поставь вард");
                        else PushCoachEvent("Скоро руна на " + m + ":00 (через " + (t - clock) + " сек)");
                    }
                    break;
                }
            }

            // Нейтральный предмет: 7:00, 17:00, 27:00, 37:00, ...
            int[] neutral = new int[] { 7, 17, 27, 37, 47, 57, 67 };
            foreach (int m in neutral)
            {
                int t = m * 60;
                if (clock >= t && clock < t + 20)
                {
                    if (_announced.Add("neutral_" + m))
                        PushCoachEvent("Нейтральный предмет на " + m + ":00 — не забудь выбрать в тайнике");
                    break;
                }
            }

            // Смерть героя
            bool alive = st.HeroAlive && !(st.HeroMaxHealth > 0 && st.HeroHealth <= 0);
            if (!alive && _wasAlive)
            {
                if (st.RespawnSeconds > 0)
                    PushCoachEvent("Ты погиб. Возрождение примерно через " + st.RespawnSeconds + " сек. Посмотри карту и закажи предметы.");
                else
                    PushCoachEvent("Ты погиб. Посмотри карту, закажи предметы через курьера и предупреди команду.");
            }
            _wasAlive = alive;

            // Хватает золота на следующий предмет или на его компонент
            BuildItem nextItem = FindNextBuildItem(st);
            if (nextItem != null && nextItem.Cost > 0 && nextItem.PhaseOrder > 0)
            {
                double unlockMin;
                bool locked = OpenDota.IsItemLockedNow(nextItem, clock, out unlockMin);
                if (!locked && st.Gold >= nextItem.Cost)
                {
                    if (_announced.Add("gold_" + nextItem.ItemId))
                        PushCoachEvent("Хватает золота на " + nextItem.Name + " (" + nextItem.Cost + " зол.) — покупай!");
                }
                else if (!locked)
                {
                    List<ItemInfo> missLeaves;
                    BuildComponentsText(st, nextItem, out missLeaves);
                    foreach (ItemInfo ci in missLeaves)
                    {
                        if (ci == null || ci.Cost <= 0 || st.Gold < ci.Cost) continue;
                        if (_announced.Add("comp_" + nextItem.ItemId + "_" + ci.Id))
                            PushCoachEvent("Хватает на компонент " + ci.Name + " (" + ci.Cost + " зол.) для " + nextItem.Name + " — купи в магазине");
                        break;
                    }
                }
            }

            // Умный закуп: золота хватает на важный контр-предмет (не из основного билда) — подскажем один раз за матч.
            if (_settings != null && _settings.SmartBuyEnabled)
            {
                try
                {
                    SmartBuyResult sr = ComputeSmartBuy(st);
                    if (sr != null && sr.Priorities.Count > 0)
                    {
                        BuyPriority bp = sr.Priorities[0];
                        bool sameAsBuildNext = nextItem != null && nextItem.ItemId == bp.ItemId;
                        if (!bp.FromBuild && !sameAsBuildNext && bp.Cost > 0 && st.Gold >= bp.Cost && _announced.Add("smart_" + bp.ItemId))
                            PushCoachEvent("Хватает золота на " + bp.Name + " (" + bp.Cost + " зол.) — " + bp.Tag + ". Покупай!");
                    }
                }
                catch { }
            }
        }

        private void CoachOnItemPurchased(int itemId, int clock)
        {
            if (clock < 0) return;
            BuildItem bi = null;
            foreach (BuildItem x in _buildItems)
            {
                if (x.ItemId == itemId && x.PhaseOrder > 0 && x.TargetMin > 0)
                {
                    if (bi == null || x.Count > bi.Count) bi = x;
                }
            }
            if (bi == null) return;
            double actualMin = clock / 60.0;
            double diff = actualMin - bi.TargetMin;
            if (diff >= 2.0)
                PushCoachEvent(bi.Name + " куплен на " + FmtClock(clock) + " — позже ориентира (" + bi.TargetLabel + ") на " + ((int)Math.Round(diff)) + " мин");
            else if (diff <= -2.0)
                PushCoachEvent(bi.Name + " куплен на " + FmtClock(clock) + " — раньше ориентира (" + bi.TargetLabel + ")");
        }

        private void PushCoachEvent(string text)
        {
            _lastEventText = text;
            _lastEventAt = DateTime.Now;
            if (_settings.VoiceEnabled && !_demo)
            {
                try { VoiceService.Speak(text); } catch { }
            }
            if (_overlay != null && _overlay.Visible) TryUpdateOverlay(LiveState());
            try { SetFoot("Тренер: " + text); } catch { }
        }

        // ----- авторазбор после матча -----

        private void OnMatchEnded(GsiState st)
        {
            string mid = _pendingMatchId;
            if (_demo || mid == "demo") return;
            // Матч закончился — драфт этого матча больше не нужен: в следующем матче враги/союзники
            // не должны переезжать со старой стороны (иначе «свои» становятся «врагами»).
            try { ClearSavedDraft(); } catch { }
            try
            {
                // Личная история покупок: закрываем матч (исход уточнит OpenDota после пост-матч разбора).
                if (_settings != null && _settings.SmartBuyEnabled && st != null)
                    BuyHistory.FinalizeCurrent(mid, st.WinnerTeam ?? "", st.TeamName ?? "", st.ClockTime > 0 ? st.ClockTime : -1,
                        st.IsPlaying || st.ClockTime > 0 ? st.Kills : -1, st.IsPlaying || st.ClockTime > 0 ? st.Deaths : -1,
                        st.IsPlaying || st.ClockTime > 0 ? st.Assists : -1, st.IsPlaying || st.ClockTime > 0 ? st.LastHits : -1,
                        st.IsPlaying || st.ClockTime > 0 ? st.Gpm : -1);
            }
            catch { }
            try { LogTrainingSessionOnce(); } catch { }
            // Профиль игрока: если матч закончился, а OpenDota ещё не ответила — сразу записываем
            // статистику из GSI (позже OpenDota с тем же MatchId не продублирует запись).
            try
            {
                if (!_demo && _settings != null && _settings.PlayerProfileEnabled && st != null && st.HeroId > 0 &&
                    st.ClockTime >= 300 && st.Gpm > 0 && st.Xpm > 0 && st.LastHits >= 0 &&
                    !string.IsNullOrEmpty(st.WinnerTeam) && (st.TeamName == "radiant" || st.TeamName == "dire"))
                {
                    long midVal;
                    long.TryParse(st.MatchId ?? "", out midVal);
                    if (midVal > 0)
                    {
                        MatchInfo gm = new MatchInfo();
                        gm.MatchId = midVal;
                        gm.HeroId = st.HeroId;
                        gm.HeroName = OpenDota.HeroDisplayName(st.HeroId);
                        gm.Win = string.Equals(st.WinnerTeam, st.TeamName, StringComparison.OrdinalIgnoreCase);
                        gm.Kills = st.Kills; gm.Deaths = st.Deaths; gm.Assists = st.Assists;
                        gm.LastHits = st.LastHits; gm.Denies = st.Denies;
                        gm.Gpm = st.Gpm; gm.Xpm = st.Xpm; gm.Duration = st.ClockTime;
                        gm.StartLocal = DateTime.Now.AddSeconds(-st.ClockTime);
                        int gsiPos = PlayerProfilePosition(st.HeroId);
                        gm.Position = gsiPos;
                        PlayerProfile.RecordMatch(gm, gsiPos);
                    }
                }
            }
            catch { }
            _pendingPostMatchAt = DateTime.Now.AddSeconds(120);
            _pendingPostMatchTries = 0;
            SetFoot("Матч завершён — через ~2 минуты подгружу разбор с OpenDota");
            if (_tray != null && _settings.TrayNotifications)
            {
                try { _tray.ShowBalloonTip(5000, "Dota 2 Помощник", "Матч завершён. Через ~2 минуты пришлю разбор с OpenDota.", ToolTipIcon.Info); } catch { }
            }
        }

        private void CheckPendingPostMatch()
        {
            if (_pendingPostMatchAt == DateTime.MinValue || DateTime.Now < _pendingPostMatchAt) return;
            if (_postMatchBusy) return;
            _postMatchBusy = true;
            long acc = 0;
            long.TryParse(_pendingAccountId, out acc);
            if (acc <= 0) acc = OpenDota.DetectAccountId();
            string wantMatch = _pendingMatchId;
            DateTime startedAt = DateTime.Now;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = "";
                List<MatchInfo> list = new List<MatchInfo>();
                if (acc > 0) list = OpenDota.GetRecentMatches(acc, out err);
                MatchInfo found = null;
                if (list != null && list.Count > 0)
                {
                    foreach (MatchInfo m in list)
                    {
                        if (!string.IsNullOrEmpty(wantMatch) && m.MatchId.ToString(CultureInfo.InvariantCulture) == wantMatch) { found = m; break; }
                    }
                    if (found == null && string.IsNullOrEmpty(wantMatch))
                    {
                        // если GSI не дал matchid — берём самый свежий матч, начавшийся недавно
                        if ((DateTime.Now - list[0].StartLocal).TotalHours < 6) found = list[0];
                    }
                }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _postMatchBusy = false;
                        if (found != null)
                        {
                            _pendingPostMatchAt = DateTime.MinValue;
                            _pendingMatchId = "";
                            ApplyPostMatchResult(found, list, acc);
                        }
                        else
                        {
                            _pendingPostMatchTries++;
                            if (_pendingPostMatchTries >= 6)
                            {
                                _pendingPostMatchAt = DateTime.MinValue;
                                SetFoot("Не удалось получить разбор матча с OpenDota — открой вкладку «Разбор матчей» вручную");
                            }
                            else _pendingPostMatchAt = DateTime.Now.AddSeconds(30);
                        }
                    });
                }
                catch { _postMatchBusy = false; }
            });
        }

        private void ApplyPostMatchResult(MatchInfo m, List<MatchInfo> list, long acc)
        {
            try { ApplyMatchesToUi(list, acc, m.MatchId); } catch { }
            string analysis = OpenDota.AnalyzeMatch(m, list);
            // Цели прошлой игры: проверяем на этом матче, обновляем серии и сохраняем новые цели на следующую игру.
            List<MatchGoalResult> prevRes = new List<MatchGoalResult>();
            MatchGoalsStore prevStore = null;
            try
            {
                prevStore = MatchGoals.LoadStore();
                prevRes = MatchGoals.EvaluatePrevious(prevStore, m);
                if (prevStore != null && prevRes.Count > 0) MatchGoals.UpdateStreaks(prevStore, prevRes);
            }
            catch { }
            string prevLine = MatchGoals.PreviousResultsLine(prevRes);
            List<MatchGoal> newGoals = new List<MatchGoal>();
            try { newGoals = MatchGoals.BuildGoals(m, list); } catch { }
            List<string> autoNotes = new List<string>();
            try { MatchGoals.ApplyAutoRaise(newGoals, prevStore, out autoNotes); } catch { autoNotes = new List<string>(); }
            string fileName = Path.Combine(AppPaths.ReportsDir, "postmatch_" + m.MatchId.ToString(CultureInfo.InvariantCulture) + ".txt");
            StringBuilder report = new StringBuilder();
            report.AppendLine("Dota 2 Помощник — разбор матча");
            report.AppendLine();
            report.Append(analysis);
            if (prevLine.Length > 0)
            {
                report.AppendLine();
                report.AppendLine("--- Цели с прошлой игры ---");
                report.AppendLine(prevLine);
            }
            if (autoNotes.Count > 0)
            {
                report.AppendLine();
                report.AppendLine("--- Автоцели: планка повышена ---");
                foreach (string an in autoNotes) if (!string.IsNullOrEmpty(an)) report.AppendLine(an);
                if (newGoals.Count > 0) report.AppendLine(MatchGoals.GoalsLine(newGoals));
            }
            try
            {
                IList<GoalStreak> streaks = prevStore != null ? prevStore.Streaks : null;
                MatchGoals.SaveStore(m.MatchId.ToString(CultureInfo.InvariantCulture), m.HeroName, newGoals, streaks);
            }
            catch { }
            // Профиль игрока: обновляем локальную статистику и добавляем персональный блок в разбор.
            string profileBlock = "";
            try
            {
                if (!_demo && _settings != null && _settings.PlayerProfileEnabled)
                {
                    PlayerProfile.Enabled = true;
                    int profPos = PlayerProfilePosition(m.HeroId);
                    m.Position = profPos;
                    PlayerProfile.RecordMatch(m, profPos);
                    profileBlock = PlayerProfile.MatchProfileBlock(m, profPos);
                }
            }
            catch { }
            if (!string.IsNullOrEmpty(profileBlock)) { report.AppendLine(); report.AppendLine(profileBlock); }
            try { File.WriteAllText(fileName, report.ToString(), new UTF8Encoding(false)); } catch { }
            try
            {
                if (_settings != null && _settings.SmartBuyEnabled)
                {
                    bool updated = BuyHistory.SetResult(m.MatchId.ToString(CultureInfo.InvariantCulture), m.Win, m.Duration, m.Kills, m.Deaths, m.Assists, m.LastHits, m.Gpm);
                    if (updated) { try { UpdateFarmAdvice(LiveState()); } catch { } }
                }
            }
            catch { }

            string hero = m.HeroName;
            string result = m.Win ? "победа" : "поражение";
            SetStatus("✅ Разбор матча готов", hero + " · " + result + " · K/D/A " + m.Kills + "/" + m.Deaths + "/" + m.Assists + " · GPM " + m.Gpm);
            if (_tray != null && _settings.TrayNotifications)
            {
                try
                {
                    string goalTip = newGoals.Count > 0 ? "\r\n🎯 Цель на следующую игру: " + MatchGoals.FormatGoalLine(newGoals[0]) : "";
                    if (prevLine.Length > 0) goalTip += "\r\n" + prevRes[0].Line;
                    _tray.ShowBalloonTip(7000, "Dota 2 Помощник — разбор матча",
                        hero + " · " + (m.Win ? "Победа" : "Поражение") + " · KDA " + m.Kills + "/" + m.Deaths + "/" + m.Assists + " · GPM " + m.Gpm +
                        goalTip + "\r\nПодробный разбор — на вкладке «Разбор матчей».", ToolTipIcon.Info);
                }
                catch { }
            }
        }
    }
}
