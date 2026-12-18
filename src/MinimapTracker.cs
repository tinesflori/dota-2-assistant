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

        private const int ContactKey = -1;            // ключ метки «неизвестный враг вплотную/поверх нашей иконки»
        private const int ScanIntervalMs = 200;       // таймер мини-карты тикает каждые 300 мс — успеваем каждый тик
        private const int DiscoveryIntervalMs = 700;  // как часто пересканировать ВСЕХ героев, пока враги не найдены

        private class EnemyLastSeen
        {
            public int HeroId; // 0 — неизвестный враг (контакт), иначе id героя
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
        // Враги, найденные прямо на мини-карте (по красной стрелке), когда список врагов ещё неизвестен
        // (например, демо-режим или матч без GSI-драфта / ручного выбора).
        private readonly HashSet<int> _minimapAutoEnemies = new HashSet<int>();
        private DateTime _minimapDiscoveryLastUtc = DateTime.MinValue;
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
            _minimapAutoEnemies.Clear();
            _minimapDiscoveryLastUtc = DateTime.MinValue;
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
                if (age > MinimapOverlayForm.LingerSeconds) { aged.Add(kv.Key); continue; }
                MinimapOverlayForm.Marker m = new MinimapOverlayForm.Marker();
                m.HeroId = e.HeroId;
                m.NormX = e.NormX;
                m.NormY = e.NormY;
                m.VisibleNow = age <= MinimapOverlayForm.FreshSeconds;
                m.AgeSeconds = age;
                marks.Add(m);
            }
            foreach (int id in aged) _enemyLastSeen.Remove(id);
            _minimapOverlay.SetMarkers(marks);
            _minimapOverlay.KeepOnTop();
        }

        /// <summary>
        /// Во время матча (таймер каждые 300 мс) ищет иконки вражеских героев на мини-карте и обновляет метки последнего места.
        /// Метка последнего места живёт ~3 секунды после того, как герой пропал из видимости, и плавно гаснет.
        /// </summary>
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
            if ((DateTime.Now - _minimapScanLast).TotalMilliseconds < ScanIntervalMs) return;

            List<int> known = EnemyIdsForMinimap(st);
            List<int> scanIds = new List<int>(known);
            foreach (int id in _minimapAutoEnemies)
                if (id > 0 && !scanIds.Contains(id)) scanIds.Add(id);

            int ownHero = st.HeroId;
            bool canContact = ownHero > 0 && MinimapAssets.HasIcon(ownHero);

            // Если враги ещё не определены (демо-режим, матч без драфта/ручного выбора) —
            // ищем на мини-карте ЛЮБЫХ героев (быстрый двухэтапный проход) и берём только тех,
            // у кого красная стрелка врага. После находок сканируем уже только найденных врагов (быстро).
            bool discovery = false;
            if (known.Count == 0 && _minimapAutoEnemies.Count < 5 &&
                (DateTime.UtcNow - _minimapDiscoveryLastUtc).TotalMilliseconds >= DiscoveryIntervalMs)
                discovery = true;
            if (!discovery && scanIds.Count == 0 && !canContact) return;
            if (!MinimapAssets.IsReady)
            {
                MinimapAssets.EnsureAllAsync();
                return;
            }
            _minimapScanBusy = true;
            _minimapScanLast = DateTime.Now;
            if (discovery) _minimapDiscoveryLastUtc = DateTime.UtcNow;
            int epoch = ++_minimapEpoch;
            Rectangle rect = MinimapRect();
            List<int> scannedIds = new List<int>(scanIds);
            List<int> trackedIds = new List<int>(scanIds);
            bool disc = discovery;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<int, MinimapDetection> dets = null;
                bool ownContact = false;
                float ownCx = 0f, ownCy = 0f;
                try
                {
                    using (Bitmap region = new Bitmap(rect.Width, rect.Height, PixelFormat.Format24bppRgb))
                    {
                        using (Graphics g = Graphics.FromImage(region))
                            g.CopyFromScreen(rect.Left, rect.Top, 0, 0, rect.Size, CopyPixelOperation.SourceCopy);
                        float scale = rect.Width / 256f;
                        if (disc)
                        {
                            List<int> exclude = new List<int>();
                            if (ownHero > 0) exclude.Add(ownHero);
                            Dictionary<int, MinimapDetection> all = MinimapVision.DetectAllHeroes(region, scale, exclude);
                            Dictionary<int, MinimapDetection> conf = new Dictionary<int, MinimapDetection>();
                            foreach (KeyValuePair<int, MinimapDetection> kv in all)
                                if (kv.Value != null && kv.Value.Score >= MinimapVision.MinScore) conf[kv.Key] = kv.Value;
                            MinimapVision.AnalyzeArrows(region, conf.Values);
                            dets = conf;
                        }
                        else if (scannedIds.Count > 0)
                        {
                            dets = MinimapVision.Detect(region, scannedIds, scale);
                        }

                        // Свой герой: если его иконка на мини-карте обведена ещё и красной стрелкой вплотную
                        // (враг стоит вплотную/поверх — его собственная иконка перекрыта нашей), запоминаем контакт.
                        if (canContact)
                        {
                            List<int> ownList = new List<int>();
                            ownList.Add(ownHero);
                            Dictionary<int, MinimapDetection> ownAll = MinimapVision.DetectAll(region, ownList, scale);
                            MinimapDetection od;
                            if (ownAll.TryGetValue(ownHero, out od) && od != null && od.Score >= 0.45)
                            {
                                ownCx = od.CenterX;
                                ownCy = od.CenterY;
                                MinimapVision.AnalyzeArrows(region, new MinimapDetection[] { od });
                                ownContact = od.RedTouchesBox && od.RedComponent >= 14;
                            }
                        }
                    }
                }
                catch { dets = null; ownContact = false; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (!IsDisposed) OnMinimapDetected(epoch, dets, trackedIds, rect, disc, ownHero, ownContact, ownCx, ownCy);
                    });
                }
                catch { _minimapScanBusy = false; }
            });
        }

        private void OnMinimapDetected(int epoch, Dictionary<int, MinimapDetection> dets, List<int> trackedIds, Rectangle rect, bool discovery, int ownHero, bool ownContact, float ownCx, float ownCy)
        {
            _minimapScanBusy = false;
            if (epoch != _minimapEpoch) return;
            if (rect.Width <= 0 || rect.Height <= 0) return;
            DateTime now = DateTime.UtcNow;

            Dictionary<int, MinimapDetection> enemyDets = new Dictionary<int, MinimapDetection>();
            if (discovery)
            {
                if (dets != null)
                {
                    foreach (KeyValuePair<int, MinimapDetection> kv in dets)
                    {
                        MinimapDetection d = kv.Value;
                        if (d == null || d.Score < MinimapVision.MinScore) continue;
                        if (!d.EnemyArrow) continue;
                        if (kv.Key == ownHero) continue;
                        enemyDets[kv.Key] = d;
                        if (!_minimapAutoEnemies.Contains(kv.Key) && _minimapAutoEnemies.Count < 5)
                            _minimapAutoEnemies.Add(kv.Key);
                    }
                }
            }
            else if (dets != null)
            {
                foreach (KeyValuePair<int, MinimapDetection> kv in dets)
                {
                    MinimapDetection d = kv.Value;
                    if (d == null || d.Score < MinimapVision.MinScore) continue;
                    enemyDets[kv.Key] = d;
                }
            }

            // Если рядом с нами уже видна отдельная иконка врага (с красной стрелкой) — это его стрелка,
            // отдельная анонимная метка контакта не нужна.
            if (ownContact)
            {
                float scale = Math.Max(0.5f, rect.Width / 256f);
                float maxDist = 36f * scale;
                foreach (MinimapDetection ed in enemyDets.Values)
                {
                    float dx = ed.CenterX - ownCx, dy = ed.CenterY - ownCy;
                    if (dx * dx + dy * dy <= maxDist * maxDist) { ownContact = false; break; }
                }
            }

            HashSet<int> tracked = new HashSet<int>();
            if (trackedIds != null) foreach (int id in trackedIds) tracked.Add(id);
            foreach (int id in _minimapAutoEnemies) tracked.Add(id);
            List<int> remove = new List<int>();
            foreach (int id in _enemyLastSeen.Keys)
                if (id != ContactKey && !tracked.Contains(id)) remove.Add(id);
            foreach (int id in remove) _enemyLastSeen.Remove(id);

            foreach (KeyValuePair<int, MinimapDetection> kv in enemyDets)
            {
                MinimapDetection d = kv.Value;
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
            if (ownContact)
            {
                EnemyLastSeen ce;
                if (!_enemyLastSeen.TryGetValue(ContactKey, out ce))
                {
                    ce = new EnemyLastSeen();
                    ce.HeroId = 0;
                    _enemyLastSeen[ContactKey] = ce;
                }
                ce.NormX = Math.Max(0f, Math.Min(1f, ownCx / rect.Width));
                ce.NormY = Math.Max(0f, Math.Min(1f, ownCy / rect.Height));
                ce.LastSeenUtc = now;
                ce.Score = 1.0;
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
