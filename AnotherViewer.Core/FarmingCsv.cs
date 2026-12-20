using System.Collections.Generic;
using System.IO;
using AnotherViewer.Core.Farming;

namespace AnotherViewer.Core
{
    /// <summary>Writes the Farming table as CSV: raw copper and a gold column for prices, empty when unknown.</summary>
    public static class FarmingCsv
    {
        private static readonly string[] Header =
        {
            "Realm", "Item Key", "Name", "Category", "Usual source",
            "Min Buyout", "Min Buyout (gold)", "Market Value", "Market Value (gold)",
            "Value/Day", "Value/Day (gold)", "Vendor Price", "Vendor Price (gold)",
            "Vs Region %", "Num Auctions", "Sold/Day", "Sale Rate", "24h %", "Flags"
        };

        public static int Write(TextWriter writer, IEnumerable<FarmRow> rows)
        {
            ItemsCsv.WriteLine(writer, new List<string>(Header));
            int count = 0;
            foreach (var r in rows)
            {
                var line = new List<string> { r.Item.Scope, r.ItemKey, r.Name, r.CategoryName, r.SourceText };
                AnalysisCsv.AddPrice(line, r.MinBuyout);
                AnalysisCsv.AddPrice(line, r.MarketValue);
                AnalysisCsv.AddPrice(line, r.ValuePerDay);
                AnalysisCsv.AddPrice(line, r.VendorPrice);
                line.Add(AnalysisCsv.Number(r.RegionGapPercent));
                line.Add(AnalysisCsv.Whole(r.NumAuctions));
                line.Add(AnalysisCsv.Number(r.SoldPerDay));
                line.Add(AnalysisCsv.Number(r.SaleRate, "0.00"));
                line.Add(AnalysisCsv.Number(r.Stats?.Change24hPercent));
                line.Add(r.FlagsText);
                ItemsCsv.WriteLine(writer, line);
                count++;
            }
            return count;
        }
    }
}
