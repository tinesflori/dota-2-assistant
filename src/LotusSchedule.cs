using System;

namespace DotaAssistant
{
    /// <summary>Снимок расписания лотосов на текущий момент игрового времени.</summary>
    public class LotusSnapshot
    {
        public int Clock;             // игровое время, сек (>= 0)
        public int Interval;          // такт спавна: 180 с (обычный) или 90 с (Turbo)
        public int NextSpawnAt;       // ближайший плановый спавн, сек игрового времени
        public int Remaining;         // сколько осталось до следующего спавна, сек
        public int MaxLotuses;        // максимум лотосов в одном пуле (6)
        public int ExpectedInPool;    // сколько накопилось бы в пуле, если не забирать
        public bool FullExpected;     // пул заполнен по таймеру
        public bool Turbo;
        public int GreatAt;           // с какого времени спавнится Great Healing Lotus
        public int GreaterAt;         // с какого времени спавнится Greater Healing Lotus
        public string TierKey;        // healing / great / greater (тип следующего лотоса)
        public string TierShort;      // Healing / Great / Greater
        public string TierFull;       // Healing Lotus / Great Healing Lotus / Greater Healing Lotus
    }

    /// <summary>
    /// Расписание лотосов Dota 2 (Lotus Pool): пул растёт по одному лотосу каждые 3:00
    /// (в Turbo — каждые 1:30), максимум 6; с 30:00 спавнится Great Healing Lotus,
    /// с 50:00 — Greater Healing Lotus (в Turbo — с 15:00 и 25:00). Оба пула идут по одному таймеру.
    /// </summary>
    public static class LotusSchedule
    {
        public const int MaxLotuses = 6;
        public const int NormalInterval = 180;       // 3:00
        public const int TurboInterval = 90;         // 1:30
        public const int NormalGreatAt = 30 * 60;    // 30:00
        public const int NormalGreaterAt = 50 * 60;  // 50:00
        public const int TurboGreatAt = 15 * 60;     // 15:00
        public const int TurboGreaterAt = 25 * 60;   // 25:00

        public static int IntervalFor(bool turbo) { return turbo ? TurboInterval : NormalInterval; }
        public static int GreatAt(bool turbo) { return turbo ? TurboGreatAt : NormalGreatAt; }
        public static int GreaterAt(bool turbo) { return turbo ? TurboGreaterAt : NormalGreaterAt; }

        public static string TierShortAt(int clockSeconds, bool turbo)
        {
            int c = Math.Max(0, clockSeconds);
            if (c >= GreaterAt(turbo)) return "Greater";
            if (c >= GreatAt(turbo)) return "Great";
            return "Healing";
        }

        public static string TierKeyAt(int clockSeconds, bool turbo)
        {
            int c = Math.Max(0, clockSeconds);
            if (c >= GreaterAt(turbo)) return "greater";
            if (c >= GreatAt(turbo)) return "great";
            return "healing";
        }

        public static string TierFullAt(int clockSeconds, bool turbo)
        {
            string k = TierKeyAt(clockSeconds, turbo);
            if (k == "greater") return "Greater Healing Lotus";
            if (k == "great") return "Great Healing Lotus";
            return "Healing Lotus";
        }

        public static LotusSnapshot Compute(int clockSeconds, bool turbo)
        {
            int interval = IntervalFor(turbo);
            int clock = Math.Max(0, clockSeconds);
            int cycle = clock / interval;
            int next = (cycle + 1) * interval;
            LotusSnapshot s = new LotusSnapshot();
            s.Clock = clock;
            s.Interval = interval;
            s.NextSpawnAt = next;
            s.Remaining = next - clock;
            s.MaxLotuses = MaxLotuses;
            s.ExpectedInPool = Math.Min(MaxLotuses, cycle);
            s.FullExpected = s.ExpectedInPool >= MaxLotuses;
            s.Turbo = turbo;
            s.GreatAt = GreatAt(turbo);
            s.GreaterAt = GreaterAt(turbo);
            s.TierKey = TierKeyAt(next, turbo);
            s.TierShort = TierShortAt(next, turbo);
            s.TierFull = TierFullAt(next, turbo);
            return s;
        }

        /// <summary>Игровое время в формате мм:сс (минуты могут быть больше 59).</summary>
        public static string FormatClock(int seconds)
        {
            if (seconds < 0) seconds = 0;
            return (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
        }
    }
}
