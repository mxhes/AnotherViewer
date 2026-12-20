using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using AnotherViewer.Core.Analysis;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Writes the Analysis table as CSV: raw copper and a gold column for prices, plain numbers for the
    /// indicators (empty when unknown, never 0), and the flags as text.
    /// </summary>
    public static class AnalysisCsv
    {
        private static readonly string[] Header =
        {
            "Realm", "Item Key", "Name",
            "Min Buyout", "Min Buyout (gold)", "Market Value", "Market Value (gold)",
            "Region Market Value", "Region Market Value (gold)",
            "Num Auctions", "Sold/Day", "Sale Rate", "Deal %",
            "Flip Profit", "Flip Profit (gold)", "Flip Margin %", "Region Gap %",
            "Profit/Day", "Profit/Day (gold)",
            "24h %", "7d %", "Volatility %", "z-score", "Trend %/day", "Flags"
        };

        public static int Write(TextWriter writer, IEnumerable<ItemAnalysis> rows)
        {
            ItemsCsv.WriteLine(writer, new List<string>(Header));

            int count = 0;
            foreach (var a in rows)
            {
                var line = new List<string> { a.Item.Scope, a.ItemKey, a.Name };
                AddPrice(line, a.MinBuyout);
                AddPrice(line, a.MarketValue);
                AddPrice(line, a.RegionMarketValue);
                line.Add(Whole(a.NumAuctions));
                line.Add(Number(a.SoldPerDay));
                line.Add(Number(a.SaleRate, "0.00"));
                line.Add(Number(a.DealPercent));
                AddPrice(line, a.FlipProfit);
                line.Add(Number(a.FlipMarginPercent));
                line.Add(Number(a.RegionGapPercent));
                AddPrice(line, a.ProfitPerDayCopper);
                line.Add(Number(a.Stats?.Change24hPercent));
                line.Add(Number(a.Stats?.Change7dPercent));
                line.Add(Number(a.Stats?.VolatilityPercent));
                line.Add(Number(a.Stats?.ZScore));
                line.Add(Number(a.Stats?.TrendPercentPerDay));
                line.Add(a.FlagsText);
                ItemsCsv.WriteLine(writer, line);
                count++;
            }
            return count;
        }

        internal static void AddPrice(List<string> line, long? copper)
        {
            line.Add(Whole(copper));
            line.Add(copper.HasValue ? (copper.Value / 10000.0).ToString("F4", CultureInfo.InvariantCulture) : string.Empty);
        }

        internal static string Whole(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

        internal static string Number(double? value, string format = "0.##") =>
            value.HasValue ? value.Value.ToString(format, CultureInfo.InvariantCulture) : string.Empty;
    }
}
