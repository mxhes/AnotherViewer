using System;
using System.Collections.Generic;
using System.Linq;
using TsmViewer.Core.Models;

namespace TsmViewer.Core.Analysis
{
    /// <summary>
    /// One analysed item. Everything here is a descriptive indicator derived from TSM's numbers, not a
    /// prediction: "FlipProfit" is what buying at the current minimum buyout and selling at market value
    /// would leave after the auction house cut.
    /// </summary>
    public sealed record ItemAnalysis(
        ItemRow Item,
        long? MinBuyout,
        long? MarketValue,
        long? RegionMarketValue,
        long? NumAuctions,
        double? SoldPerDay,
        double? SaleRate,
        double? DealPercent,
        long? FlipProfit,
        double? FlipMarginPercent,
        double? RegionGapPercent,
        PriceStats? Stats)
    {
        public string Name => Item.Name;
        public string ItemKey => Item.ItemKey;
    }

    public static class AnalysisEngine
    {
        /// <summary>The auction house takes 5% of the sale price.</summary>
        public const double AuctionHouseCut = 0.05;

        /// <summary>How far back history statistics look.</summary>
        public static readonly TimeSpan HistoryWindow = TimeSpan.FromDays(7);

        /// <summary>
        /// Analyses the given items (one realm). History statistics come from the stored minBuyout series;
        /// without a store, or for items with no history, <see cref="ItemAnalysis.Stats"/> is null.
        /// </summary>
        public static List<ItemAnalysis> Analyze(IReadOnlyList<ItemRow> items, string scope, HistoryStore? store, DateTimeOffset now)
        {
            Dictionary<string, List<(long downloadTime, long value)>>? history = null;
            if (store != null && items.Count > 0)
                history = store.QueryFieldForScope(scope, "minBuyout", (now - HistoryWindow).ToUnixTimeSeconds());

            var result = new List<ItemAnalysis>(items.Count);
            foreach (var item in items)
            {
                PriceStats? stats = null;
                if (history != null && history.TryGetValue(item.ItemKey, out var series))
                    stats = PriceStats.Compute(series);
                result.Add(Analyze(item, stats));
            }
            return result;
        }

        public static ItemAnalysis Analyze(ItemRow item, PriceStats? stats)
        {
            long? buyout = Positive(item.MinBuyout);
            long? market = Positive(item.MarketValue);
            long? region = Positive(item.RegionMarketValue);

            double? deal = null, margin = null, regionGap = null;
            long? profit = null;

            if (buyout.HasValue && market.HasValue)
            {
                deal = (market.Value - buyout.Value) * 100.0 / market.Value;
                profit = (long)Math.Round(market.Value * (1 - AuctionHouseCut)) - buyout.Value;
                margin = profit.Value * 100.0 / buyout.Value;
            }
            if (buyout.HasValue && region.HasValue)
                regionGap = (region.Value - buyout.Value) * 100.0 / region.Value;

            return new ItemAnalysis(
                item, item.MinBuyout, item.MarketValue, item.RegionMarketValue, item.NumAuctions,
                item.RegionSoldPerDay.HasValue ? item.RegionSoldPerDay.Value / FieldCatalog.Divisor("regionSoldPerDay") : null,
                item.RegionSalePercent.HasValue ? item.RegionSalePercent.Value / FieldCatalog.Divisor("regionSalePercent") : null,
                deal, profit, margin, regionGap, stats);
        }

        private static long? Positive(long? v) => v.HasValue && v.Value > 0 ? v : null;
    }

    /// <summary>User-adjustable filter for the analysis table.</summary>
    public sealed record AnalysisFilter(
        double MinSoldPerDay = 0,
        long MinMarketValueCopper = 0,
        bool OnlyProfitable = false,
        string Search = "")
    {
        public IEnumerable<ItemAnalysis> Apply(IEnumerable<ItemAnalysis> rows)
        {
            var text = (Search ?? string.Empty).Trim();
            foreach (var row in rows)
            {
                if (MinSoldPerDay > 0 && (row.SoldPerDay ?? 0) < MinSoldPerDay) continue;
                if (MinMarketValueCopper > 0 && (row.MarketValue ?? 0) < MinMarketValueCopper) continue;
                if (OnlyProfitable && (row.FlipProfit ?? 0) <= 0) continue;
                if (text.Length > 0 &&
                    !row.Name.Contains(text, StringComparison.OrdinalIgnoreCase) &&
                    !row.ItemKey.Contains(text, StringComparison.OrdinalIgnoreCase)) continue;
                yield return row;
            }
        }
    }
}
