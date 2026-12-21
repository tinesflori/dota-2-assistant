using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DotaAssistant
{
    /// <summary>Личная статистика игрока по одному герою (накапливается локально по матчам).</summary>
    public class HeroPlayerStat
    {
        public int HeroId;
        public string HeroName = "";
        public int Matches;
        public int Wins;
        public double SumGpm;
        public double SumLhMin;
        public double SumDeaths10;
        public double SumKda;
        public double SumXpm;
        public double BestGpm;
        public string LastPlayedUtc = "";

        public double AvgGpm() { return Matches > 0 ? SumGpm / Matches : 0; }
        public double AvgLhMin() { return Matches > 0 ? SumLhMin / Matches : 0; }
        public double AvgDeaths10() { return Matches > 0 ? SumDeaths10 / Matches : 0; }
        public double AvgKda() { return Matches > 0 ? SumKda / Matches : 0; }
        public double AvgXpm() { return Matches > 0 ? SumXpm / Matches : 0; }
        public int WinRatePercent() { return Matches > 0 ? (int)Math.Round(100.0 * Wins / Matches) : 0; }

        public HeroPlayerStat Clone()
        {
            HeroPlayerStat h = new HeroPlayerStat();
            h.HeroId = HeroId; h.HeroName = HeroName; h.Matches = Matches; h.Wins = Wins;
            h.SumGpm = SumGpm; h.SumLhMin = SumLhMin; h.SumDeaths10 = SumDeaths10; h.SumKda = SumKda;
            h.SumXpm = SumXpm; h.BestGpm = BestGpm; h.LastPlayedUtc = LastPlayedUtc;
            return h;
        }
    }

    /// <summary>Сводная статистика по позиции (1–5) за всё время.</summary>
    public class PositionPlayerStat
    {
        public int Position;
        public int Matches;
        public int Wins;
        public double SumGpm;
        public double SumLhMin;
        public double SumDeaths10;
        public double SumKda;
        public double SumXpm;

        public int WinRatePercent() { return Matches > 0 ? (int)Math.Round(100.0 * Wins / Matches) : 0; }
        public double AvgGpm() { return Matches > 0 ? SumGpm / Matches : 0; }
        public double AvgLhMin() { return Matches > 0 ? SumLhMin / Matches : 0; }
        public double AvgDeaths10() { return Matches > 0 ? SumDeaths10 / Matches : 0; }
        public double AvgKda() { return Matches > 0 ? SumKda / Matches : 0; }
        public double AvgXpm() { return Matches > 0 ? SumXpm / Matches : 0; }
    }

    /// <summary>Статистика конкретного героя на конкретной позиции (поз. 1–5).</summary>
    public class HeroPositionStat
    {
        public int HeroId;
        public int Position;
        public string HeroName = "";
        public int Matches;
        public int Wins;
        public double SumGpm;
        public double SumLhMin;
        public double SumDeaths10;
        public double SumKda;
        public double SumXpm;

        public int WinRatePercent() { return Matches > 0 ? (int)Math.Round(100.0 * Wins / Matches) : 0; }
        public double AvgGpm() { return Matches > 0 ? SumGpm / Matches : 0; }
        public double AvgLhMin() { return Matches > 0 ? SumLhMin / Matches : 0; }
        public double AvgDeaths10() { return Matches > 0 ? SumDeaths10 / Matches : 0; }
        public double AvgKda() { return Matches > 0 ? SumKda / Matches : 0; }
        public double AvgXpm() { return Matches > 0 ? SumXpm / Matches : 0; }
    }

    /// <summary>Одна точка истории для графика прогресса (последние матчи).</summary>
    public class MatchProfilePoint
    {
        public string AtUtc = "";
        public int HeroId;
        public int Position;
        public double Gpm;
        public int Win;
        public double LhMin;
        public double Deaths10;
    }

    /// <summary>Недельная агрегация для графика «Мой профиль…».</summary>
    public class WeeklyProfilePoint
    {
        public DateTime WeekStart;
        public string Label = "";
        public int Matches;
        public int Wins;
        public double AvgGpm;
        public double WinRate;
        public double AvgLhMin;
        public double AvgDeaths10;
    }

    /// <summary>Сериализуемое хранилище профиля игрока (learning\player_profile.json).</summary>
    public class PlayerProfileData
    {
        public int Version = 2;
        public int Matches;
        public int Wins;
        public double SumGpm;
        public double SumLhMin;
        public double SumDeaths10;
        public double SumKda;
        public double SumXpm;
        public List<HeroPlayerStat> Heroes = new List<HeroPlayerStat>();
        public List<PositionPlayerStat> Positions = new List<PositionPlayerStat>();
        public List<HeroPositionStat> HeroPositions = new List<HeroPositionStat>();
        public List<MatchProfilePoint> History = new List<MatchProfilePoint>();
        public List<string> SeenMatchIds = new List<string>();
        public List<int> RecentWins = new List<int>();
        public List<double> RecentGpm = new List<double>();
        public string UpdatedUtc = "";

        public int WinRatePercent() { return Matches > 0 ? (int)Math.Round(100.0 * Wins / Matches) : 0; }
        public double AvgGpm() { return Matches > 0 ? SumGpm / Matches : 0; }
        public double AvgLhMin() { return Matches > 0 ? SumLhMin / Matches : 0; }
        public double AvgDeaths10() { return Matches > 0 ? SumDeaths10 / Matches : 0; }
        public double AvgKda() { return Matches > 0 ? SumKda / Matches : 0; }
        public double AvgXpm() { return Matches > 0 ? SumXpm / Matches : 0; }

        public HeroPlayerStat FindHero(int heroId)
        {
            if (Heroes == null) return null;
            for (int i = 0; i < Heroes.Count; i++)
                if (Heroes[i] != null && Heroes[i].HeroId == heroId) return Heroes[i];
            return null;
        }

        public PositionPlayerStat FindPosition(int position)
        {
            if (Positions == null) return null;
            for (int i = 0; i < Positions.Count; i++)
                if (Positions[i] != null && Positions[i].Position == position) return Positions[i];
            return null;
        }

        public HeroPositionStat FindHeroPosition(int heroId, int position)
        {
            if (HeroPositions == null) return null;
            for (int i = 0; i < HeroPositions.Count; i++)
                if (HeroPositions[i] != null && HeroPositions[i].HeroId == heroId && HeroPositions[i].Position == position) return HeroPositions[i];
            return null;
        }
    }

    /// <summary>
    /// Профиль игрока, который «развивается» сам, пока ты играешь: после каждого матча локально
    /// обновляются средние GPM / LH в минуту / смерти на 10 мин / KDA, винрейт и форма по героям.
    /// На этих данных строятся персональные ориентиры в советах, оверлее, билде, драфте и разборе.
    /// Без ИИ, без сети и без отправки данных: всё лежит в learning\player_profile.json.
    /// </summary>
    public static class PlayerProfile
    {
        public const string FileName = "player_profile.json";
        private static readonly object _lock = new object();
        private static PlayerProfileData _data = null;
        private static bool _enabled = true;

        public static string FilePath { get { return Path.Combine(AppPaths.LearningDir, FileName); } }

        public static bool Enabled
        {
            get { return _enabled; }
            set { _enabled = value; }
        }

        private static string Plural(int n, string one, string few, string many)
        {
            int m10 = n % 10, m100 = n % 100;
            if (m10 == 1 && m100 != 11) return one;
            if (m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) return few;
            return many;
        }

        private static string MatchWord(int n) { return Plural(n, "матч", "матча", "матчей"); }
        private static string GameWord(int n) { return Plural(n, "игра", "игры", "игр"); }

        private static PlayerProfileData Norm(PlayerProfileData d)
        {
            if (d == null) d = new PlayerProfileData();
            if (d.Heroes == null) d.Heroes = new List<HeroPlayerStat>();
            if (d.Positions == null) d.Positions = new List<PositionPlayerStat>();
            if (d.HeroPositions == null) d.HeroPositions = new List<HeroPositionStat>();
            if (d.History == null) d.History = new List<MatchProfilePoint>();
            if (d.SeenMatchIds == null) d.SeenMatchIds = new List<string>();
            if (d.RecentWins == null) d.RecentWins = new List<int>();
            if (d.RecentGpm == null) d.RecentGpm = new List<double>();
            return d;
        }

        private static PlayerProfileData LoadInternal()
        {
            if (_data != null) return _data;
            PlayerProfileData d = null;
            try
            {
                if (File.Exists(FilePath))
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 8 * 1024 * 1024;
                    d = ser.Deserialize<PlayerProfileData>(File.ReadAllText(FilePath, Encoding.UTF8));
                }
            }
            catch { d = null; }
            _data = Norm(d);
            return _data;
        }

        private static void SaveInternal(PlayerProfileData d)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.LearningDir);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                File.WriteAllText(FilePath, ser.Serialize(d), new UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>Сбросить кэш в памяти (для тестов и после ручного изменения файла).</summary>
        public static void Reload()
        {
            lock (_lock) { _data = null; }
        }

        /// <summary>Полностью удалить профиль с диска и из памяти.</summary>
        public static void Clear()
        {
            lock (_lock)
            {
                _data = new PlayerProfileData();
                try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
            }
        }

        /// <summary>
        /// Записать матч в профиль. Один и тот же MatchId учитывается один раз (GSI-фолбэк + OpenDota).
        /// Слишком короткие матчи и записи без GPM игнорируются.
        /// </summary>
        public static bool RecordMatch(MatchInfo m, int position = 0)
        {
            if (!_enabled || m == null || m.MatchId <= 0 || m.HeroId <= 0 || m.Duration < 300 || m.Gpm <= 0) return false;
            int pos = position >= 1 && position <= 5 ? position : 0;
            lock (_lock)
            {
                PlayerProfileData d = LoadInternal();
                string id = m.MatchId.ToString(CultureInfo.InvariantCulture);
                if (d.SeenMatchIds.Contains(id)) return false;
                double min = m.Minutes;
                double lhmin = m.LastHits / min;
                double d10 = m.Deaths / min * 10.0;
                double kda = m.Kda;
                d.SeenMatchIds.Add(id);
                if (d.SeenMatchIds.Count > 300) d.SeenMatchIds.RemoveAt(0);
                d.Matches++;
                if (m.Win) d.Wins++;
                d.SumGpm += m.Gpm;
                d.SumLhMin += lhmin;
                d.SumDeaths10 += d10;
                d.SumKda += kda;
                d.SumXpm += m.Xpm;
                d.RecentWins.Add(m.Win ? 1 : 0);
                if (d.RecentWins.Count > 10) d.RecentWins.RemoveAt(0);
                d.RecentGpm.Add(m.Gpm);
                if (d.RecentGpm.Count > 10) d.RecentGpm.RemoveAt(0);
                string heroName = !string.IsNullOrEmpty(m.HeroName) ? m.HeroName : OpenDota.HeroDisplayName(m.HeroId);

                HeroPlayerStat h = d.FindHero(m.HeroId);
                if (h == null)
                {
                    h = new HeroPlayerStat();
                    h.HeroId = m.HeroId;
                    d.Heroes.Add(h);
                }
                if (!string.IsNullOrEmpty(heroName)) h.HeroName = heroName;
                h.Matches++;
                if (m.Win) h.Wins++;
                h.SumGpm += m.Gpm;
                h.SumLhMin += lhmin;
                h.SumDeaths10 += d10;
                h.SumKda += kda;
                h.SumXpm += m.Xpm;
                if (m.Gpm > h.BestGpm) h.BestGpm = m.Gpm;
                h.LastPlayedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

                if (pos > 0)
                {
                    PositionPlayerStat ps = d.FindPosition(pos);
                    if (ps == null) { ps = new PositionPlayerStat(); ps.Position = pos; d.Positions.Add(ps); }
                    ps.Matches++;
                    if (m.Win) ps.Wins++;
                    ps.SumGpm += m.Gpm; ps.SumLhMin += lhmin; ps.SumDeaths10 += d10; ps.SumKda += kda; ps.SumXpm += m.Xpm;

                    HeroPositionStat hp = d.FindHeroPosition(m.HeroId, pos);
                    if (hp == null) { hp = new HeroPositionStat(); hp.HeroId = m.HeroId; hp.Position = pos; d.HeroPositions.Add(hp); }
                    if (!string.IsNullOrEmpty(heroName)) hp.HeroName = heroName;
                    hp.Matches++;
                    if (m.Win) hp.Wins++;
                    hp.SumGpm += m.Gpm; hp.SumLhMin += lhmin; hp.SumDeaths10 += d10; hp.SumKda += kda; hp.SumXpm += m.Xpm;
                }

                MatchProfilePoint pt = new MatchProfilePoint();
                DateTime at = m.StartLocal != DateTime.MinValue ? m.StartLocal : DateTime.Now;
                pt.AtUtc = at.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
                pt.HeroId = m.HeroId;
                pt.Position = pos;
                pt.Gpm = m.Gpm;
                pt.Win = m.Win ? 1 : 0;
                pt.LhMin = lhmin;
                pt.Deaths10 = d10;
                d.History.Add(pt);
                if (d.History.Count > 400) d.History.RemoveAt(0);
                d.Version = 2;
                d.UpdatedUtc = h.LastPlayedUtc;
                SaveInternal(d);
                return true;
            }
        }

        public static bool HasData { get { if (!_enabled) return false; lock (_lock) { return LoadInternal().Matches > 0; } } }

        private static string FormText(PlayerProfileData d)
        {
            if (d.RecentWins == null || d.RecentGpm == null || d.RecentWins.Count < 3 || d.RecentWins.Count != d.RecentGpm.Count) return "";
            int n = d.RecentWins.Count;
            int lastN = Math.Min(5, n);
            int lastWins = 0;
            double lastGpm = 0;
            for (int i = n - lastN; i < n; i++) { lastWins += d.RecentWins[i]; lastGpm += d.RecentGpm[i]; }
            lastGpm /= lastN;
            StringBuilder sb = new StringBuilder();
            sb.Append("форма: последние ").Append(lastN).Append(" — побед ").Append(lastWins).Append('/').Append(lastN)
              .Append(", GPM ").Append(lastGpm.ToString("0", CultureInfo.InvariantCulture));
            if (n > lastN)
            {
                int prevN = n - lastN;
                double prevGpm = 0;
                for (int i = 0; i < prevN; i++) prevGpm += d.RecentGpm[i];
                prevGpm /= prevN;
                double diff = lastGpm - prevGpm;
                if (Math.Abs(diff) >= 15.0)
                    sb.Append(" (").Append(diff > 0 ? "+" : "").Append(diff.ToString("0", CultureInfo.InvariantCulture)).Append(" к предыдущим)");
            }
            return sb.ToString();
        }

        /// <summary>Короткая сводка профиля для вкладки «Разбор матчей», билда и отчётов.</summary>
        public static string SummaryLine()
        {
            if (!_enabled) return "";
            lock (_lock)
            {
                PlayerProfileData d = LoadInternal();
                if (d.Matches <= 0) return "";
                StringBuilder sb = new StringBuilder();
                sb.Append("📊 Твой профиль: ").Append(d.Matches).Append(" ").Append(MatchWord(d.Matches));
                sb.Append(", винрейт ").Append(d.WinRatePercent()).Append("%");
                sb.Append(" · средние: GPM ").Append(d.AvgGpm().ToString("0", CultureInfo.InvariantCulture));
                sb.Append(" · LH/мин ").Append(d.AvgLhMin().ToString("0.0", CultureInfo.InvariantCulture));
                sb.Append(" · смертей/10 ").Append(d.AvgDeaths10().ToString("0.0", CultureInfo.InvariantCulture));
                sb.Append(" · KDA ").Append(d.AvgKda().ToString("0.00", CultureInfo.InvariantCulture));
                string form = FormText(d);
                if (form.Length > 0) sb.Append(" · ").Append(form);
                return sb.ToString();
            }
        }

        /// <summary>Сводка по конкретному герою (или пусто, если герой ещё не игрался).</summary>
        public static string HeroSummaryLine(int heroId, int position = 0)
        {
            if (!_enabled || heroId <= 0) return "";
            lock (_lock)
            {
                PlayerProfileData d = LoadInternal();
                string name = OpenDota.HeroDisplayName(heroId);
                HeroPlayerStat h = d.FindHero(heroId);
                if (h != null && !string.IsNullOrEmpty(h.HeroName)) name = h.HeroName;
                int matches, wins;
                double sumGpm, sumLh, sumD10, sumKda, bestGpm = 0;
                string posTag = "";
                if (position >= 1 && position <= 5)
                {
                    HeroPositionStat hp = d.FindHeroPosition(heroId, position);
                    if (hp != null && hp.Matches > 0)
                    {
                        matches = hp.Matches; wins = hp.Wins;
                        sumGpm = hp.SumGpm; sumLh = hp.SumLhMin; sumD10 = hp.SumDeaths10; sumKda = hp.SumKda;
                        if (h != null) bestGpm = h.BestGpm;
                        posTag = " (поз. " + position + " · " + PositionShort(position) + ")";
                        double ag = matches > 0 ? sumGpm / matches : 0;
                        double al = matches > 0 ? sumLh / matches : 0;
                        double ad = matches > 0 ? sumD10 / matches : 0;
                        double ak = matches > 0 ? sumKda / matches : 0;
                        StringBuilder psb = new StringBuilder();
                        psb.Append("📊 На ").Append(name).Append(posTag).Append(": ").Append(matches).Append(" ").Append(MatchWord(matches));
                        psb.Append(", винрейт ").Append(matches > 0 ? (int)Math.Round(100.0 * wins / matches) : 0).Append("%");
                        psb.Append(", средний GPM ").Append(ag.ToString("0", CultureInfo.InvariantCulture));
                        psb.Append(" · LH/мин ").Append(al.ToString("0.0", CultureInfo.InvariantCulture));
                        psb.Append(" · смертей/10 ").Append(ad.ToString("0.0", CultureInfo.InvariantCulture));
                        psb.Append(" · KDA ").Append(ak.ToString("0.00", CultureInfo.InvariantCulture));
                        return psb.ToString();
                    }
                }
                if (h == null || h.Matches <= 0) return "";
                matches = h.Matches; wins = h.Wins;
                sumGpm = h.SumGpm; sumLh = h.SumLhMin; sumD10 = h.SumDeaths10; sumKda = h.SumKda; bestGpm = h.BestGpm;
                double avgG = matches > 0 ? sumGpm / matches : 0;
                double avgL = matches > 0 ? sumLh / matches : 0;
                double avgD = matches > 0 ? sumD10 / matches : 0;
                double avgK = matches > 0 ? sumKda / matches : 0;
                StringBuilder sb = new StringBuilder();
                sb.Append("📊 На ").Append(name).Append(": ").Append(matches).Append(" ").Append(MatchWord(matches));
                sb.Append(", винрейт ").Append(matches > 0 ? (int)Math.Round(100.0 * wins / matches) : 0).Append("%");
                sb.Append(", средний GPM ").Append(avgG.ToString("0", CultureInfo.InvariantCulture));
                if (bestGpm > 0) sb.Append(" (лучший ").Append(bestGpm.ToString("0", CultureInfo.InvariantCulture)).Append(")");
                sb.Append(" · LH/мин ").Append(avgL.ToString("0.0", CultureInfo.InvariantCulture));
                sb.Append(" · смертей/10 ").Append(avgD.ToString("0.0", CultureInfo.InvariantCulture));
                sb.Append(" · KDA ").Append(avgK.ToString("0.00", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        /// <summary>Для драфта: «твой винрейт 60% (5 игр)» или пусто, если данных мало.</summary>
        public static string HeroOwnNote(int heroId, int position = 0)
        {
            if (!_enabled || heroId <= 0) return "";
            lock (_lock)
            {
                PlayerProfileData d = LoadInternal();
                int matches = 0, wins = 0;
                if (position >= 1 && position <= 5)
                {
                    HeroPositionStat hp = d.FindHeroPosition(heroId, position);
                    if (hp != null && hp.Matches > 0) { matches = hp.Matches; wins = hp.Wins; }
                }
                if (matches == 0)
                {
                    HeroPlayerStat h = d.FindHero(heroId);
                    if (h != null && h.Matches > 0) { matches = h.Matches; wins = h.Wins; }
                }
                if (matches <= 0) return "";
                if (matches == 1) return "у тебя 1 матч на герое";
                return "твой винрейт " + (matches > 0 ? (int)Math.Round(100.0 * wins / matches) : 0) + "% (" + matches + " " + GameWord(matches) + ")";
            }
        }

        /// <summary>Для строки контр-пика: «, твой винрейт 50% (2 матча)» или пусто.</summary>
        public static string HeroDraftSuffix(int heroId, int position = 0)
        {
            string note = HeroOwnNote(heroId, position);
            return note.Length > 0 ? ", " + note : "";
        }

        private static HeroPlayerStat FromHeroPosition(HeroPositionStat hp, string heroName)
        {
            HeroPlayerStat b = new HeroPlayerStat();
            b.HeroId = hp.HeroId; b.HeroName = heroName; b.Matches = hp.Matches; b.Wins = hp.Wins;
            b.SumGpm = hp.SumGpm; b.SumLhMin = hp.SumLhMin; b.SumDeaths10 = hp.SumDeaths10; b.SumKda = hp.SumKda; b.SumXpm = hp.SumXpm;
            return b;
        }

        private static HeroPlayerStat FromPosition(PositionPlayerStat pp, string sourceName)
        {
            HeroPlayerStat b = new HeroPlayerStat();
            b.HeroId = 0; b.HeroName = sourceName; b.Matches = pp.Matches; b.Wins = pp.Wins;
            b.SumGpm = pp.SumGpm; b.SumLhMin = pp.SumLhMin; b.SumDeaths10 = pp.SumDeaths10; b.SumKda = pp.SumKda; b.SumXpm = pp.SumXpm;
            return b;
        }

        private static string PositionShort(int pos)
        {
            switch (pos)
            {
                case 1: return "Керри";
                case 2: return "Мидер";
                case 3: return "Оффлейн";
                case 4: return "Софт саппорт";
                case 5: return "Хард саппорт";
                default: return "Авто";
            }
        }

        /// <summary>
        /// Выбор базы для сравнения/целей: герой+позиция (если есть данные) → герой в целом →
        /// позиция в целом (при >=2 матчах) → null (вызывающий код решит, брать ли общий профиль).
        /// minHeroCount = 1 для сравнения в игре, 2 для целей (чтобы цель опиралась хотя бы на 2 матча).
        /// </summary>
        private static HeroPlayerStat PickBaseline(PlayerProfileData d, int heroId, int position, out string sourceName, out int sourceMatches, int minHeroCount = 1)
        {
            sourceName = "";
            sourceMatches = 0;
            HeroPlayerStat h = heroId > 0 ? d.FindHero(heroId) : null;
            string heroName = h != null && !string.IsNullOrEmpty(h.HeroName) ? h.HeroName : OpenDota.HeroDisplayName(heroId);
            if (position >= 1 && position <= 5 && heroId > 0)
            {
                HeroPositionStat hp = d.FindHeroPosition(heroId, position);
                if (hp != null && hp.Matches >= minHeroCount)
                {
                    sourceName = heroName + ", поз. " + position;
                    sourceMatches = hp.Matches;
                    return FromHeroPosition(hp, heroName);
                }
            }
            if (h != null && h.Matches >= minHeroCount)
            {
                sourceName = heroName;
                sourceMatches = h.Matches;
                return h;
            }
            if (position >= 1 && position <= 5)
            {
                PositionPlayerStat pp = d.FindPosition(position);
                int need = Math.Max(2, minHeroCount);
                if (pp != null && pp.Matches >= need)
                {
                    sourceName = "поз. " + position + " (" + PositionShort(position) + ")";
                    sourceMatches = pp.Matches;
                    return FromPosition(pp, sourceName);
                }
            }
            return null;
        }

        private static HeroPlayerStat OverallAsHero(PlayerProfileData d, out string sourceName, out int sourceMatches)
        {
            sourceName = "все герои";
            sourceMatches = d.Matches;
            HeroPlayerStat o = new HeroPlayerStat();
            o.HeroId = 0; o.HeroName = sourceName; o.Matches = d.Matches; o.Wins = d.Wins;
            o.SumGpm = d.SumGpm; o.SumLhMin = d.SumLhMin; o.SumDeaths10 = d.SumDeaths10; o.SumKda = d.SumKda; o.SumXpm = d.SumXpm;
            return o;
        }

        private static string PersonalTargetLine(PlayerProfileData d, int heroId, int position)
        {
            if (d == null || d.Matches < 2) return "";
            string src; int cnt;
            HeroPlayerStat b = PickBaseline(d, heroId, position, out src, out cnt, 2);
            if (b == null)
            {
                if (d.Matches < 3) return "";
                b = OverallAsHero(d, out src, out cnt);
            }
            if (cnt < 2) return "";
            double gpmT = Math.Min(650.0, Math.Round((b.AvgGpm() + 30.0) / 10.0, MidpointRounding.AwayFromZero) * 10.0);
            double lhT = Math.Min(7.5, Math.Round((b.AvgLhMin() + 0.5) * 10.0, MidpointRounding.AwayFromZero) / 10.0);
            double dT = Math.Max(1.0, Math.Round(b.AvgDeaths10() * 0.9, 1, MidpointRounding.AwayFromZero));
            return "🎯 Личная цель на игру (от твоего среднего): GPM ≥ " + gpmT.ToString("0", CultureInfo.InvariantCulture) +
                   " · LH/мин ≥ " + lhT.ToString("0.0", CultureInfo.InvariantCulture) +
                   " · смертей/10 ≤ " + dT.ToString("0.0", CultureInfo.InvariantCulture);
        }

        public static double PersonalGpmTarget(int heroId, int position = 0)
        {
            if (!_enabled) return 0;
            lock (_lock)
            {
                PlayerProfileData d = LoadInternal();
                if (d.Matches < 2) return 0;
                string src; int cnt;
                HeroPlayerStat b = PickBaseline(d, heroId, position, out src, out cnt, 2);
                if (b == null && d.Matches >= 3) b = OverallAsHero(d, out src, out cnt);
                if (b == null || cnt < 2) return 0;
                return Math.Min(650.0, Math.Round((b.AvgGpm() + 30.0) / 10.0, MidpointRounding.AwayFromZero) * 10.0);
            }
        }

        public static double PersonalLhTarget(int heroId, int position = 0)
        {
            if (!_enabled) return 0;
            lock (_lock)
            {
                PlayerProfileData d = LoadInternal();
                if (d.Matches < 2) return 0;
                string src; int cnt;
                HeroPlayerStat b = PickBaseline(d, heroId, position, out src, out cnt, 2);
                if (b == null && d.Matches >= 3) b = OverallAsHero(d, out src, out cnt);
                if (b == null || cnt < 2) return 0;
                return Math.Min(7.5, Math.Round((b.AvgLhMin() + 0.5) * 10.0, MidpointRounding.AwayFromZero) / 10.0);
            }
        }

        public static double PersonalDeathsTarget(int heroId, int position = 0)
        {
            if (!_enabled) return 0;
            lock (_lock)
            {
                PlayerProfileData d = LoadInternal();
                if (d.Matches < 2) return 0;
                string src; int cnt;
                HeroPlayerStat b = PickBaseline(d, heroId, position, out src, out cnt, 2);
                if (b == null && d.Matches >= 3) b = OverallAsHero(d, out src, out cnt);
                if (b == null || cnt < 2) return 0;
                return Math.Max(1.0, Math.Round(b.AvgDeaths10() * 0.9, 1, MidpointRounding.AwayFromZero));
            }
        }

        /// <summary>Блок для вкладки «Герой и билд»: профиль + герой (с учётом позиции) + личная цель.</summary>
        public static string BuildBlock(int heroId, int position = 0)
        {
            if (!_enabled) return "";
            string s = SummaryLine();
            string h = HeroSummaryLine(heroId, position);
            string t;
            lock (_lock) { t = PersonalTargetLine(LoadInternal(), heroId, position); }
            StringBuilder sb = new StringBuilder();
            if (s.Length > 0) sb.Append(s);
            if (h.Length > 0) { if (sb.Length > 0) sb.AppendLine(); sb.Append(h); }
            if (t.Length > 0) { if (sb.Length > 0) sb.AppendLine(); sb.Append(t); }
            return sb.ToString();
        }

        /// <summary>Полное сравнение текущей игры со своим средним (для вкладки «Что делать?»).</summary>
        public static string AdviceCompareLine(int heroId, int gpm, double lhmin, double deaths10, double min, int position = 0)
        {
            if (!_enabled || min < 3.0 || gpm <= 0) return "";
            lock (_lock)
            {
                PlayerProfileData d = LoadInternal();
                if (d.Matches < 2) return "";
                string src; int cnt;
                HeroPlayerStat b = PickBaseline(d, heroId, position, out src, out cnt, 1);
                if (b == null)
                {
                    if (d.Matches < 3) return "";
                    b = OverallAsHero(d, out src, out cnt);
                }
                double avgG = b.AvgGpm(), avgL = b.AvgLhMin(), avgD = b.AvgDeaths10();
                string tail;
                if (gpm < avgG - 25 || lhmin < avgL - 0.6) tail = " Ты ниже своего обычного темпа — подтяни фарм: каждая волна и лагерь по пути.";
                else if (deaths10 > avgD + 0.5) tail = " Смертей больше обычного — играй осторожнее и не выходи один в туман.";
                else tail = " Ты в своём обычном темпе — сохраняй ритм.";
                return string.Format(CultureInfo.InvariantCulture,
                    Loc.T("📊 Личный ориентир ({0}, {1} {2}): средние GPM {3} · LH/мин {4:0.0} · смертей/10 {5:0.0}. Сейчас: GPM {6} ({7}) · LH/мин {8:0.0} ({9}) · смертей/10 {10:0.0} ({11}).{12}"),
                    src, cnt, MatchWord(cnt), avgG.ToString("0", CultureInfo.InvariantCulture), avgL, avgD, gpm,
                    Signed(gpm - avgG, "0"), lhmin, Signed(lhmin - avgL, "0.0"), deaths10, Signed(deaths10 - avgD, "0.0"), tail);
            }
        }

        private static string Signed(double diff, string fmt)
        {
            if (Math.Abs(diff) < 0.05) return "= среднему";
            return (diff > 0 ? "+" : "") + diff.ToString(fmt, CultureInfo.InvariantCulture);
        }

        /// <summary>Короткая персональная подсказка для оверлея (только при заметном отклонении от своего среднего).</summary>
        public static string OverlayCompareLine(int heroId, int gpm, double lhmin, double deaths10, double min, int position = 0)
        {
            if (!_enabled || min < 4.0 || gpm <= 0) return "";
            lock (_lock)
            {
                PlayerProfileData d = LoadInternal();
                if (d.Matches < 2) return "";
                string src; int cnt;
                HeroPlayerStat b = PickBaseline(d, heroId, position, out src, out cnt, 1);
                if (b == null)
                {
                    if (d.Matches < 3) return "";
                    b = OverallAsHero(d, out src, out cnt);
                }
                double avgG = b.AvgGpm(), avgL = b.AvgLhMin(), avgD = b.AvgDeaths10();
                if (deaths10 > avgD + 0.5)
                    return string.Format(CultureInfo.InvariantCulture, Loc.T("Ты умираешь чаще обычного: {0:0.0} против {1:0.0} на 10 мин — играй осторожнее."), deaths10, avgD);
                if (gpm < avgG - 25)
                    return string.Format(CultureInfo.InvariantCulture, Loc.T("Твой средний GPM {0:0}, сейчас {1} ({2}) — подтяни фарм."), avgG, gpm, Signed(gpm - avgG, "0"));
                if (lhmin < avgL - 0.5)
                    return string.Format(CultureInfo.InvariantCulture, Loc.T("Твой средний фарм {0:0.0} LH/мин, сейчас {1:0.0} ({2}) — не пропускай волны."), avgL, lhmin, Signed(lhmin - avgL, "0.0"));
                if (gpm > avgG + 40)
                    return string.Format(CultureInfo.InvariantCulture, Loc.T("Ты выше своего среднего по GPM ({0} против {1:0}) — сохраняй темп."), gpm, avgG);
                return "";
            }
        }

        /// <summary>Блок профиля для разбора матча: сводка, герой, сравнение этого матча со средним (с учётом позиции).</summary>
        public static string MatchProfileBlock(MatchInfo m, int position = 0)
        {
            if (!_enabled || m == null) return "";
            string s = SummaryLine();
            if (s.Length == 0) return "";
            string h = HeroSummaryLine(m.HeroId, position);
            StringBuilder sb = new StringBuilder();
            sb.Append("--- Твой профиль игрока ---").AppendLine();
            sb.Append(s);
            if (h.Length > 0) sb.AppendLine().Append(h);
            lock (_lock)
            {
                PlayerProfileData d = LoadInternal();
                string src = ""; int cnt = 0;
                HeroPlayerStat b = PickBaseline(d, m.HeroId, position, out src, out cnt, 2);
                if (b == null && d.Matches >= 3) b = OverallAsHero(d, out src, out cnt);
                if (b != null && cnt >= 2)
                {
                    double lh = m.LastHits / m.Minutes;
                    double d10 = m.Deaths / m.Minutes * 10.0;
                    sb.AppendLine();
                    sb.Append(string.Format(CultureInfo.InvariantCulture,
                        Loc.T("📊 Этот матч против твоего среднего ({0}, {1} {2}): GPM {3} ({4}) · LH/мин {5:0.0} ({6}) · смертей/10 {7:0.0} ({8})"),
                        src, cnt, MatchWord(cnt), m.Gpm, Signed(m.Gpm - b.AvgGpm(), "0"), lh, Signed(lh - b.AvgLhMin(), "0.0"), d10, Signed(d10 - b.AvgDeaths10(), "0.0")));
                }
            }
            return sb.ToString();
        }

        /// <summary>Недельная серия для графика прогресса (по умолчанию 8 недель, включая текущую).</summary>
        public static List<WeeklyProfilePoint> WeeklySeries(PlayerProfileData d, int weeks, DateTime nowLocal)
        {
            if (weeks < 1) weeks = 8;
            if (weeks > 26) weeks = 26;
            List<WeeklyProfilePoint> res = new List<WeeklyProfilePoint>();
            DateTime today = nowLocal.Date;
            int diff = ((int)today.DayOfWeek + 6) % 7; // понедельник — начало недели
            DateTime curWeek = today.AddDays(-diff);
            for (int i = weeks - 1; i >= 0; i--)
            {
                DateTime ws = curWeek.AddDays(-7 * i);
                WeeklyProfilePoint p = new WeeklyProfilePoint();
                p.WeekStart = ws;
                p.Label = ws.ToString("dd.MM", CultureInfo.InvariantCulture);
                res.Add(p);
            }
            if (d == null || d.History == null || res.Count == 0) return res;
            foreach (MatchProfilePoint pt in d.History)
            {
                if (pt == null || pt.Gpm <= 0) continue;
                DateTime at;
                if (!DateTime.TryParse(pt.AtUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out at)) continue;
                DateTime local = at.Kind == DateTimeKind.Utc ? at.ToLocalTime() : at;
                int wd = ((int)local.Date.DayOfWeek + 6) % 7;
                DateTime ws = local.Date.AddDays(-wd);
                int idx = (int)Math.Round((ws - res[0].WeekStart).TotalDays / 7.0);
                if (idx < 0 || idx >= res.Count) continue;
                WeeklyProfilePoint p = res[idx];
                p.Matches++;
                if (pt.Win > 0) p.Wins++;
                p.AvgGpm += pt.Gpm;
                p.AvgLhMin += pt.LhMin;
                p.AvgDeaths10 += pt.Deaths10;
            }
            foreach (WeeklyProfilePoint p in res)
            {
                if (p.Matches > 0)
                {
                    p.AvgGpm /= p.Matches;
                    p.AvgLhMin /= p.Matches;
                    p.AvgDeaths10 /= p.Matches;
                    p.WinRate = 100.0 * p.Wins / p.Matches;
                }
            }
            return res;
        }

        public static List<WeeklyProfilePoint> WeeklySeries(int weeks = 8)
        {
            if (!_enabled) return new List<WeeklyProfilePoint>();
            lock (_lock) { return WeeklySeries(LoadInternal(), weeks, DateTime.Now); }
        }

        /// <summary>Текстовый отчёт для окна «Мой профиль…».</summary>
        public static string BuildReport()
        {
            if (!_enabled) return "Профиль игрока выключен: включи «Профиль игрока: вкл» в меню трея.";
            lock (_lock)
            {
                PlayerProfileData d = LoadInternal();
                if (d.Matches <= 0)
                    return "Профиль игрока пока пуст.\n\nСыграй матч (нужна связь GSI и OpenDota для разбора) — программа сама запишет статистику и начнёт подстраивать советы, цели и драфт-подсказки под твой стиль.\n\nДанные хранятся только локально: learning\\player_profile.json.";
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("Dota 2 Помощник — твой профиль игрока");
                sb.AppendLine("Локально, без ИИ и без отправки данных: learning\\player_profile.json");
                sb.AppendLine();
                sb.AppendLine(SummaryLine());
                sb.AppendLine();
                sb.AppendLine("По героям (сортировка по числу матчей):");
                List<HeroPlayerStat> list = new List<HeroPlayerStat>();
                foreach (HeroPlayerStat h in d.Heroes) if (h != null && h.Matches > 0) list.Add(h);
                list.Sort(delegate(HeroPlayerStat a, HeroPlayerStat b)
                {
                    int r = b.Matches.CompareTo(a.Matches);
                    if (r != 0) return r;
                    r = b.WinRatePercent().CompareTo(a.WinRatePercent());
                    if (r != 0) return r;
                    return string.Compare(a.HeroName, b.HeroName, StringComparison.OrdinalIgnoreCase);
                });
                foreach (HeroPlayerStat h in list)
                {
                    string name = !string.IsNullOrEmpty(h.HeroName) ? h.HeroName : OpenDota.HeroDisplayName(h.HeroId);
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        Loc.T("  • {0} — {1} {2}, винрейт {3}%, GPM {4:0} (лучший {5:0}) · LH/мин {6:0.0} · смертей/10 {7:0.0} · KDA {8:0.00}"),
                        name, h.Matches, MatchWord(h.Matches), h.WinRatePercent(), h.AvgGpm(), h.BestGpm, h.AvgLhMin(), h.AvgDeaths10(), h.AvgKda()));
                }
                List<PositionPlayerStat> plist = new List<PositionPlayerStat>();
                foreach (PositionPlayerStat pp in d.Positions) if (pp != null && pp.Matches > 0) plist.Add(pp);
                if (plist.Count > 0)
                {
                    plist.Sort(delegate(PositionPlayerStat a, PositionPlayerStat b) { return a.Position.CompareTo(b.Position); });
                    sb.AppendLine();
                    sb.AppendLine("По позициям:");
                    foreach (PositionPlayerStat pp in plist)
                    {
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                            Loc.T("  • Поз. {0} · {1} — {2} {3}, винрейт {4}%, GPM {5:0} · LH/мин {6:0.0} · смертей/10 {7:0.0} · KDA {8:0.00}"),
                            pp.Position, PositionShort(pp.Position), pp.Matches, MatchWord(pp.Matches), pp.WinRatePercent(), pp.AvgGpm(), pp.AvgLhMin(), pp.AvgDeaths10(), pp.AvgKda()));
                    }
                }
                List<HeroPositionStat> hplist = new List<HeroPositionStat>();
                foreach (HeroPositionStat hp in d.HeroPositions) if (hp != null && hp.Matches > 0) hplist.Add(hp);
                if (hplist.Count > 0)
                {
                    hplist.Sort(delegate(HeroPositionStat a, HeroPositionStat b)
                    {
                        int r = b.Matches.CompareTo(a.Matches);
                        if (r != 0) return r;
                        r = a.HeroName.CompareTo(b.HeroName);
                        if (r != 0) return r;
                        return a.Position.CompareTo(b.Position);
                    });
                    sb.AppendLine();
                    sb.AppendLine("Герой × позиция:");
                    foreach (HeroPositionStat hp in hplist)
                    {
                        string name = !string.IsNullOrEmpty(hp.HeroName) ? hp.HeroName : OpenDota.HeroDisplayName(hp.HeroId);
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                            Loc.T("  • {0} (поз. {1}) — {2} {3}, винрейт {4}%, GPM {5:0} · LH/мин {6:0.0} · смертей/10 {7:0.0}"),
                            name, hp.Position, hp.Matches, MatchWord(hp.Matches), hp.WinRatePercent(), hp.AvgGpm(), hp.AvgLhMin(), hp.AvgDeaths10()));
                    }
                }
                List<HeroPlayerStat> best = new List<HeroPlayerStat>();
                foreach (HeroPlayerStat h in list) if (h.Matches >= 2) best.Add(h);
                if (best.Count > 0)
                {
                    best.Sort(delegate(HeroPlayerStat a, HeroPlayerStat b)
                    {
                        int r = b.WinRatePercent().CompareTo(a.WinRatePercent());
                        if (r != 0) return r;
                        return b.Matches.CompareTo(a.Matches);
                    });
                    sb.AppendLine();
                    sb.Append("Лучше всего заходят: ");
                    for (int i = 0; i < best.Count && i < 3; i++)
                    {
                        HeroPlayerStat h = best[i];
                        if (i > 0) sb.Append(" · ");
                        string name = !string.IsNullOrEmpty(h.HeroName) ? h.HeroName : OpenDota.HeroDisplayName(h.HeroId);
                        sb.Append(name).Append(" — ").Append(h.WinRatePercent()).Append("% (").Append(h.Matches).Append(" ").Append(MatchWord(h.Matches)).Append(')');
                    }
                    sb.AppendLine();
                }
                string goalLine = "";
                try { goalLine = MatchGoals.GoalsLine(MatchGoals.LoadStore() != null ? MatchGoals.LoadStore().Goals : null); } catch { }
                if (!string.IsNullOrEmpty(goalLine))
                {
                    sb.AppendLine();
                    sb.AppendLine("Текущие цели: " + goalLine);
                }
                return sb.ToString().TrimEnd();
            }
        }
    }
}
