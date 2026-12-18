using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ МЕТКИ ПОСЛЕДНЕГО МЕСТОНАХОЖДЕНИЯ ВРАГОВ НА МИНИ-КАРТЕ ============================

        private class EnemyLastSeen
        {
            public int HeroId;
            public float NormX;
            public float NormY;
            public DateTime LastSeenUtc;
            public double Score;
        }

        private MinimapOverlayForm _minimapOverlay = null;
        private bool _minimapScanBusy = false;
        private DateTime _minimapScanLast = DateTime.MinValue;
        private int _minimapEpoch = 0;
        private readonly Dictionary<int, EnemyLastSeen> _enemyLastSeen = new Dictionary<int, EnemyLastSeen>();
        private ToolStripMenuItem _trayMinimapItem = null;
        private Dictionary<string, int> _heroIdByName = null;

        /// <summary>Область мини-карты (правый нижний угол; доли экрана, откалибровано на 1920×1080).</summary>
        private static Rectangle MinimapRect()
        {
            Rectangle scr = Screen.PrimaryScreen.Bounds;
            int w = (int)Math.Round(scr.Width * (256.0 / 1920.0));
            int h = (int)Math.Round(scr.Height * (256.0 / 1080.0));
            if (w < 64) w = 64;
            if (h < 64) h = 64;
            return new Rectangle(scr.Right - w, scr.Bottom - h, w, h);
        }

        private int HeroIdByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            if (_heroIdByName == null)
            {
                Dictionary<string, int> d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    Dictionary<int, HeroInfo> meta = OpenDota.GetHeroesMeta();
                    foreach (KeyValuePair<int, HeroInfo> kv in meta)
                    {
                        if (kv.Value == null || string.IsNullOrEmpty(kv.Value.Name)) continue;
                        d[kv.Value.Name] = kv.Key;
                    }
                }
                catch { }
                _heroIdByName = d;
            }
            int id;
            if (_heroIdByName.TryGetValue(name.Trim(), out id)) return id;
            return 0;
        }

        private List<int> EnemyIdsForMinimap(GsiState st)
        {
            List<int> ids = new List<int>();
            // Имена, уже определённые для окна «КД врагов» (ручной выбор или авто-пик/драфт), имеют приоритет.
            if (_enemyPanelNames != null && _enemyPanelNames.Count > 0)
            {
                foreach (string n in _enemyPanelNames)
                {
                    int id = HeroIdByName(n);
                    if (id > 0 && !ids.Contains(id)) ids.Add(id);
                }
            }
            if (ids.Count == 0 && st != null)
            {
                List<int> gsi = GetEnemyHeroIds(st);
                if (gsi != null) foreach (int id in gsi) if (id > 0 && !ids.Contains(id)) ids.Add(id);
            }
            if (ids.Count == 0 && _enemyHeroIds != null)
                foreach (int id in _enemyHeroIds) if (id > 0 && !ids.Contains(id)) ids.Add(id);
            if (ids.Count > 5) ids.RemoveRange(5, ids.Count - 5);
            return ids;
        }

        private void ResetMinimapTracking()
        {
            _enemyLastSeen.Clear();
            _minimapScanBusy = false;
            _minimapEpoch++;
            try { UpdateMinimapMarkers(); } catch { }
        }

        private void EnsureMinimapOverlay()
        {
            Rectangle rect = MinimapRect();
            if (_minimapOverlay == null)
            {
                _minimapOverlay = new MinimapOverlayForm();
                _minimapOverlay.ShowInTaskbar = false;
            }
            if (_minimapOverlay.Bounds != rect) _minimapOverlay.Bounds = rect;
            if (!_minimapOverlay.Visible) _minimapOverlay.Show();
            _minimapOverlay.KeepOnTop();
        }

        private void HideMinimapOverlay()
        {
            try { if (_minimapOverlay != null && _minimapOverlay.Visible) _minimapOverlay.Hide(); } catch { }
        }

        private void UpdateMinimapMarkers()
        {
            if (_minimapOverlay == null) return;
            List<MinimapOverlayForm.Marker> marks = new List<MinimapOverlayForm.Marker>();
            DateTime now = DateTime.UtcNow;
            List<int> aged = new List<int>();
            foreach (KeyValuePair<int, EnemyLastSeen> kv in _enemyLastSeen)
            {
                EnemyLastSeen e = kv.Value;
                double age = (now - e.LastSeenUtc).TotalSeconds;
                if (age > 240) { aged.Add(kv.Key); continue; }
                MinimapOverlayForm.Marker m = new MinimapOverlayForm.Marker();
                m.HeroId = e.HeroId;
                m.NormX = e.NormX;
                m.NormY = e.NormY;
                m.VisibleNow = age <= 1.8;
                m.AgeSeconds = age;
                marks.Add(m);
            }
            foreach (int id in aged) _enemyLastSeen.Remove(id);
            _minimapOverlay.SetMarkers(marks);
            _minimapOverlay.KeepOnTop();
        }

        /// <summary>Раз в ~0.65 с во время матча ищет иконки вражеских героев на мини-карте и обновляет метки последнего места.</summary>
        private void MinimapTrackTick(GsiState st)
        {
            if (_settings == null || !_settings.MinimapOverlayEnabled)
            {
                HideMinimapOverlay();
                return;
            }
            bool dotaRun = SteamLocator.IsDotaRunning();
            bool inMatch = st != null && st.IsPlaying && st.ClockTime >= 0 && st.HeroId > 0 && !st.IsMenuState;
            if (!dotaRun || !inMatch)
            {
                HideMinimapOverlay();
                return;
            }
            EnsureMinimapOverlay();
            UpdateMinimapMarkers();
            if (_minimapScanBusy) return;
            if ((DateTime.Now - _minimapScanLast).TotalMilliseconds < 650) return;
            List<int> ids = EnemyIdsForMinimap(st);
            if (ids.Count == 0) return;
            if (!MinimapAssets.IsReady)
            {
                MinimapAssets.EnsureAllAsync();
                return;
            }
            _minimapScanBusy = true;
            _minimapScanLast = DateTime.Now;
            int epoch = ++_minimapEpoch;
            Rectangle rect = MinimapRect();
            List<int> idsCopy = new List<int>(ids);
            ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<int, MinimapDetection> dets = null;
                try
                {
                    using (Bitmap region = new Bitmap(rect.Width, rect.Height, PixelFormat.Format24bppRgb))
                    {
                        using (Graphics g = Graphics.FromImage(region))
                            g.CopyFromScreen(rect.Left, rect.Top, 0, 0, rect.Size, CopyPixelOperation.SourceCopy);
                        dets = MinimapVision.Detect(region, idsCopy, rect.Width / 256f);
                    }
                }
                catch { dets = null; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (!IsDisposed) OnMinimapDetected(epoch, dets, idsCopy, rect);
                    });
                }
                catch { _minimapScanBusy = false; }
            });
        }

        private void OnMinimapDetected(int epoch, Dictionary<int, MinimapDetection> dets, List<int> scannedIds, Rectangle rect)
        {
            _minimapScanBusy = false;
            if (epoch != _minimapEpoch) return;
            if (rect.Width <= 0 || rect.Height <= 0) return;
            DateTime now = DateTime.UtcNow;
            HashSet<int> scanned = new HashSet<int>();
            if (scannedIds != null) foreach (int id in scannedIds) scanned.Add(id);
            List<int> remove = new List<int>();
            foreach (int id in _enemyLastSeen.Keys) if (!scanned.Contains(id)) remove.Add(id);
            foreach (int id in remove) _enemyLastSeen.Remove(id);
            if (dets != null)
            {
                foreach (KeyValuePair<int, MinimapDetection> kv in dets)
                {
                    MinimapDetection d = kv.Value;
                    if (d == null || d.Score < MinimapVision.MinScore) continue;
                    EnemyLastSeen e;
                    if (!_enemyLastSeen.TryGetValue(kv.Key, out e))
                    {
                        e = new EnemyLastSeen();
                        e.HeroId = kv.Key;
                        _enemyLastSeen[kv.Key] = e;
                    }
                    e.NormX = Math.Max(0f, Math.Min(1f, d.CenterX / rect.Width));
                    e.NormY = Math.Max(0f, Math.Min(1f, d.CenterY / rect.Height));
                    e.LastSeenUtc = now;
                    e.Score = d.Score;
                }
            }
            UpdateMinimapMarkers();
        }

        private void ToggleMinimapOverlay()
        {
            try
            {
                _settings.MinimapOverlayEnabled = !_settings.MinimapOverlayEnabled;
                _settings.Save();
                UpdateMinimapTrayText();
                if (!_settings.MinimapOverlayEnabled) HideMinimapOverlay();
                SetFoot(_settings.MinimapOverlayEnabled ? "Метки врагов на мини-карте включены" : "Метки врагов на мини-карте выключены");
                try { MinimapTrackTick(LiveState()); } catch { }
            }
            catch { }
        }

        private void UpdateMinimapTrayText()
        {
            try
            {
                if (_trayMinimapItem == null || _settings == null) return;
                _trayMinimapItem.Text = _settings.MinimapOverlayEnabled ? "Метки врагов на мини-карте: вкл" : "Метки врагов на мини-карте: выкл";
            }
            catch { }
        }
    }
}
