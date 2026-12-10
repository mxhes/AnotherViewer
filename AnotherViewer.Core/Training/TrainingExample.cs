using System;
using System.Collections.Generic;

namespace AnotherViewer.Core.Training
{
    /// <summary>
    /// The model inputs, in column order. Every feature is computed from data at or before the anchor time
    /// (no look-ahead); a missing input is NaN. Money is in gold, ratios are fractions (0.25 = 25%).
    /// </summary>
    public static class TrainingFeatures
    {
        public const int LogBuyout = 0;          // ln(min buyout in gold)
        public const int NumAuctions = 1;
        public const int DealMarket = 2;         // (marketValue - buyout) / marketValue
        public const int DealRecent = 3;         // same against marketValueRecent
        public const int DealHistorical = 4;     // same against historical
        public const int RegionGap = 5;          // same against regionMarketValue
        public const int SoldPerDay = 6;         // region sales per day
        public const int SaleRate = 7;           // region sale rate
        public const int FlipProfitGold = 8;     // marketValue after the AH cut minus buyout
        public const int FlipProfitPerDay = 9;   // FlipProfitGold * SoldPerDay
        public const int Return6h = 10;          // buyout / buyout 6h earlier - 1
        public const int Return24h = 11;
        public const int Return72h = 12;
        public const int Z24h = 13;              // (buyout - mean) / std over the last 24h
        public const int Z72h = 14;
        public const int Volatility24h = 15;     // std / mean over the last 24h
        public const int RelMedian72h = 16;      // buyout / median of the last 72h - 1
        public const int AuctionChange24h = 17;  // numAuctions / numAuctions 24h earlier - 1
        public const int Points72h = 18;         // how many snapshots the 72h window holds
        public const int HourUtc = 19;
        public const int DayOfWeekUtc = 20;      // 0 = Sunday

        public static readonly IReadOnlyList<string> Names = new[]
        {
            "logBuyout", "numAuctions", "dealMarket", "dealRecent", "dealHistorical", "regionGap",
            "soldPerDay", "saleRate", "flipProfitGold", "flipProfitPerDay",
            "return6h", "return24h", "return72h", "z24h", "z72h", "volatility24h", "relMedian72h",
            "auctionChange24h", "points72h", "hourUtc", "dayOfWeekUtc"
        };

        public const int Count = 21;
    }

    /// <summary>
    /// One (item, moment) pair: what was known at <see cref="Time"/> and what happened <c>HorizonHours</c> later.
    /// </summary>
    /// <param name="Time">Anchor time, unix seconds (a snapshot time).</param>
    /// <param name="ItemKey">TSM item key (e.g. "i:12345").</param>
    /// <param name="BuyoutCopper">Min buyout at the anchor: what buying it would cost.</param>
    /// <param name="Features">See <see cref="TrainingFeatures"/>; NaN = unknown.</param>
    /// <param name="NetReturn">
    /// Realized outcome of buying at <paramref name="BuyoutCopper"/> and selling at the min buyout seen at the horizon,
    /// after the 5% AH cut: <c>future * 0.95 / buyout - 1</c>. Null when the item has no listing near the horizon
    /// (the item is then unlabeled, not a loss; see the limitations in the docs).
    /// </param>
    public sealed record TrainingExample(long Time, string ItemKey, long BuyoutCopper, double[] Features, double? NetReturn)
    {
        public double Feature(int index) => Features[index];
        public bool HasLabel => NetReturn.HasValue;
    }
}
