using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Контроллер лотосов: таймер следующего спавна в Lotus Pool (оба пула идут по одному таймеру).
    /// Когда шрайн лотоса виден на экране (Dota 2 на переднем плане, идёт матч), табличка с
    /// обратным отсчётом «приклеивается» к нему и следует за камерой; верхняя панель по центру
    /// служит запасным вариантом, когда шрайн не в кадре. Работает по времени игры из GSI.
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

        // Трекер шрайнов Lotus Pool на экране (см. LotusShrineVision) и оверлей-таблички у шрайнов.
        private System.Windows.Forms.Timer _lotusScanTimer = null;
        private LotusShrineOverlay _lotusShrineOverlay = null;
        private bool _lotusScanBusy = false;
        private int _lotusScanEpoch = 0;
        private Bitmap _lotusCapture = null;
        private Rectangle _lotusCaptureRect = Rectangle.Empty;
        private Rectangle _lotusCaptureScreen = Rectangle.Empty;
        private List<LotusShrineDetection> _lotusDetections = new List<LotusShrineDetection>();
        private DateTime _lotusLastDetectionAt = DateTime.MinValue;
        private DateTime _lotusNextScanAt = DateTime.MinValue;
        private bool _lotusHadTags = false;
        private bool _lotusHasSnapshot = false;
        private DateTime _lotusSnapAt = DateTime.MinValue;
        private int _lotusSnapClock = 0;
        private bool _lotusSnapPaused = false;
        private bool _lotusSnapTurbo = false;
        private string _lotusPreferredScale = null;

        private void InitLotusShrineTracker()
        {
            try
            {
                _lotusScanTimer = new System.Windows.Forms.Timer();
                _lotusScanTimer.Interval = 200;
                _lotusScanTimer.Tick += delegate { try { LotusShrineTick(); } catch { } };
                _lotusScanTimer.Start();
            }
            catch { }
        }

        private void DisposeLotusShrineTracker()
        {
            try { if (_lotusScanTimer != null) { _lotusScanTimer.Stop(); _lotusScanTimer.Dispose(); _lotusScanTimer = null; } } catch { }
            _lotusScanEpoch++;
            try { if (_lotusShrineOverlay != null) { _lotusShrineOverlay.Dispose(); _lotusShrineOverlay = null; } } catch { }
            try { if (_lotusCapture != null) { _lotusCapture.Dispose(); _lotusCapture = null; } } catch { }
            _lotusDetections.Clear();
            _lotusHadTags = false;
        }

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
            _lotusScanEpoch++;
            _lotusDetections.Clear();
            _lotusLastDetectionAt = DateTime.MinValue;
            _lotusNextScanAt = DateTime.MinValue;
            _lotusHadTags = false;
            _lotusHasSnapshot = false;
            if (_lotusShrineOverlay != null) _lotusShrineOverlay.Clear();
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
                    ? "Контроллер лотосов включён: таймер приклеивается к шрайну лотоса на экране"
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
                try { UpdateRuneTrackerPanel(LiveState()); } catch { }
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
                    if (_invokerClassicForm != null && _invokerClassicForm.Visible)
                    {
                        Rectangle ib = _invokerClassicForm.Bounds;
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

        private LotusSnapshot CurrentLotusSnapshot()
        {
            if (!_lotusHasSnapshot) return null;
            double elapsed = _lotusSnapPaused ? 0.0 : (DateTime.Now - _lotusSnapAt).TotalSeconds;
            if (elapsed < 0) elapsed = 0;
            if (elapsed > 3.0) elapsed = 3.0; // если GSI замер — не убегаем далеко вперёд
            int eff = _lotusSnapClock + (int)elapsed;
            return LotusSchedule.Compute(eff, _lotusSnapTurbo);
        }

        /// <summary>Показать/обновить таблички, приклеенные к видимым шрайнам Lotus Pool.</summary>
        private void RefreshLotusShrineOverlay()
        {
            try
            {
                bool show = _settings != null && _settings.LotusControllerEnabled && _lotusHadTags && _lotusDetections.Count > 0;
                if (!show)
                {
                    if (_lotusShrineOverlay != null) _lotusShrineOverlay.Clear();
                    return;
                }
                LotusSnapshot snap = CurrentLotusSnapshot();
                if (snap == null)
                {
                    if (_lotusShrineOverlay != null) _lotusShrineOverlay.Clear();
                    return;
                }
                if (_lotusShrineOverlay == null) _lotusShrineOverlay = new LotusShrineOverlay();
                bool flash = DateTime.Now < _lotusFlashUntil;
                Rectangle scr = Screen.PrimaryScreen.Bounds;
                double baseScale = Math.Max(0.5, scr.Height / 1080.0);
                float uiScale = (float)Math.Max(0.75, Math.Min(1.6, baseScale * (_settings.EnemyCooldownScale / 100.0)));
                int opacity = _settings.EnemyCooldownOpacity;
                List<LotusShrineTag> tags = new List<LotusShrineTag>();
                for (int i = 0; i < _lotusDetections.Count; i++)
                {
                    LotusShrineDetection d = _lotusDetections[i];
                    LotusShrineTag t = new LotusShrineTag();
                    t.AnchorX = d.CenterX;
                    // Носик таблички — к верхнему краю шрайна (центр верхней дуги пула);
                    // смещение пропорционально размеру найденного шаблона (масштабу камеры).
                    t.AnchorY = d.BoxTop + (int)Math.Round(d.BoxHeight * 0.051);
                    t.Remaining = snap.Remaining;
                    t.Interval = snap.Interval;
                    t.NextSpawnAt = snap.NextSpawnAt;
                    t.TierShort = snap.TierShort;
                    t.Expected = snap.ExpectedInPool;
                    t.Max = snap.MaxLotuses;
                    t.Full = snap.FullExpected;
                    t.Flash = flash;
                    t.Turbo = snap.Turbo;
                    tags.Add(t);
                }
                _lotusShrineOverlay.SetTags(tags, uiScale, opacity);
            }
            catch { }
        }

        /// <summary>Обновляет панель/таймер контроллера лотосов по состоянию GSI (вызывается из UI-потока).</summary>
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
                _lotusSnapClock = clock;
                _lotusSnapAt = DateTime.Now;
                _lotusSnapPaused = st.Paused;
                _lotusSnapTurbo = turbo;
                _lotusHasSnapshot = true;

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
                _lotusForm.SetRows(rows);
                ApplyLotusControllerPosition();

                // Если шрайн виден на экране — таймер уже «приклеен» к нему табличкой, верхнюю панель прячем.
                bool attached = _lotusHadTags && _lotusDetections.Count > 0;
                if (attached)
                {
                    if (_lotusForm.Visible) _lotusForm.Hide();
                }
                else
                {
                    if (!_lotusForm.Visible) _lotusForm.Show();
                    _lotusForm.KeepOnTop();
                }
                RefreshLotusShrineOverlay();
            }
            catch { }
        }

        private void LotusShrineTick()
        {
            GsiState st = LiveState();
            bool active = !_demo && _settings != null && _settings.LotusControllerEnabled &&
                          SteamLocator.IsDotaRunning() && SteamLocator.IsDotaForeground() &&
                          st != null && st.IsPlaying && st.ClockTime >= 0 && !st.IsMenuState && st.HeroId > 0;
            if (!active)
            {
                if (_lotusHadTags || _lotusDetections.Count > 0)
                {
                    _lotusScanEpoch++;
                    _lotusHadTags = false;
                    _lotusDetections.Clear();
                    _lotusLastDetectionAt = DateTime.MinValue;
                    _lotusNextScanAt = DateTime.MinValue;
                    RefreshLotusShrineOverlay();
                    UpdateLotusControllerPanel(st);
                }
                return;
            }
            if (_lotusScanBusy) return;
            if (SystemGuard.AutoPaused("контроллер лотосов")) return;
            DateTime now = DateTime.Now;
            if (now < _lotusNextScanAt) return;
            bool haveFresh = _lotusHadTags && _lotusDetections.Count > 0;
            // Если шрайн пропал из кадра — держим табличку не дольше ~0.5 с (перекрытие/миг камеры),
            // затем скрываем и возвращаем запасную верхнюю панель.
            if (haveFresh && _lotusLastDetectionAt != DateTime.MinValue && (now - _lotusLastDetectionAt).TotalMilliseconds > 520)
            {
                _lotusDetections.Clear();
                _lotusHadTags = false;
                haveFresh = false;
                RefreshLotusShrineOverlay();
                UpdateLotusControllerPanel(st);
            }
            int intervalMs = haveFresh ? 200 : 1000;
            _lotusNextScanAt = now.AddMilliseconds(intervalMs);

            Rectangle scr = Screen.PrimaryScreen.Bounds;
            int top = (int)Math.Round(scr.Height * 0.06);
            int bottom = (int)Math.Round(scr.Height * 0.19);
            int h = Math.Max(60, scr.Height - top - bottom);
            Rectangle capRect = new Rectangle(scr.Left, scr.Top + top, scr.Width, h);
            if (_lotusCapture == null || _lotusCaptureRect != capRect || _lotusCaptureScreen != scr)
            {
                try { if (_lotusCapture != null) _lotusCapture.Dispose(); } catch { }
                _lotusCapture = null;
                try { _lotusCapture = new Bitmap(capRect.Width, capRect.Height, PixelFormat.Format24bppRgb); } catch { return; }
                _lotusCaptureRect = capRect;
                _lotusCaptureScreen = scr;
            }
            _lotusScanBusy = true;
            int epoch = _lotusScanEpoch;
            Bitmap cap = _lotusCapture;
            Rectangle capR = capRect;
            Rectangle screenR = scr;
            string preferredScale = _lotusPreferredScale;
            try
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    List<LotusShrineDetection> res = null;
                    try
                    {
                        using (Graphics g = Graphics.FromImage(cap))
                            g.CopyFromScreen(capR.Left, capR.Top, 0, 0, capR.Size, CopyPixelOperation.SourceCopy);
                        // На карте в кадре бывает максимум один шрайн: останавливаемся на первой находке,
                        // начиная с выученного масштаба камеры (std/alt).
                        res = LotusShrineVision.DetectRegion(cap, capR, screenR.Height,
                            LotusShrineVision.DefaultThreshold, preferredScale, true);
                    }
                    catch { res = null; }
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (!IsDisposed) HandleLotusScanResult(epoch, res);
                        });
                    }
                    catch { _lotusScanBusy = false; }
                });
            }
            catch { _lotusScanBusy = false; }
        }

        private void HandleLotusScanResult(int epoch, List<LotusShrineDetection> res)
        {
            _lotusScanBusy = false;
            if (epoch != _lotusScanEpoch || IsDisposed) return;
            DateTime now = DateTime.Now;
            bool wasHad = _lotusHadTags;
            if (res != null)
            {
                if (res.Count > 0)
                {
                    _lotusPreferredScale = res[0].ScaleKey;
                    _lotusDetections = new List<LotusShrineDetection>(res);
                    _lotusLastDetectionAt = now;
                    _lotusHadTags = true;
                }
                else if (wasHad && _lotusLastDetectionAt != DateTime.MinValue &&
                         (now - _lotusLastDetectionAt).TotalMilliseconds <= 520)
                {
                    // Короткое пропадание (перекрыли героем/эффектом) — держим прежнюю позицию.
                }
                else
                {
                    _lotusDetections.Clear();
                    _lotusLastDetectionAt = DateTime.MinValue;
                    _lotusHadTags = false;
                }
            }
            RefreshLotusShrineOverlay();
            if (wasHad != _lotusHadTags)
            {
                // Переключаем «приклеенную» табличку <-> запасную верхнюю панель.
                UpdateLotusControllerPanel(LiveState());
            }
        }
    }
}
