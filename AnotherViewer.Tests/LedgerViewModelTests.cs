using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Ledger;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class LedgerViewModelTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "TsmLedgerVm_" + Guid.NewGuid().ToString("N"));
        private readonly HistoryStore _history;
        private readonly SettingsManager _settings;
        private readonly string _lua;
        // the fixture's records are at 1700000100..1700000700
        private DateTimeOffset _now = DateTimeOffset.FromUnixTimeSeconds(1700000000 + 3 * 86400);

        public LedgerViewModelTests()
        {
            Directory.CreateDirectory(_dir);
            _lua = Path.Combine(_dir, "TradeSkillMaster.lua");
            File.WriteAllText(_lua, TsmSavedVariablesTests.Fixture());
            _history = new HistoryStore(Path.Combine(_dir, "h.db"));
            _settings = new SettingsManager(null);
            _settings.Current.TsmSavedVariablesPath = _lua;
        }

        public void Dispose()
        {
            _history.Dispose();
            SQLiteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch { }
        }

        private sealed class Names : IItemNameProvider
        {
            public bool TryGetName(string itemKey, out string name) { name = "Item " + itemKey; return true; }
        }

        private static List<ItemRow> RealmItems()
        {
            ItemRow Row(string key) { var r = new ItemRow(key, new Dictionary<string, long?>()) { Scope = "Normal-Horde" }; r.SetItemNameProvider(new Names()); return r; }
            return new List<ItemRow> { Row("3822"), Row("2589") };
        }

        private (LedgerViewModel Vm, LedgerSync Sync) Make()
        {
            var sync = new LedgerSync(_history, _settings, null);
            Assert.NotNull(sync.ImportIfChanged(null));
            return (new LedgerViewModel(_history, _settings, null, () => _now, sync, TimeSpan.FromMilliseconds(5)), sync);
        }

        [Fact]
        public async Task Update_WithoutAFile_SaysWhereItLooked()
        {
            var appData = Path.Combine(_dir, "_forever_", "Interface", "AddOns", "TradeSkillMaster_AppHelper", "AppData.lua");
            _settings.Current.TsmSavedVariablesPath = "";
            using var vm = new LedgerViewModel(_history, _settings, null, () => _now) { AppDataPath = appData };

            await vm.UpdateAsync(RealmItems(), "Normal-Horde");

            Assert.Empty(vm.Rows);
            Assert.Contains("No TradeSkillMaster.lua found under", vm.Status);
            Assert.Contains(Path.Combine(_dir, "_forever_", "WTF", "Account"), vm.Status);
            Assert.Contains("Settings", vm.Status);
        }

        [Fact]
        public async Task Update_NoRecordsForTheRealm_SaysSo()
        {
            var (vm, _) = Make();
            using var _v = vm;
            await vm.UpdateAsync(RealmItems(), "Other-Horde");
            Assert.Empty(vm.Rows);
            Assert.Contains("No ledger records for Other yet", vm.Status);
        }

        [Fact]
        public async Task Update_ShowsRowsForTheSelectedRealm()
        {
            var (vm, _) = Make();
            using var _v = vm;
            await vm.UpdateAsync(RealmItems(), "Normal-Horde");

            Assert.Equal(2, vm.Rows.Count);
            var flipped = vm.Rows.Single(r => r.ItemKey == "3822");
            Assert.Equal("Item 3822", flipped.Name);
            Assert.Equal(5, flipped.Sold);                 // the 3 sold to the bank character are internal
            Assert.Equal(5 * 1200, flipped.Revenue);
            Assert.Equal(new[] { "All characters", "Main", "Bank" }.OrderBy(x => x), vm.Characters.OrderBy(x => x));
            Assert.Equal(300, vm.Totals.RepairBills);
            Assert.StartsWith("2 items, last import", vm.Status);
            Assert.Equal(5 * 1200 + 20 * 50 - 4 * 40, vm.Totals.NetCash);
        }

        [Fact]
        public async Task ChangingThePeriod_RefiltersWithoutReloading()
        {
            var (vm, _) = Make();
            using var _v = vm;
            await vm.UpdateAsync(RealmItems(), "Normal-Horde");
            int loads = vm.LoadCount;
            Assert.Equal(LedgerPeriod.Last30Days, vm.Period);
            Assert.Equal(2, vm.Rows.Count);

            _now = _now.AddDays(60);   // the records are now older than 30 days
            vm.Period = LedgerPeriod.Last30Days;
            vm.Period = LedgerPeriod.Last7Days;
            Assert.Empty(vm.Rows);
            vm.Period = LedgerPeriod.All;
            Assert.Equal(2, vm.Rows.Count);
            vm.SourceFilter = LedgerSourceFilter.Vendor;
            Assert.Equal("2589", Assert.Single(vm.Rows).ItemKey);
            vm.SourceFilter = LedgerSourceFilter.All;
            vm.SelectedCharacter = "Bank";
            Assert.Empty(vm.Rows);

            Assert.Equal(loads, vm.LoadCount);
        }

        [Fact]
        public async Task SortBy_NetCash_DescendingFirst()
        {
            var (vm, _) = Make();
            using var _v = vm;
            await vm.UpdateAsync(RealmItems(), "Normal-Horde");

            Assert.True(vm.SortBy("NetCash"));
            Assert.Equal(new[] { "3822", "2589" }, vm.Rows.Select(r => r.ItemKey).ToArray());
            vm.SortBy("NetCash");
            Assert.Equal(new[] { "2589", "3822" }, vm.Rows.Select(r => r.ItemKey).ToArray());
            Assert.False(vm.SortBy("NoSuchColumn"));
        }

        [Fact]
        public async Task SortBy_PutsMissingValuesLast_InBothDirections()
        {
            var (vm, _) = Make();
            using var _v = vm;
            await vm.UpdateAsync(RealmItems(), "Normal-Horde");

            vm.SortBy("AvgBuy");   // only 2589 was bought
            Assert.Equal(new[] { "2589", "3822" }, vm.Rows.Select(r => r.ItemKey).ToArray());
            vm.SortBy("AvgBuy");
            Assert.Equal(new[] { "2589", "3822" }, vm.Rows.Select(r => r.ItemKey).ToArray());
        }

        [Fact]
        public async Task Wealth_ShowsGoldSeriesSummaryAndLocations()
        {
            var (vm, _) = Make();
            using var _v = vm;
            await vm.UpdateAsync(RealmItems(), "Normal-Horde");

            Assert.Equal(2, vm.GoldSeries.Count);
            Assert.Single(vm.NetWorth);
            Assert.Equal(123456 + 900, vm.Summary.Gold);
            Assert.Contains(vm.Locations, l => l.Character == "Main" && l.Location == "Auction");
            Assert.Contains(vm.Locations, l => l.Character == "Bank" && l.Location == "Bank");
        }

        [Fact]
        public async Task Search_FiltersAfterTheDelay()
        {
            var (vm, _) = Make();
            using var _v = vm;
            await vm.UpdateAsync(RealmItems(), "Normal-Horde");
            vm.SearchText = "2589";
            for (int i = 0; i < 100 && vm.Rows.Count != 1; i++)
                await Task.Delay(20);
            Assert.Equal("2589", Assert.Single(vm.Rows).ItemKey);
        }
    
        [Fact]
        public async Task DescribeItem_ListsYourLastSaleAndPurchaseWithTotals()
        {
            var (vm, _) = Make();
            using var _v = vm;
            await vm.UpdateAsync(RealmItems(), "Normal-Horde");

            var sold = vm.DescribeItem("3822").ToDictionary(r => r.Field);
            Assert.Equal(new[] { "My last sale", "My sales" }, sold.Keys.OrderBy(k => k));
            Assert.StartsWith("12s 0c each, 5 on", sold["My last sale"].FormattedValue);
            Assert.Equal("5 sold for 60s 0c", sold["My sales"].FormattedValue);   // the 3 sold to your bank character do not count

            var mixed = vm.DescribeItem("2589").ToDictionary(r => r.Field);
            Assert.Equal("20 sold for 10s 0c", mixed["My sales"].FormattedValue);
            Assert.Equal("4 bought for 1s 60c", mixed["My purchases"].FormattedValue);
            Assert.Equal("40", mixed["My last purchase"].CopperValue);

            Assert.Empty(vm.DescribeItem("999999"));
        }

        [Fact]
        public void DescribeItem_BeforeTheLedgerIsLoaded_IsEmpty()
        {
            using var vm = new LedgerViewModel(_history, _settings, null, () => _now);
            Assert.Empty(vm.DescribeItem("3822"));
        }
}
}
