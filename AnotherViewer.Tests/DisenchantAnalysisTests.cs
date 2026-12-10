using System;
using System.Collections.Generic;
using System.IO;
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
    public class DisenchantAnalysisTests : IDisposable
    {
        // Hand-written, made-up table: one material, armour quality 2, item level 10..20, 2 per item.
        private const string Lua = @"
DATA.Forever = {
	[""i:9001""] = {
		sourceInfo = {
			{class = Disenchant.ITEM_CLASSES.ARMOR, quality = 2, minItemLevel = 10, maxItemLevel = 20, matRate = 1, minAmount = 2, maxAmount = 2, amountOfMats = 2},
		},
	},
}";
        private readonly string _root = Path.Combine(Path.GetTempPath(), "dea-" + Guid.NewGuid().ToString("N"));

        public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

        private string AppDataPath => Path.Combine(_root, "_forever_", "Interface", "AddOns", "TradeSkillMaster_AppHelper", "AppData.lua");

        private void InstallTsm()
        {
            var data = Path.Combine(_root, "_forever_", "Interface", "AddOns", "TradeSkillMaster", "LibTSMData");
            Directory.CreateDirectory(Path.Combine(data, "Destroy"));
            File.WriteAllText(Path.Combine(data, "Destroy", "Disenchant.lua"), Lua);
        }

        private static ItemRow Gear(string key, long buyout, int ilvl = 15)
        {
            var r = new ItemRow(key, new Dictionary<string, long?> { ["minBuyout"] = buyout, ["marketValue"] = 100000, ["regionSoldPerDay"] = 50000, ["numAuctions"] = 20 }) { Scope = "Realm-A" };
            r.Meta = new ItemMeta(2, 4, 1, 0, ilvl);
            return r;
        }

        private static ItemRow Dust(long market)
        {
            var r = new ItemRow("9001", new Dictionary<string, long?> { ["minBuyout"] = market, ["marketValue"] = market, ["regionSoldPerDay"] = 50000, ["numAuctions"] = 20 }) { Scope = "Realm-A" };
            r.Meta = new ItemMeta(1, 7, 0, 0, 0);
            return r;
        }

        private AnalysisViewModel Vm() => new(null, null, null, new MemoryAnalysisViewStore()) { AppDataPath = AppDataPath };

        [Fact]
        public async Task Analysis_FillsDeValueAndProfit()
        {
            InstallTsm();
            var vm = Vm();
            vm.OnlyProfitable = false; vm.HideFlagged = false; vm.MinMarketGold = 0;
            await vm.UpdateAsync(new[] { Gear("100", 3000), Gear("101", 5000), Dust(1500) }, "Realm-A");
            // value = 2 * 1500 = 3000; profit = 2850 - buyout
            var cheap = vm.Rows.Single(r => r.ItemKey == "100");
            Assert.Equal(3000, cheap.DeValue);
            Assert.Null(cheap.DeProfit);   // 2850 - 3000 < 0
            var none = vm.Rows.Single(r => r.ItemKey == "9001");
            Assert.Null(none.DeValue);

            await vm.UpdateAsync(new[] { Gear("100", 1000), Dust(1500) }, "Realm-A");
            var flip = vm.Rows.Single(r => r.ItemKey == "100");
            Assert.Equal(3000, flip.DeValue);
            Assert.Equal(1850, flip.DeProfit);
            Assert.NotNull(vm.DisenchantFor(flip.Item));
        }

        [Fact]
        public async Task DisenchantFlipsView_ShowsOnlyRowsWithProfit_SortedDescending()
        {
            InstallTsm();
            var vm = Vm();
            await vm.UpdateAsync(new[] { Gear("1", 1000), Gear("2", 500), Gear("3", 4000), Dust(1500) }, "Realm-A");
            vm.SelectedView = vm.Views.Single(v => v.Name == "Disenchant flips");
            Assert.Equal(new[] { "2", "1" }, vm.Rows.Select(r => r.ItemKey));
            Assert.False(vm.IsModified);
        }

        [Fact]
        public async Task DisenchantFlipsView_WithoutTsm_SaysWhereItLooked()
        {
            var vm = Vm();
            vm.SelectedView = vm.Views.Single(v => v.Name == "Disenchant flips");
            await vm.UpdateAsync(new[] { Gear("1", 1000), Dust(1500) }, "Realm-A");
            Assert.Contains("not found", vm.Status);
            Assert.Contains("TradeSkillMaster", vm.Status);
            Assert.Empty(vm.Rows);
        }

        [Fact]
        public async Task DisenchantFlipsView_WithoutItemLevels_SaysToRedownload()
        {
            InstallTsm();
            var vm = Vm();
            vm.SelectedView = vm.Views.Single(v => v.Name == "Disenchant flips");
            await vm.UpdateAsync(new[] { Gear("1", 1000, ilvl: 0), Dust(1500) }, "Realm-A");
            Assert.Contains("item levels", vm.Status);
            Assert.Contains("Settings", vm.Status);
        }

        [Fact]
        public void OldSavedView_WithoutTheFlag_LoadsUnmodified()
        {
            const string json = """
            {"LastAnalysisView":"Old","AnalysisViews":[{"Name":"Old","MinSoldPerDay":7,"MinMarketGold":1,"OnlyProfitable":true,"HideFlagged":true,"ClassId":null,"SortPath":"FlipProfit","SortDescending":true,"HiddenColumns":[]}]}
            """;
            var settings = JsonSerializer.Deserialize<Settings>(json)!;
            var vm = new AnalysisViewModel(null, null, null, new SettingsAnalysisViewStore(settings, () => { }));
            Assert.False(vm.OnlyDisenchantFlips);
            Assert.False(vm.IsModified);
        }

        [Fact]
        public async Task Details_ShowDisenchantLine_WhenKnown()
        {
            InstallTsm();
            var vm = Vm();
            await vm.UpdateAsync(new[] { Gear("100", 1000), Dust(1500) }, "Realm-A");
            var item = vm.Rows.Single(r => r.ItemKey == "100").Item;
            var detail = new ItemDetailViewModel(null, new FakeDialogs());
            detail.Show(item, vm.DisenchantFor(item));
            var line = detail.Overview.Single(o => o.Field == "Disenchant");
            Assert.Equal("3000", line.CopperValue);
            Assert.Contains("2 × Item 9001", line.FormattedValue);

            detail.Show(item);
            Assert.DoesNotContain(detail.Overview, o => o.Field == "Disenchant");
        }
    }
}
