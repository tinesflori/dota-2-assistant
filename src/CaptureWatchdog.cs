using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>Простые проверяемые правила watchdog-а захвата/OCR.</summary>
    public static class CaptureWatchdogUtil
    {
        public const double MinAwaySeconds = 2.0;
        public const double StuckScanSeconds = 12.0;
        public const int MaxCaptureFailStreak = 3;

        public static bool ShouldReinitOnForegroundReturn(double awaySeconds)
        {
            return awaySeconds >= MinAwaySeconds;
        }

        public static bool IsUnhealthyGap(double secondsSinceScan, int consecutiveFailures)
        {
            if (consecutiveFailures >= MaxCaptureFailStreak) return true;
            return secondsSinceScan >= StuckScanSeconds;
        }

        public static string DisplayChangeLabel(Rectangle oldB, Rectangle newB)
        {
            if (oldB.Width <= 0 || oldB.Height <= 0) return "экран " + newB.Width + "x" + newB.Height;
            if (oldB.Width != newB.Width || oldB.Height != newB.Height)
                return "разрешение " + oldB.Width + "x" + oldB.Height + " → " + newB.Width + "x" + newB.Height;
            return "смещение экрана (" + oldB.Left + "," + oldB.Top + ") → (" + newB.Left + "," + newB.Top + ")";
        }

        public static string FormatLogLine(DateTime at, string reason)
        {
            return at.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " watchdog: " + (reason ?? "");
        }
    }

    public partial class MainForm
    {
        // ============================ WATCHDOG ЗАХВАТА/OCR (v1.30.0) ============================
        // Следит за сменой разрешения/экрана, возвратом из alt-tab, ошибками захвата и «залипанием»
        // последнего скана ластхита. При проблеме переинициализирует захват и anchor OCR,
        // сбрасывает устаревшие состояния и пишет событие в reports\watchdog.log.

        private Rectangle _wdScreen = Rectangle.Empty;
        private bool _wdWasDotaForeground = false;
        private DateTime _wdAwaySince = DateTime.MinValue;
        private DateTime _wdLastReinitAt = DateTime.MinValue;
        private DateTime _wdLastUnhealthyReinitAt = DateTime.MinValue;
        private DateTime _wdLastScanOkAt = DateTime.MinValue;
        private int _wdCaptureFailStreak = 0;
        private string _wdLastReason = "";
        private DateTime _wdLastLogAt = DateTime.MinValue;

        private void InitCaptureWatchdog()
        {
            try
            {
                _wdScreen = Screen.PrimaryScreen.Bounds;
                _wdWasDotaForeground = SteamLocator.IsDotaForeground();
                _wdLastScanOkAt = DateTime.Now;
                _wdAwaySince = DateTime.MinValue;
            }
            catch { }
        }

        private void CaptureWatchdogTick()
        {
            try
            {
                Rectangle scr = Screen.PrimaryScreen.Bounds;
                if (_wdScreen == Rectangle.Empty) _wdScreen = scr;
                if (scr != _wdScreen)
                {
                    string reason = CaptureWatchdogUtil.DisplayChangeLabel(_wdScreen, scr);
                    _wdScreen = scr;
                    CaptureWatchdogReinit(reason, true);
                }
                if (_demo) return;
                bool running = SteamLocator.IsDotaRunning();
                bool fg = running && SteamLocator.IsDotaForeground();
                if (fg && !_wdWasDotaForeground && _wdAwaySince != DateTime.MinValue)
                {
                    double away = (DateTime.UtcNow - _wdAwaySince).TotalSeconds;
                    if (CaptureWatchdogUtil.ShouldReinitOnForegroundReturn(away))
                        CaptureWatchdogReinit("возврат в Dota после alt-tab (" + ((int)Math.Round(away)).ToString(CultureInfo.InvariantCulture) + " с)", false);
                    _wdAwaySince = DateTime.MinValue;
                }
                else if (!fg && _wdWasDotaForeground && running)
                {
                    _wdAwaySince = DateTime.UtcNow;
                }
                if (!running) _wdAwaySince = DateTime.MinValue;
                _wdWasDotaForeground = fg;

                GsiState st = LiveState();
                bool lhShouldRun = _settings != null && _settings.LastHitHelperEnabled && !_safeModeActive && fg &&
                                   st != null && st.IsPlaying && st.HeroId > 0 && st.HeroAlive;
                if (lhShouldRun)
                {
                    DateTime now = DateTime.Now;
                    DateTime lastOk = _wdLastScanOkAt == DateTime.MinValue ? now : _wdLastScanOkAt;
                    double gap = (now - lastOk).TotalSeconds;
                    if (CaptureWatchdogUtil.IsUnhealthyGap(gap, _wdCaptureFailStreak) && (now - _wdLastUnhealthyReinitAt).TotalSeconds >= 20.0)
                    {
                        _wdLastUnhealthyReinitAt = now;
                        string why = _wdCaptureFailStreak >= CaptureWatchdogUtil.MaxCaptureFailStreak
                            ? ("ошибки захвата подряд: " + _wdCaptureFailStreak)
                            : ("нет успешных сканов " + ((int)gap).ToString(CultureInfo.InvariantCulture) + " с");
                        CaptureWatchdogReinit("захват/OCR залип (" + why + ")", false);
                    }
                }
                else
                {
                    _wdLastScanOkAt = DateTime.Now;
                    _wdCaptureFailStreak = 0;
                }
            }
            catch { }
        }

        /// <summary>Вызывается из фонового потока захвата при ошибке CopyFromScreen/анализа кадра.</summary>
        private void CaptureWatchdogReportCaptureError(string message)
        {
            if (_demo) return;
            _wdCaptureFailStreak++;
            if (_wdCaptureFailStreak >= CaptureWatchdogUtil.MaxCaptureFailStreak && (DateTime.Now - _wdLastReinitAt).TotalSeconds >= 10.0)
                CaptureWatchdogReinit("ошибка захвата экрана: " + (message ?? ""), false);
        }

        private void CaptureWatchdogReinit(string reason, bool displayChanged)
        {
            DateTime now = DateTime.Now;
            if (reason == _wdLastReason && (now - _wdLastLogAt).TotalSeconds < 2.0) return;
            _wdLastReason = reason ?? "";
            _wdLastLogAt = now;
            _wdLastReinitAt = now;
            _wdLastScanOkAt = now;
            _wdCaptureFailStreak = 0;
            try
            {
                Directory.CreateDirectory(AppPaths.ReportsDir);
                File.AppendAllText(Path.Combine(AppPaths.ReportsDir, "watchdog.log"),
                    CaptureWatchdogUtil.FormatLogLine(now, reason) + Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }
            try { LhDiagEvent("watchdog: " + reason); } catch { }
            try
            {
                // Устаревшие фоновые результаты отбрасываем (epoch), буфер захвата пересоздаём,
                // запомненную позицию числа урона сбрасываем — OCR заново найдёт HUD.
                _lastHitEpoch++;
                _lastHitBusy = false;
                if (_lastHitCapture != null) { try { _lastHitCapture.Dispose(); } catch { } _lastHitCapture = null; }
                _lastHitCaptureRect = Rectangle.Empty;
                _lastHitScreenRect = Rectangle.Empty;
                _lastHitNextScanAt = DateTime.MinValue;
                _lastHitNextReadAt = DateTime.MinValue;
                _lastHitPendingDamage = 0;
                _lastHitPendingDamageCount = 0;
                HeroDamageReader.ResetLayoutAnchor();
                if (displayChanged)
                {
                    _lastHitDamage = 0;
                    _lastHitDamageSig = "";
                    _lastHitDamageAt = DateTime.MinValue;
                    try { ResetMinimapTracking(); } catch { }
                }
                ClearLastHitTracks();
                HideLastHitStars();
            }
            catch { }
            try { if (!_demo) SetFoot("🔄 Захват перезапущен: " + reason); } catch { }
        }
    }
}
