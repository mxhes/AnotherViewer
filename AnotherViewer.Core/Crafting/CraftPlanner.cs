using System;
using System.Collections.Generic;
using System.Linq;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.Crafting
{
    /// <summary>
    /// What one unit of an item costs: <see cref="Buy"/> at the auction house, <see cref="Craft"/> by the cheapest complete
    /// recipe (null when none), and <see cref="Via"/> that recipe. <see cref="Best"/> is the cheaper of the two; a tie buys.
    /// </summary>
    public sealed record UnitCost(long? Buy, long? Craft, Recipe? Via)
    {
        /// <summary>True when crafting is known and strictly cheaper than buying (or buying is not possible).</summary>
        public bool Crafted => Craft.HasValue && (!Buy.HasValue || Craft.Value < Buy.Value);

        public long? Best => Crafted ? Craft : Buy;
    }

    /// <summary>
    /// Works out the cheapest unit cost of items, crafting intermediates when that is cheaper than buying them.
    /// Cooldown recipes are never used for intermediates, an item already on the current path is bought rather than
    /// crafted (loops), and with a known-recipe set only those spells are crafted.
    /// </summary>
    public sealed class CraftPlanner
    {
        private readonly IReadOnlyDictionary<int, ItemRow> _rows;
        private readonly MaterialPriceBasis _basis;
        private readonly bool _craftIntermediates;
        private readonly IReadOnlySet<int>? _known;
        private readonly Dictionary<int, List<Recipe>> _byProduct = new();
        private readonly Dictionary<int, UnitCost> _memo = new();
        private readonly HashSet<int> _path = new();

        public CraftPlanner(IReadOnlyList<Recipe> recipes, IReadOnlyDictionary<int, ItemRow> realmItemsById,
            MaterialPriceBasis basis, bool craftIntermediates, IReadOnlySet<int>? knownSpellIds)
        {
            _rows = realmItemsById;
            _basis = basis;
            _craftIntermediates = craftIntermediates;
            _known = knownSpellIds;
            foreach (var r in recipes)
            {
                if (r.HasCooldown || r.ProductCount <= 0 || r.Materials.Count == 0)
                    continue;
                if (_known != null && !_known.Contains(r.SpellId))
                    continue;
                if (!_byProduct.TryGetValue(r.ProductItemId, out var list))
                    _byProduct[r.ProductItemId] = list = new List<Recipe>();
                list.Add(r);
            }
        }

        /// <summary>The cheapest way to get one of the item (memoised).</summary>
        public UnitCost CostOf(int itemId)
        {
            if (_memo.TryGetValue(itemId, out var done))
                return done;

            long? buy = null;
            if (_rows.TryGetValue(itemId, out var row))
            {
                long? v = _basis == MaterialPriceBasis.MinBuyout ? row.MinBuyout : row.MarketValue;
                buy = v is > 0 ? v : null;
            }

            long? craft = null;
            Recipe? via = null;
            if (_craftIntermediates && _byProduct.TryGetValue(itemId, out var candidates))
            {
                _path.Add(itemId);
                try
                {
                    foreach (var recipe in candidates)
                    {
                        long total = 0;
                        bool complete = true;
                        foreach (var m in recipe.Materials)
                        {
                            // an item on the current path is only bought: crafting it again would be a loop
                            long? unit = _path.Contains(m.ItemId) ? BuyOnly(m.ItemId) : CostOf(m.ItemId).Best;
                            if (unit == null) { complete = false; break; }
                            total += unit.Value * m.Count;
                        }
                        if (!complete)
                            continue;
                        long perUnit = (long)Math.Round(total / (double)recipe.ProductCount);
                        if (craft == null || perUnit < craft)
                        {
                            craft = perUnit;
                            via = recipe;
                        }
                    }
                }
                finally { _path.Remove(itemId); }
            }

            var result = new UnitCost(buy, craft, via);
            _memo[itemId] = result;
            return result;
        }

        private long? BuyOnly(int itemId)
        {
            if (!_rows.TryGetValue(itemId, out var row))
                return null;
            long? v = _basis == MaterialPriceBasis.MinBuyout ? row.MinBuyout : row.MarketValue;
            return v is > 0 ? v : null;
        }

        /// <summary>The materials of one craft of a recipe with the planner's unit costs (for expanding a crafted material).</summary>
        public IReadOnlyList<MaterialCost> MaterialsOf(Recipe recipe, Func<int, string> nameOf) =>
            recipe.Materials.Select(m =>
            {
                var c = CostOf(m.ItemId);
                long? unit = c.Best;
                _rows.TryGetValue(m.ItemId, out var row);
                return new MaterialCost(m.ItemId, row?.Name ?? nameOf(m.ItemId), m.Count, unit,
                    unit.HasValue ? unit.Value * m.Count : null, row?.Quality, c.Buy, c.Craft, c.Crafted, c.Crafted ? c.Via : null);
            }).ToList();
    }
}
