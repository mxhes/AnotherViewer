using Xunit;
using AnotherViewer.Core.Export;

namespace AnotherViewer.Tests
{
    public class TsmExportTests
    {
        [Theory]
        [InlineData("15510", "i:15510")]
        [InlineData("i:285282::i1", "i:285282")]
        [InlineData("p:1234:25:3", null)]
        [InlineData("", null)]
        public void TsmItemString_MapsKeys(string key, string? expected) => Assert.Equal(expected, TsmExport.TsmItemString(key));

        [Theory]
        [InlineData(15000, "1g50s")] [InlineData(8000, "80s")] [InlineData(20005, "2g5c")]
        [InlineData(7, "7c")] [InlineData(0, "1c")] [InlineData(-5, "1c")] [InlineData(10000, "1g")]
        public void MoneyText_Formats(long copper, string expected) => Assert.Equal(expected, TsmExport.MoneyText(copper));

        [Fact]
        public void GroupString_PutsItemsUnderAnotherViewer_WithoutDuplicates() =>
            Assert.Equal("group:AnotherViewer`Analysis - Quick flips,i:2770,i:2772",
                TsmExport.GroupString("Analysis - Quick flips", new[] { "2770", "2772", "2770", "p:1:1:1" }));

        [Theory]
        [InlineData("Ore, cheap`one", "Ore cheap one")]
        [InlineData("  ``  ", "Export")]
        [InlineData("Crafting - Bolt (x2)", "Crafting - Bolt (x2)")]
        public void CleanGroupName_KeepsOnlySafeCharacters(string name, string expected) =>
            Assert.Equal(expected, TsmExport.CleanGroupName(name));

        [Fact]
        public void ShoppingString_WritesMaxPrices_AndBareItemsWithoutOne() =>
            Assert.Equal("i:2770/1g50s;i:2772",
                TsmExport.ShoppingString(new[] { new TsmExportItem("2770", 15000), new TsmExportItem("2772", null), new TsmExportItem("2770", 1) }));

        [Fact]
        public void CountExportable_CountsDistinctItems() =>
            Assert.Equal(2, TsmExport.CountExportable(new[] { "1", "i:1::i2", "2", "p:3:1:1" }));
    }
}
