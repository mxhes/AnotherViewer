using System;
using System.Collections.Generic;
using System.Linq;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.Crafting
{
    /// <summary>Which price of an item is used for the materials.</summary>
    public enum MaterialPriceBasis { MinBuyout, MarketValue }

    /// <summary>One material line of a recipe at the current prices; a null price means the item has no usable price.</summary>
    public sealed record MaterialCost(int ItemId, string Name, int Count, long? UnitPrice, long? LineTotal, int? Quality = null,
        long? BuyPrice = null, long? CraftPrice = null, bool Crafted = false, Recipe? Via = null)
    {
        /// <summary>"craft 1s 0c (buy 1s 65c)", "buy 1s 65c" or "craft 1s 0c"; empty when no source prices are known.</summary>
        public string SourceText => CraftPrice.HasValue
            ? $"craft {PriceFormatter.Format(CraftPrice.Value)}" + (BuyPrice.HasValue ? $" (buy {PriceFormatter.Format(BuyPrice.Value)})" : string.Empty)
            : BuyPrice.HasValue ? $"buy {PriceFormatter.Format(BuyPrice.Value)}" : string.Empty;

        /// <summary>"Unpriced" when the item has no usable auction house price.</summary>
        public string Note => UnitPrice.HasValue ? string.Empty : "Unpriced";
    }

    /// <summary>
    /// A recipe worked out at the current prices. When a material has no price the recipe is <see cref="Incomplete"/>
    /// and cost, profit, margin and profit per day are null: a missing price must never look cheap.
    /// </summary>
    public sealed record CraftResult(
        Recipe Recipe,
        string ProductName,
        IReadOnlyList<MaterialCost> Materials,
        long? Cost,
        long? ProductValue,
        long? Revenue,
        long? Profit,
        double? MarginPercent,
        double? SoldPerDay,
        double? ProfitPerDay,
        AnalysisFlags Flags,
        bool Incomplete,
        int? Quality = null,
        bool ValueFromRegion = false)
    {
        /// <summary>True when a flag marks the product's numbers as untrustworthy (see <see cref="AnalysisFlags"/>).</summary>
        public bool IsHidden => (Flags & AnalysisFlags.Untrusted) != 0;
        public string FlagsText => Flags == AnalysisFlags.None ? string.Empty : Flags.ToString();
        /// <summary>Profit/day rounded to whole copper, for display.</summary>
        public long? ProfitPerDayCopper => ProfitPerDay.HasValue ? (long)Math.Round(ProfitPerDay.Value) : null;
        /// <summary>What the products sell for before the auction house takes its cut.</summary>
        public long? GrossValue => ProductValue.HasValue ? ProductValue.Value * Recipe.ProductCount : null;
        /// <summary>The auction house's 5% of <see cref="GrossValue"/> (as rounded in <see cref="Revenue"/>).</summary>
        public long? AuctionCut => GrossValue.HasValue && Revenue.HasValue ? GrossValue.Value - Revenue.Value : null;
        /// <summary>A short note for the grid: unpriced materials first, then the flags.</summary>
        public string NoteText => string.Join(", ", new[] { Incomplete ? "Unpriced materials" : "", ValueFromRegion ? "Region price" : "", CooldownText, FlagsText }.Where(t => t.Length > 0));
        /// <summary>"Cooldown 4d" (or hours when under a day) for recipes that can only be crafted once per cooldown.</summary>
        public string CooldownText => !Recipe.HasCooldown ? string.Empty
            : Recipe.CooldownDays >= 1 ? $"Cooldown {Recipe.CooldownDays:0.#}d" : $"Cooldown {Recipe.CooldownSeconds / 3600.0:0.#}h";
        public string ProfessionName => Recipe.Profession;
        public string RecipeName => Recipe.Name;
    }

    /// <summary>The results plus how many recipes were left out because their product has no value.</summary>
    public sealed record CraftingRun(IReadOnlyList<CraftResult> Results, int WithoutProductValue,
        IReadOnlyDictionary<string, ItemAnalysis>? Analysis = null);

    public static class CraftingEngine
    {
        /// <summary>
        /// Works out every recipe against the loaded items of one realm. Items are matched by plain item id; the order
        /// of the recipes is kept.
        /// </summary>
        public static CraftingRun Compute(IReadOnlyList<Recipe> recipes, IReadOnlyList<ItemRow> realmItems, string scope,
            MaterialPriceBasis basis, HistoryStore? store, DateTimeOffset now,
            IReadOnlyDictionary<string, ItemAnalysis>? reuseAnalysis = null, CraftPlanner? planner = null)
        {
            var rows = RowsById(realmItems);

            // Products that have a value at all, analysed once (sales per day and flags come from the Analysis logic)
            var productRows = recipes
                .Select(r => rows.TryGetValue(r.ProductItemId, out var row) ? row : null)
                .Where(row => row != null && ValueOf(row) != null)
                .Distinct()
                .ToList()!;
            // an earlier analysis of the same items is reused (it does not depend on the material price basis)
            IReadOnlyDictionary<string, ItemAnalysis> analysis =
                reuseAnalysis != null && productRows.All(row => reuseAnalysis.ContainsKey(row!.ItemKey)) ? reuseAnalysis
                : productRows.Count == 0 ? new Dictionary<string, ItemAnalysis>()
                : AnalysisEngine.Analyze(productRows!, scope, store, now).ToDictionary(a => a.ItemKey, a => a);
            var names = realmItems.Select(r => r.NameProvider).FirstOrDefault(p => p != null);

            var results = new List<CraftResult>(recipes.Count);
            int without = 0;
            foreach (var recipe in recipes)
            {
                if (!rows.TryGetValue(recipe.ProductItemId, out var product) || ValueOf(product) is not long value)
                {
                    without++;
                    continue;
                }

                var materials = new List<MaterialCost>(recipe.Materials.Count);
                bool incomplete = false;
                long cost = 0;
                foreach (var m in recipe.Materials)
                {
                    rows.TryGetValue(m.ItemId, out var row);
                    var unitCost = planner?.CostOf(m.ItemId);
                    long? unit = unitCost != null ? unitCost.Best
                        : row == null ? null : PositiveOrNull(basis == MaterialPriceBasis.MinBuyout ? row.MinBuyout : row.MarketValue);
                    long? line = unit.HasValue ? unit.Value * m.Count : null;
                    if (line == null) incomplete = true; else cost += line.Value;
                    materials.Add(unitCost == null
                        ? new MaterialCost(m.ItemId, row?.Name ?? NameOf(names, m.ItemId), m.Count, unit, line, row?.Quality)
                        : new MaterialCost(m.ItemId, row?.Name ?? NameOf(names, m.ItemId), m.Count, unit, line, row?.Quality,
                            unitCost.Buy, unitCost.Craft, unitCost.Crafted, unitCost.Crafted ? unitCost.Via : null));
                }

                long revenue = (long)Math.Round(recipe.ProductCount * value * (1 - AnalysisEngine.AuctionHouseCut));
                var a = analysis.TryGetValue(product.ItemKey, out var found) ? found : null;
                long? totalCost = incomplete ? null : cost;
                long? profit = incomplete ? null : revenue - cost;
                double? margin = profit.HasValue && cost > 0 ? profit.Value * 100.0 / cost : null;
                // a recipe on cooldown can only make ProductCount items per cooldown, however many the market would take
                double? perDay = profit.HasValue && a?.SoldPerDay is double sold
                    ? profit.Value / (double)recipe.ProductCount * (recipe.HasCooldown ? Math.Min(sold, recipe.ProductCount / recipe.CooldownDays) : sold)
                    : null;

                results.Add(new CraftResult(recipe, product.Name, materials, totalCost, value, revenue, profit, margin,
                    a?.SoldPerDay, perDay, a?.Flags ?? AnalysisFlags.None, incomplete, product.Quality, PositiveOrNull(product.MarketValue) == null));
            }
            return new CraftingRun(results, without, analysis);
        }

        /// <summary>The loaded items of one realm by plain item id (variants are left out).</summary>
        public static Dictionary<int, ItemRow> RowsById(IEnumerable<ItemRow> realmItems)
        {
            var rows = new Dictionary<int, ItemRow>();
            foreach (var row in realmItems)
            {
                if (int.TryParse(row.ItemKey, out int id) && id.ToString() == row.ItemKey)
                    rows.TryAdd(id, row);
            }
            return rows;
        }

        private static string NameOf(IItemNameProvider? names, int itemId) =>
            names != null && names.TryGetName(itemId.ToString(), out var name) && !string.IsNullOrWhiteSpace(name) ? name : $"Item {itemId}";

        /// <summary>Market value, falling back to the region market value; none when neither is positive.</summary>
        private static long? ValueOf(ItemRow row) => PositiveOrNull(row.MarketValue) ?? PositiveOrNull(row.RegionMarketValue);

        private static long? PositiveOrNull(long? value) => value is > 0 ? value : null;
    }
}
