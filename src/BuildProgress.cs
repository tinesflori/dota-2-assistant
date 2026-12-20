using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DotaAssistant
{
    /// <summary>Прогресс к следующему предмету: сколько золота уже «вложено» в компоненты, что куплено, что осталось.</summary>
    public class BuildProgressInfo
    {
        public bool HasData;
        public int RootId;
        public bool SingleItem;
        public string ItemName = "";
        public int TotalCost;
        public int HaveValue;
        public int GoldInPocket;
        public int Remaining;
        public int NeedAfterGold;
        public int EtaMin;
        public int Percent;
        public readonly List<KeyValuePair<ItemInfo, int>> Have = new List<KeyValuePair<ItemInfo, int>>();
        public readonly List<KeyValuePair<ItemInfo, int>> Missing = new List<KeyValuePair<ItemInfo, int>>();
    }

    /// <summary>
    /// Разбор предмета на компоненты для наглядного прогресса:
    /// «до Battle Fury осталось 900 золота ≈ 2 мин · уже есть Claymore · докупить Broadsword (1100)».
    /// </summary>
    public static class BuildProgress
    {
        public static BuildProgressInfo Compute(ItemInfo root, IDictionary<int, int> ownedCounts, int gold, int gpm, Func<string, ItemInfo> findItemByKey)
        {
            BuildProgressInfo p = new BuildProgressInfo();
            if (root == null) return p;
            Dictionary<int, int> owned = new Dictionary<int, int>();
            if (ownedCounts != null)
            {
                foreach (KeyValuePair<int, int> kv in ownedCounts)
                    if (kv.Key > 0 && kv.Value > 0) owned[kv.Key] = kv.Value;
            }
            int rootHave;
            if (owned.TryGetValue(root.Id, out rootHave) && rootHave > 0) return p; // предмет уже собран

            Dictionary<int, int> haveCounts = new Dictionary<int, int>();
            Dictionary<int, int> missCounts = new Dictionary<int, int>();
            List<int> order = new List<int>();
            Collect(root, owned, haveCounts, missCounts, order, findItemByKey, 0);

            int leafSum = 0;
            foreach (KeyValuePair<int, int> kv in missCounts)
            {
                ItemInfo ci = findItemByKey != null ? FindById(root, kv.Key) : null;
                if (ci != null) leafSum += Math.Max(0, ci.Cost) * kv.Value;
            }
            foreach (KeyValuePair<int, int> kv in haveCounts)
            {
                ItemInfo hi = FindById(root, kv.Key);
                if (hi != null) leafSum += Math.Max(0, hi.Cost) * kv.Value;
            }
            int total = Math.Max(0, root.Cost);
            // Если в справочнике у предмета нет цены — берём сумму листьев; иначе цена предмета точнее (включает рецепт).
            if (total <= 0) total = leafSum;
            if (total <= 0) return p;

            int haveVal = 0;
            foreach (KeyValuePair<int, int> kv in haveCounts)
            {
                ItemInfo hi = FindById(root, kv.Key);
                if (hi != null) haveVal += Math.Max(0, hi.Cost) * kv.Value;
            }
            if (haveVal > total) haveVal = total;

            p.RootId = root.Id;
            p.SingleItem = root.Components == null || root.Components.Length == 0;
            p.ItemName = root.Name ?? "";
            p.TotalCost = total;
            p.HaveValue = haveVal;
            p.GoldInPocket = Math.Max(0, gold);
            p.Remaining = Math.Max(0, total - haveVal);
            p.NeedAfterGold = Math.Max(0, p.Remaining - p.GoldInPocket);
            p.Percent = Math.Max(0, Math.Min(100, (int)Math.Round(100.0 * haveVal / total)));
            int g = Math.Max(150, gpm);
            p.EtaMin = p.NeedAfterGold > 0 ? (int)Math.Ceiling(p.NeedAfterGold / (double)g) : 0;
            foreach (int id in order)
            {
                ItemInfo info = FindById(root, id);
                if (info == null) continue;
                int hc, mc;
                if (haveCounts.TryGetValue(id, out hc) && hc > 0) p.Have.Add(new KeyValuePair<ItemInfo, int>(info, hc));
                else if (missCounts.TryGetValue(id, out mc) && mc > 0) p.Missing.Add(new KeyValuePair<ItemInfo, int>(info, mc));
            }
            p.HasData = true;
            return p;
        }

        private static ItemInfo FindById(ItemInfo root, int id)
        {
            if (root != null && root.Id == id) return root;
            ItemInfo byId = OpenDota.FindItem(id);
            if (byId != null) return byId;
            return FindInTree(root, id, 0);
        }

        private static ItemInfo FindInTree(ItemInfo item, int id, int depth)
        {
            if (item == null || depth > 8 || item.Components == null) return null;
            foreach (string k in item.Components)
            {
                ItemInfo sub = OpenDota.FindItemByKey(k);
                if (sub == null) continue;
                if (sub.Id == id) return sub;
                ItemInfo deep = FindInTree(sub, id, depth + 1);
                if (deep != null) return deep;
            }
            return null;
        }

        private static void Collect(ItemInfo item, Dictionary<int, int> owned, Dictionary<int, int> haveCounts,
            Dictionary<int, int> missCounts, List<int> order, Func<string, ItemInfo> findItemByKey, int depth)
        {
            if (item == null || depth > 8) return;
            int c;
            if (depth > 0 && owned.TryGetValue(item.Id, out c) && c > 0)
            {
                owned[item.Id] = c - 1;
                int hc;
                haveCounts.TryGetValue(item.Id, out hc);
                haveCounts[item.Id] = hc + 1;
                if (!order.Contains(item.Id)) order.Add(item.Id);
                return;
            }
            if (item.Components != null && item.Components.Length > 0)
            {
                foreach (string k in item.Components)
                {
                    ItemInfo sub = findItemByKey != null ? findItemByKey(k) : null;
                    if (sub != null) Collect(sub, owned, haveCounts, missCounts, order, findItemByKey, depth + 1);
                }
            }
            else
            {
                int mc;
                missCounts.TryGetValue(item.Id, out mc);
                missCounts[item.Id] = mc + 1;
                if (!order.Contains(item.Id)) order.Add(item.Id);
            }
        }

        /// <summary>Короткая строка прогресса: «Прогресс к «Battle Fury»: 2400 / 4100 зол. (59%) · осталось 1700 · ...».</summary>
        public static string ProgressLine(BuildProgressInfo p)
        {
            if (p == null || !p.HasData) return "";
            StringBuilder sb = new StringBuilder();
            sb.Append("Прогресс к «").Append(p.ItemName).Append("»: ");
            sb.Append(p.HaveValue.ToString(CultureInfo.InvariantCulture)).Append(" / ").Append(p.TotalCost.ToString(CultureInfo.InvariantCulture)).Append(" зол. (").Append(p.Percent.ToString(CultureInfo.InvariantCulture)).Append("%)");
            if (p.NeedAfterGold <= 0)
            {
                sb.Append(" · золота уже хватает — покупай!");
            }
            else
            {
                sb.Append(" · осталось ").Append(p.Remaining.ToString(CultureInfo.InvariantCulture)).Append(" зол.");
                if (p.GoldInPocket > 0)
                    sb.Append(" (в кармане ").Append(p.GoldInPocket.ToString(CultureInfo.InvariantCulture)).Append(" → не хватает ").Append(p.NeedAfterGold.ToString(CultureInfo.InvariantCulture)).Append(")");
                sb.Append(" ≈ ").Append(p.EtaMin.ToString(CultureInfo.InvariantCulture)).Append(" мин при GPM");
            }
            return sb.ToString();
        }

        /// <summary>Компактная строка прогресса для оверлея: «Прогресс: 59% (2400/4100) · осталось 900 зол. ≈ 2 мин».</summary>
        public static string ShortProgressLine(BuildProgressInfo p)
        {
            if (p == null || !p.HasData) return "";
            if (p.NeedAfterGold <= 0) return "Прогресс: " + p.Percent + "% (" + p.HaveValue + "/" + p.TotalCost + ") · золота хватает — покупай!";
            return "Прогресс: " + p.Percent + "% (" + p.HaveValue + "/" + p.TotalCost + ") · осталось " + p.NeedAfterGold + " зол. ≈ " + p.EtaMin + " мин";
        }

        /// <summary>Строка компонентов: «Компоненты «Battle Fury»: уже есть — Claymore (1350) · докупить — Broadsword (1100) (1800 зол.)».</summary>
        public static string ComponentsLine(BuildProgressInfo p)
        {
            if (p == null || !p.HasData) return "";
            if (p.SingleItem) return "";
            if (p.Have.Count == 0 && p.Missing.Count == 0) return "";
            StringBuilder sb = new StringBuilder();
            sb.Append("Компоненты «").Append(p.ItemName).Append("»: ");
            int missingGold = 0;
            List<string> miss = new List<string>();
            foreach (KeyValuePair<ItemInfo, int> kv in p.Missing)
            {
                ItemInfo ci = kv.Key;
                if (ci == null) continue;
                int cost = Math.Max(0, ci.Cost) * kv.Value;
                missingGold += cost;
                miss.Add(ci.Name + (kv.Value > 1 ? " ×" + kv.Value : "") + (cost > 0 ? " (" + cost + ")" : ""));
            }
            List<string> have = new List<string>();
            foreach (KeyValuePair<ItemInfo, int> kv in p.Have)
            {
                if (kv.Key == null) continue;
                have.Add("✓ " + kv.Key.Name + (kv.Value > 1 ? " ×" + kv.Value : "") + (kv.Key.Cost > 0 ? " (" + kv.Key.Cost + ")" : ""));
            }
            if (miss.Count == 0) sb.Append("все компоненты уже есть — собирай предмет!");
            else
            {
                sb.Append("докупить — ").Append(string.Join(", ", miss.ToArray()));
                if (missingGold > 0) sb.Append(" — ").Append(missingGold).Append(" зол.");
            }
            if (have.Count > 0) sb.Append(" · уже есть: ").Append(string.Join(", ", have.ToArray()));
            return sb.ToString();
        }

        /// <summary>Короткая строка для списка билда: «⏳ 59% · осталось 900 зол.» / «✓ готово — покупай!».</summary>
        public static string ShortStatus(BuildProgressInfo p)
        {
            if (p == null || !p.HasData) return "—";
            if (p.NeedAfterGold <= 0) return "✓ готово — покупай!";
            return "⏳ " + p.Percent + "% · осталось " + p.NeedAfterGold + " зол.";
        }
    }
}
