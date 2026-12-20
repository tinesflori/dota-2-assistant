using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DotaAssistant
{
    /// <summary>Персональная цель на следующую игру (например, «GPM ≥ 480» или «смертей ≤ 1.5 на 10 мин»).</summary>
    public class MatchGoal
    {
        public string Metric = "";
        public double Target;
        public bool Minimize;
        public string Text = "";
    }

    public class MatchGoalResult
    {
        public MatchGoal Goal;
        public double Actual;
        public bool Done;
        public string Line = "";
    }

    public class GoalStreak
    {
        /// <summary>Ключ цели: Metric|max/min.</summary>
        public string Key = "";
        public string Metric = "";
        public bool Minimize;
        public int Streak;
        public double LastTarget;
    }

    public class MatchGoalsStore
    {
        public string MatchId = "";
        public string Hero = "";
        public string SavedAtUtc = "";
        public List<MatchGoal> Goals = new List<MatchGoal>();
        public List<GoalStreak> Streaks = new List<GoalStreak>();
    }

    /// <summary>
    /// Послематчевые цели и недельная динамика относительно своего среднего (без сети и ИИ).
    /// Хранит цели прошлой игры в learning\match_goals.json и проверяет их выполнение в следующем матче.
    /// </summary>
    public static class MatchGoals
    {
        public const string StoreFileName = "match_goals.json";

        public static string StorePath { get { return Path.Combine(AppPaths.LearningDir, StoreFileName); } }

        public static double MetricValue(MatchInfo m, string metric)
        {
            if (m == null) return 0;
            switch ((metric ?? "").ToLowerInvariant())
            {
                case "gpm": return m.Gpm;
                case "lhmin": return m.LastHits / m.Minutes;
                case "deaths10": return m.Deaths / m.Minutes * 10.0;
                case "xpm": return m.Xpm;
                case "kda": return m.Kda;
                default: return 0;
            }
        }

        public static string MetricLabel(string metric)
        {
            switch ((metric ?? "").ToLowerInvariant())
            {
                case "gpm": return "GPM";
                case "lhmin": return "LH/мин";
                case "deaths10": return "смертей на 10 мин";
                case "xpm": return "XPM";
                case "kda": return "KDA";
                default: return metric ?? "";
            }
        }

        public static string FormatGoalLine(MatchGoal g)
        {
            if (g == null) return "";
            if (!string.IsNullOrEmpty(g.Text)) return g.Text;
            string sign = g.Minimize ? "≤ " : "≥ ";
            return MetricLabel(g.Metric) + ": " + sign + g.Target.ToString("0.0", CultureInfo.InvariantCulture);
        }

        public static MatchGoalResult Evaluate(MatchGoal g, MatchInfo m)
        {
            MatchGoalResult r = new MatchGoalResult();
            r.Goal = g;
            if (g == null || m == null) return r;
            r.Actual = MetricValue(m, g.Metric);
            double eps = 0.05;
            r.Done = g.Minimize ? r.Actual <= g.Target + eps : r.Actual >= g.Target - eps;
            string nowVal = g.Metric == "deaths10" || g.Metric == "lhmin" || g.Metric == "kda"
                ? r.Actual.ToString("0.0", CultureInfo.InvariantCulture)
                : ((int)Math.Round(r.Actual)).ToString(CultureInfo.InvariantCulture);
            string targetVal = g.Metric == "deaths10" || g.Metric == "lhmin" || g.Metric == "kda"
                ? g.Target.ToString("0.0", CultureInfo.InvariantCulture)
                : ((int)Math.Round(g.Target)).ToString(CultureInfo.InvariantCulture);
            string label = MetricLabel(g.Metric);
            string sign = g.Minimize ? "≤ " : "≥ ";
            r.Line = (r.Done ? "✅" : "❌") + " Цель прошлой игры " + (r.Done ? "выполнена" : "не выполнена") + ": " +
                     label + " " + sign + targetVal + " (сейчас " + nowVal + ")";
            return r;
        }

        private static bool IsSameMatch(MatchInfo a, MatchInfo b)
        {
            if (a == null || b == null) return false;
            if (a.MatchId > 0 && b.MatchId > 0) return a.MatchId == b.MatchId;
            return ReferenceEquals(a, b);
        }

        /// <summary>Матчи за последние 7 дней (последний матч всегда включается, даже если StartLocal не задан).</summary>
        public static List<MatchInfo> LastWeek(MatchInfo current, IList<MatchInfo> recent, DateTime nowLocal)
        {
            List<MatchInfo> res = new List<MatchInfo>();
            DateTime from = nowLocal.AddDays(-7);
            HashSet<long> seen = new HashSet<long>();
            if (recent != null)
            {
                foreach (MatchInfo m in recent)
                {
                    if (m == null) continue;
                    if (m.StartLocal != DateTime.MinValue && m.StartLocal < from) continue;
                    if (m.MatchId > 0 && !seen.Add(m.MatchId)) continue;
                    res.Add(m);
                }
            }
            if (current != null && (current.StartLocal == DateTime.MinValue || current.StartLocal >= from))
            {
                if (current.MatchId <= 0 || seen.Add(current.MatchId)) res.Add(current);
            }
            return res;
        }

        private class WeekAvg
        {
            public int Count;
            public double WinRate;
            public double Gpm;
            public double LhMin;
            public double Deaths10;
            public double Kda;
            public double Xpm;
        }

        private static WeekAvg Average(IList<MatchInfo> list)
        {
            WeekAvg a = new WeekAvg();
            if (list == null || list.Count == 0) return a;
            int wins = 0;
            double gpm = 0, lh = 0, d10 = 0, kda = 0, xpm = 0;
            foreach (MatchInfo m in list)
            {
                if (m == null) continue;
                a.Count++;
                if (m.Win) wins++;
                gpm += m.Gpm;
                lh += m.LastHits / m.Minutes;
                d10 += m.Deaths / m.Minutes * 10.0;
                kda += m.Kda;
                xpm += m.Xpm;
            }
            if (a.Count == 0) return a;
            a.WinRate = 100.0 * wins / a.Count;
            a.Gpm = gpm / a.Count;
            a.LhMin = lh / a.Count;
            a.Deaths10 = d10 / a.Count;
            a.Kda = kda / a.Count;
            a.Xpm = xpm / a.Count;
            return a;
        }

        private static string Delta(double cur, double baseline, bool lowerIsBetter, string fmt)
        {
            double d = cur - baseline;
            if (Math.Abs(d) < 0.05) return "= среднему";
            bool good = lowerIsBetter ? d < 0 : d > 0;
            return (good ? "▲" : "▼") + " " + (d > 0 ? "+" : "") + d.ToString(fmt, CultureInfo.InvariantCulture) + " к среднему";
        }

        /// <summary>Динамика выбранного матча относительно своего среднего за 7 дней.</summary>
        public static string WeeklyLine(MatchInfo current, IList<MatchInfo> recent)
        {
            if (current == null) return "";
            List<MatchInfo> week = LastWeek(null, recent, DateTime.Now);
            WeekAvg a = Average(week);
            if (a.Count == 0) return "";
            List<MatchInfo> prev = new List<MatchInfo>();
            foreach (MatchInfo m in week) if (!IsSameMatch(m, current)) prev.Add(m);
            WeekAvg b = Average(prev);
            double lh = current.LastHits / current.Minutes;
            double d10 = current.Deaths / current.Minutes * 10.0;
            StringBuilder sb = new StringBuilder();
            sb.Append("📈 За 7 дней: матчей ").Append(a.Count).Append(", винрейт ").Append(a.WinRate.ToString("0", CultureInfo.InvariantCulture)).Append("%");
            sb.Append(" · средние: GPM ").Append(a.Gpm.ToString("0", CultureInfo.InvariantCulture));
            sb.Append(" · LH/мин ").Append(a.LhMin.ToString("0.0", CultureInfo.InvariantCulture));
            sb.Append(" · смертей/10 мин ").Append(a.Deaths10.ToString("0.0", CultureInfo.InvariantCulture));
            sb.Append(" · KDA ").Append(a.Kda.ToString("0.00", CultureInfo.InvariantCulture));
            if (b.Count >= 1)
            {
                sb.AppendLine();
                sb.Append("Этот матч против своего среднего (за 7 дней): GPM ").Append(current.Gpm).Append(" (").Append(Delta(current.Gpm, b.Gpm, false, "0")).Append(")");
                sb.Append(" · LH/мин ").Append(lh.ToString("0.0", CultureInfo.InvariantCulture)).Append(" (").Append(Delta(lh, b.LhMin, false, "0.0")).Append(")");
                sb.Append(" · смертей/10 ").Append(d10.ToString("0.0", CultureInfo.InvariantCulture)).Append(" (").Append(Delta(d10, b.Deaths10, true, "0.0")).Append(")");
            }
            else
            {
                sb.AppendLine();
                sb.Append("Это первый матч за 7 дней — среднее накопится после следующих игр.");
            }
            return sb.ToString();
        }

        /// <summary>Короткая недельная сводка для вкладки «Разбор матчей».</summary>
        public static string WeeklyOverview(IList<MatchInfo> recent)
        {
            List<MatchInfo> week = LastWeek(null, recent, DateTime.Now);
            WeekAvg a = Average(week);
            if (a.Count == 0) return "";
            StringBuilder sb = new StringBuilder();
            sb.Append("📈 За 7 дней: матчей ").Append(a.Count).Append(", винрейт ").Append(a.WinRate.ToString("0", CultureInfo.InvariantCulture)).Append("%");
            sb.Append(" · средние: GPM ").Append(a.Gpm.ToString("0", CultureInfo.InvariantCulture));
            sb.Append(" · LH/мин ").Append(a.LhMin.ToString("0.0", CultureInfo.InvariantCulture));
            sb.Append(" · смертей/10 мин ").Append(a.Deaths10.ToString("0.0", CultureInfo.InvariantCulture));
            sb.Append(" · KDA ").Append(a.Kda.ToString("0.00", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>2–3 персональные цели на следующую игру по слабым местам текущего матча и своему среднему.</summary>
        public static List<MatchGoal> BuildGoals(MatchInfo m, IList<MatchInfo> recent)
        {
            List<MatchGoal> goals = new List<MatchGoal>();
            if (m == null) return goals;
            double min = m.Minutes;
            double lhmin = m.LastHits / min;
            double d10 = m.Deaths / min * 10.0;

            List<MatchInfo> prev = new List<MatchInfo>();
            if (recent != null)
            {
                foreach (MatchInfo x in recent)
                    if (x != null && !IsSameMatch(x, m) && (x.StartLocal == DateTime.MinValue || (DateTime.Now - x.StartLocal).TotalDays <= 7)) prev.Add(x);
            }
            WeekAvg baseAvg = Average(prev);
            bool hasBase = baseAvg.Count >= 2;

            // 1) Смерти — если умирает часто.
            if (d10 > 1.6 || m.Deaths >= 5)
            {
                double target = Math.Min(d10 - 0.2, d10 * 0.75);
                if (hasBase) target = Math.Min(target, baseAvg.Deaths10 * 0.9);
                target = Math.Max(1.0, Math.Min(1.8, Math.Round(target * 10.0) / 10.0));
                if (target < d10 - 0.05)
                {
                    MatchGoal g = new MatchGoal();
                    g.Metric = "deaths10";
                    g.Minimize = true;
                    g.Target = target;
                    g.Text = "Смерти: ≤ " + target.ToString("0.0", CultureInfo.InvariantCulture) + " на 10 мин (сейчас " + d10.ToString("0.0", CultureInfo.InvariantCulture) + ") — следи за миникартой и не выходи один в туман.";
                    goals.Add(g);
                }
            }

            // 2) Доход/GPM.
            if (m.Gpm < 450 || (hasBase && baseAvg.Gpm >= 450 && m.Gpm < baseAvg.Gpm - 30))
            {
                double t = m.Gpm + (m.Gpm < 350 ? 50 : 35);
                if (hasBase) t = Math.Max(t, baseAvg.Gpm + 15);
                t = Math.Min(600, Math.Round(t / 10.0) * 10.0);
                if (t > m.Gpm + 5)
                {
                    MatchGoal g = new MatchGoal();
                    g.Metric = "gpm";
                    g.Target = t;
                    g.Text = "GPM: ≥ " + ((int)Math.Round(t)).ToString(CultureInfo.InvariantCulture) + " (сейчас " + m.Gpm + (hasBase ? ", твоё среднее " + baseAvg.Gpm.ToString("0", CultureInfo.InvariantCulture) : "") + ") — после каждой драки забирай волну или лагерь.";
                    goals.Add(g);
                }
            }

            // 3) Фарм/LH в минуту.
            if (min >= 8 && goals.Count < 3 && (lhmin < 5.0 || (hasBase && baseAvg.LhMin >= 5.0 && lhmin < baseAvg.LhMin - 0.5)))
            {
                double t = Math.Max(5.0, lhmin + 0.7);
                if (hasBase) t = Math.Max(t, baseAvg.LhMin + 0.3);
                t = Math.Min(7.0, Math.Round(t * 10.0) / 10.0);
                if (t > lhmin + 0.05)
                {
                    MatchGoal g = new MatchGoal();
                    g.Metric = "lhmin";
                    g.Target = t;
                    g.Text = "Фарм: ≥ " + t.ToString("0.0", CultureInfo.InvariantCulture) + " LH/мин (сейчас " + lhmin.ToString("0.0", CultureInfo.InvariantCulture) + ", это ≈ " + ((int)Math.Round(t * 10)).ToString(CultureInfo.InvariantCulture) + " LH к 10-й минуте).";
                    goals.Add(g);
                }
            }

            // 4) Опыт — если совсем просел и ещё есть место.
            if (goals.Count < 3 && m.Xpm > 0 && m.Xpm < 380)
            {
                double t = Math.Min(500, m.Xpm + 40);
                MatchGoal g = new MatchGoal();
                g.Metric = "xpm";
                g.Target = t;
                g.Text = "Опыт: XPM ≥ " + ((int)Math.Round(t)).ToString(CultureInfo.InvariantCulture) + " (сейчас " + m.Xpm + ") — не отрывайся от волн и участвуй в драках за объекты.";
                goals.Add(g);
            }

            // Если явных провалов нет — цели «удержать и закрепить».
            if (goals.Count == 0)
            {
                MatchGoal g1 = new MatchGoal();
                g1.Metric = "gpm";
                g1.Target = hasBase ? Math.Round(Math.Max(m.Gpm, baseAvg.Gpm) / 10.0) * 10.0 : m.Gpm;
                g1.Text = "Удержать доход: GPM ≥ " + ((int)Math.Round(g1.Target)).ToString(CultureInfo.InvariantCulture) + " (сейчас " + m.Gpm + ") — без пустых перемещений по карте.";
                goals.Add(g1);
                MatchGoal g2 = new MatchGoal();
                g2.Metric = "deaths10";
                g2.Minimize = true;
                g2.Target = Math.Max(1.0, Math.Ceiling(d10 * 10.0) / 10.0);
                g2.Text = "Дисциплина: смертей ≤ " + g2.Target.ToString("0.0", CultureInfo.InvariantCulture) + " на 10 мин (сейчас " + d10.ToString("0.0", CultureInfo.InvariantCulture) + ").";
                goals.Add(g2);
                if (min >= 8)
                {
                    MatchGoal g3 = new MatchGoal();
                    g3.Metric = "lhmin";
                    g3.Target = Math.Max(5.0, Math.Round(lhmin * 10.0) / 10.0);
                    g3.Text = "Фарм: удержать ≥ " + g3.Target.ToString("0.0", CultureInfo.InvariantCulture) + " LH/мин (сейчас " + lhmin.ToString("0.0", CultureInfo.InvariantCulture) + ").";
                    goals.Add(g3);
                }
                return goals;
            }

            // Добираем до двух-трёх целей, если получилась одна: вторая — удержание сильной стороны.
            if (goals.Count < 2)
            {
                bool hasGpm = false, hasLh = false;
                foreach (MatchGoal g in goals)
                {
                    if (g.Metric == "gpm") hasGpm = true;
                    else if (g.Metric == "lhmin") hasLh = true;
                }
                if (!hasLh && min >= 8)
                {
                    MatchGoal g = new MatchGoal();
                    g.Metric = "lhmin";
                    g.Target = Math.Max(5.0, Math.Round(Math.Max(lhmin, 5.0) * 10.0) / 10.0);
                    g.Text = "Фарм: ≥ " + g.Target.ToString("0.0", CultureInfo.InvariantCulture) + " LH/мин (сейчас " + lhmin.ToString("0.0", CultureInfo.InvariantCulture) + ", ≈ " + ((int)Math.Round(g.Target * 10)).ToString(CultureInfo.InvariantCulture) + " LH к 10-й минуте).";
                    goals.Add(g);
                }
                else if (!hasGpm)
                {
                    MatchGoal g = new MatchGoal();
                    g.Metric = "gpm";
                    g.Target = Math.Max(m.Gpm, hasBase ? Math.Round(baseAvg.Gpm / 10.0) * 10.0 : m.Gpm);
                    g.Text = "Доход: GPM ≥ " + ((int)Math.Round(g.Target)).ToString(CultureInfo.InvariantCulture) + " (сейчас " + m.Gpm + ").";
                    goals.Add(g);
                }
            }
            if (goals.Count > 3) goals.RemoveRange(3, goals.Count - 3);
            return goals;
        }

        public static string GoalsLine(IList<MatchGoal> goals)
        {
            if (goals == null || goals.Count == 0) return "";
            StringBuilder sb = new StringBuilder();
            sb.Append("🎯 Цели на следующую игру: ");
            for (int i = 0; i < goals.Count; i++)
            {
                if (i > 0) sb.Append(" ");
                sb.Append((i + 1)).Append(") ").Append(FormatGoalLine(goals[i]));
            }
            return sb.ToString();
        }

        public static MatchGoalsStore LoadStore()
        {
            try
            {
                if (!File.Exists(StorePath)) return null;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                MatchGoalsStore s = ser.Deserialize<MatchGoalsStore>(File.ReadAllText(StorePath, Encoding.UTF8));
                if (s == null || s.Goals == null) return null;
                if (s.Streaks == null) s.Streaks = new List<GoalStreak>();
                return s;
            }
            catch { return null; }
        }

        public static void SaveStore(string matchId, string hero, IList<MatchGoal> goals)
        {
            MatchGoalsStore old = LoadStore();
            SaveStore(matchId, hero, goals, old != null ? old.Streaks : null);
        }

        public static void SaveStore(string matchId, string hero, IList<MatchGoal> goals, IList<GoalStreak> streaks)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.LearningDir);
                MatchGoalsStore s = new MatchGoalsStore();
                s.MatchId = matchId ?? "";
                s.Hero = hero ?? "";
                s.SavedAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                if (goals != null) foreach (MatchGoal g in goals) if (g != null) s.Goals.Add(g);
                if (streaks != null) foreach (GoalStreak st in streaks) if (st != null) s.Streaks.Add(st);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                File.WriteAllText(StorePath, ser.Serialize(s), new UTF8Encoding(false));
            }
            catch { }
        }

        // ============================ АВТОЦЕЛИ: ПОВЫШЕНИЕ ПЛАНКИ ЗА СЕРИЮ ============================

        public const int RaiseStreakGames = 2;

        public static string GoalKey(MatchGoal g)
        {
            return g == null ? "" : ((g.Metric ?? "").ToLowerInvariant() + "|" + (g.Minimize ? "min" : "max"));
        }

        private static GoalStreak FindStreak(MatchGoalsStore store, string key)
        {
            if (store == null || store.Streaks == null) return null;
            for (int i = 0; i < store.Streaks.Count; i++)
                if (store.Streaks[i] != null && store.Streaks[i].Key == key) return store.Streaks[i];
            return null;
        }

        private static string GamesWord(int n)
        {
            int m10 = n % 10, m100 = n % 100;
            if (m10 == 1 && m100 != 11) return "игру";
            if (m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) return "игры";
            return "игр";
        }

        private static string TargetNumberText(string metric, double value)
        {
            switch ((metric ?? "").ToLowerInvariant())
            {
                case "lhmin":
                case "deaths10": return value.ToString("0.0", CultureInfo.InvariantCulture);
                case "kda": return value.ToString("0.00", CultureInfo.InvariantCulture);
                default: return ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Один шаг повышения планки для типа цели.</summary>
        public static double RaiseTarget(string metric, bool minimize, double target)
        {
            switch ((metric ?? "").ToLowerInvariant())
            {
                case "gpm": return Math.Min(650.0, Math.Round(target + 20.0, MidpointRounding.AwayFromZero));
                case "lhmin": return Math.Min(7.5, Math.Round(target + 0.3, 1, MidpointRounding.AwayFromZero));
                case "deaths10": return Math.Max(1.0, Math.Round(target - 0.1, 1, MidpointRounding.AwayFromZero));
                case "xpm": return Math.Min(650.0, Math.Round(target + 20.0, MidpointRounding.AwayFromZero));
                case "kda": return Math.Round(target + 0.25, 2, MidpointRounding.AwayFromZero);
                default: return target;
            }
        }

        private static double Stricter(string metric, bool minimize, double a, double b)
        {
            return minimize ? Math.Min(a, b) : Math.Max(a, b);
        }

        private static void ReplaceTargetInText(MatchGoal g, double oldTarget, double newTarget)
        {
            if (g == null) return;
            string oldS = TargetNumberText(g.Metric, oldTarget);
            string newS = TargetNumberText(g.Metric, newTarget);
            if (!string.IsNullOrEmpty(g.Text))
            {
                int idx = g.Text.IndexOf(oldS, StringComparison.Ordinal);
                if (idx >= 0)
                {
                    g.Text = g.Text.Substring(0, idx) + newS + g.Text.Substring(idx + oldS.Length);
                    return;
                }
            }
            g.Text = MetricLabel(g.Metric) + ": " + (g.Minimize ? "≤ " : "≥ ") + newS;
        }

        /// <summary>
        /// Обновляет серии выполнения целей по результатам прошлой игры: выполнено — серия +1,
        /// провалено или цель больше не ставится — серия сбрасывается.
        /// </summary>
        public static void UpdateStreaks(MatchGoalsStore store, IList<MatchGoalResult> results)
        {
            if (store == null) return;
            if (store.Streaks == null) store.Streaks = new List<GoalStreak>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (results != null)
            {
                foreach (MatchGoalResult r in results)
                {
                    if (r == null || r.Goal == null) continue;
                    string key = GoalKey(r.Goal);
                    if (key.Length == 0) continue;
                    seen.Add(key);
                    GoalStreak st = FindStreak(store, key);
                    if (st == null)
                    {
                        st = new GoalStreak();
                        st.Key = key;
                        st.Metric = (r.Goal.Metric ?? "").ToLowerInvariant();
                        st.Minimize = r.Goal.Minimize;
                        store.Streaks.Add(st);
                    }
                    if (r.Done)
                    {
                        st.Streak++;
                        st.LastTarget = r.Goal.Target;
                    }
                    else
                    {
                        st.Streak = 0;
                        st.LastTarget = r.Goal.Target;
                    }
                }
            }
            foreach (GoalStreak st in store.Streaks)
                if (st != null && !seen.Contains(st.Key ?? "")) st.Streak = 0;
        }

        /// <summary>
        /// Если цель выполнена 2+ игры подряд — поднимает планку следующей цели на шаг
        /// (GPM/XPM +20, LH/мин +0.3, смертей/10 −0.1 до минимума 1.0, KDA +0.25).
        /// Возвращает пояснения для отчёта в notes.
        /// </summary>
        public static void ApplyAutoRaise(IList<MatchGoal> goals, MatchGoalsStore store, out List<string> notes)
        {
            notes = new List<string>();
            if (goals == null || store == null) return;
            foreach (MatchGoal g in goals)
            {
                if (g == null) continue;
                string key = GoalKey(g);
                GoalStreak st = FindStreak(store, key);
                if (st == null || st.Streak < RaiseStreakGames) continue;
                double baseTarget = st.LastTarget > 0 ? st.LastTarget : g.Target;
                double proposed = RaiseTarget(g.Metric, g.Minimize, baseTarget);
                double newTarget = Stricter(g.Metric, g.Minimize, g.Target, proposed);
                bool changed = g.Minimize ? newTarget < g.Target - 0.0001 : newTarget > g.Target + 0.0001;
                if (!changed)
                {
                    st.LastTarget = g.Target;
                    continue;
                }
                double oldTarget = g.Target;
                g.Target = newTarget;
                ReplaceTargetInText(g, oldTarget, newTarget);
                st.LastTarget = newTarget;
                notes.Add("🔥 Автоцель: «" + MetricLabel(g.Metric) + " " + (g.Minimize ? "≤ " : "≥ ") + TargetNumberText(g.Metric, oldTarget) +
                          "» выполнена " + st.Streak + " " + GamesWord(st.Streak) + " подряд — поднимаю планку до " +
                          (g.Minimize ? "≤ " : "≥ ") + TargetNumberText(g.Metric, newTarget) + ".");
            }
        }

        /// <summary>Проверить цели прошлой игры на текущем матче (если это действительно следующий матч).</summary>
        public static List<MatchGoalResult> EvaluatePrevious(MatchGoalsStore prev, MatchInfo current)
        {
            List<MatchGoalResult> res = new List<MatchGoalResult>();
            if (prev == null || current == null || prev.Goals == null || prev.Goals.Count == 0) return res;
            string curId = current.MatchId.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(prev.MatchId) && prev.MatchId == curId) return res; // тот же матч — цели ещё не на следующую игру
            try
            {
                if (!string.IsNullOrEmpty(prev.SavedAtUtc))
                {
                    DateTime saved;
                    if (DateTime.TryParse(prev.SavedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out saved) && saved.Kind == DateTimeKind.Utc)
                    {
                        if ((DateTime.UtcNow - saved).TotalDays > 14) return res; // слишком старые цели
                    }
                }
            }
            catch { }
            foreach (MatchGoal g in prev.Goals)
            {
                if (g == null) continue;
                res.Add(Evaluate(g, current));
            }
            return res;
        }

        public static string PreviousResultsLine(IList<MatchGoalResult> results)
        {
            if (results == null || results.Count == 0) return "";
            StringBuilder sb = new StringBuilder();
            foreach (MatchGoalResult r in results)
            {
                if (r == null) continue;
                if (sb.Length > 0) sb.AppendLine();
                sb.Append(r.Line);
            }
            return sb.ToString();
        }
    }
}
