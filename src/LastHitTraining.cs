using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Режим тренировки ластхита: считает взятые ластхиты/денаи (по GSI LastHits/Denies),
    /// упущенные возможности (зелёная звезда исчезла, а счётчик не вырос), серию и точность.
    /// Показывает компактную панель поверх игры; при выключении пишет короткий отчёт в reports\.
    /// </summary>
    public partial class MainForm
    {
        private class LastHitTrainingPending
        {
            public bool Ally;
            public DateTime At;
        }

        private CooldownForm _trainingForm = null;
        private ToolStripMenuItem _trayTrainingItem = null;
        private readonly List<LastHitTrainingPending> _trainingPending = new List<LastHitTrainingPending>();
        private int _trainingSuppressLh = 0;
        private int _trainingSuppressDeny = 0;
        private int _trainingLhTaken = 0;
        private int _trainingDenyTaken = 0;
        private int _trainingLhMissed = 0;
        private int _trainingDenyMissed = 0;
        private int _trainingStreak = 0;
        private int _trainingBestStreak = 0;
        private string _trainingMatchKey = "";
        private int _trainingLastClock = -1;
        private DateTime _trainingSessionStart = DateTime.MinValue;

        private void UpdateTrainingTrayText()
        {
            try
            {
                if (_trayTrainingItem == null || _settings == null) return;
                _trayTrainingItem.Text = _settings.LastHitTrainingEnabled ? "Тренировка ластхита: вкл" : "Тренировка ластхита: выкл";
            }
            catch { }
        }

        private void ResetLastHitTrainingStats()
        {
            _trainingPending.Clear();
            _trainingSuppressLh = 0;
            _trainingSuppressDeny = 0;
            _trainingLhTaken = 0;
            _trainingDenyTaken = 0;
            _trainingLhMissed = 0;
            _trainingDenyMissed = 0;
            _trainingStreak = 0;
            _trainingBestStreak = 0;
            _trainingSessionStart = DateTime.Now;
            _trainingSessionLogged = false;
        }

        private void ClearTrainingPendingOnly()
        {
            _trainingPending.Clear();
            _trainingSuppressLh = 0;
            _trainingSuppressDeny = 0;
        }

        private int TrainingAccuracyPercent()
        {
            int taken = _trainingLhTaken + _trainingDenyTaken;
            int missed = _trainingLhMissed + _trainingDenyMissed;
            int total = taken + missed;
            if (total <= 0) return -1;
            return (int)Math.Round(100.0 * taken / total);
        }

        private string SaveLastHitTrainingReport()
        {
            try
            {
                int taken = _trainingLhTaken + _trainingDenyTaken;
                int missed = _trainingLhMissed + _trainingDenyMissed;
                if (taken + missed <= 0) return "";
                int acc = TrainingAccuracyPercent();
                TimeSpan dur = _trainingSessionStart != DateTime.MinValue ? DateTime.Now - _trainingSessionStart : TimeSpan.Zero;
                if (dur.TotalSeconds < 0) dur = TimeSpan.Zero;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("Тренировка ластхита — Dota 2 Помощник");
                sb.AppendLine("Дата: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("Матч: " + (_trainingMatchKey.Length > 0 ? _trainingMatchKey : "—"));
                sb.AppendLine("Длительность: " + ((int)dur.TotalMinutes).ToString("00") + ":" + dur.Seconds.ToString("00"));
                sb.AppendLine("Взято ластхитов: " + _trainingLhTaken);
                sb.AppendLine("Денаев: " + _trainingDenyTaken);
                sb.AppendLine("Упущено ластхитов: " + _trainingLhMissed);
                sb.AppendLine("Упущено денаев: " + _trainingDenyMissed);
                sb.AppendLine("Точность: " + (acc >= 0 ? acc + "%" : "—"));
                sb.AppendLine("Лучшая серия: " + _trainingBestStreak);
                try
                {
                    int hid = _lastHitPrevCounterHero > 0 ? _lastHitPrevCounterHero : _lastGsiHeroId;
                    string learnSummary = LastHitLearning.Summary(_lhLearning, hid);
                    if (learnSummary.Length > 0) sb.AppendLine(learnSummary);
                    string week = LastHitLearning.WeekTrendText(_lhLearning, DateTime.Now);
                    if (week.Length > 0) sb.AppendLine(week);
                }
                catch { }
                sb.AppendLine();
                sb.AppendLine("Подсказка: упущенной считается зелёная звезда, исчезнувшая без роста LastHits/Denies");
                sb.AppendLine("в течение ~1.8 с (перекрытие полоски или уход камеры могут дать редкие ложные срабатывания).");
                string name = "last_hit_training_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
                string path = Path.Combine(AppPaths.ReportsDir, name);
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                return path;
            }
            catch { return ""; }
        }

        private void ToggleLastHitTraining()
        {
            try
            {
                if (_settings == null) return;
                _settings.LastHitTrainingEnabled = !_settings.LastHitTrainingEnabled;
                _settings.Save();
                UpdateTrainingTrayText();
                string reportNote = "";
                if (_settings.LastHitTrainingEnabled)
                {
                    ResetLastHitTrainingStats();
                    _trainingMatchKey = "";
                    _trainingLastClock = -1;
                    SetFoot("Тренировка ластхита включена: статистика в верхней панели (нужен помощник ластхита)");
                }
                else
                {
                    string report = SaveLastHitTrainingReport();
                    // История тренировок для прогресса за неделю (один раз на сессию).
                    try { LogTrainingSessionOnce(); } catch { }
                    ClearTrainingPendingOnly();
                    if (report.Length > 0)
                    {
                        int acc = TrainingAccuracyPercent();
                        string msg = "Взято: " + _trainingLhTaken + " ластхитов, " + _trainingDenyTaken + " денаев\nТочность: " + (acc >= 0 ? acc + "%" : "—") + "\nОтчёт: " + report;
                        try { if (_tray != null) _tray.ShowBalloonTip(7000, "Dota 2 Помощник — тренировка ластхита", msg, ToolTipIcon.Info); } catch { }
                        reportNote = " · отчёт: " + report;
                    }
                    SetFoot("Тренировка ластхита выключена" + reportNote);
                }
                UpdateLastHitTrainingPanel(LiveState());
                if (!_settings.LastHitTrainingEnabled && _trainingForm != null && _trainingForm.Visible) _trainingForm.Hide();
            }
            catch { }
        }

        private void SaveTrainingCustomPosition()
        {
            try
            {
                if (_trainingForm == null || _settings == null) return;
                _settings.LastHitTrainingUseCustomPos = true;
                _settings.LastHitTrainingLeft = _trainingForm.Location.X;
                _settings.LastHitTrainingTop = _trainingForm.Location.Y;
                _settings.Save();
            }
            catch { }
        }

        private void ApplyTrainingFormPosition()
        {
            try
            {
                if (_trainingForm == null) return;
                Rectangle scr = Screen.PrimaryScreen.Bounds;
                if (_settings != null && _settings.LastHitTrainingUseCustomPos)
                {
                    int x = _settings.LastHitTrainingLeft;
                    int y = _settings.LastHitTrainingTop;
                    if (x < scr.Left - _trainingForm.Width + 80) x = scr.Left - _trainingForm.Width + 80;
                    if (x > scr.Right - 80) x = scr.Right - 80;
                    if (y < scr.Top) y = scr.Top;
                    if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                    Point want = new Point(x, y);
                    if (_trainingForm.Location != want) _trainingForm.Location = want;
                }
                else
                {
                    int x = scr.Left + (scr.Width - _trainingForm.Width) / 2;
                    int y = scr.Top + 18;
                    if (_cooldownForm != null && _cooldownForm.Visible)
                    {
                        Rectangle b = _cooldownForm.Bounds;
                        if (x < b.Right + 8 && x + _trainingForm.Width > b.Left - 8) y = Math.Max(y, b.Bottom + 4);
                    }
                    if (_invokerForm != null && _invokerForm.Visible)
                    {
                        Rectangle b = _invokerForm.Bounds;
                        if (x < b.Right + 8 && x + _trainingForm.Width > b.Left - 8) y = Math.Max(y, b.Bottom + 4);
                    }
                    if (_invokerClassicForm != null && _invokerClassicForm.Visible)
                    {
                        Rectangle b = _invokerClassicForm.Bounds;
                        if (x < b.Right + 8 && x + _trainingForm.Width > b.Left - 8) y = Math.Max(y, b.Bottom + 4);
                    }
                    if (_lotusForm != null && _lotusForm.Visible)
                    {
                        Rectangle b = _lotusForm.Bounds;
                        if (x < b.Right + 8 && x + _trainingForm.Width > b.Left - 8) y = Math.Max(y, b.Bottom + 4);
                    }
                    if (_runesForm != null && _runesForm.Visible)
                    {
                        Rectangle b = _runesForm.Bounds;
                        if (x < b.Right + 8 && x + _trainingForm.Width > b.Left - 8) y = Math.Max(y, b.Bottom + 4);
                    }
                    if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                    Point want = new Point(x, y);
                    if (_trainingForm.Location != want) _trainingForm.Location = want;
                }
            }
            catch { }
        }

        private void OnTrainingRowClicked(string key)
        {
            try
            {
                if (key != "reset") return;
                ResetLastHitTrainingStats();
                UpdateLastHitTrainingPanel(LiveState());
                SetFoot("Статистика тренировки ластхита сброшена");
            }
            catch { }
        }

        private List<CooldownForm.CooldownRow> BuildTrainingRows()
        {
            List<CooldownForm.CooldownRow> rows = new List<CooldownForm.CooldownRow>(6);
            int acc = TrainingAccuracyPercent();
            string[,] items = new string[,] {
                { "Взято ластхитов", _trainingLhTaken.ToString(), "" },
                { "Денаев", _trainingDenyTaken.ToString(), "" },
                { "Серия (лучшая " + _trainingBestStreak + ")", _trainingStreak.ToString(), "" },
                { "Точность", acc >= 0 ? acc + "%" : "—", "" },
                { "Упущено (лх/дн)", _trainingLhMissed + "/" + _trainingDenyMissed, "" },
                { "Сбросить статистику", "клик", "reset" }
            };
            for (int i = 0; i < 6; i++)
            {
                CooldownForm.CooldownRow r = new CooldownForm.CooldownRow();
                r.Key = items[i, 2];
                r.Name = items[i, 0];
                r.CustomRight = items[i, 1];
                r.Remaining = 0; r.Total = 0;
                rows.Add(r);
            }
            return rows;
        }

        /// <summary>Обновляет панель «ТРЕНИРОВКА ЛАСТХИТА» и истечение упущенных возможностей (UI-поток).</summary>
        public void UpdateLastHitTrainingPanel(GsiState st)
        {
            try
            {
                bool enabled = _settings != null && _settings.LastHitTrainingEnabled;
                if (!enabled)
                {
                    if (_trainingForm != null && _trainingForm.Visible) _trainingForm.Hide();
                    ClearTrainingPendingOnly();
                    return;
                }
                bool inMatch = st != null && st.IsPlaying && st.ClockTime >= 0 && !st.IsMenuState && st.HeroId > 0;
                if (!inMatch)
                {
                    if (_trainingForm != null && _trainingForm.Visible) _trainingForm.Hide();
                    ClearTrainingPendingOnly();
                    return;
                }
                // Новая тренировка/новый матч или перемотка времени назад — обнуляем статистику.
                string mid = st.MatchId ?? "";
                bool newMatch = !string.Equals(mid, _trainingMatchKey, StringComparison.Ordinal) ||
                                (_trainingLastClock >= 0 && st.ClockTime < _trainingLastClock - 120);
                if (newMatch)
                {
                    try { LogTrainingSessionOnce(); } catch { }
                    _trainingMatchKey = mid;
                    ResetLastHitTrainingStats();
                }
                _trainingLastClock = st.ClockTime;
                TrainingExpirePending(DateTime.Now);

                if (_trainingForm == null)
                {
                    _trainingForm = new CooldownForm();
                    _trainingForm.ShowInTaskbar = false;
                    _trainingForm.SetHeader("ТРЕНИРОВКА ЛАСТХИТА", "GSI LastHits/Denies + звёзды · клик по строке = сброс", true);
                    _trainingForm.MovedByUser += delegate { SaveTrainingCustomPosition(); };
                    _trainingForm.RowClicked += delegate(string key) { OnTrainingRowClicked(key); };
                }
                _trainingForm.ApplyLook(_settings.EnemyCooldownScale / 100f, _settings.EnemyCooldownOpacity);
                string learnHint = "";
                try
                {
                    if (_settings.LastHitLearningEnabled && _lhLearning != null)
                        learnHint = LastHitLearning.ShortHint(_lhLearning, _lastGsiHeroId > 0 ? _lastGsiHeroId : _lastHitPrevCounterHero, DateTime.Now);
                }
                catch { learnHint = ""; }
                string hint = GsiCountersActive()
                    ? ("GSI-счётчики активны" + (learnHint.Length > 0 ? " · " + learnHint : " · клик по «Сбросить статистику»"))
                    : "Жду счётчики GSI (LastHits/Denies)…";
                _trainingForm.SetHeader("ТРЕНИРОВКА ЛАСТХИТА", hint, true);
                bool wasVisible = _trainingForm.Visible;
                if (!_settings.LastHitHelperEnabled)
                {
                    _trainingForm.SetEmptyText("Включите помощника ластхита");
                    _trainingForm.SetRows(new List<CooldownForm.CooldownRow>());
                }
                else
                {
                    _trainingForm.SetRows(BuildTrainingRows());
                }
                ApplyTrainingFormPosition();
                if (!wasVisible) _trainingForm.Show();
                _trainingForm.KeepOnTop();
            }
            catch { }
        }

        private void TrainingExpirePending(DateTime now)
        {
            if (_trainingPending.Count == 0) return;
            if (_settings == null || !_settings.LastHitTrainingEnabled)
            {
                _trainingPending.Clear();
                return;
            }
            for (int i = _trainingPending.Count - 1; i >= 0; i--)
            {
                LastHitTrainingPending p = _trainingPending[i];
                if ((now - p.At).TotalSeconds <= 1.8) continue;
                _trainingPending.RemoveAt(i);
                if (p.Ally) _trainingDenyMissed++; else _trainingLhMissed++;
                _trainingStreak = 0;
            }
        }

        /// <summary>Вызывается из UpdateLastHitCounters при росте GSI LastHits/Denies.</summary>
        private void OnLastHitTrainingSuccess(bool ally, int count)
        {
            if (_settings == null || !_settings.LastHitTrainingEnabled || count <= 0) return;
            DateTime now = DateTime.Now;
            TrainingExpirePending(now);
            int n = Math.Min(10, Math.Max(1, count));
            if (ally) _trainingDenyTaken += n; else _trainingLhTaken += n;
            _trainingStreak += n;
            if (_trainingStreak > _trainingBestStreak) _trainingBestStreak = _trainingStreak;
            for (int k = 0; k < n; k++)
            {
                int found = -1;
                for (int i = _trainingPending.Count - 1; i >= 0; i--)
                    if (_trainingPending[i].Ally == ally) { found = i; break; }
                if (found >= 0)
                {
                    _trainingPending.RemoveAt(found);
                }
                else
                {
                    // Успех пришёл раньше, чем трекер заметил исчезновение звезды: следующее такое исчезновение — не промах.
                    if (ally) _trainingSuppressDeny = Math.Min(4, _trainingSuppressDeny + 1);
                    else _trainingSuppressLh = Math.Min(4, _trainingSuppressLh + 1);
                }
            }
        }

        /// <summary>Вызывается из UpdateLastHitTracks, когда зелёная звезда исчезла (creep умер/пропал).</summary>
        private void OnLastHitTrainingStarVanished(bool ally)
        {
            if (_settings == null || !_settings.LastHitTrainingEnabled) return;
            if (!GsiCountersActive()) return;
            DateTime now = DateTime.Now;
            TrainingExpirePending(now);
            if (ally)
            {
                if (_trainingSuppressDeny > 0) { _trainingSuppressDeny--; return; }
            }
            else
            {
                if (_trainingSuppressLh > 0) { _trainingSuppressLh--; return; }
            }
            LastHitTrainingPending p = new LastHitTrainingPending();
            p.Ally = ally;
            p.At = now;
            _trainingPending.Add(p);
            if (_trainingPending.Count > 24) _trainingPending.RemoveAt(0);
        }
    }
}
