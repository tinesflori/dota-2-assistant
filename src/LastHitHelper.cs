using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DotaAssistant
{
    /// <summary>
    /// Помощник ластхита: периодически снимает область экрана без HUD, находит полоски здоровья
    /// лайновых крипов и рисует над ними звёзды (зелёная — бить/денаить, красная — ждать).
    /// Трекинг со сглаживанием удерживает звезду на крипе между кадрами и не даёт цвету мигать.
    /// Урон героя читается с HUD (маленький кроп + Tesseract) и обновляется при смене предметов/уровня.
    /// На успешный ластхит/денай (по счётчикам GSI LastHits/Denies) запускаются настраиваемые партиклы.
    /// </summary>
    public partial class MainForm
    {
        private class LastHitTrack
        {
            public double X, Y, Hp;
            public bool Green, Ally, ParticleConsumed;
            public int Missed;
            /// <summary>Когда звезда загорелась зелёным (для обучения: задержка «окно открылось → крип умер»).</summary>
            public DateTime GreenSince = DateTime.MinValue;
            /// <summary>Устойчивый тип крипа (защита от мерцания melee↔ranged при ложной классификации).</summary>
            public int CreepType = 0;
            public int TypeCandidate = -1;
            public int TypeCandidateCount = 0;
            /// <summary>Тип уже подтверждён (или новый трек сразу melee); false — ждём подтверждения ranged/siege.</summary>
            public bool TypeConfirmed = true;
        }

        private class LastHitPendingKill
        {
            public double X, Y;
            public bool Ally;
            public DateTime At;
        }

        private System.Windows.Forms.Timer _lastHitTimer = null;
        private LastHitOverlay _lastHitOverlay = null;
        private LastHitParticleOverlay _lastHitParticles = null;
        private ToolStripMenuItem _trayLastHitItem = null;
        // ~10 Гц при видимых крипах; при высокой нагрузке — ~3.3 Гц (только OCR реже, звёзды не отстают).
        private const int LastHitScanVisibleMs = 95;
        private const int LastHitScanIdleMs = 280;
        private const int LastHitScanHighLoadMs = 300;
        private bool _lastHitBusy = false;
        private bool _lastHitOcrBusy = false;
        private bool _lastHitActive = false;
        private bool _lastHitBarsWereVisible = false;
        private DateTime _lastHitNextScanAt = DateTime.MinValue;
        private int _lastHitEpoch = 0;
        private int _lastHitDamage = 0;
        private string _lastHitDamageSig = "";
        private DateTime _lastHitDamageAt = DateTime.MinValue;
        private DateTime _lastHitNextReadAt = DateTime.MinValue;
        private DateTime _lastHitHighLoadOcrAt = DateTime.MinValue;
        // Защита от ошибочных перечитываний урона: сомнительный скачок принимается только после серии
        // из 4 последовательных чтений (без OCR-пропусков) за время не меньше 1 с — паузы и одиночные
        // мисчтения не должны «подтверждать» неверный урон и уводить якорь OCR.
        private const int OcrSuspiciousConfirmReads = 4;
        private const double OcrSuspiciousMaxGapSec = 1.2;
        private const double OcrSuspiciousMinSpanSec = 1.0;
        private int _lastHitPendingDamage = 0;
        private int _lastHitPendingDamageCount = 0;
        private DateTime _lastHitPendingDamageAt = DateTime.MinValue;
        private DateTime _lastHitPendingDamageFirstAt = DateTime.MinValue;
        private double _lastHitBonusHp = 0.0;
        private int _lastHitClock = 0;
        private double _lastHitArmorBonusAlly = 0.0;
        private double _lastHitArmorBonusEnemy = 0.0;
        private Bitmap _lastHitCapture = null;
        private Rectangle _lastHitCaptureRect = Rectangle.Empty;
        private Rectangle _lastHitScreenRect = Rectangle.Empty;
        private GsiState _lastHitSigState = null;
        private string _lastHitCurrentSig = "";
        private byte[] _lastHitScanBuffer = null;
        private readonly List<LastHitTrack> _lastHitTracks = new List<LastHitTrack>();
        private readonly List<LastHitPendingKill> _lastHitPendingKills = new List<LastHitPendingKill>();
        private GsiState _lastHitCounterState = null;
        private int _lastHitPrevLastHits = 0;
        private int _lastHitPrevDenies = 0;
        private int _lastHitPrevCounterHero = 0;
        private string _lastHitPrevCounterMatch = "";
        private DateTime _lastHitCounterSeenAt = DateTime.MinValue;

        private void InitLastHitHelper()
        {
            try { _lhLearning = LastHitLearning.Load(); } catch { _lhLearning = new LastHitLearningData(); }
            try
            {
                _lastHitTimer = new System.Windows.Forms.Timer();
                // Частый тик UI: сканирование полосок адаптивное — ~10 раз/с, пока крипы в кадре,
                // и ~3–4 раза/с в ожидании; OCR урона вынесен в отдельный поток и не задерживает звёзды.
                _lastHitTimer.Interval = 30;
                _lastHitTimer.Tick += delegate { try { LastHitTick(); } catch { } };
                _lastHitTimer.Start();
            }
            catch { }
        }

        private void DisposeLastHitHelper()
        {
            try { if (_lastHitTimer != null) { _lastHitTimer.Stop(); _lastHitTimer.Dispose(); _lastHitTimer = null; } } catch { }
            try { if (_lastHitOverlay != null) { _lastHitOverlay.Dispose(); _lastHitOverlay = null; } } catch { }
            try { if (_lastHitParticles != null) { _lastHitParticles.Dispose(); _lastHitParticles = null; } } catch { }
            try { if (_lastHitCapture != null) { _lastHitCapture.Dispose(); _lastHitCapture = null; } } catch { }
            _lastHitTracks.Clear();
            _lastHitPendingKills.Clear();
            try { _lhLearnPending.Clear(); _lhLearnSuppressLh = 0; _lhLearnSuppressDeny = 0; } catch { }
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
                if (_safeModeActive)
                {
                    SetFoot("Безопасный режим: помощник ластхита отключён до ручного перезапуска программы");
                    return;
                }
                _settings.LastHitHelperEnabled = !_settings.LastHitHelperEnabled;
                _settings.Save();
                UpdateLastHitTrayText();
                _lastHitEpoch++;
                if (!_settings.LastHitHelperEnabled)
                {
                    ClearLastHitTracks();
                    HideLastHitStars();
                }
                SetFoot(_settings.LastHitHelperEnabled
                    ? "Помощник ластхита включён: зелёная ★ — бить/денаить, красная ★ — ждать"
                    : "Помощник ластхита выключен");
            }
            catch { }
        }

        private void OnLastHitParticlesClick()
        {
            try
            {
                using (LastHitParticleForm pf = new LastHitParticleForm(_settings, delegate(AppSettings snap) { PreviewLastHitParticles(snap); }))
                {
                    if (pf.ShowDialog(this) == DialogResult.OK)
                    {
                        _settings.Save();
                        SetFoot("Настройки партиклов ластхита сохранены");
                    }
                }
            }
            catch (Exception ex)
            {
                SetFoot("Не удалось открыть настройки партиклов: " + ex.Message);
            }
        }

        private void PreviewLastHitParticles(AppSettings snap)
        {
            try
            {
                if (snap == null) return;
                if (_lastHitParticles == null) _lastHitParticles = new LastHitParticleOverlay();
                Rectangle scr = Screen.PrimaryScreen.Bounds;
                int cx = scr.Left + scr.Width / 2;
                int cy = scr.Top + (int)Math.Round(scr.Height * 0.72);
                _lastHitParticles.Trigger(cx - 95, cy, false, snap);
                _lastHitParticles.Trigger(cx + 95, cy, true, snap);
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
            bool active = !_demo && !_safeModeActive && _settings != null && _settings.LastHitHelperEnabled &&
                          SteamLocator.IsDotaRunning() && SteamLocator.IsDotaForeground() && !gsiDead;
            if (!active)
            {
                if (_lastHitActive)
                {
                    _lastHitActive = false;
                    _lastHitEpoch++;
                    _lastHitBarsWereVisible = false;
                    _lastHitNextScanAt = DateTime.MinValue;
                    ClearLastHitTracks();
                    HideLastHitStars();
                }
                _lastHitCounterState = null;
                return;
            }
            _lastHitActive = true;
            UpdateLastHitCounters(st);
            UpdateLastHitOwnArmorAuras(st);

            if (!object.ReferenceEquals(st, _lastHitSigState))
            {
                _lastHitSigState = st;
                _lastHitCurrentSig = BuildLastHitDamageSignature(st);
            }
            DateTime now = DateTime.Now;
            Rectangle scr = Screen.PrimaryScreen.Bounds;
            // При высокой нагрузке (CPU/память) не выключаем помощник полностью (раньше звёзды
            // исчезали и watchdog писал «захват/OCR залип»): реже сканируем полоски и временно
            // не запускаем OCR урона — звёзды остаются на экране (красные, пока урон не прочитан).
            bool highLoad = SystemGuard.AutoPaused("помощник ластхита");
            if (!highLoad) MaybeStartLastHitOcr(scr, now);
            else if (_lastHitDamage <= 0 && (now - _lastHitHighLoadOcrAt).TotalSeconds >= 5.0)
            {
                // Под нагрузкой урон всё же пытаемся прочитать, но не чаще раза в 5 с.
                _lastHitHighLoadOcrAt = now;
                MaybeStartLastHitOcr(scr, now);
            }
            if (_lastHitBusy) return;
            if (now < _lastHitNextScanAt) return;
            // Пока крипы в кадре — обновляем полоски ~10 раз/с (задержка ≤ ~0.1 с); без них — реже,
            // экономя CPU; при перегрузке — ~3 раза/с (OCR при этом всё ещё раз в 5 с), чтобы звёзды
            // не отставали от камеры огромным хвостом, как было при 900 мс.
            _lastHitNextScanAt = now.AddMilliseconds(highLoad ? LastHitScanHighLoadMs : (_lastHitBarsWereVisible ? LastHitScanVisibleMs : LastHitScanIdleMs));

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
                catch (Exception ex) { CaptureWatchdogReportCaptureError("буфер захвата: " + ex.Message); return; }
            }
            if (_lastHitCapture == null) return;

            _lastHitBusy = true;
            int epoch = _lastHitEpoch;
            int clock = (st != null && st.ClockTime > 0) ? st.ClockTime : 0;
            _lastHitClock = clock;
            int damage = _lastHitDamage;
            // Обучение: если игрок стабильно добивает с задержкой, звезда загорается чуть раньше (по профилю реакции).
            int heroId = st != null ? st.HeroId : 0;
            double leadMs = CurrentLastHitLeadMs(heroId);
            _lastHitLeadMs = leadMs;
            double bonusHp = LastHitLearning.EffectiveBonusHp(damage, leadMs);
            _lastHitBonusHp = bonusHp;
            Bitmap cap = _lastHitCapture;
            Rectangle capR = capRect;
            int fullH = scr.Height;
            double allyArmor = _lastHitArmorBonusAlly; double enemyArmor = _lastHitArmorBonusEnemy;
            try
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    LastHitWorker(epoch, cap, capR, fullH, clock, damage, bonusHp, allyArmor, enemyArmor);
                });
            }
            catch { _lastHitBusy = false; }
        }

        /// <summary>Запуск фонового OCR урона с HUD (отдельно от сканирования полосок крипов).</summary>
        private void MaybeStartLastHitOcr(Rectangle screenRect, DateTime now)
        {
            if (_lastHitOcrBusy) return;
            bool sigChanged = _lastHitCurrentSig != _lastHitDamageSig;
            bool periodic = _lastHitBarsWereVisible && (_lastHitDamage <= 0 || (now - _lastHitDamageAt).TotalSeconds > 3.0);
            if (!sigChanged && !periodic) return;
            if (now < _lastHitNextReadAt) return;
            _lastHitOcrBusy = true;
            int epoch = _lastHitEpoch;
            string sig = _lastHitCurrentSig;
            Rectangle rect = screenRect;
            // Если экипировка/уровень/способности не менялись — передаём ожидаемый урон, чтобы OCR
            // не уводил якорь на чужую группу цифр при резком скачке.
            int expected = !sigChanged && _lastHitDamage > 0 ? _lastHitDamage : 0;
            try
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    int d = 0;
                    try { d = HeroDamageReader.CaptureAndRead(rect, expected); } catch { d = 0; }
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (!IsDisposed) HandleLastHitOcrResult(epoch, sig, d);
                        });
                    }
                    catch { _lastHitOcrBusy = false; }
                });
            }
            catch { _lastHitOcrBusy = false; }
        }

        private static bool IsSuspiciousDamageJump(int oldDamage, int newDamage)
        {
            if (oldDamage <= 0 || newDamage <= 0) return false;
            double ratio = newDamage / (double)oldDamage;
            // Плановое перечитывание без смены предметов/уровня не должно менять урон в 1.3 раза и больше:
            // это почти всегда мисчтение OCR (цифры кулдауна, обрезанный разряд и т.п.).
            return ratio < 0.78 || ratio > 1.28;
        }

        private void HandleLastHitOcrResult(int epoch, string signature, int damage)
        {
            _lastHitOcrBusy = false;
            if (epoch != _lastHitEpoch || !_lastHitActive) return;
            string sig = signature ?? "";
            string curSig = _lastHitCurrentSig ?? "";
            if (curSig.Length > 0 && sig.Length > 0 && !string.Equals(sig, curSig, StringComparison.Ordinal))
            {
                // Пока OCR читал, сменились предметы/уровень/способности — результат устарел, перечитаем сразу.
                LhDiagOcr("устаревшее чтение " + damage + " (сигнатура изменилась) — перечитываю");
                _lastHitNextReadAt = DateTime.MinValue;
                return;
            }
            DateTime now = DateTime.Now;
            if (damage > 0)
            {
                bool sigChanged = _lastHitDamage <= 0 || !string.Equals(sig, _lastHitDamageSig, StringComparison.Ordinal);
                bool suspicious = !sigChanged && IsSuspiciousDamageJump(_lastHitDamage, damage);
                if (suspicious)
                {
                    bool same = _lastHitPendingDamage == damage && _lastHitPendingDamageCount > 0 &&
                                (now - _lastHitPendingDamageAt).TotalSeconds <= OcrSuspiciousMaxGapSec;
                    if (same) _lastHitPendingDamageCount++;
                    else
                    {
                        _lastHitPendingDamage = damage;
                        _lastHitPendingDamageCount = 1;
                        _lastHitPendingDamageFirstAt = now;
                    }
                    _lastHitPendingDamageAt = now;
                    double span = (now - _lastHitPendingDamageFirstAt).TotalSeconds;
                    if (_lastHitPendingDamageCount < OcrSuspiciousConfirmReads || span < OcrSuspiciousMinSpanSec)
                    {
                        LhDiagOcr("урон " + damage + " отклонён как сомнительный скачок с " + _lastHitDamage +
                            " (подтверждений " + _lastHitPendingDamageCount + "/" + OcrSuspiciousConfirmReads +
                            ", " + span.ToString("0.0", CultureInfo.InvariantCulture) + " с)");
                        _lastHitNextReadAt = now.AddMilliseconds(220);
                        return;
                    }
                    LhDiagOcr("урон " + damage + " подтверждён серией чтений (" + _lastHitPendingDamageCount +
                        " за " + span.ToString("0.0", CultureInfo.InvariantCulture) + " с; было " + _lastHitDamage + ")");
                }
                else
                {
                    LhDiagOcr("урон " + damage + (sigChanged ? " (смена сигнатуры)" : "") + (_lastHitDamage != damage ? " (было " + _lastHitDamage + ")" : ""));
                }
                _lastHitPendingDamage = 0;
                _lastHitPendingDamageCount = 0;
                _lastHitPendingDamageAt = DateTime.MinValue;
                _lastHitPendingDamageFirstAt = DateTime.MinValue;
                _lastHitDamage = damage;
                _lastHitDamageAt = now;
                _lastHitDamageSig = sig;
                _lastHitNextReadAt = DateTime.MinValue;
            }
            else
            {
                // OCR не прочитал число (пауза/занят движок/перекрыт HUD) — сбрасываем незавершённое
                // подтверждение сомнительного скачка и повторим позже; без крипов в кадре — реже.
                _lastHitPendingDamage = 0;
                _lastHitPendingDamageCount = 0;
                _lastHitPendingDamageAt = DateTime.MinValue;
                _lastHitPendingDamageFirstAt = DateTime.MinValue;
                LhDiagOcr("OCR не распознал урон (оставляю " + _lastHitDamage + ")");
                int retryMs = _lastHitBarsWereVisible ? (_lastHitDamage > 0 ? 700 : 350) : 2500;
                _lastHitNextReadAt = now.AddMilliseconds(retryMs);
            }
        }

        /// <summary>Счётчики LastHits/Denies из GSI: надёжный сигнал, что ластхит/денай сделал именно игрок.</summary>
        private void UpdateLastHitOwnArmorAuras(GsiState st)
        {
            List<string> keys = new List<string>();
            if (st != null && st.Items != null)
            {
                for (int i = 0; i < st.Items.Count; i++)
                {
                    GsiItem it = st.Items[i];
                    if (it == null || string.IsNullOrEmpty(it.Key)) continue;
                    if (it.Order > 5) continue; // только активный инвентарь (slot0..slot5), не рюкзак/тайник/TP/нейтральный
                    keys.Add(it.Key);
                }
            }
            double ally, enemy;
            LastHitVision.OwnItemArmorAuras(keys, out ally, out enemy);
            _lastHitArmorBonusAlly = ally;
            _lastHitArmorBonusEnemy = enemy;
        }

        private void UpdateLastHitCounters(GsiState st)
        {
            if (st == null || st.HeroId <= 0 || !st.IsPlaying)
            {
                _lastHitCounterState = null;
                return;
            }
            DateTime now = DateTime.Now;
            _lastHitCounterSeenAt = now;
            string mid = st.MatchId ?? "";
            bool same = _lastHitCounterState != null && _lastHitPrevCounterHero == st.HeroId &&
                        string.Equals(_lastHitPrevCounterMatch, mid, StringComparison.Ordinal);
            if (!same)
            {
                _lastHitPrevCounterHero = st.HeroId;
                _lastHitPrevCounterMatch = mid;
                _lastHitPrevLastHits = st.LastHits;
                _lastHitPrevDenies = st.Denies;
                _lastHitCounterState = st;
                return;
            }
            int dlh = st.LastHits - _lastHitPrevLastHits;
            int dd = st.Denies - _lastHitPrevDenies;
            if (dlh < 0) { _lastHitPrevLastHits = st.LastHits; dlh = 0; }
            if (dd < 0) { _lastHitPrevDenies = st.Denies; dd = 0; }
            if (dlh > 0)
            {
                _lastHitPrevLastHits = st.LastHits;
                try { OnLastHitTrainingSuccess(false, dlh); } catch { }
                try { OnLastHitLearningSuccess(false, dlh, st.HeroId); } catch { }
                TriggerLastHitParticles(false, Math.Min(3, dlh));
            }
            if (dd > 0)
            {
                _lastHitPrevDenies = st.Denies;
                try { OnLastHitTrainingSuccess(true, dd); } catch { }
                try { OnLastHitLearningSuccess(true, dd, st.HeroId); } catch { }
                TriggerLastHitParticles(true, Math.Min(3, dd));
            }
            _lastHitCounterState = st;
        }

        private bool GsiCountersActive()
        {
            return _lastHitCounterState != null && (DateTime.Now - _lastHitCounterSeenAt).TotalSeconds <= 3.0;
        }

        private void EnsureLastHitParticleOverlay()
        {
            if (_lastHitParticles == null) _lastHitParticles = new LastHitParticleOverlay();
        }

        private void TriggerLastHitParticles(bool ally, int count)
        {
            if (_settings == null || !_settings.LastHitParticlesEnabled) return;
            EnsureLastHitParticleOverlay();
            DateTime now = DateTime.Now;
            for (int i = _lastHitPendingKills.Count - 1; i >= 0; i--)
                if ((now - _lastHitPendingKills[i].At).TotalSeconds > 3.5) _lastHitPendingKills.RemoveAt(i);
            for (int n = 0; n < count; n++)
            {
                double px = 0, py = 0;
                bool found = false;
                for (int i = _lastHitPendingKills.Count - 1; i >= 0; i--)
                {
                    LastHitPendingKill pk = _lastHitPendingKills[i];
                    if (pk.Ally != ally) continue;
                    px = pk.X; py = pk.Y;
                    _lastHitPendingKills.RemoveAt(i);
                    found = true;
                    break;
                }
                if (!found)
                {
                    for (int i = 0; i < _lastHitTracks.Count; i++)
                    {
                        LastHitTrack t = _lastHitTracks[i];
                        if (t.Ally == ally && t.Green && !t.ParticleConsumed)
                        {
                            t.ParticleConsumed = true;
                            px = t.X;
                            py = t.Y - 2.0 - LastHitOverlay.DefaultStarSize() / 2.0;
                            found = true;
                            break;
                        }
                    }
                }
                if (!found)
                {
                    Rectangle scr = Screen.PrimaryScreen.Bounds;
                    px = scr.Left + scr.Width / 2;
                    py = scr.Top + scr.Height / 2;
                }
                _lastHitParticles.Trigger((int)Math.Round(px), (int)Math.Round(py), ally, _settings);
            }
        }

        private void LastHitWorker(int epoch, Bitmap capBmp, Rectangle capRect,
            int fullScreenHeight, int clockSeconds, int damage, double bonusHp, double allyArmorBonus, double enemyArmorBonus)
        {
            List<LastHitStarInfo> stars = null;
            int barCount = 0;
            try
            {
                using (Graphics g = Graphics.FromImage(capBmp))
                {
                    g.CopyFromScreen(capRect.Left, capRect.Top, 0, 0, capRect.Size, CopyPixelOperation.SourceCopy);
                }
                try { TrySaveLastHitDiagShot(capBmp); } catch { }
                byte[] scanBuf = _lastHitScanBuffer;
                List<CreepBarInfo> bars = LastHitVision.Detect(capBmp, capRect.X, capRect.Y, fullScreenHeight, ref scanBuf);
                _lastHitScanBuffer = scanBuf;
                barCount = bars.Count;
                stars = new List<LastHitStarInfo>();
                if (bars.Count > 0)
                {
                    for (int i = 0; i < bars.Count; i++)
                    {
                        CreepBarInfo b = bars[i];
                        LastHitStarInfo s = new LastHitStarInfo();
                        s.X = b.X + b.Width / 2;
                        s.Y = b.Y;
                        s.IsAlly = b.IsAlly;
                        s.EstimatedHp = LastHitVision.EstimateHp(b, clockSeconds);
                        s.Fill = b.Fill;
                        s.CreepType = b.CreepType;
                        // Если урон ещё не прочитан (OCR стартует/недоступен) — показываем красные звёзды-ожидание,
                        // чтобы помощник не выглядел полностью неработающим; зелёные появятся после чтения урона.
                        s.Green = damage > 0 && LastHitVision.ShouldHit(b, damage, clockSeconds, bonusHp, b.IsAlly ? allyArmorBonus : enemyArmorBonus);
                        stars.Add(s);
                    }
                }
            }
            catch (Exception ex)
            {
                stars = null;
                string msg = ex.Message;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (!IsDisposed) CaptureWatchdogReportCaptureError(msg);
                    });
                }
                catch { }
            }
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (!IsDisposed) HandleLastHitResult(epoch, stars, barCount);
                });
            }
            catch { _lastHitBusy = false; }
        }

        private void HandleLastHitResult(int epoch, List<LastHitStarInfo> stars, int barCount)
        {
            _lastHitBusy = false;
            if (epoch != _lastHitEpoch || !_lastHitActive)
            {
                HideLastHitStars();
                return;
            }
            DateTime now = DateTime.Now;
            if (stars != null)
            {
                _wdLastScanOkAt = now;
                _wdCaptureFailStreak = 0;
            }
            _lastHitBarsWereVisible = barCount > 0;
            if (stars == null)
            {
                ClearLastHitTracks();
                HideLastHitStars();
                return;
            }
            UpdateLastHitTracks(stars, now);
        }

        private void ClearLastHitTracks()
        {
            _lastHitTracks.Clear();
            _lastHitPendingKills.Clear();
            try { ClearTrainingPendingOnly(); } catch { }
            try { _lhLearnPending.Clear(); _lhLearnSuppressLh = 0; _lhLearnSuppressDeny = 0; } catch { }
        }

        /// <summary>
        /// Определяет резкое движение камеры между кадрами: ищет такую общую дельту X/Y, при которой
        /// ≥60% старых полосок находят соответствующую полоску в новом кадре (а не только ближайшую —
        /// в плотной толпе крипов ближайшая может быть соседом). Позволяет сдвинуть треки вместе с
        /// камерой и не плодить «хвост» из старых звёзд при панорамировании.
        /// </summary>
        private static bool TryDetectCameraPan(List<LastHitTrack> tracks, List<LastHitStarInfo> raw, double scale, out double panDx, out double panDy)
        {
            panDx = 0; panDy = 0;
            if (tracks == null || raw == null || tracks.Count < 2 || raw.Count < 2) return false;
            double maxPan = 1400.0 * scale;
            double maxPan2 = maxPan * maxPan;
            double tol = 14.0 * scale;
            // Кандидаты — все возможные смещения «старый трек → любая полоска того же лагеря».
            List<double> candDx = new List<double>();
            List<double> candDy = new List<double>();
            for (int ti = 0; ti < tracks.Count; ti++)
            {
                LastHitTrack t = tracks[ti];
                for (int i = 0; i < raw.Count; i++)
                {
                    if (raw[i].IsAlly != t.Ally) continue;
                    double dx = raw[i].X - t.X, dy = raw[i].Y - t.Y;
                    if (dx * dx + dy * dy > maxPan2) continue;
                    candDx.Add(dx); candDy.Add(dy);
                }
            }
            if (candDx.Count == 0) return false;
            int bestCount = 0;
            double bestDx = 0, bestDy = 0;
            for (int c = 0; c < candDx.Count; c++)
            {
                double cx = candDx[c], cy = candDy[c];
                int cnt = 0; double sx = 0, sy = 0;
                for (int ti = 0; ti < tracks.Count; ti++)
                {
                    LastHitTrack t = tracks[ti];
                    double bestD = tol * tol;
                    double bdx = 0, bdy = 0;
                    bool found = false;
                    for (int i = 0; i < raw.Count; i++)
                    {
                        if (raw[i].IsAlly != t.Ally) continue;
                        double dx = raw[i].X - (t.X + cx), dy = raw[i].Y - (t.Y + cy);
                        double d = dx * dx + dy * dy;
                        if (d <= bestD) { bestD = d; bdx = raw[i].X - t.X; bdy = raw[i].Y - t.Y; found = true; }
                    }
                    if (found) { cnt++; sx += bdx; sy += bdy; }
                }
                if (cnt > bestCount)
                {
                    bestCount = cnt;
                    bestDx = sx / cnt;
                    bestDy = sy / cnt;
                }
            }
            int need = Math.Max(2, (tracks.Count * 3 + 4) / 5);
            if (bestCount < need) return false;
            if (Math.Abs(bestDx) < 12.0 * scale && Math.Abs(bestDy) < 12.0 * scale) return false;
            panDx = bestDx; panDy = bestDy;
            return true;
        }

        private void UpdateLastHitTracks(List<LastHitStarInfo> raw, DateTime now)
        {
            try { TrainingExpirePending(now); } catch { }
            try { LearningExpirePending(now); } catch { }
            double scale = Screen.PrimaryScreen.Bounds.Height / 1080.0;
            double maxDist = 70.0 * scale;
            if (maxDist < 42.0) maxDist = 42.0;
            double maxDist2 = maxDist * maxDist;
            bool[] used = new bool[raw.Count];
            List<LastHitTrack> keep = new List<LastHitTrack>();
            bool cameraPan = false;
            double panDx, panDy;
            if (TryDetectCameraPan(_lastHitTracks, raw, scale, out panDx, out panDy))
            {
                cameraPan = true;
                for (int ti = 0; ti < _lastHitTracks.Count; ti++)
                {
                    _lastHitTracks[ti].X += panDx;
                    _lastHitTracks[ti].Y += panDy;
                }
            }
            int matchedExisting = 0;

            for (int ti = 0; ti < _lastHitTracks.Count; ti++)
            {
                LastHitTrack t = _lastHitTracks[ti];
                int best = -1;
                double bestD = maxDist2;
                for (int i = 0; i < raw.Count; i++)
                {
                    if (used[i] || raw[i].IsAlly != t.Ally) continue;
                    double dx = raw[i].X - t.X, dy = raw[i].Y - t.Y;
                    double d = dx * dx + dy * dy;
                    if (d < bestD) { bestD = d; best = i; }
                }
                if (best >= 0)
                {
                    matchedExisting++;
                    used[best] = true;
                    LastHitStarInfo r = raw[best];
                    double armorBonus = t.Ally ? _lastHitArmorBonusAlly : _lastHitArmorBonusEnemy;
                    if (t.Missed > 0 || cameraPan) { t.X = r.X; t.Y = r.Y; }
                    else { t.X = t.X * 0.35 + r.X * 0.65; t.Y = t.Y * 0.35 + r.Y * 0.65; }
                    // Тип крипа меняем только после серии одинаковых кадров (melee -> ranged/siege: 5 кадров,
                    // обратно: 3). Одиночные/краткие ложные срабатывания (эффект/тень/соседний крип под
                    // полоской) не должны перекидывать HP melee↔ranged и зажигать зелёную звезду раньше времени.
                    // Но цвет звезды не «замораживаем»: считаем его по устойчивому типу трека, иначе один
                    // кадр с ошибочным melee на ranged-крипе оставлял звезду красной, пока крип не умрёт.
                    if (r.CreepType != t.CreepType)
                    {
                        if (t.TypeCandidate == r.CreepType) t.TypeCandidateCount++;
                        else { t.TypeCandidate = r.CreepType; t.TypeCandidateCount = 1; }
                        int needFrames = r.CreepType == LastHitVision.CreepMelee ? 3 : 5;
                        if (t.TypeCandidateCount >= needFrames)
                        {
                            LhDiagEvent("тип крипа " + CreepTypeLabel(t.CreepType) + " -> " + CreepTypeLabel(r.CreepType) + " @ (" + (int)Math.Round(t.X) + "," + (int)Math.Round(t.Y) + ")");
                            t.CreepType = r.CreepType;
                            t.TypeCandidate = -1;
                            t.TypeCandidateCount = 0;
                            t.TypeConfirmed = true;
                        }
                    }
                    else { t.TypeCandidate = -1; t.TypeCandidateCount = 0; t.TypeConfirmed = true; }
                    bool prevGreen = t.Green;
                    bool ng = r.Green;
                    bool guaranteed = LastHitVision.GuaranteedLethal(r.Fill, r.IsAlly, _lastHitDamage, _lastHitClock, _lastHitBonusHp, r.CreepType, armorBonus);
                    if (r.CreepType != t.CreepType)
                    {
                        // Текущий кадр не совпал с устойчивым типом трека. Для подтверждённого трека
                        // считаем по его типу; для нового без подтверждения — только 100% добиваемые.
                        if (t.TypeConfirmed)
                            ng = LastHitVision.ShouldHit(r.IsAlly, r.Fill, t.CreepType, _lastHitDamage, _lastHitClock, _lastHitBonusHp, armorBonus);
                        else
                            ng = false;
                    }
                    if (guaranteed) ng = true;
                    if (!ng && t.Green && _lastHitDamage > 0)
                    {
                        // Гистерезис: не мигаем красным, если HP у самой границы урона (реген/округление пикселей).
                        // Считаем по фактическому урону после брони/Reinforced и устойчивому типу трека.
                        double estHp;
                        double limit;
                        if (t.TypeConfirmed && r.CreepType == t.CreepType)
                        {
                            estHp = r.EstimatedHp;
                            limit = LastHitVision.HysteresisLimit(_lastHitDamage, _lastHitBonusHp, t.CreepType, armorBonus);
                        }
                        else if (!t.TypeConfirmed)
                        {
                            estHp = r.Fill * Math.Max(LastHitVision.MaxHealth(t.CreepType, _lastHitClock), LastHitVision.MaxHealth(r.CreepType, _lastHitClock));
                            limit = Math.Min(
                                LastHitVision.HysteresisLimit(_lastHitDamage, _lastHitBonusHp, t.CreepType, armorBonus),
                                LastHitVision.HysteresisLimit(_lastHitDamage, _lastHitBonusHp, r.CreepType, armorBonus));
                        }
                        else
                        {
                            estHp = r.Fill * LastHitVision.MaxHealth(t.CreepType, _lastHitClock);
                            limit = LastHitVision.HysteresisLimit(_lastHitDamage, _lastHitBonusHp, t.CreepType, armorBonus);
                        }
                        if (estHp <= limit && (!t.Ally || r.Fill <= 0.505)) ng = true;
                    }
                    t.Green = ng;
                    if (t.Green)
                    {
                        if (t.GreenSince == DateTime.MinValue) t.GreenSince = now;
                    }
                    else t.GreenSince = DateTime.MinValue;
                    if (prevGreen != t.Green) LhDiagColorFlip(t, prevGreen, t.Green, r, now);
                    t.Hp = r.EstimatedHp;
                    t.Missed = 0;
                    keep.Add(t);
                }
                else
                {
                    t.Missed++;
                    if (!cameraPan && t.Missed <= 1)
                    {
                        keep.Add(t); // короткое перекрытие/пропуск — звезда и накопленный кандидат типа сохраняются
                    }
                    else
                    {
                        t.TypeCandidate = -1;
                        t.TypeCandidateCount = 0;
                        // При панорамировании камеры пропажа полоски — не смерть крипа: не считаем
                        // промах/убийство и не спавним партиклы в старом месте экрана.
                        if (!cameraPan && t.Green)
                        {
                            try { OnLastHitTrainingStarVanished(t.Ally); } catch { }
                            try { OnLastHitLearningStarVanished(t.Ally, t.GreenSince, now); } catch { }
                            if (!t.ParticleConsumed) AddPendingLastHitKill(t);
                        }
                    }
                }
            }
            // Резкая смена сцены (камера/телепорт): ни один старый трек не совпал — старые звёзды
            // не удерживаем даже на один кадр, иначе на экране остаётся «хвост» из призраков.
            if (!cameraPan && matchedExisting == 0 && _lastHitTracks.Count > 0 && raw.Count > 0)
                keep.Clear();
            for (int i = 0; i < raw.Count; i++)
            {
                if (used[i]) continue;
                LastHitTrack t = new LastHitTrack();
                t.X = raw[i].X;
                t.Y = raw[i].Y;
                t.Hp = raw[i].EstimatedHp;
                t.Ally = raw[i].IsAlly;
                // Новый трек стартует с самого «безопасного» типа melee (550 HP, 2 брони): если кадр ошибочно
                // распознал ranged (300 HP), зелёная звезда не загорится, пока тип не подтвердится серией кадров.
                // Исключение — 100% добиваемые крипы с учётом брони/Reinforced (проверяем и melee, и заявленный тип).
                t.CreepType = LastHitVision.CreepMelee;
                double rawArmor = raw[i].IsAlly ? _lastHitArmorBonusAlly : _lastHitArmorBonusEnemy;
                if (raw[i].CreepType != LastHitVision.CreepMelee)
                {
                    t.TypeCandidate = raw[i].CreepType;
                    t.TypeCandidateCount = 1;
                    t.TypeConfirmed = false;
                    t.Green = LastHitVision.GuaranteedLethal(raw[i].Fill, raw[i].IsAlly, _lastHitDamage, _lastHitClock, _lastHitBonusHp, raw[i].CreepType, rawArmor);
                }
                else
                {
                    t.TypeCandidate = -1;
                    t.TypeCandidateCount = 0;
                    t.TypeConfirmed = true;
                    t.Green = raw[i].Green;
                }
                t.Missed = 0;
                if (t.Green) t.GreenSince = now;
                keep.Add(t);
            }
            _lastHitTracks.Clear();
            _lastHitTracks.AddRange(keep);

            for (int i = _lastHitPendingKills.Count - 1; i >= 0; i--)
                if ((now - _lastHitPendingKills[i].At).TotalSeconds > 3.5) _lastHitPendingKills.RemoveAt(i);

            if (_lastHitTracks.Count == 0)
            {
                HideLastHitStars();
            }
            else
            {
                List<LastHitStarInfo> display = new List<LastHitStarInfo>();
                for (int i = 0; i < _lastHitTracks.Count; i++)
                {
                    LastHitTrack t = _lastHitTracks[i];
                    LastHitStarInfo s = new LastHitStarInfo();
                    s.X = (int)Math.Round(t.X);
                    s.Y = (int)Math.Round(t.Y);
                    s.Green = t.Green;
                    s.IsAlly = t.Ally;
                    s.EstimatedHp = t.Hp;
                    s.CreepType = t.CreepType;
                    display.Add(s);
                }
                ShowLastHitStars(display);
                try { LhDiagAfterTracks(raw, now); } catch { }
            }
        }

        private void AddPendingLastHitKill(LastHitTrack t)
        {
            double sx = t.X;
            double sy = t.Y - 2.0 - LastHitOverlay.DefaultStarSize() / 2.0;
            if (GsiCountersActive())
            {
                LastHitPendingKill pk = new LastHitPendingKill();
                pk.X = sx; pk.Y = sy; pk.Ally = t.Ally; pk.At = DateTime.Now;
                _lastHitPendingKills.Add(pk);
                if (_lastHitPendingKills.Count > 16) _lastHitPendingKills.RemoveAt(0);
            }
            else
            {
                // Без GSI (демо/нет счётчиков) показываем партиклы сразу при исчезновении зелёной звезды.
                if (_settings != null && _settings.LastHitParticlesEnabled)
                {
                    EnsureLastHitParticleOverlay();
                    _lastHitParticles.Trigger((int)Math.Round(sx), (int)Math.Round(sy), t.Ally, _settings);
                }
            }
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
