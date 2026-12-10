using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class WatchlistViewModelTests : IDisposable
    {
        private readonly string _db = Path.Combine(Path.GetTempPath(), $"TsmWatch_{Guid.NewGuid():N}.db");
        private readonly HistoryStore _store;

        public WatchlistViewModelTests() { _store = new HistoryStore(_db); }

        public void Dispose()
        {
            _store.Dispose();
            SQLiteConnection.ClearAllPools();
            foreach (var f in new[] { _db, _db + "-wal", _db + "-shm" }) try { File.Delete(f); } catch { }
        }

        private sealed class Name : IItemNameProvider
        {
            private readonly string _n; public Name(string n) { _n = n; }
            public bool TryGetName(string itemKey, out string name) { name = _n; return true; }
        }

        private static ItemRow Item(string key, string name = "Iron Sword", string scope = "Realm-A")
        {
            var row = new ItemRow(key, new Dictionary<string, long?>()) { Scope = scope };
            row.SetItemNameProvider(new Name(name));
            return row;
        }

        [Fact]
        public void Add_CreatesRuleWithoutPrices_AndIsIdempotent()
        {
            var vm = new WatchlistViewModel(_store);
            vm.Add(Item("1"));
            vm.Add(Item("1"));

            var row = Assert.Single(vm.Rows);
            Assert.Equal("Iron Sword", row.Name);
            Assert.Null(row.BelowGold);
            Assert.True(row.Enabled);
            Assert.True(vm.Contains("Realm-A", "1"));
            Assert.False(vm.Contains("Realm-B", "1"));
            Assert.Equal(new WatchRule("Realm-A", "1", null, null, true), Assert.Single(_store.GetWatches()));
        }

        [Fact]
        public void EditingBelowGold_PersistsCopper()
        {
            var vm = new WatchlistViewModel(_store);
            vm.Add(Item("1"));
            vm.Rows[0].BelowGold = 12.5;
            vm.Rows[0].AboveGold = 100;

            var rule = Assert.Single(_store.GetWatches());
            Assert.Equal(125000, rule.BelowCopper);
            Assert.Equal(1000000, rule.AboveCopper);
        }

        [Fact]
        public void ClearingPrice_PersistsNull_AndEnabledToggles()
        {
            var vm = new WatchlistViewModel(_store);
            vm.Add(Item("1"));
            vm.Rows[0].BelowGold = 5;
            vm.Rows[0].BelowGold = null;
            vm.Rows[0].Enabled = false;

            var rule = Assert.Single(_store.GetWatches());
            Assert.Null(rule.BelowCopper);
            Assert.False(rule.Enabled);
        }

        [Fact]
        public void Remove_DeletesFromStore()
        {
            var vm = new WatchlistViewModel(_store);
            vm.Add(Item("1"));
            vm.Add(Item("2"));
            vm.RemoveCommand.Execute(vm.Rows[0]);

            Assert.Single(vm.Rows);
            Assert.Equal("2", Assert.Single(_store.GetWatches()).ItemKey);
        }

        [Fact]
        public void ScanRuleEdits_Persist_AndLoadOnConstruction()
        {
            var vm = new WatchlistViewModel(_store);
            Assert.False(vm.ScanEnabled);
            vm.ScanEnabled = true;
            vm.ScanMinDealPercent = 35;
            vm.ScanMinSoldPerDay = 12;
            Assert.Equal(new ScanRule(true, 35, 12), _store.GetScanRule());

            var again = new WatchlistViewModel(_store);
            Assert.True(again.ScanEnabled);
            Assert.Equal(35, again.ScanMinDealPercent);
        }

        [Fact]
        public void VendorRule_IsLoadedAndSaved()
        {
            var vm = new WatchlistViewModel(_store);
            Assert.False(vm.VendorEnabled);
            Assert.Equal(0.1, vm.VendorMinGold);
            vm.VendorEnabled = true;
            vm.VendorMinGold = 2.5;
            Assert.Equal(new VendorRule(true, 25000), _store.GetVendorRule());

            var again = new WatchlistViewModel(_store);
            Assert.True(again.VendorEnabled);
            Assert.Equal(2.5, again.VendorMinGold);
        }

        [Fact]
        public void Reload_ShowsStoredRules_WithNames()
        {
            _store.UpsertWatch(new WatchRule("Realm-A", "1", 50000, null, true));
            _store.UpsertWatch(new WatchRule("Realm-A", "gone", null, 70000, true));
            var vm = new WatchlistViewModel(_store);

            vm.Reload((scope, key) => key == "1" ? "Iron Sword" : null);

            Assert.Equal(2, vm.Rows.Count);
            var known = vm.Rows.Single(r => r.ItemKey == "1");
            Assert.Equal("Iron Sword", known.Name);
            Assert.Equal(5.0, known.BelowGold);
            Assert.Equal("gone", vm.Rows.Single(r => r.ItemKey == "gone").Name);   // unknown item: falls back to the key
        }

        [Fact]
        public void NullStore_IsInert_NoThrow()
        {
            var vm = new WatchlistViewModel(null);
            vm.Add(Item("1"));
            vm.ScanEnabled = true;
            vm.Reload((_, _) => null);
            Assert.Empty(vm.Rows);
        }
    }
}
