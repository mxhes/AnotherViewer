using System;
using System.Collections.Generic;
using System.Linq;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core.Analysis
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
        PriceStats? Stats,
        double? ProfitPerDay = null,
        AnalysisFlags Flags = AnalysisFlags.None,
        double? ModelReturn = null,
        long? VendorPrice = null,
        long? VendorProfit = null,
        long? DeValue = null,
        long? DeProfit = null,
        AnotherViewer.Core.Disenchant.DisenchantResult? DeDetail = null,
        long? Deposit = null,
        long? ProfitAfterDeposit = null)
    {
        /// <summary>The saved model's predicted return in percent (after the AH cut, over the model's horizon); null without a model or score.</summary>
        public double? ModelReturnPercent => ModelReturn * 100;

        public string Name => Item.Name;
        public string ItemKey => Item.ItemKey;
        /// <summary>Profit/day rounded to whole copper, for display (the price converter formats integers).</summary>
        public long? ProfitPerDayCopper => ProfitPerDay.HasValue ? (long)Math.Round(ProfitPerDay.Value) : null;
        public int? ClassId => Item.ClassId;
        public int? Quality => Item.Quality;

        /// <summary>Comma-separated flag names for display; empty when nothing is flagged.</summary>
        public string FlagsText => Flags == AnalysisFlags.None ? string.Empty : Flags.ToString();

        /// <summary>True when a flag marks the numbers as untrustworthy (see <see cref="AnalysisFlags"/>).</summary>
        public bool IsHidden => (Flags & AnalysisFlags.Untrusted) != 0;
    }

    /// <summary>Warnings attached to an analysed item. Descriptive, not predictive.</summary>
    [Flags]
    public enum AnalysisFlags
    {
        None = 0,
        /// <summary>Few auctions or few region sales per day: prices are easy to move or hard to realise.</summary>
        ThinMarket = 1,
        /// <summary>Price is far above its recent mean (z-score), so a "deal" may be a blip.</summary>
        Spike = 2,
        /// <summary>Price is far below its recent mean (informational).</summary>
        Dip = 4,
        /// <summary>Market value is well above the recent median of actual minimum buyouts.</summary>
        InflatedValue = 8,
        /// <summary>Market value was missing, so the region value was used (informational).</summary>
        RegionFallback = 16,
        Untrusted = ThinMarket | Spike | InflatedValue,
    }

    public static class AnalysisEngine
    {
        /// <summary>The auction house takes 5% of the sale price.</summary>
        public const double AuctionHouseCut = 0.05;

        /// <summary>Fewer auctions than this makes a market "thin".</summary>
        public const long ThinMinAuctions = 3;
        /// <summary>Fewer region sales per day than this makes a market "thin".</summary>
        public const double ThinMinSoldPerDay = 1.0;
        /// <summary>|z-score| at or beyond which a price counts as a spike or dip.</summary>
        public const double SpikeZ = 2.0;
        /// <summary>Market value above this multiple of the 7-day median minimum buyout is "inflated".</summary>
        public const double InflatedFactor = 1.5;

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
            long? ownMarket = Positive(item.MarketValue);
            long? region = Positive(item.RegionMarketValue);
            long? market = ownMarket ?? region;
            bool regionFallback = ownMarket == null && region != null && buyout != null;

            long? vendorPrice = Positive(item.VendorSellPrice);
            long? vendorProfit = vendorPrice.HasValue && buyout.HasValue && vendorPrice.Value > buyout.Value
                ? vendorPrice.Value - buyout.Value : null;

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

            double? soldPerDay = item.RegionSoldPerDay.HasValue ? item.RegionSoldPerDay.Value / FieldCatalog.Divisor("regionSoldPerDay") : null;
            double? saleRate = item.RegionSalePercent.HasValue ? item.RegionSalePercent.Value / FieldCatalog.Divisor("regionSalePercent") : null;
            double? profitPerDay = profit.HasValue && soldPerDay.HasValue ? profit.Value * soldPerDay.Value : null;

            // The deposit comes back when the item sells, so only the expected loss on unsold stock is charged
            long deposit = AuctionDeposit.ForUnit(vendorPrice);
            long? profitAfterDeposit = profit.HasValue
                ? profit.Value - (long)Math.Round(AuctionDeposit.ExpectedLoss(deposit, saleRate), MidpointRounding.AwayFromZero)
                : null;

            var flags = AnalysisFlags.None;
            if ((item.NumAuctions.HasValue && item.NumAuctions.Value < ThinMinAuctions) ||
                (soldPerDay.HasValue && soldPerDay.Value < ThinMinSoldPerDay))
                flags |= AnalysisFlags.ThinMarket;
            if (stats?.ZScore is double z)
            {
                if (z >= SpikeZ) flags |= AnalysisFlags.Spike;
                else if (z <= -SpikeZ) flags |= AnalysisFlags.Dip;
            }
            if (stats != null && stats.Count >= PriceStats.MinSamples && ownMarket.HasValue && ownMarket.Value > InflatedFactor * stats.Median)
                flags |= AnalysisFlags.InflatedValue;
            if (regionFallback)
                flags |= AnalysisFlags.RegionFallback;

            return new ItemAnalysis(
                item, item.MinBuyout, item.MarketValue, item.RegionMarketValue, item.NumAuctions,
                soldPerDay, saleRate, deal, profit, margin, regionGap, stats, profitPerDay, flags,
                VendorPrice: vendorPrice, VendorProfit: vendorProfit,
                Deposit: vendorPrice.HasValue ? deposit : null, ProfitAfterDeposit: profitAfterDeposit);
        }

        private static long? Positive(long? v) => v.HasValue && v.Value > 0 ? v : null;
    }

    /// <summary>User-adjustable filter for the analysis table.</summary>
    public sealed record AnalysisFilter(
        double MinSoldPerDay = 0,
        long MinMarketValueCopper = 0,
        bool OnlyProfitable = false,
        string Search = "",
        bool HideFlagged = false,
        int? ClassId = null,
        bool OnlyVendorFlips = false,
        bool OnlyDisenchantFlips = false)
    {
        public IEnumerable<ItemAnalysis> Apply(IEnumerable<ItemAnalysis> rows)
        {
            var text = (Search ?? string.Empty).Trim();
            foreach (var row in rows)
            {
                if (MinSoldPerDay > 0 && (row.SoldPerDay ?? 0) < MinSoldPerDay) continue;
                // the realm value, or the region value the flip and deal numbers fall back to when the realm has none
                if (MinMarketValueCopper > 0 && (row.MarketValue ?? row.RegionMarketValue ?? 0) < MinMarketValueCopper) continue;
                if (OnlyProfitable && (row.FlipProfit ?? 0) <= 0) continue;
                if (OnlyVendorFlips && (row.VendorProfit ?? 0) <= 0) continue;
                if (OnlyDisenchantFlips && (row.DeProfit ?? 0) <= 0) continue;
                if (HideFlagged && row.IsHidden) continue;
                if (ClassId.HasValue && row.ClassId != ClassId) continue;
                if (text.Length > 0 &&
                    !row.Name.Contains(text, StringComparison.OrdinalIgnoreCase) &&
                    !row.ItemKey.Contains(text, StringComparison.OrdinalIgnoreCase)) continue;
                yield return row;
            }
        }
    }
}
