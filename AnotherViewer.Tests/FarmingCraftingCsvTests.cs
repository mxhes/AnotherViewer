using System.Collections.Generic;
using System.IO;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Crafting;
using AnotherViewer.Core.Farming;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class FarmingCraftingCsvTests
    {
        private sealed class Names : IItemNameProvider
        {
            public bool TryGetName(string itemKey, out string name) { name = "Peacebloom, fresh"; return true; }
        }

        private static string[] Lines(StringWriter writer) =>
            writer.ToString().Split("\r\n", System.StringSplitOptions.RemoveEmptyEntries);

        [Fact]
        public void Farming_WritesOneLinePerRow_WithPricesInCopperAndGold_AndQuotesCommas()
        {
            var item = new ItemRow("2447", new Dictionary<string, long?>
            {
                ["minBuyout"] = 20000, ["marketValue"] = 25000, ["regionMarketValue"] = 27000,
                ["regionSoldPerDay"] = 5000, ["regionSalePercent"] = 700, ["numAuctions"] = 12
            }) { Scope = "Realm-A" };
            item.SetItemNameProvider(new Names());
            var row = new FarmRow(AnalysisEngine.Analyze(item, null), new FarmCategory(9, "Herb", "Picked from herb nodes"));

            using var writer = new StringWriter();
            int count = FarmingCsv.Write(writer, new[] { row });
            var lines = Lines(writer);

            Assert.Equal(1, count);
            Assert.Equal(2, lines.Length);
            Assert.StartsWith("Realm,Item Key,Name,Category", lines[0]);
            Assert.StartsWith("Realm-A,2447,\"Peacebloom, fresh\",Herb,Picked from herb nodes,20000,2.0000,25000,2.5000", lines[1]);
        }

        [Fact]
        public void Crafting_WritesCostProfitAndEmptyCellsForUnknownValues()
        {
            var recipe = new Recipe(1, "Bolt of Linen", 197, "Tailoring", 2996, 1, new[] { new RecipeMaterial(2589, 2) });
            var known = new CraftResult(recipe, "Bolt of Linen", new List<MaterialCost>(), 1000, 2000, 1900, 900, 90.0, 4.5, 4050, AnalysisFlags.None, false);
            var unknown = new CraftResult(recipe, "Bolt of Linen", new List<MaterialCost>(), null, null, null, null, null, null, null, AnalysisFlags.None, true);

            using var writer = new StringWriter();
            int count = CraftingCsv.Write(writer, new[] { known, unknown });
            var lines = Lines(writer);

            Assert.Equal(2, count);
            Assert.Equal(3, lines.Length);
            Assert.StartsWith("Bolt of Linen,Tailoring,Bolt of Linen,1,1000,0.1000,2000,0.2000,1900,0.1900,900,0.0900,90,4.5,4050,0.4050,,", lines[1]);
            Assert.StartsWith("Bolt of Linen,Tailoring,Bolt of Linen,1,,,,,,,,,,,,,yes,", lines[2]);
        }
    }
}
