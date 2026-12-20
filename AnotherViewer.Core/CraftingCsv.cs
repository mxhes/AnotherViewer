using System.Collections.Generic;
using System.IO;
using AnotherViewer.Core.Crafting;

namespace AnotherViewer.Core
{
    /// <summary>Writes the Crafting table as CSV: raw copper and a gold column for prices, empty when unknown.</summary>
    public static class CraftingCsv
    {
        private static readonly string[] Header =
        {
            "Recipe", "Profession", "Product", "Product Count",
            "Cost", "Cost (gold)", "Product Value", "Product Value (gold)", "Revenue", "Revenue (gold)",
            "Profit", "Profit (gold)", "Margin %", "Sold/Day", "Profit/Day", "Profit/Day (gold)",
            "Incomplete", "Flags"
        };

        public static int Write(TextWriter writer, IEnumerable<CraftResult> rows)
        {
            ItemsCsv.WriteLine(writer, new List<string>(Header));
            int count = 0;
            foreach (var r in rows)
            {
                var line = new List<string> { r.Recipe.Name, r.Recipe.Profession, r.ProductName, r.Recipe.ProductCount.ToString(System.Globalization.CultureInfo.InvariantCulture) };
                AnalysisCsv.AddPrice(line, r.Cost);
                AnalysisCsv.AddPrice(line, r.ProductValue);
                AnalysisCsv.AddPrice(line, r.Revenue);
                AnalysisCsv.AddPrice(line, r.Profit);
                line.Add(AnalysisCsv.Number(r.MarginPercent));
                line.Add(AnalysisCsv.Number(r.SoldPerDay));
                AnalysisCsv.AddPrice(line, r.ProfitPerDayCopper);
                line.Add(r.Incomplete ? "yes" : string.Empty);
                line.Add(r.FlagsText);
                ItemsCsv.WriteLine(writer, line);
                count++;
            }
            return count;
        }
    }
}
