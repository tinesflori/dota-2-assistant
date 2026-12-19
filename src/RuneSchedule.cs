using System;

namespace DotaAssistant
{
    public class RiverRuneSnapshot
    {
        public int Clock;
        public int NextSpawnAt;
        public int Remaining;
        public int Total;
        public bool IsPower;
        public string TypeName;      // Water / Power
        public int CompletedCount;   // сколько спавнов уже прошло (для вспышки)
    }

    public class BountyRuneSnapshot
    {
        public int Clock;
        public int NextSpawnAt;
        public int Remaining;
        public int Total;
        public int CompletedCount;
    }

    /// <summary>
    /// Расписание рун и Рошана для актуальной Dota 2 (7.42):
    /// - Water Rune в реке: 2:00 и 4:00;
    /// - Power Rune в реке: первый в 6:00, далее каждые 2:00 (8:00, 10:00…);
    /// - Bounty Rune в джунглях: каждые 4:00 (4:00, 8:00, 12:00…; первая пара на реке в 0:00);
    /// - Рошан: окно респавна 8:00–11:00 / 7:00–10:00 / 6:00–9:00 / 5:00–8:00 (Turbo 4:00–5:30 … 2:30–4:00).
    /// </summary>
    public static class RuneSchedule
    {
        public const int Water1 = 120;      // 2:00
        public const int Water2 = 240;      // 4:00
        public const int PowerFirst = 360;  // 6:00
        public const int PowerInterval = 120;
        public const int BountyInterval = 240; // 4:00
        public const int AegisDuration = 300;  // 5:00

        public static RiverRuneSnapshot ComputeRiver(int clockSeconds)
        {
            int c = Math.Max(0, clockSeconds);
            int next, prev;
            bool power;
            int completed;
            if (c < Water1)
            {
                next = Water1; prev = 0; power = false; completed = 0;
            }
            else if (c < Water2)
            {
                next = Water2; prev = Water1; power = false; completed = 1;
            }
            else if (c < PowerFirst)
            {
                next = PowerFirst; prev = Water2; power = true; completed = 2;
            }
            else
            {
                int k = c / PowerInterval;
                next = (k + 1) * PowerInterval;
                prev = k * PowerInterval;
                power = true;
                completed = 3 + (c - PowerFirst) / PowerInterval;
            }
            RiverRuneSnapshot s = new RiverRuneSnapshot();
            s.Clock = c;
            s.NextSpawnAt = next;
            s.Remaining = next - c;
            s.Total = Math.Max(1, next - prev);
            s.IsPower = power;
            s.TypeName = power ? "Power" : "Water";
            s.CompletedCount = completed;
            return s;
        }

        public static BountyRuneSnapshot ComputeBounty(int clockSeconds)
        {
            int c = Math.Max(0, clockSeconds);
            int k = c / BountyInterval;
            BountyRuneSnapshot s = new BountyRuneSnapshot();
            s.Clock = c;
            s.NextSpawnAt = (k + 1) * BountyInterval;
            s.Remaining = s.NextSpawnAt - c;
            s.Total = BountyInterval;
            s.CompletedCount = k;
            return s;
        }

        /// <summary>Минимальное время респавна Рошана после N-й смерти (1..4+, дальше кап 5:00 / 2:30).</summary>
        public static int RoshanMinSeconds(int deathNumber, bool turbo)
        {
            int idx = Math.Max(1, deathNumber) - 1;
            if (idx > 3) idx = 3;
            if (turbo) { int[] a = { 240, 210, 180, 150 }; return a[idx]; }
            int[] n = { 480, 420, 360, 300 };
            return n[idx];
        }

        /// <summary>Максимальное время респавна Рошана после N-й смерти (1..4+, дальше кап 8:00 / 4:00).</summary>
        public static int RoshanMaxSeconds(int deathNumber, bool turbo)
        {
            int idx = Math.Max(1, deathNumber) - 1;
            if (idx > 3) idx = 3;
            if (turbo) { int[] a = { 330, 300, 270, 240 }; return a[idx]; }
            int[] n = { 660, 600, 540, 480 };
            return n[idx];
        }

        public static string FormatClock(int seconds)
        {
            if (seconds < 0) seconds = 0;
            return (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
        }
    }
}
