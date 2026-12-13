using System;
using System.Collections.Generic;
using System.Linq;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.Farming
{
    /// <summary>A kind of farmable item: a Trade Goods subclass and where such items usually come from.</summary>
    public sealed record FarmCategory(int SubclassId, string Name, string Source);

    /// <summary>
    /// The item categories the Farming tab lists. The game tables say what kind of item something is, not which
    /// creature drops it, so the source is the usual one for the category (no drop chances).
    /// </summary>
    public static class FarmCategories
    {
        /// <summary>The "Trade Goods" item class.</summary>
        public const int TradeGoodsClass = 7;

        /// <summary>
        /// Fish and the other things fishing brings up (shellfish, bloated fish, crates, chests, bottles). The game tables
        /// file them under several item classes (Trade Goods, Consumable, Miscellaneous), so they are listed by item id.
        /// </summary>
        // Declared before All: static initializers run in the order written
        public static FarmCategory Fishing { get; } = new(-1, "Fishing", "Fishing");

        public static IReadOnlyList<FarmCategory> All { get; } = new[]
        {
            new FarmCategory(9, "Herb", "Herbalism"),
            new FarmCategory(7, "Metal & Stone", "Mining"),
            new FarmCategory(6, "Leather", "Skinning and drops"),
            new FarmCategory(8, "Meat", "Skinning and drops"),
            new FarmCategory(5, "Cloth", "Drops"),
            new FarmCategory(10, "Elemental", "Drops"),
            Fishing,
        };

        private static readonly HashSet<int> FishingCatches = new()
        {
            // raw fish and shellfish
            4603, 5503, 5504, 5523, 5524, 6289, 6291, 6303, 6308, 6317, 6358, 6359, 6361, 6362, 7974, 8365, 8959,
            13422, 13754, 13755, 13756, 13757, 13758, 13759, 13760, 13888, 13889, 13893, 21071, 21153,
            // bloated and heavy fish, big fish
            6292, 6294, 6295, 6643, 6644, 6645, 6647, 8366, 13891, 13901, 13902, 13903, 13904, 13905, 13906, 21163,
            // crates, chests, trunks and bottles
            6307, 6351, 6352, 6353, 6354, 6355, 6356, 6357, 10752, 13874, 13875, 13918, 21113, 21228,
        };

        public static FarmCategory? For(ItemRow item)
        {
            if (item.ItemId is int id && FishingCatches.Contains(id))
                return Fishing;
            return item.Meta is { } meta && meta.ClassId == TradeGoodsClass
                ? All.FirstOrDefault(c => c.SubclassId == meta.SubclassId)
                : null;
        }
    }

    /// <summary>One row of the Farming tab: an analysed item with its category and what an hour of farming sells for per day.</summary>
    public sealed record FarmRow(ItemAnalysis Analysis, FarmCategory Category)
    {
        public ItemRow Item => Analysis.Item;
        public string Name => Analysis.Name;
        public string ItemKey => Analysis.ItemKey;
        public int? Quality => Analysis.Quality;
        public string CategoryName => Category.Name;
        public string SourceText => Category.Source;
        public long? MinBuyout => Analysis.MinBuyout;
        public long? MarketValue => Analysis.MarketValue;
        public long? NumAuctions => Analysis.NumAuctions;
        public double? SoldPerDay => Analysis.SoldPerDay;
        public double? SaleRate => Analysis.SaleRate;
        public double? RegionGapPercent => Analysis.RegionGapPercent;
        public long? VendorPrice => Analysis.VendorPrice;
        public PriceStats? Stats => Analysis.Stats;
        public string FlagsText => Analysis.FlagsText;
        public bool IsHidden => Analysis.IsHidden;

        /// <summary>
        /// What the region sells of the item per day, at the market value after the auction house cut, in copper:
        /// a measure of how much money is in the item. Null when the market value or the sales rate is unknown.
        /// </summary>
        public long? ValuePerDay => Analysis.MarketValue.HasValue && Analysis.SoldPerDay.HasValue
            ? (long)Math.Round(Analysis.MarketValue.Value * (1 - AnalysisEngine.AuctionHouseCut) * Analysis.SoldPerDay.Value)
            : null;
    }

    public static class FarmingEngine
    {
        /// <summary>
        /// The farmable items among <paramref name="items"/> (one realm), analysed like the Analysis tab does. Items that a
        /// known recipe makes (bars, bolts, cured leather) are left out: they are crafted, not farmed.
        /// </summary>
        public static List<FarmRow> Build(IReadOnlyList<ItemRow> items, string scope, HistoryStore? store,
            DateTimeOffset now, IReadOnlySet<int> craftedProducts)
        {
            var farmable = new List<ItemRow>();
            var categories = new List<FarmCategory>();
            foreach (var item in items)
            {
                var category = FarmCategories.For(item);
                if (category == null || (item.ItemId is int id && craftedProducts.Contains(id)))
                    continue;
                farmable.Add(item);
                categories.Add(category);
            }

            var analysed = AnalysisEngine.Analyze(farmable, scope, store, now);
            var rows = new List<FarmRow>(analysed.Count);
            for (int i = 0; i < analysed.Count; i++)
                rows.Add(new FarmRow(analysed[i], categories[i]));
            return rows;
        }
    }
}
