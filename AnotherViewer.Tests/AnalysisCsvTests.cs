using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class AnalysisCsvTests
    {
        private sealed class Names : IItemNameProvider
        {
            private readonly string _name; public Names(string name) { _name = name; }
            public bool TryGetName(string itemKey, out string name) { name = _name; return true; }
        }

        private static ItemAnalysis Analysed(string key, string name, long buyout, long market)
        {
            var row = new ItemRow(key, new Dictionary<string, long?>
            {
                ["minBuyout"] = buyout, ["marketValue"] = market, ["regionMarketValue"] = market + 2500,
                ["regionSoldPerDay"] = 5000, ["regionSalePercent"] = 700, ["numAuctions"] = 12
            }) { Scope = "Realm-A" };
            row.SetItemNameProvider(new Names(name));
            return AnalysisEngine.Analyze(row, null);
        }

        private static string[] Export(params ItemAnalysis[] rows)
        {
            using var writer = new StringWriter();
            AnalysisCsv.Write(writer, rows);
            return writer.ToString().Split("\r\n", System.StringSplitOptions.RemoveEmptyEntries);
        }

        [Fact]
        public void Header_ListsEveryColumn()
        {
            Assert.Equal(
                "Realm,Item Key,Name,Min Buyout,Min Buyout (gold),Market Value,Market Value (gold),Region Market Value,Region Market Value (gold)," +
                "Num Auctions,Sold/Day,Sale Rate,Deal %,Flip Profit,Flip Profit (gold),Flip Margin %,Region Gap %,Profit/Day,Profit/Day (gold)," +
                "24h %,7d %,Volatility %,z-score,Trend %/day,Flags",
                Export()[0]);
        }

        [Fact]
        public void Row_CarriesRawCopperAndGold_AndTheIndicators()
        {
            var a = Analysed("15510", "Iron Sword", 8000, 10000);
            var line = Export(a)[1].Split(',');

            Assert.Equal("Realm-A", line[0]);
            Assert.Equal("15510", line[1]);
            Assert.Equal("Iron Sword", line[2]);
            Assert.Equal("8000", line[3]);
            Assert.Equal("0.8000", line[4]);
            Assert.Equal("10000", line[5]);
            Assert.Equal("1.0000", line[6]);
            Assert.Equal("12", line[9]);
            Assert.Equal(a.DealPercent!.Value.ToString("0.##", CultureInfo.InvariantCulture), line[12]);
            Assert.Equal(a.FlipProfit!.Value.ToString(CultureInfo.InvariantCulture), line[13]);
            Assert.Equal((a.FlipProfit.Value / 10000.0).ToString("F4", CultureInfo.InvariantCulture), line[14]);
        }

        [Fact]
        public void MissingValues_AreEmptyCells_NotZero()
        {
            var row = new ItemRow("7", new Dictionary<string, long?> { ["minBuyout"] = null }) { Scope = "Realm-A" };
            var line = Export(AnalysisEngine.Analyze(row, null))[1].Split(',');

            Assert.Equal(25, line.Length);
            Assert.All(line.Skip(3), cell => Assert.Equal(string.Empty, cell));
        }

        [Fact]
        public void NamesAndFlags_WithCommas_AreQuoted()
        {
            var a = Analysed("1", "Sword, Iron \"Big\"", 8000, 10000) with { Flags = AnalysisFlags.ThinMarket | AnalysisFlags.Spike };
            var text = Export(a)[1];

            Assert.Contains("\"Sword, Iron \"\"Big\"\"\"", text);
            Assert.EndsWith("\"ThinMarket, Spike\"", text);
        }

        [Fact]
        public void Write_ReturnsTheNumberOfRows()
        {
            using var writer = new StringWriter();
            Assert.Equal(2, AnalysisCsv.Write(writer, new[] { Analysed("1", "A", 8000, 10000), Analysed("2", "B", 8000, 10000) }));
        }
    }
}
