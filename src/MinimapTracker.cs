using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ МЕТКИ ПОСЛЕДНЕГО МЕСТОНАХОЖДЕНИЯ ВРАГОВ НА МИНИ-КАРТЕ ============================

        private const int ContactKey = -1;            // ключ метки «неизвестный враг вплотную/поверх нашей иконки»
        private const int ScanIntervalMs = 500;       // таймер мини-карты тикает каждые 300 мс — фактически сканируем раз в ~600 мс
        private const int DiscoveryIntervalMs = 15000; // как часто пересканировать ВСЕХ героев, пока враги не найдены (тяжёлый проход)
        private const double GeometryRefreshSeconds = 1.5;      // пока геометрия мини-карты ещё не найдена/не стабильна
        private const double GeometryStableRefreshSeconds = 5.0; // когда уже найдена — перепроверяем реже (меньше полных скриншотов)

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

        // Автоопределение геометрии мини-карты: внутренний квадрат карты (экранные координаты), сторона
        // (слева/справа — у игроков по-разному), реальный масштаб иконок героев (Minimap Hero Size 50–200%,
        // разрешение, Extra Large Minimap). Обновляется в фоне каждые ~1.5 с.
        private Rectangle _minimapMapRect = Rectangle.Empty;
        private float _minimapIconScale = 0.608f;
        private string _minimapSide = "";
        private bool _minimapGeometryStrong = false;
        private DateTime _minimapGeometryLastUtc = DateTime.MinValue;
        private bool _minimapGeometryBusy = false;
        private int _minimapGeometryEpoch = 0;
        private Bitmap _minimapGeometryCapture = null;
        private readonly object _minimapGeometryCaptureLock = new object();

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
            _minimapGeometryLastUtc = DateTime.MinValue; // перепроверить сторону/размер карты в новом матче
            _minimapScanBusy = false;
            _minimapEpoch++;
            try { UpdateMinimapMarkers(); } catch { }
        }

        private void EnsureMinimapOverlay()
        {
            Rectangle rect = _minimapMapRect;
            if (rect.Width < 40 || rect.Height < 40) return;
            if (_minimapOverlay == null)
            {
                _minimapOverlay = new MinimapOverlayForm();
                _minimapOverlay.ShowInTaskbar = false;
            }
            if (_minimapOverlay.Bounds != rect) _minimapOverlay.Bounds = rect;
            if (!_minimapOverlay.Visible) _minimapOverlay.Show();
            _minimapOverlay.KeepOnTop();
        }

        /// <summary>Фоновое автоопределение: где мини-карта (слева/справа), её квадрат и масштаб иконок героев.</summary>
        private void StartMinimapGeometryCheck(GsiState st)
        {
            _minimapGeometryBusy = true;
            _minimapGeometryLastUtc = DateTime.UtcNow;
            int epoch = ++_minimapGeometryEpoch;
            string accountId = st != null ? (st.AccountId ?? "") : "";
            int ownHero = st != null ? st.HeroId : 0;
            Rectangle scr = Screen.PrimaryScreen.Bounds;
            ThreadPool.QueueUserWorkItem(delegate
            {
                MinimapGeometry geo = null;
                float calibrated = 0f;
                try
                {
                    MinimapConfigHints hints = MinimapConfigHints.Read(accountId);
                    lock (_minimapGeometryCaptureLock)
                    {
                        // Один переиспользуемый полноэкранный буфер вместо новой аллокации ~6 МБ каждые 1.5–5 с.
                        Bitmap screen = AppServices.ScreenCapture.CaptureRegion(ref _minimapGeometryCapture, scr);
                        geo = MinimapLocator.Detect(screen, hints);
                        if (geo != null && geo.Rect.Width >= 40 && geo.Rect.Height >= 40)
                        {
                            Rectangle safe = Rectangle.Intersect(new Rectangle(0, 0, scr.Width, scr.Height), geo.Rect);
                            if (safe.Width >= 40 && safe.Height >= 40)
                            {
                                using (Bitmap map = screen.Clone(safe, PixelFormat.Format24bppRgb))
                                {
                                    float hintPx = hints != null ? hints.IconSizeHintPx(scr.Height) : 0f;
                                    float hintScale = hints != null && hints.HeroSize > 1 ? hints.IconScaleHint(scr.Height) : 0f;
                                    MinimapDetection own = ownHero > 0 ? MinimapVision.CalibrateIconSize(map, ownHero, hintPx) : null;
                                    if (own != null && own.IconSize >= 10)
                                    {
                                        float cal = own.IconSize / 34f;
                                        // Если конфиг Dota доступен и калибровка почти совпадает с ним (в пределах 15%),
                                        // берём стабильное значение из настроек — иначе перекрытая/окружённая иконка своего героя
                                        // может «плавать» на несколько пикселей между проверками.
                                        if (hintScale > 0.15f && Math.Abs(cal - hintScale) <= hintScale * 0.15f) cal = hintScale;
                                        calibrated = cal;
                                    }
                                    else if (hintScale > 0.15f) calibrated = hintScale;
                                    else calibrated = 0.608f * (scr.Height / 1080f);
                                    MinimapDiag.Log("geom side=" + geo.Side + " rect=" + geo.Rect + " strong=" + geo.Strong + " hint=" + (hints != null ? hints.Side + "/" + hints.HeroSize.ToString("0.#") : "none") + " own=" + (own != null ? own.IconSize + "@" + own.Score.ToString("0.00") : "null") + " hintScale=" + hintScale.ToString("0.000") + " cal=" + calibrated.ToString("0.000"));
                                }
                            }
                        }
                    }
                }
                catch (Exception ex) { geo = null; calibrated = 0f; MinimapDiag.Log("geom EX: " + ex.GetType().Name + ": " + ex.Message); }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (!IsDisposed) OnMinimapGeometry(epoch, geo, calibrated);
                    });
                }
                catch { _minimapGeometryBusy = false; }
            });
        }

        private void OnMinimapGeometry(int epoch, MinimapGeometry geo, float calibrated)
        {
            _minimapGeometryBusy = false;
            if (epoch != _minimapGeometryEpoch) return;
            if (geo == null || geo.Rect.Width < 40 || geo.Rect.Height < 40) return;
            Rectangle scr = Screen.PrimaryScreen.Bounds;
            Rectangle abs = geo.Rect;
            abs.Offset(scr.Left, scr.Top);
            if (abs.Width < 40 || abs.Height < 40) return;
            // Слабый (запасной по настройкам) результат не должен перебивать уже найденную визуально рамку карты.
            bool allowRect = geo.Strong || _minimapMapRect.IsEmpty;
            bool bigChange = allowRect && (_minimapMapRect.IsEmpty
                || Math.Abs(abs.X - _minimapMapRect.X) > 4 || Math.Abs(abs.Y - _minimapMapRect.Y) > 4
                || Math.Abs(abs.Width - _minimapMapRect.Width) > 4 || Math.Abs(abs.Height - _minimapMapRect.Height) > 4
                || (geo.Strong && geo.Side != _minimapSide && _minimapSide.Length > 0));
            if (bigChange)
            {
                MinimapDiag.Log("geometry apply side=" + geo.Side + " abs=" + abs + " strong=" + geo.Strong + " cal=" + calibrated.ToString("0.000"));
                _minimapMapRect = abs;
                _minimapSide = geo.Side;
                _minimapGeometryStrong = geo.Strong;
                _enemyLastSeen.Clear();
                _minimapEpoch++;
                if (_minimapOverlay != null)
                {
                    if (_minimapOverlay.Bounds != abs) _minimapOverlay.Bounds = abs;
                    UpdateMinimapMarkers();
                }
            }
            else if (geo.Strong)
            {
                _minimapSide = geo.Side;
                _minimapGeometryStrong = true;
            }
            if (calibrated > 0.15f) _minimapIconScale = Math.Max(0.3f, Math.Min(2.5f, calibrated));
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
            if (_safeModeActive)
            {
                HideMinimapOverlay();
                return;
            }
            if (_settings == null || !_settings.MinimapOverlayEnabled)
            {
                HideMinimapOverlay();
                return;
            }
            // Не тратим CPU на сканы мини-карты, пока окно Dota 2 не на переднем плане
            // (иначе в фоне зря крутится полный поиск героев по 121 иконке).
            if (!SteamLocator.IsDotaForeground())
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
            DateTime nowUtc = DateTime.UtcNow;
            double geomInterval = (!_minimapMapRect.IsEmpty && _minimapGeometryStrong) ? GeometryStableRefreshSeconds : GeometryRefreshSeconds;
            if (!_minimapGeometryBusy && (nowUtc - _minimapGeometryLastUtc).TotalSeconds >= geomInterval)
            {
                if (!SystemGuard.AutoPaused("поиск мини-карты"))
                {
                    try { StartMinimapGeometryCheck(st); } catch { _minimapGeometryBusy = false; }
                }
            }
            if (_minimapMapRect.IsEmpty || _minimapMapRect.Width < 40 || _minimapMapRect.Height < 40) return;
            EnsureMinimapOverlay();
            UpdateMinimapMarkers();
            if (_minimapScanBusy) return;
            if ((DateTime.Now - _minimapScanLast).TotalMilliseconds < ScanIntervalMs) return;
            if (SystemGuard.AutoPaused("сканирование мини-карты")) return;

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
            Rectangle rect = _minimapMapRect;
            float iconScale = _minimapIconScale;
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
                        float scale = iconScale;
                        MinimapDetection ownOd = null;
                        if (disc)
                        {
                            // Все герои включены (включая своего): свой герой нужен для контакта, но в враги не попадает.
                            Dictionary<int, MinimapDetection> all = MinimapVision.DetectAllHeroes(region, scale, null);
                            if (ownHero > 0) all.TryGetValue(ownHero, out ownOd);
                            if (ownOd != null && ownOd.Score < 0.45) ownOd = null;
                            Dictionary<int, MinimapDetection> conf = new Dictionary<int, MinimapDetection>();
                            foreach (KeyValuePair<int, MinimapDetection> kv in all)
                            {
                                if (kv.Key == ownHero) continue;
                                if (kv.Value != null && kv.Value.Score >= MinimapVision.MinScore) conf[kv.Key] = kv.Value;
                            }
                            // Стрелки анализируем одним проходом сразу для найденных врагов и своего героя.
                            List<MinimapDetection> toAnalyze = new List<MinimapDetection>(conf.Values);
                            if (canContact && ownOd != null) toAnalyze.Add(ownOd);
                            if (toAnalyze.Count > 0) MinimapVision.AnalyzeArrows(region, toAnalyze, scale);
                            dets = conf;
                        }
                        else
                        {
                            // Быстрый двухэтапный проход по известным врагам + своему герою (вместо полного DetectAll).
                            List<int> fastIds = new List<int>(scannedIds);
                            if (canContact && ownHero > 0 && !fastIds.Contains(ownHero)) fastIds.Add(ownHero);
                            Dictionary<int, MinimapDetection> fast = fastIds.Count > 0
                                ? MinimapVision.DetectFast(region, fastIds, scale)
                                : new Dictionary<int, MinimapDetection>();
                            dets = new Dictionary<int, MinimapDetection>();
                            foreach (KeyValuePair<int, MinimapDetection> kv in fast)
                            {
                                if (kv.Key == ownHero) continue;
                                if (kv.Value != null && kv.Value.Score >= MinimapVision.MinScore) dets[kv.Key] = kv.Value;
                            }
                            if (canContact && ownHero > 0)
                            {
                                MinimapDetection od;
                                if (fast.TryGetValue(ownHero, out od) && od != null && od.Score >= 0.45) ownOd = od;
                            }
                        }

                        // Свой герой: если его иконка на мини-карте обведена ещё и красной стрелкой вплотную
                        // (враг стоит вплотную/поверх — его собственная иконка перекрыта нашей), запоминаем контакт.
                        if (canContact && ownOd != null)
                        {
                            if (!disc) MinimapVision.AnalyzeArrows(region, new MinimapDetection[] { ownOd }, scale);
                            ownCx = ownOd.CenterX;
                            ownCy = ownOd.CenterY;
                            int minContactRed = Math.Max(7, (int)Math.Round(14f * Math.Max(0.4f, scale)));
                            ownContact = ownOd.RedTouchesBox && ownOd.RedComponent >= minContactRed;
                        }
                    }
                }
                catch (Exception ex) { dets = null; ownContact = false; MinimapDiag.Log("scan EX: " + ex.GetType().Name + ": " + ex.Message); }
                try
                {
                    StringBuilder dsb = new StringBuilder();
                    if (dets != null) foreach (KeyValuePair<int, MinimapDetection> kv in dets) dsb.Append(kv.Key + ":" + kv.Value.Score.ToString("0.00") + (kv.Value.EnemyArrow ? "E" : "a") + "/" + kv.Value.RedComponent + "-" + kv.Value.GreenComponent + " ");
                    MinimapDiag.Log("scan disc=" + disc + " rect=" + rect + " scale=" + iconScale.ToString("0.000") + " ownContact=" + ownContact + " dets=[" + dsb + "] tracked=" + trackedIds.Count);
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
                float scale = Math.Max(0.5f, _minimapIconScale);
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
            if (MinimapDiag.Enabled)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("apply disc=" + discovery + " enemies=[");
                foreach (int id in enemyDets.Keys) sb.Append(id + " ");
                sb.Append("] lastSeen=[");
                foreach (int id in _enemyLastSeen.Keys) sb.Append(id + " ");
                sb.Append("] auto=[");
                foreach (int id in _minimapAutoEnemies) sb.Append(id + " ");
                sb.Append("] ownContact=" + ownContact);
                MinimapDiag.Log(sb.ToString());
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
