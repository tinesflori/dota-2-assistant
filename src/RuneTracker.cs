using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Трекер рун и Рошана: компактная панель поверх игры с таймерами Water/Power рун в реке,
    /// бонусных рун в джунглях и окном респавна Рошана. Рошан отмечается кликом по строке
    /// (или автоматически, когда у героя в GSI появляется Аегис). Данные — только время игры GSI.
    /// </summary>
    public partial class MainForm
    {
        private CooldownForm _runesForm = null;
        private ToolStripMenuItem _trayRunesItem = null;
        private int _runeLastClock = -1;
        private string _runeMatchKey = "";
        private int _runeLastRiverCompleted = -1;
        private DateTime _runeFlashUntil = DateTime.MinValue;
        private bool _roshanTimerActive = false;
        private int _roshanDeathNumber = 0;
        private int _roshanStartClock = 0;
        private bool _runePrevHasAegis = false;
        private bool _runeFirstState = true;
        private int _aegisPickupClock = -1;

        private void UpdateRuneTrayText()
        {
            try
            {
                if (_trayRunesItem == null || _settings == null) return;
                _trayRunesItem.Text = _settings.RunesRoshanTrackerEnabled ? "Трекер рун и Рошана: вкл" : "Трекер рун и Рошана: выкл";
            }
            catch { }
        }

        private void ResetRuneState()
        {
            _runeLastClock = -1;
            _runeMatchKey = "";
            _runeLastRiverCompleted = -1;
            _runeFlashUntil = DateTime.MinValue;
            _roshanTimerActive = false;
            _roshanDeathNumber = 0;
            _roshanStartClock = 0;
            _runePrevHasAegis = false;
            _runeFirstState = true;
            _aegisPickupClock = -1;
        }

        private void ToggleRuneTracker()
        {
            try
            {
                if (_settings == null) return;
                _settings.RunesRoshanTrackerEnabled = !_settings.RunesRoshanTrackerEnabled;
                _settings.Save();
                UpdateRuneTrayText();
                ResetRuneState();
                UpdateRuneTrackerPanel(LiveState());
                if (!_settings.RunesRoshanTrackerEnabled && _runesForm != null && _runesForm.Visible) _runesForm.Hide();
                SetFoot(_settings.RunesRoshanTrackerEnabled
                    ? "Трекер рун и Рошана включён: таймеры в верхней панели, клик по «Рошан» = убит"
                    : "Трекер рун и Рошана выключен");
            }
            catch { }
        }

        private void SaveRuneTrackerCustomPosition()
        {
            try
            {
                if (_runesForm == null || _settings == null) return;
                _settings.RunesRoshanUseCustomPos = true;
                _settings.RunesRoshanLeft = _runesForm.Location.X;
                _settings.RunesRoshanTop = _runesForm.Location.Y;
                _settings.Save();
            }
            catch { }
        }

        private void ApplyRuneTrackerPosition()
        {
            try
            {
                if (_runesForm == null) return;
                Rectangle scr = Screen.PrimaryScreen.Bounds;
                if (_settings != null && _settings.RunesRoshanUseCustomPos)
                {
                    int x = _settings.RunesRoshanLeft;
                    int y = _settings.RunesRoshanTop;
                    if (x < scr.Left - _runesForm.Width + 80) x = scr.Left - _runesForm.Width + 80;
                    if (x > scr.Right - 80) x = scr.Right - 80;
                    if (y < scr.Top) y = scr.Top;
                    if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                    Point want = new Point(x, y);
                    if (_runesForm.Location != want) _runesForm.Location = want;
                }
                else
                {
                    int x = scr.Left + (scr.Width - _runesForm.Width) / 2;
                    int y = scr.Top + 18;
                    if (_cooldownForm != null && _cooldownForm.Visible)
                    {
                        Rectangle b = _cooldownForm.Bounds;
                        if (x < b.Right + 8 && x + _runesForm.Width > b.Left - 8) y = Math.Max(y, b.Bottom + 4);
                    }
                    if (_invokerForm != null && _invokerForm.Visible)
                    {
                        Rectangle b = _invokerForm.Bounds;
                        if (x < b.Right + 8 && x + _runesForm.Width > b.Left - 8) y = Math.Max(y, b.Bottom + 4);
                    }
                    if (_invokerClassicForm != null && _invokerClassicForm.Visible)
                    {
                        Rectangle b = _invokerClassicForm.Bounds;
                        if (x < b.Right + 8 && x + _runesForm.Width > b.Left - 8) y = Math.Max(y, b.Bottom + 4);
                    }
                    if (_lotusForm != null && _lotusForm.Visible)
                    {
                        Rectangle b = _lotusForm.Bounds;
                        if (x < b.Right + 8 && x + _runesForm.Width > b.Left - 8) y = Math.Max(y, b.Bottom + 4);
                    }
                    if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                    Point want = new Point(x, y);
                    if (_runesForm.Location != want) _runesForm.Location = want;
                }
            }
            catch { }
        }

        private static bool HasAegis(GsiState st)
        {
            if (st == null || st.Items == null) return false;
            for (int i = 0; i < st.Items.Count; i++)
            {
                GsiItem it = st.Items[i];
                if (it == null) continue;
                if (!string.IsNullOrEmpty(it.RawName) && it.RawName.IndexOf("aegis", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (!string.IsNullOrEmpty(it.Key) && it.Key.IndexOf("aegis", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private void StartRoshanTimer(int clock)
        {
            // Защита от случайного двойного клика: второй клик в первые 5 секунд игнорируем.
            if (_roshanTimerActive && clock >= _roshanStartClock && clock - _roshanStartClock < 5) return;
            _roshanDeathNumber = Math.Min(4, _roshanDeathNumber + 1);
            _roshanStartClock = clock;
            _roshanTimerActive = true;
        }

        private void OnRuneRowClicked(string key)
        {
            try
            {
                if (key != "roshan" || _settings == null || !_settings.RunesRoshanTrackerEnabled) return;
                GsiState st = LiveState();
                if (st == null || !st.IsPlaying || st.ClockTime < 0 || st.IsMenuState || st.HeroId <= 0) return;
                StartRoshanTimer(st.ClockTime);
                UpdateRuneTrackerPanel(st);
            }
            catch { }
        }

        private List<CooldownForm.CooldownRow> BuildRuneRows(GsiState st)
        {
            List<CooldownForm.CooldownRow> rows = new List<CooldownForm.CooldownRow>(5);
            int clock = Math.Max(0, st != null ? st.ClockTime : 0);
            bool turbo = _settings != null && _settings.LotusTurboMode;
            RiverRuneSnapshot rv = RuneSchedule.ComputeRiver(clock);
            BountyRuneSnapshot bn = RuneSchedule.ComputeBounty(clock);
            bool flash = DateTime.Now < _runeFlashUntil;

            CooldownForm.CooldownRow r1 = new CooldownForm.CooldownRow();
            r1.Key = "";
            r1.Name = flash ? "РУНА В РЕКЕ" : ("Руны в реке · " + rv.TypeName);
            r1.Remaining = flash ? 0 : rv.Remaining;
            r1.Total = flash ? 0 : rv.Total;
            r1.CustomRight = flash ? "СПАВН!" : RuneSchedule.FormatClock(rv.Remaining);
            rows.Add(r1);

            CooldownForm.CooldownRow r2 = new CooldownForm.CooldownRow();
            r2.Key = "";
            r2.Name = "Бонусные руны";
            r2.Remaining = bn.Remaining;
            r2.Total = bn.Total;
            r2.CustomRight = RuneSchedule.FormatClock(bn.Remaining);
            rows.Add(r2);

            CooldownForm.CooldownRow r3 = new CooldownForm.CooldownRow();
            r3.Key = "roshan";
            if (!_roshanTimerActive)
            {
                r3.Name = "Рошан (клик = убит)";
                r3.Remaining = 0; r3.Total = 0;
                r3.CustomRight = "жив";
            }
            else
            {
                int elapsed = Math.Max(0, clock - _roshanStartClock);
                int minSec = RuneSchedule.RoshanMinSeconds(_roshanDeathNumber, turbo);
                int maxSec = RuneSchedule.RoshanMaxSeconds(_roshanDeathNumber, turbo);
                int remMin = minSec - elapsed;
                int remMax = maxSec - elapsed;
                if (remMin > 0)
                {
                    int absMin = clock + remMin;
                    int absMax = clock + remMax;
                    r3.Name = "Рошан " + RuneSchedule.FormatClock(absMin) + "–" + RuneSchedule.FormatClock(absMax);
                    r3.Remaining = remMin;
                    r3.Total = minSec;
                    r3.CustomRight = RuneSchedule.FormatClock(remMin);
                }
                else if (remMax > 0)
                {
                    r3.Name = "Рошан: мог встать";
                    r3.Remaining = 0; r3.Total = 0;
                    r3.CustomRight = RuneSchedule.FormatClock(remMax);
                }
                else
                {
                    r3.Name = "Рошан: точно жив";
                    r3.Remaining = 0; r3.Total = 0;
                    r3.CustomRight = "жив!";
                }
            }
            rows.Add(r3);

            if (HasAegis(st) && _aegisPickupClock >= 0 && clock >= _aegisPickupClock)
            {
                int remA = RuneSchedule.AegisDuration - (clock - _aegisPickupClock);
                if (remA > 0)
                {
                    CooldownForm.CooldownRow r4 = new CooldownForm.CooldownRow();
                    r4.Key = "";
                    r4.Name = "Аегис (у тебя)";
                    r4.Remaining = remA;
                    r4.Total = RuneSchedule.AegisDuration;
                    r4.CustomRight = RuneSchedule.FormatClock(remA);
                    rows.Add(r4);
                }
            }
            return rows;
        }

        /// <summary>Обновляет панель «РУНЫ И РОШАН» по состоянию GSI (вызывается из UI-потока).</summary>
        public void UpdateRuneTrackerPanel(GsiState st)
        {
            try
            {
                bool enabled = _settings != null && _settings.RunesRoshanTrackerEnabled;
                if (!enabled)
                {
                    if (_runesForm != null && _runesForm.Visible) _runesForm.Hide();
                    ResetRuneState();
                    return;
                }
                bool inMatch = st != null && st.IsPlaying && st.ClockTime >= 0 && !st.IsMenuState && st.HeroId > 0;
                if (!inMatch)
                {
                    if (_runesForm != null && _runesForm.Visible) _runesForm.Hide();
                    ResetRuneState();
                    return;
                }

                int clock = st.ClockTime;
                string mid = st.MatchId ?? "";
                if (!string.Equals(mid, _runeMatchKey, StringComparison.Ordinal) || (_runeLastClock >= 0 && clock < _runeLastClock - 10))
                {
                    _runeLastClock = -1;
                    _runeLastRiverCompleted = -1;
                    _runeFlashUntil = DateTime.MinValue;
                    _roshanTimerActive = false;
                    _roshanDeathNumber = 0;
                    _roshanStartClock = 0;
                    _runePrevHasAegis = false;
                    _runeFirstState = true;
                    _aegisPickupClock = -1;
                    _runeMatchKey = mid;
                }

                RiverRuneSnapshot rv = RuneSchedule.ComputeRiver(clock);
                bool hasAegis = HasAegis(st);
                if (_runeFirstState)
                {
                    // При входе в матч (или после перезапуска приложения) не считаем текущий Аегис новой смертью Рошана.
                    _runePrevHasAegis = hasAegis;
                    _aegisPickupClock = hasAegis ? clock : -1;
                    _runeFirstState = false;
                }
                else
                {
                    if (hasAegis && !_runePrevHasAegis)
                    {
                        _aegisPickupClock = clock;
                        StartRoshanTimer(clock);
                    }
                    else if (!hasAegis && _runePrevHasAegis)
                    {
                        _aegisPickupClock = -1;
                    }
                    _runePrevHasAegis = hasAegis;
                }
                if (_runeLastClock >= 0 && clock > _runeLastClock && clock - _runeLastClock <= 10 &&
                    _runeLastRiverCompleted >= 0 && rv.CompletedCount > _runeLastRiverCompleted)
                {
                    _runeFlashUntil = DateTime.Now.AddSeconds(4.5);
                }
                else if (_runeLastClock >= 0 && clock - _runeLastClock > 10)
                {
                    // Игровое время перескочили (перемотка/демо) — старую вспышку не держим.
                    _runeFlashUntil = DateTime.MinValue;
                }
                _runeLastRiverCompleted = rv.CompletedCount;
                _runeLastClock = clock;

                if (_runesForm == null)
                {
                    _runesForm = new CooldownForm();
                    _runesForm.ShowInTaskbar = false;
                    _runesForm.SetHeader("РУНЫ И РОШАН", "Клик по строке «Рошан» = убит · данные GSI", true);
                    _runesForm.MovedByUser += delegate { SaveRuneTrackerCustomPosition(); };
                    _runesForm.RowClicked += delegate(string key) { OnRuneRowClicked(key); };
                }
                List<CooldownForm.CooldownRow> rows = BuildRuneRows(st);
                _runesForm.SetHeader("РУНЫ И РОШАН", "Клик по строке «Рошан» = убит · данные GSI", true);
                _runesForm.ApplyLook(_settings.EnemyCooldownScale / 100f, _settings.EnemyCooldownOpacity);
                bool wasVisible = _runesForm.Visible;
                _runesForm.SetRows(rows);
                ApplyRuneTrackerPosition();
                if (!wasVisible) _runesForm.Show();
                _runesForm.KeepOnTop();
            }
            catch { }
        }
    }
}
