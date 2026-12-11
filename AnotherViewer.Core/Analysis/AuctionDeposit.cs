using System;

namespace AnotherViewer.Core.Analysis
{
    /// <summary>
    /// The auction house deposit: paid when listing, based on the item's vendor value (not its auction price), refunded
    /// when the item sells and lost when it expires or is cancelled. So it only costs you on stock that does not sell.
    /// Source: fan-measured rates, not published by Blizzard (see the project's WoW Forever AH notes): faction houses take
    /// 5% / 20% / 60% of vendor value for 2 / 8 / 24 hour listings (which length goes with which rate is unconfirmed);
    /// neutral houses take five times that.
    /// </summary>
    public static class AuctionDeposit
    {
        /// <summary>Rate used by the Analysis tab and the backtest: the middle faction rate (assumed 8 h listing).</summary>
        public const double DefaultRate = 0.20;

        /// <summary>Deposit for one unit: vendor value times the rate, rounded to whole copper. 0 when the item has no vendor value.</summary>
        public static long ForUnit(long? vendorPrice, double rate = DefaultRate) =>
            vendorPrice is > 0 ? (long)Math.Round(vendorPrice.Value * rate, MidpointRounding.AwayFromZero) : 0;

        /// <summary>
        /// Expected deposit lost per unit: the deposit times the chance the unit does not sell. <paramref name="saleRate"/>
        /// (0..1, region sale rate) stands in for the chance to sell; when unknown the whole deposit counts (conservative).
        /// </summary>
        public static double ExpectedLoss(long deposit, double? saleRate)
        {
            if (deposit <= 0) return 0;
            double sell = saleRate.HasValue && !double.IsNaN(saleRate.Value) ? Math.Clamp(saleRate.Value, 0, 1) : 0;
            return deposit * (1 - sell);
        }
    }
}
