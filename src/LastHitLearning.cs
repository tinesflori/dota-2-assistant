using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DotaAssistant
{
    /// <summary>Профиль реакции игрока: HeroId = 0 — общий по всем героям, иначе — по конкретному герою.</summary>
    public class LastHitProfile
    {
        public int HeroId { get; set; }
        /// <summary>Сколько успешных добиваний с измеренной задержкой «звезда загорелась → крип умер».</summary>
        public int LatencySamples { get; set; }
        public double SumLatencyMs { get; set; }
        /// <summary>Упущенные окна: зелёная звезда исчезла, а LastHits/Denies не выросли.</summary>
        public int Misses { get; set; }
        /// <summary>Всего успешных добиваний, связанных с зелёной звездой.</summary>
        public int Hits { get; set; }
        public string UpdatedAt { get; set; }
        public LastHitProfile() { UpdatedAt = ""; }

        public double AvgLatencyMs { get { return LatencySamples > 0 ? SumLatencyMs / LatencySamples : 0.0; } }
    }

    /// <summary>Одна тренировка ластхита (сохраняется при выключении тренировки, смене/конце матча).</summary>
    public class LastHitSession
    {
        public string At { get; set; }
        public int HeroId { get; set; }
        public int Taken { get; set; }
        public int Missed { get; set; }
        public int BestStreak { get; set; }
        public int DurationSec { get; set; }
        public int Accuracy { get; set; }
        public LastHitSession() { At = ""; }
    }

    public class LastHitLearningData
    {
        public int Version { get; set; }
        public List<LastHitProfile> Profiles { get; set; }
        public List<LastHitSession> Sessions { get; set; }
        public LastHitLearningData()
        {
            Version = 1;
            Profiles = new List<LastHitProfile>();
            Sessions = new List<LastHitSession>();
        }
    }

    /// <summary>
    /// Обучение ластхита без ИИ: локально копит статистику реакции (как быстро игрок добивает после того,
    /// как звезда загорелась), считает персональный сдвиг сигнала «раньше на N мс» и историю тренировок
    /// для прогресса за неделю. Всё хранится в learning\last_hit_profile.json, наружу ничего не уходит.
    /// </summary>
    public static class LastHitLearning
    {
        public const int DataVersion = 2;
        public const int MinSamplesForLead = 5;
        /// <summary>Задержка, которая считается нормальной реакцией (мс): раньше неё сигнал не сдвигаем.</summary>
        public const double GoodLatencyMs = 180.0;
        /// <summary>Максимальный сдвиг сигнала (мс): даже при медленной реакции не раньше чем на 0.3 с.</summary>
        public const double MaxLeadMs = 300.0;
        /// <summary>Максимальный запас HP сверх урона (12%): защита от «зелёной звезды» слишком рано.</summary>
        public const double MaxBonusFraction = 0.12;
        /// <summary>Правдоподобный диапазон задержки реакции: всё вне него — пауза/ложная звезда/баг, а не реакция.</summary>
        public const double MinValidLatencyMs = 80.0;
        public const double MaxValidLatencyMs = 800.0;
        private const int MaxSessions = 200;
        private static readonly object _lock = new object();
        private static LastHitLearningData _cache = null;

        public static string FilePath { get { return Path.Combine(AppPaths.LearningDir, "last_hit_profile.json"); } }

        public static void ResetCache()
        {
            lock (_lock) { _cache = null; }
        }

        private static LastHitLearningData LoadLocked()
        {
            if (_cache != null) return _cache;
            LastHitLearningData data = null;
            try
            {
                if (File.Exists(FilePath))
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 8 * 1024 * 1024;
                    data = ser.Deserialize<LastHitLearningData>(File.ReadAllText(FilePath, Encoding.UTF8));
                }
            }
            catch { data = null; }
            if (data == null) data = new LastHitLearningData();
            if (data.Profiles == null) data.Profiles = new List<LastHitProfile>();
            if (data.Sessions == null) data.Sessions = new List<LastHitSession>();
            if (data.Version < DataVersion)
            {
                // Миграция v1 -> v2: старые профили могли накопить «задержки» 1000+ мс (паузы/ложные
                // зелёные звёзды) и сдвинуть сигнал на максимум. Сбрасываем только недостоверные замеры,
                // сохраняя Hits/Misses и историю тренировок.
                foreach (LastHitProfile p in data.Profiles)
                {
                    if (p == null) continue;
                    if (p.LatencySamples > 0 && (p.AvgLatencyMs > MaxValidLatencyMs || p.SumLatencyMs <= 0))
                    {
                        p.LatencySamples = 0;
                        p.SumLatencyMs = 0;
                    }
                }
                data.Version = DataVersion;
            }
            _cache = data;
            return data;
        }

        private static void SaveLocked(LastHitLearningData data)
        {
            try
            {
                data.Version = DataVersion;
                Directory.CreateDirectory(AppPaths.LearningDir);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                File.WriteAllText(FilePath, ser.Serialize(data), new UTF8Encoding(false));
            }
            catch { }
        }

        public static LastHitLearningData Load()
        {
            lock (_lock) { return LoadLocked(); }
        }

        public static void Save(LastHitLearningData data)
        {
            if (data == null) return;
            lock (_lock) { SaveLocked(data); }
        }

        public static void Clear()
        {
            lock (_lock)
            {
                _cache = new LastHitLearningData();
                try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
            }
        }

        public static LastHitProfile FindProfile(LastHitLearningData data, int heroId)
        {
            if (data == null || data.Profiles == null) return null;
            foreach (LastHitProfile p in data.Profiles) if (p != null && p.HeroId == heroId) return p;
            return null;
        }

        private static LastHitProfile GetProfileLocked(LastHitLearningData data, int heroId)
        {
            LastHitProfile p = FindProfile(data, heroId);
            if (p != null) return p;
            p = new LastHitProfile();
            p.HeroId = heroId;
            data.Profiles.Add(p);
            return p;
        }

        public static string NowText() { return DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); }

        /// <summary>Успешное добивание: задержка от открытия окна (зелёная звезда) до смерти крипа, мс. Пишет и личный профиль героя, и общий.</summary>
        public static void RecordSample(int heroId, double latencyMs)
        {
            // В Hits попадает каждое подтверждённое добивание, но в профиль реакции — только правдоподобная
            // задержка (80..800 мс). Паузы, ложные ранние звёзды и «звезда висела 3 секунды» не должны
            // разгонять обучение: иначе оно сдвигает сигнал ещё раньше и зацикливает ошибку.
            bool validLatency = !double.IsNaN(latencyMs) && !double.IsInfinity(latencyMs) &&
                                latencyMs >= MinValidLatencyMs && latencyMs <= MaxValidLatencyMs;
            lock (_lock)
            {
                LastHitLearningData data = LoadLocked();
                string now = NowText();
                LastHitProfile gp = GetProfileLocked(data, 0);
                gp.Hits++;
                if (validLatency) { gp.LatencySamples++; gp.SumLatencyMs += latencyMs; }
                gp.UpdatedAt = now;
                if (heroId > 0)
                {
                    LastHitProfile hp = GetProfileLocked(data, heroId);
                    hp.Hits++;
                    if (validLatency) { hp.LatencySamples++; hp.SumLatencyMs += latencyMs; }
                    hp.UpdatedAt = now;
                }
                data.Version = DataVersion;
                SaveLocked(data);
            }
        }

        /// <summary>Упущенное окно: зелёная звезда исчезла, а LastHits/Denies не выросли.</summary>
        public static void RecordMiss(int heroId)
        {
            lock (_lock)
            {
                LastHitLearningData data = LoadLocked();
                string now = NowText();
                LastHitProfile gp = GetProfileLocked(data, 0);
                gp.Misses++; gp.UpdatedAt = now;
                if (heroId > 0)
                {
                    LastHitProfile hp = GetProfileLocked(data, heroId);
                    hp.Misses++; hp.UpdatedAt = now;
                }
                SaveLocked(data);
            }
        }

        /// <summary>
        /// Сдвиг сигнала вперёд по средней задержке реакции: при хорошей реакции (≤180 мс) — 0,
        /// дальше 0.8 мс сдвига за каждый лишний мс задержки (шаг 20 мс, максимум 450 мс).
        /// Пока проб меньше MinSamplesForLead — 0 (сигнал как раньше).
        /// </summary>
        public static double ComputeLeadMs(double avgLatencyMs, int samples)
        {
            if (samples < MinSamplesForLead) return 0.0;
            if (double.IsNaN(avgLatencyMs) || double.IsInfinity(avgLatencyMs) || avgLatencyMs <= GoodLatencyMs) return 0.0;
            if (avgLatencyMs > MaxValidLatencyMs) return 0.0; // недостоверные замеры (паузы/баги) не сдвигают сигнал
            double lead = (avgLatencyMs - GoodLatencyMs) * 0.8;
            if (lead > MaxLeadMs) lead = MaxLeadMs;
            lead = Math.Round(lead / 20.0, MidpointRounding.AwayFromZero) * 20.0;
            if (lead > MaxLeadMs) lead = Math.Floor(MaxLeadMs / 20.0) * 20.0;
            return lead;
        }

        /// <summary>
        /// Персональный сдвиг сигнала: смесь профиля героя (вес растёт с числом проб) и общего профиля.
        /// После 8 проб героя — 50/50, после 24 — 75% личного опыта.
        /// </summary>
        public static double GetLeadMs(LastHitLearningData data, int heroId)
        {
            if (data == null) return 0.0;
            LastHitProfile gp = FindProfile(data, 0);
            LastHitProfile hp = heroId > 0 ? FindProfile(data, heroId) : null;
            int gs = gp != null ? gp.LatencySamples : 0;
            int hs = hp != null ? hp.LatencySamples : 0;
            if (gs < MinSamplesForLead) return 0.0; // общий профиль включает и пробы героя — он и есть общее число проб
            // Если зелёная звезда чаще оказывается ложной (промахов намного больше добиваний),
            // обучение не имеет права сдвигать сигнал ещё раньше — сначала чиним распознавание.
            if (gp != null && gp.Misses > gp.Hits * 2 + 4) return 0.0;
            double gAvg = gs > 0 ? gp.AvgLatencyMs : 0.0;
            if (gAvg <= 0 || gAvg > MaxValidLatencyMs) return 0.0;
            double hAvg = hs > 0 ? hp.AvgLatencyMs : 0.0;
            if (hs > 0 && (hAvg <= 0 || hAvg > MaxValidLatencyMs)) hs = 0;
            double w = hs / (hs + 8.0);
            double avg = hs > 0 ? w * hAvg + (1.0 - w) * gAvg : gAvg;
            return ComputeLeadMs(avg, hs + gs);
        }

        /// <summary>Доля урона, на которую расширяется окно добивания при сдвиге leadMs (не более 12%).</summary>
        public static double BonusFraction(double leadMs)
        {
            if (leadMs <= 0) return 0.0;
            double f = leadMs / 1000.0;
            if (f > MaxBonusFraction) f = MaxBonusFraction;
            return f;
        }

        /// <summary>Запас HP сверх урона героя: звезда загорается чуть раньше, пока крип ещё чуть выше урона.</summary>
        public static double EffectiveBonusHp(int heroDamage, double leadMs)
        {
            if (heroDamage <= 0 || leadMs <= 0) return 0.0;
            return heroDamage * BonusFraction(leadMs);
        }

        /// <summary>Эффективный «урон» для ShouldHit с учётом раннего сигнала (ошибка округляется вверх, чтобы не опоздать).</summary>
        public static int EffectiveDamage(int heroDamage, double leadMs)
        {
            if (heroDamage <= 0) return 0;
            double bonus = EffectiveBonusHp(heroDamage, leadMs);
            if (bonus <= 0) return heroDamage;
            return heroDamage + (int)Math.Ceiling(bonus);
        }

        public static string Plural(int n, string one, string few, string many)
        {
            int m10 = n % 10, m100 = n % 100;
            if (m10 == 1 && m100 != 11) return one;
            if (m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) return few;
            return many;
        }

        /// <summary>Короткая строка для панели тренировки/отчёта: «🧠 учится: 3/5 проб» или «🧠 сигнал раньше на 80 мс (ср. 380 мс, 12 проб)».</summary>
        public static string Summary(LastHitLearningData data, int heroId)
        {
            if (data == null) return "";
            LastHitProfile gp = FindProfile(data, 0);
            int samples = gp != null ? gp.LatencySamples : 0;
            if (samples < MinSamplesForLead) return "🧠 учится: " + samples + "/" + MinSamplesForLead + " " + Plural(samples, "проба", "пробы", "проб");
            int avg = (int)Math.Round(gp.AvgLatencyMs);
            double lead = GetLeadMs(data, heroId);
            if (lead <= 0) return "🧠 темп идеальный: ср. " + avg + " мс (" + samples + " " + Plural(samples, "проба", "пробы", "проб") + ")";
            return "🧠 сигнал раньше на " + ((int)Math.Round(lead)).ToString(CultureInfo.InvariantCulture) + " мс (ср. " + avg + " мс, " + samples + " " + Plural(samples, "проба", "пробы", "проб") + ")";
        }

        /// <summary>Совсем короткая строка для заголовка панели: «🧠 раньше на 80 мс · 7д 78%».</summary>
        public static string ShortHint(LastHitLearningData data, int heroId, DateTime now)
        {
            if (data == null) return "";
            LastHitProfile gp = FindProfile(data, 0);
            int samples = gp != null ? gp.LatencySamples : 0;
            string s;
            if (samples < MinSamplesForLead) s = "🧠 " + samples + "/" + MinSamplesForLead;
            else
            {
                double lead = GetLeadMs(data, heroId);
                if (lead <= 0) s = "🧠 темп ок";
                else s = "🧠 раньше на " + ((int)Math.Round(lead)).ToString(CultureInfo.InvariantCulture) + " мс";
            }
            int la, pa, lc, pc;
            if (WeekTrend(data, now, out la, out pa, out lc, out pc)) s += " · 7д " + la + "%";
            return s;
        }

        /// <summary>Добавить тренировку в историю (для прогресса за неделю).</summary>
        public static void RecordSession(int heroId, int taken, int missed, int bestStreak, int durationSec)
        {
            if (taken + missed <= 0) return;
            lock (_lock)
            {
                LastHitLearningData data = LoadLocked();
                LastHitSession s = new LastHitSession();
                s.At = NowText();
                s.HeroId = heroId;
                s.Taken = Math.Max(0, taken);
                s.Missed = Math.Max(0, missed);
                s.BestStreak = Math.Max(0, bestStreak);
                s.DurationSec = Math.Max(0, durationSec);
                s.Accuracy = (int)Math.Round(100.0 * s.Taken / Math.Max(1, s.Taken + s.Missed));
                data.Sessions.Add(s);
                if (data.Sessions.Count > MaxSessions) data.Sessions.RemoveRange(0, data.Sessions.Count - MaxSessions);
                SaveLocked(data);
            }
        }

        /// <summary>Точность за последние 7 дней и за предыдущие 7 дней по сохранённым тренировкам.</summary>
        public static bool WeekTrend(LastHitLearningData data, DateTime now, out int lastAcc, out int prevAcc, out int lastCount, out int prevCount)
        {
            lastAcc = 0; prevAcc = 0; lastCount = 0; prevCount = 0;
            if (data == null || data.Sessions == null) return false;
            int lt = 0, lm = 0, pt = 0, pm = 0;
            foreach (LastHitSession s in data.Sessions)
            {
                if (s == null || string.IsNullOrEmpty(s.At)) continue;
                DateTime at;
                if (!DateTime.TryParseExact(s.At, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out at)) continue;
                double days = (now - at).TotalDays;
                if (days < 0) days = 0;
                if (days <= 7) { lt += Math.Max(0, s.Taken); lm += Math.Max(0, s.Missed); }
                else if (days <= 14) { pt += Math.Max(0, s.Taken); pm += Math.Max(0, s.Missed); }
            }
            lastCount = lt + lm;
            prevCount = pt + pm;
            if (lastCount <= 0) return false;
            lastAcc = (int)Math.Round(100.0 * lt / lastCount);
            if (prevCount > 0) prevAcc = (int)Math.Round(100.0 * pt / prevCount);
            return true;
        }

        /// <summary>Текст прогресса: «📈 за 7 дней: 78% (+14% к прошлой неделе, 42 добивания)».</summary>
        public static string WeekTrendText(LastHitLearningData data, DateTime now)
        {
            int la, pa, lc, pc;
            if (!WeekTrend(data, now, out la, out pa, out lc, out pc)) return "";
            string s = "📈 за 7 дней: " + la + "%";
            if (pc > 0)
            {
                int d = la - pa;
                s += " (" + (d >= 0 ? "+" : "") + d + "% к прошлой неделе: " + pa + "%)";
            }
            s += ", окон: " + lc;
            return s;
        }
    }
}
