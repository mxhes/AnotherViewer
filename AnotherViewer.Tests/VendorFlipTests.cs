using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class VendorFlipTests
    {
        private static ItemRow Item(string key, long? buyout, long? vendor, long? auctions = 20, long sold = 50000)
        {
            var row = new ItemRow(key, new Dictionary<string, long?>
            {
                ["minBuyout"] = buyout, ["marketValue"] = 100000, ["regionSoldPerDay"] = sold, ["numAuctions"] = auctions
            }) { Scope = "Realm-A" };
            if (vendor != null) row.Meta = new ItemMeta(1, 15, 0, vendor.Value);
            return row;
        }

        [Fact]
        public void Analyze_VendorProfit_IsVendorMinusBuyout()
        {
            var a = AnalysisEngine.Analyze(Item("1", 300, 500), null);
            Assert.Equal(500, a.VendorPrice);
            Assert.Equal(200, a.VendorProfit);
        }

        [Theory]
        [InlineData(500L, 500L)]
        [InlineData(600L, 500L)]
        [InlineData(300L, null)]
        [InlineData(0L, 500L)]
        public void Analyze_NoVendorProfit_WhenEqualOrHigherOrMissing(long buyout, long? vendor)
        {
            Assert.Null(AnalysisEngine.Analyze(Item("1", buyout, vendor), null).VendorProfit);
        }

        [Fact]
        public void Filter_OnlyVendorFlips_KeepsRowsWithAVendorProfit()
        {
            var rows = new[]
            {
                AnalysisEngine.Analyze(Item("1", 300, 500), null),
                AnalysisEngine.Analyze(Item("2", 600, 500), null),
                AnalysisEngine.Analyze(Item("3", 300, null), null),
            };
            Assert.Equal(3, new AnalysisFilter().Apply(rows).Count());
            Assert.Equal(new[] { "1" }, new AnalysisFilter(OnlyVendorFlips: true).Apply(rows).Select(r => r.ItemKey));
        }

        private static AnalysisViewModel Vm(MemoryAnalysisViewStore? store = null) =>
            new(null, null, null, store ?? new MemoryAnalysisViewStore());

        [Fact]
        public async Task BuiltInView_VendorFlips_ShowsThinMarketsAndSortsByVendorProfit()
        {
            var vm = Vm();
            await vm.UpdateAsync(new[]
            {
                Item("1", 300, 500, auctions: 1, sold: 100),   // thin market, profit 200
                Item("2", 100, 900),                           // profit 800
                Item("3", 600, 500),                           // not a flip
            }, "Realm-A");
            vm.SelectedView = vm.Views.Single(v => v.Name == "Vendor flips");

            Assert.Equal(new[] { "2", "1" }, vm.Rows.Select(r => r.ItemKey));
            Assert.False(vm.IsModified);
        }

        [Fact]
        public void OldSavedView_WithoutTheFlag_LoadsUnmodified()
        {
            const string json = """
            {"LastAnalysisView":"Old","AnalysisViews":[{"Name":"Old","MinSoldPerDay":7,"MinMarketGold":1,"OnlyProfitable":true,"HideFlagged":true,"ClassId":null,"SortPath":"FlipProfit","SortDescending":true,"HiddenColumns":[]}]}
            """;
            var settings = JsonSerializer.Deserialize<Settings>(json)!;
            var vm = new AnalysisViewModel(null, null, null, new SettingsAnalysisViewStore(settings, () => { }));
            Assert.Equal("Old", vm.SelectedView.Name);
            Assert.False(vm.OnlyVendorFlips);
            Assert.False(vm.IsModified);
        }

        [Fact]
        public async Task VendorFlipsView_WithoutItemData_SaysToDownloadIt()
        {
            var vm = Vm();
            vm.SelectedView = vm.Views.Single(v => v.Name == "Vendor flips");
            await vm.UpdateAsync(new[] { Item("1", 300, null) }, "Realm-A");
            Assert.Contains("item data", vm.Status);
        }
    }
}
