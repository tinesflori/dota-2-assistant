using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;

namespace DotaAssistant
{
    public partial class MainForm
    {
        // ============================ СИТУАТИВНЫЕ НАПОМИНАНИЯ: ГДЕ ФАРМИТЬ, ТЫ ОДИН, ТП ============================

        private int _nextFarmAdviceAt = 150;   // первое напоминание «где фармить» на 2:30
        private int _nextSoloAdviceAt = 270;   // первое «ты один» на 4:30
        private int _tpMissingSince = -1;      // с какого времени нет ТП
        private int _lastTpRemindAt = -9999;   // последнее напоминание про ТП

        private void ResetSituationalReminders()
        {
            _nextFarmAdviceAt = 150;
            _nextSoloAdviceAt = 270;
            _tpMissingSince = -1;
            _lastTpRemindAt = -9999;
        }

        private static bool HasTpScroll(GsiState st)
        {
            if (st == null || st.Items == null) return false;
            foreach (GsiItem it in st.Items)
            {
                if (it == null) continue;
                string k = (it.Key ?? "").Trim().ToLowerInvariant();
                if (k.StartsWith("item_")) k = k.Substring(5);
                if (k == "tpscroll") return true;
            }
            return false;
        }

        private static bool HasTravelBootsItem(GsiState st)
        {
            if (st == null || st.Items == null) return false;
            foreach (GsiItem it in st.Items)
            {
                if (it == null) continue;
                string k = (it.Key ?? "").Trim().ToLowerInvariant();
                if (k.StartsWith("item_")) k = k.Substring(5);
                if (k == "travel_boots" || k == "travel_boots_2") return true;
            }
            return false;
        }

        /// <summary>Нужно ли напомнить про ТП: нет Town Portal Scroll и нет Boots of Travel.</summary>
        private static bool NeedsTpScroll(GsiState st)
        {
            if (st == null) return false;
            return !HasTpScroll(st) && !HasTravelBootsItem(st);
        }

        private int ScoreDiff(GsiState st)
        {
            if (st == null) return 0;
            return st.TeamName == "dire" ? st.DireScore - st.RadiantScore : st.RadiantScore - st.DireScore;
        }

        /// <summary>Совет «где фармить» по позиции, времени игры и счёту.</summary>
        private string BuildFarmZoneAdvice(GsiState st)
        {
            if (st == null) return "";
            int clock = st.ClockTime;
            int diff = ScoreDiff(st);
            bool behind = diff <= -5;
            bool ahead = diff >= 5;
            bool support = _buildPosition == 4 || _buildPosition == 5;
            bool offlane = _buildPosition == 3;
            bool mid = _buildPosition == 2;
            if (clock < 8 * 60)
            {
                if (support) return "Где фармить: не забирай волну у кора — пулль и стакай лагеря, ставь вард на линии.";
                if (offlane) return "Где фармить: оффлейн у своей вышки — забирай безопасные волны и не выходи за реку без варда.";
                if (mid) return "Где фармить: мид — добивай волну под своей вышкой и ближайший лес, не стой под чужой башней.";
                return "Где фармить: безопасная линия у своей вышки и ближайший лес — добивай каждую волну, не лезь под чужую башню.";
            }
            if (clock < 22 * 60)
            {
                if (support)
                {
                    return behind
                        ? "Где фармить: держись с кором, ставь варды у рун и в своём лесу, стакай лагеря — не выходи один."
                        : "Где фармить: варды у рун и на подходах, стакай лагеря и помогай кору; не стой в линии без нужды.";
                }
                if (behind) return "Где фармить: вы отстаёте — безопасные волны у своих вышек и лес рядом, не выходи один за реку.";
                if (ahead) return "Где фармить: волны и лагеря рядом с командой, потом вместе пушить вышку — не фарми один в чужой части карты.";
                if (offlane) return "Где фармить: оффлейн у своей вышки и лес рядом с командой, выходи на драки только с вардом и ТП.";
                return "Где фармить: безопасные волны у своей вышки и лагеря рядом с командой; не ходи один в чужой лес.";
            }
            if (support) return "Где фармить: держись с командой, ставь варды перед дракой и не уходи один в лес.";
            return "Где фармить: волны у своей вышки и лес рядом с командой, не выходи один; после драки — объекты.";
        }

        /// <summary>Напоминание «ты один»: не геройствовать без варда и ТП, фармить ближе к своим.</summary>
        private string BuildSoloSafetyAdvice(GsiState st)
        {
            if (st == null) return "Ты один — не выходи за реку и в туман без варда и ТП; фарми ближе к своей вышке и жди союзников.";
            int diff = ScoreDiff(st);
            bool support = _buildPosition == 4 || _buildPosition == 5;
            if (st.Deaths >= 3 || diff <= -4)
                return "Ты один — не ходи в туман и за реку без варда и ТП: фарми ближе к своей вышке, врагов лови только с командой.";
            if (support)
                return "Ты один — не уходи в лес и на вражескую половину без варда: держись рядом с кором и командой.";
            return "Ты один — не выходи за реку и в чужой лес без варда и ТП; фарми ближе к своей вышке и жди союзников.";
        }

        /// <summary>Периодические напоминания тренера: ТП, где фармить, ты один (озвучиваются и показываются в оверлее).</summary>
        private void EvaluateSituationalReminders(GsiState st, bool alive, int clock)
        {
            if (st == null) return;

            // ТП: если нет свитка телепорта (и нет Boots of Travel) — напоминаем
            if (NeedsTpScroll(st))
            {
                if (_tpMissingSince < 0) _tpMissingSince = clock;
                if (clock >= 45 && clock - _tpMissingSince >= 30 && clock - _lastTpRemindAt >= 120)
                {
                    _lastTpRemindAt = clock;
                    string txt = st.Gold >= 50
                        ? "Нет ТП — купи свиток телепорта за 50 зол. и держи под рукой."
                        : "Нет ТП — докупи свиток телепорта за 50 зол., как появится золото.";
                    PushCoachEvent(txt);
                }
            }
            else
            {
                _tpMissingSince = -1;
            }

            // Где фармить — каждые 4 минуты
            if (alive && clock >= _nextFarmAdviceAt)
            {
                _nextFarmAdviceAt = clock + 240;
                PushCoachEvent(BuildFarmZoneAdvice(st));
            }

            // Ты один — каждые 8 минут
            if (alive && clock >= _nextSoloAdviceAt)
            {
                _nextSoloAdviceAt = clock + 480;
                PushCoachEvent(BuildSoloSafetyAdvice(st));
            }
        }
    }
}
