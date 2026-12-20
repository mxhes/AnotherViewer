using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class TooltipTests
    {
        private static readonly (string XamlName, string Key)[] Grids =
        {
            ("ItemsDataGrid", ColumnHelp.Items), ("AnalysisGrid", ColumnHelp.Analysis), ("CraftingGrid", ColumnHelp.Crafting),
            ("MaterialsGrid", ColumnHelp.Materials), ("SubMaterialsGrid", ColumnHelp.SubMaterials), ("ShoppingBuyGrid", ColumnHelp.Shopping),
            ("FarmingGrid", ColumnHelp.Farming), ("WatchlistGrid", ColumnHelp.Watchlist), ("LedgerGrid", ColumnHelp.Ledger),
            ("LocationsGrid", ColumnHelp.Locations), ("AlertsGrid", ColumnHelp.Alerts), ("OverviewGrid", ColumnHelp.Overview),
        };

        [Fact]
        public void EveryColumnHeaderInXaml_HasATooltip()
        {
            var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AnotherViewer.sln")))
                dir = dir.Parent;
            Assert.NotNull(dir);

            var doc = XDocument.Load(Path.Combine(dir!.FullName, "AnotherViewer.App", "MainWindow.xaml"));
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            foreach (var (xamlName, key) in Grids)
            {
                var grid = doc.Descendants().Single(e => (string?)e.Attribute(x + "Name") == xamlName);
                var headers = grid.Descendants().Where(e => e.Name.LocalName.EndsWith("Column"))
                    .Select(e => (string?)e.Attribute("Header")).Where(h => !string.IsNullOrEmpty(h)).ToList();
                Assert.NotEmpty(headers);
                foreach (var header in headers)
                    Assert.True(ColumnHelp.Get(key, header) != null, $"{xamlName}: no tooltip for column \"{header}\"");
            }
        }

        [Fact]
        public void ColumnHelp_UnknownHeaderOrEmpty_IsNull()
        {
            Assert.Null(ColumnHelp.Get(ColumnHelp.Items, "No such column"));
            Assert.Null(ColumnHelp.Get(ColumnHelp.Items, null));
            Assert.Null(ColumnHelp.Get(ColumnHelp.Items, ""));
        }

        [Fact]
        public void ItemTooltipInfo_UsesWhatTheItemDataHolds()
        {
            var row = new ItemRow("1234", new System.Collections.Generic.Dictionary<string, long?> { ["minBuyout"] = 500, ["marketValue"] = 0 })
            {
                Meta = new ItemMeta(4, 2, 7, 12345, 60),
            };
            var info = ItemTooltipInfo.From(row);
            Assert.Equal("Item 1234", info.Name);
            Assert.Equal("Epic", info.QualityName);
            Assert.Equal(60, info.ItemLevel);
            Assert.Equal("Weapon", info.ClassName);
            Assert.Equal(12345, info.VendorSellPrice);
            Assert.Equal(500, info.MinBuyout);
            Assert.Null(info.MarketValue);   // a zero price means no price
            Assert.Equal(1234, info.ItemId);
        }

        [Fact]
        public void ItemTooltipInfo_WithoutMeta_LeavesTheItemDataOut()
        {
            var info = ItemTooltipInfo.From(new ItemRow("9", new System.Collections.Generic.Dictionary<string, long?>()));
            Assert.Null(info.QualityName);
            Assert.Null(info.ItemLevel);
            Assert.Null(info.ClassName);
            Assert.Null(info.VendorSellPrice);
        }
    }
}
