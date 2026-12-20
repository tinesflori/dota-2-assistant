using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DotaAssistant
{
    /// <summary>Предмет «по ситуации»: герой покупает его иногда / в отдельных матчах, но он не вошёл в основной план из 9 предметов.</summary>
    public class SituationalItem
    {
        public int ItemId;
        public string Key = "";
        public string Name = "";
        public int Cost;
        public string Frequency = "";
        public string Source = "";
        public string Line
        {
            get
            {
                StringBuilder sb = new StringBuilder();
                sb.Append(Name);
                if (Cost > 0) sb.Append(" (").Append(Cost.ToString(CultureInfo.InvariantCulture)).Append(" зол.)");
                if (!string.IsNullOrEmpty(Frequency)) sb.Append(" — ").Append(Frequency);
                return sb.ToString();
            }
        }
    }

    /// <summary>
    /// Собирает «ситуативные» предметы героя из остатка статистики источника (OpenDota itemPopularity / Dotabuff Most Used Items):
    /// всё, что не попало в основной план из 9 предметов, но иногда покупается героем на этой позиции.
    /// </summary>
    public static class SituationalItems
    {
        private class Cand
        {
            public ItemInfo Info;
            public double Score;
            public double WinRate;
        }

        private static void RemoveComponents(List<Cand> cands)
        {
            for (int i = cands.Count - 1; i >= 0; i--)
            {
                Cand a = cands[i];
                bool isComp = false;
                foreach (Cand b in cands)
                {
                    if (ReferenceEquals(a, b) || b.Info == null || a.Info == null) continue;
                    if (b.Info.Cost <= a.Info.Cost) continue;
                    if (BuildSanitizer.IsComponentOf(a.Info.Key, b.Info.Key)) { isComp = true; break; }
                }
                if (isComp) cands.RemoveAt(i);
            }
        }

        private static void FillOut(List<Cand> cands, int maxItems, List<SituationalItem> outList, string sourceName, bool withWinRate, double topScore)
        {
            if (cands == null || outList == null) return;
            int added = 0;
            foreach (Cand c in cands)
            {
                if (added >= maxItems) break;
                if (c == null || c.Info == null) continue;
                double ratio = topScore > 0 ? c.Score / topScore : 0;
                string label = ratio >= 0.5 ? "часто" : (ratio >= 0.2 ? "иногда" : "реже");
                SituationalItem s = new SituationalItem();
                s.ItemId = c.Info.Id;
                s.Key = c.Info.Key ?? "";
                s.Name = string.IsNullOrEmpty(c.Info.Name) ? s.Key : c.Info.Name;
                s.Cost = c.Info.Cost;
                s.Source = sourceName;
                s.Frequency = label + " · " + sourceName + (withWinRate && c.WinRate > 0 ? " " + c.WinRate.ToString("0.#", CultureInfo.InvariantCulture) + "% WR" : "");
                outList.Add(s);
                added++;
            }
        }

        private static HashSet<int> UsedItemIds(IList<BuildItem> mainPlan)
        {
            HashSet<int> used = new HashSet<int>();
            if (mainPlan != null) foreach (BuildItem b in mainPlan) if (b != null && b.ItemId > 0) used.Add(b.ItemId);
            return used;
        }

        /// <summary>Ситуативные предметы из остатка таблицы Dotabuff (после основного плана).</summary>
        public static void CollectDotabuff(DotabuffHeroData data, int pos, IList<BuildItem> mainPlan, int maxItems, List<SituationalItem> outList)
        {
            if (data == null || data.Items == null || data.Items.Count == 0 || outList == null) return;
            Dictionary<string, ItemInfo> byName = DotabuffSource.BuildNameMap();
            HashSet<int> usedIds = UsedItemIds(mainPlan);
            HashSet<string> usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (mainPlan != null) foreach (BuildItem b in mainPlan) if (b != null && !string.IsNullOrEmpty(b.Key)) usedKeys.Add(b.Key);
            // Общий топ по герою (с учётом предметов основного плана) — для роль-порогов «часто/редко».
            // Отдельный топ по остатку (sitTop) — только для подписи частоты «часто/иногда/реже».
            long overallTop = 0;
            foreach (DotabuffItemStat st in data.Items)
            {
                if (st == null || string.IsNullOrEmpty(st.Name) || st.Matches <= 0) continue;
                ItemInfo info;
                if (!byName.TryGetValue(DotabuffSource.NormalizeItemName(st.Name), out info) || info == null) continue;
                string key = info.Key ?? "";
                if (key.Length == 0) continue;
                if (!BuildSanitizer.IsMainCandidate(info) || !OpenDota.RoleAllowsItem(key, info.Cost, pos)) continue;
                if (OpenDota.BootLineKey(key) > 0) continue;
                if (st.Matches > overallTop) overallTop = st.Matches;
            }
            long sitTop = 0;
            List<Cand> cands = new List<Cand>();
            foreach (DotabuffItemStat st in data.Items)
            {
                if (st == null || string.IsNullOrEmpty(st.Name)) continue;
                ItemInfo info;
                if (!byName.TryGetValue(DotabuffSource.NormalizeItemName(st.Name), out info) || info == null) continue;
                string key = info.Key ?? "";
                if (key.Length == 0) continue;
                if (usedIds.Contains(info.Id) || usedKeys.Contains(key)) continue;
                if (!BuildSanitizer.IsMainCandidate(info)) continue;
                if (!OpenDota.RoleAllowsItem(key, info.Cost, pos)) continue;
                if (OpenDota.BootLineKey(key) > 0) continue; // обувь в основном плане уже одна
                double overallRatio = overallTop > 0 ? st.Matches / (double)overallTop : 0;
                if (!BuildRolePolicy.AllowedForPosition(key, info.Cost, pos, overallRatio)) continue;
                Cand c = new Cand();
                c.Info = info;
                c.Score = st.Matches;
                c.WinRate = st.WinRate;
                usedIds.Add(info.Id);
                usedKeys.Add(key);
                cands.Add(c);
                if (st.Matches > sitTop) sitTop = st.Matches;
            }
            RemoveComponents(cands);
            FillOut(cands, maxItems, outList, "Dotabuff", true, sitTop);
        }

        /// <summary>Ситуативные предметы героя из OpenDota itemPopularity (всё, что не вошло в основной план).</summary>
        public static void CollectOpenDota(int heroId, int pos, IList<BuildItem> mainPlan, int maxItems, List<SituationalItem> outList)
        {
            if (outList == null) return;
            ItemPopularity pop = null;
            try { string perr; pop = OpenDota.GetHeroPopularity(heroId, out perr); } catch { pop = null; }
            if (pop == null || pop.IsEmpty) return;
            HashSet<int> usedIds = UsedItemIds(mainPlan);
            HashSet<string> usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (mainPlan != null) foreach (BuildItem b in mainPlan) if (b != null && !string.IsNullOrEmpty(b.Key)) usedKeys.Add(b.Key);
            Dictionary<int, double> scores = new Dictionary<int, double>();
            Dictionary<int, int> overallTotals = new Dictionary<int, int>();
            List<Dictionary<int, int>> phases = new List<Dictionary<int, int>>();
            phases.Add(pop.Early); phases.Add(pop.Mid); phases.Add(pop.Late);
            foreach (Dictionary<int, int> phase in phases)
            {
                if (phase == null) continue;
                foreach (KeyValuePair<int, int> kv in phase)
                {
                    int id = kv.Key;
                    if (id <= 0 || kv.Value <= 0) continue;
                    ItemInfo info = OpenDota.FindItem(id);
                    if (info == null) continue;
                    string key = info.Key ?? "";
                    if (key.Length == 0) continue;
                    if (!BuildSanitizer.IsMainCandidate(info)) continue;
                    if (!OpenDota.RoleAllowsItem(key, info.Cost, pos)) continue;
                    if (OpenDota.BootLineKey(key) > 0) continue;
                    int tc; overallTotals.TryGetValue(id, out tc); overallTotals[id] = tc + kv.Value;
                    if (usedIds.Contains(id) || usedKeys.Contains(key)) continue;
                    double cur;
                    scores.TryGetValue(id, out cur);
                    scores[id] = cur + kv.Value;
                    usedKeys.Add(key);
                }
            }
            double overallTop = 0;
            foreach (KeyValuePair<int, int> kv in overallTotals) if (kv.Value > overallTop) overallTop = kv.Value;
            List<Cand> cands = new List<Cand>();
            foreach (KeyValuePair<int, double> kv in scores)
            {
                ItemInfo info = OpenDota.FindItem(kv.Key);
                if (info == null) continue;
                int total; overallTotals.TryGetValue(kv.Key, out total);
                double overallRatio = overallTop > 0 ? total / overallTop : 0;
                // Ситуативные тоже уважают роль: керри не получает «иногда» Владимирку/Глимбер, саппорт — Battle Fury и т.п.
                if (!BuildRolePolicy.AllowedForPosition(info.Key, info.Cost, pos, overallRatio)) continue;
                Cand c = new Cand();
                c.Info = info;
                c.Score = kv.Value;
                cands.Add(c);
            }
            cands.Sort(delegate(Cand a, Cand b)
            {
                int r = b.Score.CompareTo(a.Score);
                if (r != 0) return r;
                return string.Compare(a.Info.Name, b.Info.Name, StringComparison.OrdinalIgnoreCase);
            });
            double top = cands.Count > 0 ? cands[0].Score : 0;
            RemoveComponents(cands);
            FillOut(cands, maxItems, outList, "OpenDota", false, top);
        }

        /// <summary>Короткая строка для оверлея: «Swift Blink · Abyssal Blade · Eye of Skadi».</summary>
        public static string OverlayLine(IList<SituationalItem> list, int maxItems)
        {
            if (list == null || list.Count == 0) return "";
            List<string> parts = new List<string>();
            for (int i = 0; i < list.Count && i < maxItems; i++)
            {
                SituationalItem s = list[i];
                if (s == null || string.IsNullOrEmpty(s.Name)) continue;
                parts.Add(s.Name + (s.Cost > 0 ? " (" + s.Cost.ToString(CultureInfo.InvariantCulture) + ")" : ""));
            }
            return string.Join(" · ", parts.ToArray());
        }
    }
}
