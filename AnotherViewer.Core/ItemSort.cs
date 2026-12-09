using System;
using System.Collections.Generic;
using System.Linq;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core
{
    /// <summary>Sorting for the item grid: numeric columns sort numerically with nulls always last.</summary>
    public static class ItemSort
    {
        private static readonly Dictionary<string, Func<ItemRow, long?>> Numeric = new(StringComparer.Ordinal)
        {
            ["MinBuyout"] = i => i.MinBuyout,
            ["NumAuctions"] = i => i.NumAuctions,
            ["MarketValueRecent"] = i => i.MarketValueRecent,
            ["MarketValue"] = i => i.MarketValue,
            ["Historical"] = i => i.Historical,
            ["RegionMarketValue"] = i => i.RegionMarketValue,
            ["RegionSoldPerDay"] = i => i.RegionSoldPerDay,
            ["RegionSalePercent"] = i => i.RegionSalePercent,
        };

        /// <summary>True if <paramref name="path"/> names a sortable column.</summary>
        public static bool CanSort(string? path) =>
            path != null && (Numeric.ContainsKey(path) || path is "Name" or "ItemKey");

        /// <summary>Returns a new, stably sorted list. Unknown paths return the items unchanged.</summary>
        public static List<ItemRow> Sort(IEnumerable<ItemRow> items, string? path, bool descending)
        {
            if (path != null && Numeric.TryGetValue(path, out var key))
            {
                // One pass: evaluate each key once, then sort only the rows that have a value
                var withValue = new List<(ItemRow Row, long Key)>();
                var without = new List<ItemRow>();
                foreach (var item in items)
                {
                    var v = key(item);
                    if (v.HasValue) withValue.Add((item, v.Value)); else without.Add(item);
                }

                var sorted = descending
                    ? withValue.OrderByDescending(t => t.Key)
                    : withValue.OrderBy(t => t.Key);
                var result = new List<ItemRow>(withValue.Count + without.Count);
                foreach (var t in sorted) result.Add(t.Row);
                result.AddRange(without);   // nulls last in both directions
                return result;
            }

            if (path == "Name")
                return (descending
                    ? items.OrderByDescending(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                    : items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)).ToList();

            if (path == "ItemKey")
            {
                // Plain item IDs sort numerically, variant keys (i:123::i1) after them by text
                IOrderedEnumerable<ItemRow> ordered = descending
                    ? items.OrderByDescending(i => i.ItemId.HasValue).ThenByDescending(i => i.ItemId ?? 0)
                    : items.OrderByDescending(i => i.ItemId.HasValue).ThenBy(i => i.ItemId ?? 0);
                ordered = descending
                    ? ordered.ThenByDescending(i => i.ItemKey, StringComparer.Ordinal)
                    : ordered.ThenBy(i => i.ItemKey, StringComparer.Ordinal);
                return ordered.ToList();
            }

            return items.ToList();
        }
    }
}
