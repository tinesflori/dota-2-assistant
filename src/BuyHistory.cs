using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DotaAssistant
{
    /// <summary>Одна покупка в матче: предмет и минута, когда он появился в инвентаре (по GSI).</summary>
    public class PurchaseRecord
    {
        public int ItemId { get; set; }
        public string Key { get; set; }
        public string Name { get; set; }
        public double Minute { get; set; }
        public bool InBuild { get; set; }
        public PurchaseRecord() { Key = ""; Name = ""; }
    }

    /// <summary>Итог одного матча для личной статистики покупок (локально, без выгрузки наружу).</summary>
    public class MatchPurchaseLog
    {
        public string MatchId { get; set; }
        public int HeroId { get; set; }
        public string HeroName { get; set; }
        public int Position { get; set; }
        public string RecordedAt { get; set; }
        public int DurationSec { get; set; }
        public int Kills { get; set; }
        public int Deaths { get; set; }
        public int Assists { get; set; }
        public int LastHits { get; set; }
        public int Gpm { get; set; }
        /// <summary>0 — исход неизвестен, 1 — победа, 2 — поражение.</summary>
        public int Result { get; set; }
        public List<PurchaseRecord> Purchases { get; set; }
        public MatchPurchaseLog()
        {
            MatchId = ""; HeroName = ""; RecordedAt = "";
            Purchases = new List<PurchaseRecord>();
        }
    }

    public class BuyHistoryData
    {
        public int Version { get; set; }
        public List<MatchPurchaseLog> Matches { get; set; }
        public BuyHistoryData() { Version = 1; Matches = new List<MatchPurchaseLog>(); }
    }

    public class ItemPersonalStat
    {
        public int ItemId;
        public string Key = "";
        public string Name = "";
        public int Bought;
        public double AvgMin;
        public double BestMin;
        public int WinsWith;
        public int LossesWith;
        public int Decided { get { return WinsWith + LossesWith; } }
        public int WinRatePercent { get { return Decided > 0 ? (int)Math.Round(100.0 * WinsWith / Decided) : 0; } }
    }

    public class PurchaseStats
    {
        public int HeroId;
        public int Position;
        public int Matches;
        public int Wins;
        public int Losses;
        public Dictionary<int, ItemPersonalStat> Items = new Dictionary<int, ItemPersonalStat>();
        public int Decided { get { return Wins + Losses; } }
        public int WinRatePercent { get { return Decided > 0 ? (int)Math.Round(100.0 * Wins / Decided) : 0; } }
        public ItemPersonalStat Find(int itemId)
        {
            ItemPersonalStat s;
            return Items.TryGetValue(itemId, out s) ? s : null;
        }
        public List<ItemPersonalStat> TopItems(int max)
        {
            List<ItemPersonalStat> list = new List<ItemPersonalStat>(Items.Values);
            list.Sort(delegate(ItemPersonalStat a, ItemPersonalStat b)
            {
                int c = b.Bought.CompareTo(a.Bought);
                if (c != 0) return c;
                c = a.AvgMin.CompareTo(b.AvgMin);
                if (c != 0) return c;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            if (list.Count > max) list.RemoveRange(max, list.Count - max);
            return list;
        }
    }

    /// <summary>
    /// Личная история покупок: какие предметы и на какой минуте игрок реально покупал в своих матчах.
    /// Хранится локально в learning\buy_history.json, последние 200 матчей. Используется «Умным закупом»
    /// для реалистичных целей по времени и личного винрейта с предметом. Наружу ничего не отправляется.
    /// </summary>
    public static class BuyHistory
    {
        private static readonly object _lock = new object();
        private static BuyHistoryData _cache = null;
        private static MatchPurchaseLog _current = null;
        private const int MaxMatches = 200;

        public static string FilePath { get { return Path.Combine(AppPaths.LearningDir, "buy_history.json"); } }

        /// <summary>Сбросить кэш в памяти (например, после ручной очистки файла или в тестах).</summary>
        public static void ResetCache()
        {
            lock (_lock) { _cache = null; _current = null; }
        }

        private static BuyHistoryData LoadLocked()
        {
            if (_cache != null) return _cache;
            BuyHistoryData data = null;
            try
            {
                if (File.Exists(FilePath))
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = 16 * 1024 * 1024;
                    data = ser.Deserialize<BuyHistoryData>(File.ReadAllText(FilePath, Encoding.UTF8));
                }
            }
            catch { data = null; }
            if (data == null) data = new BuyHistoryData();
            if (data.Matches == null) data.Matches = new List<MatchPurchaseLog>();
            _cache = data;
            return data;
        }

        private static void SaveLocked(BuyHistoryData data)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.LearningDir);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                File.WriteAllText(FilePath, ser.Serialize(data), new UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>Запомнить покупку в текущем матче (вызывается из TrackItems при появлении предмета в инвентаре).</summary>
        public static void NotePurchase(string matchId, int heroId, int position, int itemId, string key, string name, int clockSeconds, bool inBuild)
        {
            if (heroId <= 0 || itemId <= 0 || clockSeconds < 0) return;
            lock (_lock)
            {
                string mid = matchId ?? "";
                if (mid == "0") mid = "";
                if (_current != null && (_current.MatchId != mid || _current.HeroId != heroId))
                    FinalizeCurrentLocked(0, -1, -1, -1, -1, -1, -1);
                if (_current == null)
                {
                    _current = new MatchPurchaseLog();
                    _current.MatchId = mid;
                    _current.HeroId = heroId;
                    _current.HeroName = OpenDota.HeroDisplayName(heroId);
                    _current.Position = position;
                    _current.RecordedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                }
                if (position > 0) _current.Position = position;
                foreach (PurchaseRecord pr in _current.Purchases) if (pr != null && pr.ItemId == itemId) return;
                PurchaseRecord rec = new PurchaseRecord();
                rec.ItemId = itemId;
                rec.Key = key ?? "";
                rec.Name = name ?? "";
                rec.Minute = clockSeconds / 60.0;
                rec.InBuild = inBuild;
                _current.Purchases.Add(rec);
            }
        }

        private static void FinalizeCurrentLocked(int result, int durationSec, int kills, int deaths, int assists, int lastHits, int gpm)
        {
            if (_current == null) return;
            MatchPurchaseLog log = _current;
            _current = null;
            if (log.Purchases == null || log.Purchases.Count == 0) return;
            if (result != 0) log.Result = result;
            if (durationSec >= 0) log.DurationSec = durationSec;
            if (kills >= 0) log.Kills = kills;
            if (deaths >= 0) log.Deaths = deaths;
            if (assists >= 0) log.Assists = assists;
            if (lastHits >= 0) log.LastHits = lastHits;
            if (gpm >= 0) log.Gpm = gpm;
            BuyHistoryData data = LoadLocked();
            data.Matches.Add(log);
            if (data.Matches.Count > MaxMatches) data.Matches.RemoveRange(0, data.Matches.Count - MaxMatches);
            SaveLocked(data);
        }

        /// <summary>
        /// Завершить текущий матч (GSI: матч закончился). Победа определяется по win_team, если GSI его прислал;
        /// иначе исход останется неизвестным и его уточнит OpenDota после матча (SetResult).
        /// </summary>
        public static void FinalizeCurrent(string matchId, string winnerTeam, string myTeam, int durationSec, int kills, int deaths, int assists, int lastHits, int gpm)
        {
            lock (_lock)
            {
                if (_current == null) return;
                string mid = matchId ?? "";
                if (mid == "0") mid = "";
                if (mid.Length > 0 && _current.MatchId.Length > 0 && mid != _current.MatchId) return;
                string w = (winnerTeam ?? "").ToLowerInvariant();
                string me = (myTeam ?? "").ToLowerInvariant();
                int result = 0;
                if ((w == "radiant" || w == "dire") && (me == "radiant" || me == "dire")) result = w == me ? 1 : 2;
                FinalizeCurrentLocked(result, durationSec, kills, deaths, assists, lastHits, gpm);
            }
        }

        /// <summary>Уточнить исход матча по данным OpenDota (вызывается после пост-матч разбора).</summary>
        public static bool SetResult(string matchId, bool win, int durationSec, int kills, int deaths, int assists, int lastHits, int gpm)
        {
            lock (_lock)
            {
                BuyHistoryData data = LoadLocked();
                string mid = matchId ?? "";
                MatchPurchaseLog found = null;
                for (int i = data.Matches.Count - 1; i >= 0; i--)
                {
                    MatchPurchaseLog m = data.Matches[i];
                    if (m == null) continue;
                    if (mid.Length > 0 && m.MatchId.Length > 0)
                    {
                        if (m.MatchId == mid) { found = m; break; }
                    }
                    else if (m.Result == 0)
                    {
                        found = m;
                        break;
                    }
                }
                if (found == null) return false;
                found.Result = win ? 1 : 2;
                if (!string.IsNullOrEmpty(mid) && found.MatchId.Length == 0) found.MatchId = mid;
                if (durationSec > 0) found.DurationSec = durationSec;
                if (kills > 0) found.Kills = kills;
                if (deaths > 0) found.Deaths = deaths;
                if (assists > 0) found.Assists = assists;
                if (lastHits > 0) found.LastHits = lastHits;
                if (gpm > 0) found.Gpm = gpm;
                SaveLocked(data);
                return true;
            }
        }

        /// <summary>Полностью очистить личную историю покупок.</summary>
        public static void Clear()
        {
            lock (_lock)
            {
                _cache = new BuyHistoryData();
                _current = null;
                try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
            }
        }

        /// <summary>Личная статистика по герою и позиции; если для позиции матчей нет — по всем позициям героя.</summary>
        public static PurchaseStats GetStats(int heroId, int pos)
        {
            lock (_lock)
            {
                BuyHistoryData data = LoadLocked();
                PurchaseStats stats = BuildStats(data, heroId, pos, true);
                if (stats.Matches == 0) stats = BuildStats(data, heroId, pos, false);
                return stats;
            }
        }

        private static PurchaseStats BuildStats(BuyHistoryData data, int heroId, int pos, bool filterPos)
        {
            PurchaseStats st = new PurchaseStats();
            st.HeroId = heroId;
            st.Position = pos;
            Dictionary<int, double> sum = new Dictionary<int, double>();
            foreach (MatchPurchaseLog m in data.Matches)
            {
                if (m == null || m.HeroId != heroId) continue;
                if (filterPos && pos > 0 && m.Position != pos) continue;
                st.Matches++;
                if (m.Result == 1) st.Wins++; else if (m.Result == 2) st.Losses++;
                if (m.Purchases == null) continue;
                HashSet<int> seen = new HashSet<int>();
                foreach (PurchaseRecord p in m.Purchases)
                {
                    if (p == null || p.ItemId <= 0 || p.Minute <= 0) continue;
                    if (!seen.Add(p.ItemId)) continue;
                    ItemPersonalStat it;
                    if (!st.Items.TryGetValue(p.ItemId, out it))
                    {
                        it = new ItemPersonalStat();
                        it.ItemId = p.ItemId;
                        it.Key = p.Key ?? "";
                        it.Name = !string.IsNullOrEmpty(p.Name) ? p.Name : (p.Key ?? "");
                        it.BestMin = p.Minute;
                        st.Items[p.ItemId] = it;
                    }
                    it.Bought++;
                    double cur;
                    sum.TryGetValue(p.ItemId, out cur);
                    cur += p.Minute;
                    sum[p.ItemId] = cur;
                    if (p.Minute < it.BestMin) it.BestMin = p.Minute;
                    if (m.Result == 1) it.WinsWith++; else if (m.Result == 2) it.LossesWith++;
                }
            }
            foreach (KeyValuePair<int, ItemPersonalStat> kv in st.Items)
            {
                double s;
                if (sum.TryGetValue(kv.Key, out s) && kv.Value.Bought > 0) kv.Value.AvgMin = s / kv.Value.Bought;
            }
            return st;
        }

        /// <summary>Минута в формате мм:сс (24.5 → «24:30»).</summary>
        public static string FormatMinute(double minute)
        {
            int total = (int)Math.Round(Math.Max(0.0, minute) * 60.0);
            return (total / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (total % 60).ToString("00", CultureInfo.InvariantCulture);
        }
    }
}
