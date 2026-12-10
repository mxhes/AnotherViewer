using System;
using System.Collections.Generic;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.Disenchant
{
    /// <summary>Expected disenchant value in copper and what it is made of (material, expected amount, unit price).</summary>
    public sealed record DisenchantResult(long Value, IReadOnlyList<(int MaterialId, double Amount, long Price)> Materials);

    public static class DisenchantCalculator
    {
        /// <summary>
        /// Expected value of disenchanting <paramref name="item"/>: the sum of material price x expected amount over the
        /// entries matching the item's class, quality and item level. A material is priced at the realm market value, else
        /// the minimum buyout. Null when the item can't be valued (unknown class/quality/level, not disenchantable, no
        /// matching entry, or any material unpriced: never a partial sum).
        /// </summary>
        public static DisenchantResult? Value(ItemRow item, DisenchantTable table, IReadOnlyDictionary<int, ItemRow> realmItemsById)
        {
            if (item.ItemId is not int id || item.Meta == null || item.ClassId is not int cls || item.ItemLevel is not int ilvl)
                return null;
            if (cls != 4 && cls != 2)
                return null;
            if (table.NonDisenchantable.Contains(id))
                return null;
            int quality = item.Meta.Quality;

            var materials = new List<(int, double, long)>();
            var seen = new HashSet<int>();
            double total = 0;
            foreach (var s in table.Sources)
            {
                if (s.ClassId != cls || s.Quality != quality || ilvl < s.MinItemLevel || ilvl > s.MaxItemLevel)
                    continue;
                if (!seen.Add(s.MaterialId))
                    continue;
                if (!realmItemsById.TryGetValue(s.MaterialId, out var mat))
                    return null;
                long? price = mat.MarketValue > 0 ? mat.MarketValue : mat.MinBuyout > 0 ? mat.MinBuyout : null;
                if (price is not long p)
                    return null;
                materials.Add((s.MaterialId, s.AmountOfMats, p));
                total += s.AmountOfMats * p;
            }
            if (materials.Count == 0)
                return null;
            return new DisenchantResult((long)Math.Round(total, MidpointRounding.AwayFromZero), materials);
        }

        /// <summary>Value after the 5% auction house cut (floored, integer maths) minus the buyout; null unless positive and the buyout is known.</summary>
        public static long? Profit(DisenchantResult? result, long minBuyout)
        {
            if (result == null || minBuyout <= 0)
                return null;
            long profit = result.Value * 95 / 100 - minBuyout;
            return profit > 0 ? profit : null;
        }
    }
}
