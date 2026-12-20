using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ ОБУЧЕНИЕ ЛАСТХИТА (v1.29.0) ============================

        private class LastHitLearnPending
        {
            public bool Ally;
            public int HeroId;
            public DateTime GreenSince;
            public DateTime VanishedAt;
        }

        private LastHitLearningData _lhLearning = null;
        private readonly List<LastHitLearnPending> _lhLearnPending = new List<LastHitLearnPending>();
        private int _lhLearnSuppressLh = 0;
        private int _lhLearnSuppressDeny = 0;
        private double _lastHitLeadMs = 0.0;
        private bool _trainingSessionLogged = false;
        private ToolStripMenuItem _trayLastHitLearningItem = null;
        private ToolStripMenuItem _trayResetLearningItem = null;

        /// <summary>Персональный сдвиг сигнала для героя (мс); 0, если обучение выключено или данных мало.</summary>
        private double CurrentLastHitLeadMs(int heroId)
        {
            if (_settings == null || !_settings.LastHitLearningEnabled) return 0.0;
            if (_lhLearning == null) return 0.0;
            try { return LastHitLearning.GetLeadMs(_lhLearning, heroId); } catch { return 0.0; }
        }

        /// <summary>Зелёная звезда исчезла (крип умер/пропал): ждём подтверждения от GSI LastHits/Denies.</summary>
        private void OnLastHitLearningStarVanished(bool ally, DateTime greenSince, DateTime now)
        {
            if (_demo || _settings == null || !_settings.LastHitLearningEnabled) return;
            if (!GsiCountersActive()) return;
            if (ally)
            {
                if (_lhLearnSuppressDeny > 0) { _lhLearnSuppressDeny--; return; }
            }
            else
            {
                if (_lhLearnSuppressLh > 0) { _lhLearnSuppressLh--; return; }
            }
            if (greenSince == DateTime.MinValue) greenSince = now;
            LastHitLearnPending p = new LastHitLearnPending();
            p.Ally = ally;
            p.HeroId = _lastHitPrevCounterHero;
            p.GreenSince = greenSince;
            p.VanishedAt = now;
            _lhLearnPending.Add(p);
            if (_lhLearnPending.Count > 24) _lhLearnPending.RemoveAt(0);
        }

        /// <summary>GSI подтвердил добивание: если была зелёная звезда — записываем задержку реакции в профиль.</summary>
        private void OnLastHitLearningSuccess(bool ally, int count, int heroId)
        {
            if (_demo || _settings == null || !_settings.LastHitLearningEnabled) return;
            DateTime now = DateTime.Now;
            LearningExpirePending(now);
            int n = Math.Min(10, Math.Max(1, count));
            for (int k = 0; k < n; k++)
            {
                int found = -1;
                for (int i = _lhLearnPending.Count - 1; i >= 0; i--)
                    if (_lhLearnPending[i].Ally == ally) { found = i; break; }
                if (found >= 0)
                {
                    LastHitLearnPending p = _lhLearnPending[found];
                    _lhLearnPending.RemoveAt(found);
                    double latency = (p.VanishedAt - p.GreenSince).TotalMilliseconds;
                    if (latency < 0) latency = 0;
                    try { LastHitLearning.RecordSample(heroId > 0 ? heroId : p.HeroId, latency); } catch { }
                    try { _lhLearning = LastHitLearning.Load(); } catch { }
                }
                else
                {
                    // Успех пришёл раньше, чем трекер заметил исчезновение звезды: следующее исчезновение — не промах.
                    if (ally) _lhLearnSuppressDeny = Math.Min(4, _lhLearnSuppressDeny + 1);
                    else _lhLearnSuppressLh = Math.Min(4, _lhLearnSuppressLh + 1);
                }
            }
        }

        /// <summary>Окно добивания истекло без подтверждения GSI — записываем промах (поздно/не добил).</summary>
        private void LearningExpirePending(DateTime now)
        {
            if (_lhLearnPending.Count == 0) return;
            for (int i = _lhLearnPending.Count - 1; i >= 0; i--)
            {
                LastHitLearnPending p = _lhLearnPending[i];
                if ((now - p.VanishedAt).TotalSeconds <= 1.8) continue;
                _lhLearnPending.RemoveAt(i);
                if (_demo || _settings == null || !_settings.LastHitLearningEnabled) continue;
                try { LastHitLearning.RecordMiss(p.HeroId); } catch { }
            }
        }

        /// <summary>Сохранить итог тренировки в историю (один раз на сессию): при выключении, новом матче или конце матча.</summary>
        private void LogTrainingSessionOnce()
        {
            if (_trainingSessionLogged) return;
            if (_demo || _settings == null || !_settings.LastHitTrainingEnabled) return;
            int taken = _trainingLhTaken + _trainingDenyTaken;
            int missed = _trainingLhMissed + _trainingDenyMissed;
            if (taken + missed <= 0) return;
            int dur = _trainingSessionStart != DateTime.MinValue ? (int)Math.Max(0.0, (DateTime.Now - _trainingSessionStart).TotalSeconds) : 0;
            int heroId = _lastHitPrevCounterHero > 0 ? _lastHitPrevCounterHero : (_lastGsiHeroId > 0 ? _lastGsiHeroId : 0);
            try { LastHitLearning.RecordSession(heroId, taken, missed, _trainingBestStreak, dur); } catch { }
            _trainingSessionLogged = true;
        }

        private void UpdateLastHitLearningTrayText()
        {
            try
            {
                if (_trayLastHitLearningItem == null || _settings == null) return;
                _trayLastHitLearningItem.Text = _settings.LastHitLearningEnabled ? "Обучение ластхита: вкл" : "Обучение ластхита: выкл";
            }
            catch { }
        }

        private void ToggleLastHitLearning()
        {
            try
            {
                if (_settings == null) return;
                _settings.LastHitLearningEnabled = !_settings.LastHitLearningEnabled;
                _settings.Save();
                UpdateLastHitLearningTrayText();
                if (!_settings.LastHitLearningEnabled)
                {
                    _lhLearnPending.Clear();
                    _lhLearnSuppressLh = 0;
                    _lhLearnSuppressDeny = 0;
                }
                SetFoot(_settings.LastHitLearningEnabled
                    ? "Обучение ластхита включено: сигнал подстраивается под твою реакцию (локально, без ИИ)"
                    : "Обучение ластхита выключено: звёзды работают по стандартному порогу");
                try { UpdateLastHitTrainingPanel(LiveState()); } catch { }
            }
            catch { }
        }

        /// <summary>Сброс всех обучающих данных: история покупок («Умный закуп») и профиль/история ластхита.</summary>
        private void OnResetLearningClick()
        {
            try
            {
                DialogResult dr = MessageBox.Show(this,
                    "Сбросить обучающую статистику?\n\nБудут удалены:\n• история покупок для «Умного закупа» (learning\\buy_history.json);\n• профиль реакции и история тренировок ластхита (learning\\last_hit_profile.json);\n• профиль игрока и личная статистика по героям (learning\\player_profile.json);\n• цели на следующую игру (learning\\match_goals.json).\n\nБилды, настройки, отчёты и история матчей не тронуты.",
                    "Сбросить обучающую статистику", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (dr != DialogResult.Yes) return;
                BuyHistory.Clear();
                LastHitLearning.Clear();
                PlayerProfile.Clear();
                try { if (System.IO.File.Exists(MatchGoals.StorePath)) System.IO.File.Delete(MatchGoals.StorePath); } catch { }
                _lhLearning = LastHitLearning.Load();
                _lhLearnPending.Clear();
                _lhLearnSuppressLh = 0;
                _lhLearnSuppressDeny = 0;
                GsiState st = LiveState();
                try { UpdateLastHitTrainingPanel(st); } catch { }
                try { UpdateAdviceContext(st); } catch { }
                try { UpdateFarmAdvice(st); } catch { }
                if (_overlay != null && _overlay.Visible) TryUpdateOverlay(st);
                SetFoot("Обучающая статистика сброшена: покупки, ластхит, профиль игрока и цели очищены");
            }
            catch { }
        }
    }
}
