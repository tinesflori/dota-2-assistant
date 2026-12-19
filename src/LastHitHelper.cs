using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Помощник ластхита: периодически снимает область экрана без HUD, находит полоски здоровья
    /// лайновых крипов и рисует над ними звёзды (зелёная — бить/денаить, красная — ждать).
    /// Урон героя читается с HUD (маленький кроп + Tesseract) и обновляется при смене предметов/уровня.
    /// </summary>
    public partial class MainForm
    {
        private System.Windows.Forms.Timer _lastHitTimer = null;
        private LastHitOverlay _lastHitOverlay = null;
        private ToolStripMenuItem _trayLastHitItem = null;
        private bool _lastHitBusy = false;
        private bool _lastHitActive = false;
        private bool _lastHitBarsWereVisible = false;
        private int _lastHitEpoch = 0;
        private int _lastHitDamage = 0;
        private string _lastHitDamageSig = "";
        private DateTime _lastHitDamageAt = DateTime.MinValue;
        private DateTime _lastHitNextReadAt = DateTime.MinValue;
        private Bitmap _lastHitCapture = null;
        private Rectangle _lastHitCaptureRect = Rectangle.Empty;
        private Rectangle _lastHitScreenRect = Rectangle.Empty;
        private GsiState _lastHitSigState = null;
        private string _lastHitCurrentSig = "";
        private DateTime _lastHitNextIdleScanAt = DateTime.MinValue;
        private byte[] _lastHitScanBuffer = null;

        private void InitLastHitHelper()
        {
            try
            {
                _lastHitTimer = new System.Windows.Forms.Timer();
                _lastHitTimer.Interval = 200; // 5 проверок в секунду (легче для CPU, достаточно для ластхита)
                _lastHitTimer.Tick += delegate { try { LastHitTick(); } catch { } };
                _lastHitTimer.Start();
            }
            catch { }
        }

        private void DisposeLastHitHelper()
        {
            try { if (_lastHitTimer != null) { _lastHitTimer.Stop(); _lastHitTimer.Dispose(); _lastHitTimer = null; } } catch { }
            try { if (_lastHitOverlay != null) { _lastHitOverlay.Dispose(); _lastHitOverlay = null; } } catch { }
            try { if (_lastHitCapture != null) { _lastHitCapture.Dispose(); _lastHitCapture = null; } } catch { }
        }

        private void UpdateLastHitTrayText()
        {
            try
            {
                if (_trayLastHitItem == null || _settings == null) return;
                _trayLastHitItem.Text = _settings.LastHitHelperEnabled ? "Помощник ластхита: вкл" : "Помощник ластхита: выкл";
            }
            catch { }
        }

        private void ToggleLastHitHelper()
        {
            try
            {
                if (_settings == null) return;
                _settings.LastHitHelperEnabled = !_settings.LastHitHelperEnabled;
                _settings.Save();
                UpdateLastHitTrayText();
                _lastHitEpoch++;
                if (!_settings.LastHitHelperEnabled) HideLastHitStars();
                SetFoot(_settings.LastHitHelperEnabled
                    ? "Помощник ластхита включён: зелёная ★ — бить/денаить, красная ★ — ждать"
                    : "Помощник ластхита выключен");
            }
            catch { }
        }

        private static string BuildLastHitDamageSignature(GsiState st)
        {
            if (st == null) return "";
            StringBuilder sb = new StringBuilder();
            sb.Append(st.HeroId).Append('|').Append(st.HeroLevel).Append('|');
            if (st.Abilities != null)
            {
                sb.Append("A:");
                foreach (GsiAbility a in st.Abilities)
                {
                    if (a == null || string.IsNullOrEmpty(a.Name)) continue;
                    sb.Append(a.Name).Append(':').Append(a.Level).Append(':').Append(a.AbilityActive ? 1 : 0).Append(';');
                }
            }
            sb.Append("|I:");
            if (st.Items != null)
            {
                foreach (GsiItem it in st.Items)
                {
                    if (it == null) continue;
                    sb.Append(it.Id).Append(':').Append(it.Key).Append(';');
                }
            }
            return sb.ToString();
        }

        private void LastHitTick()
        {
            GsiState st = LiveState();
            bool gsiDead = st != null && st.IsPlaying && st.HeroId > 0 && !st.HeroAlive;
            // Работаем, когда открыта Dota 2 (даже в демо-режиме без GSI), но герой не мёртв.
            // Звёзды показываем только поверх самой игры (при alt-tab помощник спит).
            bool active = !_demo && _settings != null && _settings.LastHitHelperEnabled &&
                          SteamLocator.IsDotaRunning() && SteamLocator.IsDotaForeground() && !gsiDead;
            if (!active)
            {
                if (_lastHitActive)
                {
                    _lastHitActive = false;
                    _lastHitEpoch++;
                    HideLastHitStars();
                }
                return;
            }
            _lastHitActive = true;

            if (!object.ReferenceEquals(st, _lastHitSigState))
            {
                _lastHitSigState = st;
                _lastHitCurrentSig = BuildLastHitDamageSignature(st);
            }
            if (_lastHitBusy) return;
            if (SystemGuard.AutoPaused("помощник ластхита"))
            {
                HideLastHitStars();
                return;
            }

            DateTime now = DateTime.Now;
            if (!_lastHitBarsWereVisible && now < _lastHitNextIdleScanAt) return;
            bool periodicDue = now >= _lastHitNextReadAt;
            bool needRead = (_lastHitCurrentSig != _lastHitDamageSig) ||
                            (periodicDue && (_lastHitDamage <= 0 || (now - _lastHitDamageAt).TotalSeconds > 3.0));

            Rectangle scr = Screen.PrimaryScreen.Bounds;
            int topMargin = (int)Math.Round(scr.Height * 0.06);
            int bottomExclude = (int)Math.Round(scr.Height * 0.19);
            Rectangle capRect = new Rectangle(scr.Left, scr.Top + topMargin, scr.Width,
                Math.Max(60, scr.Height - topMargin - bottomExclude));
            if (_lastHitCapture == null || _lastHitCaptureRect != capRect || _lastHitScreenRect != scr)
            {
                try { if (_lastHitCapture != null) _lastHitCapture.Dispose(); } catch { }
                _lastHitCapture = null;
                _lastHitCaptureRect = capRect;
                _lastHitScreenRect = scr;
                try { _lastHitCapture = new Bitmap(capRect.Width, capRect.Height, PixelFormat.Format24bppRgb); }
                catch { return; }
            }
            if (_lastHitCapture == null) return;

            _lastHitBusy = true;
            int epoch = _lastHitEpoch;
            int clock = (st != null && st.ClockTime > 0) ? st.ClockTime : 0;
            int oldDamage = _lastHitDamage;
            string sig = _lastHitCurrentSig;
            Bitmap cap = _lastHitCapture;
            Rectangle capR = capRect;
            Rectangle screenR = scr;
            int fullH = scr.Height;
            try
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    LastHitWorker(epoch, cap, capR, screenR, fullH, clock, needRead, oldDamage, sig);
                });
            }
            catch { _lastHitBusy = false; }
        }

        private void LastHitWorker(int epoch, Bitmap capBmp, Rectangle capRect, Rectangle screenRect,
            int fullScreenHeight, int clockSeconds, bool needRead, int oldDamage, string signature)
        {
            List<LastHitStarInfo> stars = null;
            int newDamage = 0;
            bool attempted = false;
            bool readOk = false;
            int barCount = 0;
            try
            {
                using (Graphics g = Graphics.FromImage(capBmp))
                {
                    g.CopyFromScreen(capRect.Left, capRect.Top, 0, 0, capRect.Size, CopyPixelOperation.SourceCopy);
                }
                byte[] scanBuf = _lastHitScanBuffer;
                List<CreepBarInfo> bars = LastHitVision.Detect(capBmp, capRect.X, capRect.Y, fullScreenHeight, ref scanBuf);
                _lastHitScanBuffer = scanBuf;
                barCount = bars.Count;
                int damage = oldDamage;
                if (bars.Count > 0 && needRead)
                {
                    attempted = true;
                    int d = HeroDamageReader.CaptureAndRead(screenRect);
                    if (d > 0)
                    {
                        newDamage = d;
                        readOk = true;
                        damage = d;
                    }
                }
                stars = new List<LastHitStarInfo>();
                if (bars.Count > 0 && damage > 0)
                {
                    for (int i = 0; i < bars.Count; i++)
                    {
                        CreepBarInfo b = bars[i];
                        LastHitStarInfo s = new LastHitStarInfo();
                        s.X = b.X + b.Width / 2;
                        s.Y = b.Y;
                        s.IsAlly = b.IsAlly;
                        s.EstimatedHp = LastHitVision.EstimateHp(b, clockSeconds);
                        s.Green = LastHitVision.ShouldHit(b, damage, clockSeconds);
                        stars.Add(s);
                    }
                }
            }
            catch { stars = null; }
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (!IsDisposed) HandleLastHitResult(epoch, stars, newDamage, readOk, attempted, barCount, signature);
                });
            }
            catch { _lastHitBusy = false; }
        }

        private void HandleLastHitResult(int epoch, List<LastHitStarInfo> stars, int newDamage, bool readOk,
            bool attempted, int barCount, string signature)
        {
            _lastHitBusy = false;
            if (epoch != _lastHitEpoch || !_lastHitActive)
            {
                HideLastHitStars();
                return;
            }
            DateTime now = DateTime.Now;
            if (readOk && newDamage > 0)
            {
                _lastHitDamage = newDamage;
                _lastHitDamageAt = now;
                _lastHitDamageSig = signature ?? "";
                _lastHitNextReadAt = now.AddSeconds(3.0);
            }
            else if (attempted)
            {
                _lastHitNextReadAt = now.AddMilliseconds(_lastHitDamage > 0 ? 1200 : 350);
            }
            _lastHitBarsWereVisible = barCount > 0;
            _lastHitNextIdleScanAt = barCount > 0 ? DateTime.MinValue : now.AddMilliseconds(450);
            if (stars != null && stars.Count > 0) ShowLastHitStars(stars);
            else HideLastHitStars();
        }

        private void ShowLastHitStars(List<LastHitStarInfo> stars)
        {
            try
            {
                if (_lastHitOverlay == null) _lastHitOverlay = new LastHitOverlay();
                _lastHitOverlay.SetStars(stars);
            }
            catch { }
        }

        private void HideLastHitStars()
        {
            try { if (_lastHitOverlay != null) _lastHitOverlay.HideAll(); } catch { }
        }
    }
}
