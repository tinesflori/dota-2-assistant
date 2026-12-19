using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Контроллер лотосов: небольшая панель поверх игры с обратным отсчётом до следующего
    /// спавна Healing / Great / Greater Healing Lotus в Lotus Pool (оба пула идут по одному таймеру).
    /// Работает по времени игры из GSI; панель можно перетаскивать, вкл/выкл и Turbo — в трее.
    /// </summary>
    public partial class MainForm
    {
        private CooldownForm _lotusForm = null;
        private ToolStripMenuItem _trayLotusItem = null;
        private ToolStripMenuItem _trayLotusTurboItem = null;
        private int _lotusLastClock = -1;
        private int _lotusLastInterval = 0;
        private string _lotusMatchKey = "";
        private DateTime _lotusFlashUntil = DateTime.MinValue;

        private void UpdateLotusTrayText()
        {
            try
            {
                if (_trayLotusItem == null || _settings == null) return;
                _trayLotusItem.Text = _settings.LotusControllerEnabled ? "Контроллер лотосов: вкл" : "Контроллер лотосов: выкл";
            }
            catch { }
        }

        private void UpdateLotusTurboTrayText()
        {
            try
            {
                if (_trayLotusTurboItem == null || _settings == null) return;
                _trayLotusTurboItem.Text = _settings.LotusTurboMode
                    ? "Лотосы: Turbo (такт 1:30, Great 15:00, Greater 25:00)"
                    : "Лотосы: обычный матч (такт 3:00, Great 30:00, Greater 50:00)";
            }
            catch { }
        }

        private void ResetLotusTracker()
        {
            _lotusLastClock = -1;
            _lotusLastInterval = 0;
            _lotusFlashUntil = DateTime.MinValue;
        }

        private void ToggleLotusController()
        {
            try
            {
                if (_settings == null) return;
                _settings.LotusControllerEnabled = !_settings.LotusControllerEnabled;
                _settings.Save();
                UpdateLotusTrayText();
                ResetLotusTracker();
                UpdateLotusControllerPanel(LiveState());
                if (!_settings.LotusControllerEnabled && _lotusForm != null && _lotusForm.Visible) _lotusForm.Hide();
                SetFoot(_settings.LotusControllerEnabled
                    ? "Контроллер лотосов включён: обратный отсчёт до спавна (панель можно перетащить за заголовок)"
                    : "Контроллер лотосов выключен");
            }
            catch { }
        }

        private void ToggleLotusTurboMode()
        {
            try
            {
                if (_settings == null) return;
                _settings.LotusTurboMode = !_settings.LotusTurboMode;
                _settings.Save();
                UpdateLotusTurboTrayText();
                ResetLotusTracker();
                UpdateLotusControllerPanel(LiveState());
                SetFoot(_settings.LotusTurboMode
                    ? "Лотосы: режим Turbo — такт 1:30, Great с 15:00, Greater с 25:00"
                    : "Лотосы: обычный матч — такт 3:00, Great с 30:00, Greater с 50:00");
            }
            catch { }
        }

        private void SaveLotusControllerCustomPosition()
        {
            try
            {
                if (_lotusForm == null || _settings == null) return;
                _settings.LotusControllerUseCustomPos = true;
                _settings.LotusControllerLeft = _lotusForm.Location.X;
                _settings.LotusControllerTop = _lotusForm.Location.Y;
                _settings.Save();
            }
            catch { }
        }

        private void ApplyLotusControllerPosition()
        {
            try
            {
                if (_lotusForm == null) return;
                Rectangle scr = Screen.PrimaryScreen.Bounds;
                if (_settings != null && _settings.LotusControllerUseCustomPos)
                {
                    int x = _settings.LotusControllerLeft;
                    int y = _settings.LotusControllerTop;
                    if (x < scr.Left - _lotusForm.Width + 80) x = scr.Left - _lotusForm.Width + 80;
                    if (x > scr.Right - 80) x = scr.Right - 80;
                    if (y < scr.Top) y = scr.Top;
                    if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                    Point want = new Point(x, y);
                    if (_lotusForm.Location != want) _lotusForm.Location = want;
                }
                else
                {
                    // По умолчанию — сверху по центру, под окном «КД врагов» и панелью Invoker (если они видны).
                    int x = scr.Left + (scr.Width - _lotusForm.Width) / 2;
                    int y = scr.Top + 18;
                    if (_cooldownForm != null && _cooldownForm.Visible)
                    {
                        Rectangle cb = _cooldownForm.Bounds;
                        if (x < cb.Right + 8 && x + _lotusForm.Width > cb.Left - 8) y = Math.Max(y, cb.Bottom + 4);
                    }
                    if (_invokerForm != null && _invokerForm.Visible)
                    {
                        Rectangle ib = _invokerForm.Bounds;
                        if (x < ib.Right + 8 && x + _lotusForm.Width > ib.Left - 8) y = Math.Max(y, ib.Bottom + 4);
                    }
                    if (y > scr.Bottom - 40) y = scr.Bottom - 40;
                    Point want = new Point(x, y);
                    if (_lotusForm.Location != want) _lotusForm.Location = want;
                }
            }
            catch { }
        }

        private static string LotusHint(bool turbo)
        {
            if (turbo) return "такт 1:30 · до 6 · Great 15:00 · Greater 25:00";
            return "такт 3:00 · до 6 · Great 30:00 · Greater 50:00";
        }

        private static List<CooldownForm.CooldownRow> BuildLotusRows(LotusSnapshot snap, bool flash)
        {
            List<CooldownForm.CooldownRow> rows = new List<CooldownForm.CooldownRow>(4);
            if (flash)
            {
                CooldownForm.CooldownRow r = new CooldownForm.CooldownRow();
                r.Key = "spawn";
                r.Name = "ЛОТУС ЗАСПАВНИЛСЯ!";
                r.CustomRight = "СПАВН!";
                r.Remaining = 0; r.Total = 0;
                rows.Add(r);
            }
            else
            {
                CooldownForm.CooldownRow r = new CooldownForm.CooldownRow();
                r.Key = "next";
                r.Name = "До спавна";
                r.Remaining = snap.Remaining;
                r.Total = snap.Interval;
                r.CustomRight = LotusSchedule.FormatClock(snap.Remaining);
                rows.Add(r);
            }

            CooldownForm.CooldownRow timeRow = new CooldownForm.CooldownRow();
            timeRow.Key = "time";
            timeRow.Name = flash ? "Следующий спавн" : "Спавн в игре";
            timeRow.CustomRight = LotusSchedule.FormatClock(snap.NextSpawnAt);
            timeRow.Remaining = 0; timeRow.Total = 0;
            rows.Add(timeRow);

            CooldownForm.CooldownRow tierRow = new CooldownForm.CooldownRow();
            tierRow.Key = "tier";
            tierRow.Name = "Тип лотоса";
            tierRow.CustomRight = snap.TierShort;
            tierRow.Remaining = 0; tierRow.Total = 0;
            rows.Add(tierRow);

            CooldownForm.CooldownRow poolRow = new CooldownForm.CooldownRow();
            poolRow.Key = "pool";
            poolRow.Name = snap.FullExpected ? "Пул полон — забери" : "В пуле (по таймеру)";
            poolRow.CustomRight = snap.ExpectedInPool + "/" + snap.MaxLotuses;
            poolRow.Charges = snap.ExpectedInPool;
            poolRow.MaxCharges = snap.MaxLotuses;
            poolRow.Remaining = 0; poolRow.Total = 0;
            rows.Add(poolRow);
            return rows;
        }

        /// <summary>Обновляет панель «Контроллер лотосов» по состоянию GSI (вызывается из UI-потока).</summary>
        public void UpdateLotusControllerPanel(GsiState st)
        {
            try
            {
                bool enabled = _settings != null && _settings.LotusControllerEnabled;
                if (!enabled)
                {
                    if (_lotusForm != null && _lotusForm.Visible) _lotusForm.Hide();
                    ResetLotusTracker();
                    return;
                }
                bool inMatch = st != null && st.IsPlaying && st.ClockTime >= 0 && !st.IsMenuState && st.HeroId > 0;
                if (!inMatch)
                {
                    if (_lotusForm != null && _lotusForm.Visible) _lotusForm.Hide();
                    ResetLotusTracker();
                    return;
                }

                bool turbo = _settings.LotusTurboMode;
                int interval = LotusSchedule.IntervalFor(turbo);
                int clock = st.ClockTime;
                string mid = st.MatchId ?? "";
                if (_lotusLastInterval != interval)
                {
                    _lotusLastClock = -1;
                    _lotusFlashUntil = DateTime.MinValue;
                    _lotusLastInterval = interval;
                }
                if (!string.Equals(mid, _lotusMatchKey, StringComparison.Ordinal) || (_lotusLastClock >= 0 && clock < _lotusLastClock - 5))
                {
                    _lotusLastClock = -1;
                    _lotusFlashUntil = DateTime.MinValue;
                    _lotusMatchKey = mid;
                }
                // Момент спавна: игровое время перешло на следующий такт (например 179 -> 180 с).
                if (_lotusLastClock >= 0 && clock > _lotusLastClock)
                {
                    int prevCycle = _lotusLastClock / interval;
                    int curCycle = clock / interval;
                    if (curCycle > prevCycle && clock >= interval) _lotusFlashUntil = DateTime.Now.AddSeconds(5.0);
                }
                _lotusLastClock = clock;

                if (_lotusForm == null)
                {
                    _lotusForm = new CooldownForm();
                    _lotusForm.ShowInTaskbar = false;
                    _lotusForm.SetHeader("КОНТРОЛЛЕР ЛОТУСОВ", LotusHint(turbo), false);
                    _lotusForm.MovedByUser += delegate { SaveLotusControllerCustomPosition(); };
                }

                LotusSnapshot snap = LotusSchedule.Compute(clock, turbo);
                bool flash = DateTime.Now < _lotusFlashUntil;
                List<CooldownForm.CooldownRow> rows = BuildLotusRows(snap, flash);

                _lotusForm.SetHeader("КОНТРОЛЛЕР ЛОТУСОВ", LotusHint(turbo), false);
                _lotusForm.ApplyLook(_settings.EnemyCooldownScale / 100f, _settings.EnemyCooldownOpacity);
                bool wasVisible = _lotusForm.Visible;
                _lotusForm.SetRows(rows);
                if (!wasVisible)
                {
                    ApplyLotusControllerPosition();
                    _lotusForm.Show();
                }
                else
                {
                    ApplyLotusControllerPosition();
                }
                _lotusForm.KeepOnTop();
            }
            catch { }
        }
    }
}
