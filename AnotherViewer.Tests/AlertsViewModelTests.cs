using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class AlertsViewModelTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "tsmv_alerts_" + Guid.NewGuid().ToString("N"));
        private readonly HistoryStore _store;
        private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

        public AlertsViewModelTests()
        {
            Directory.CreateDirectory(_dir);
            _store = new HistoryStore(Path.Combine(_dir, "h.db"));
        }

        public void Dispose()
        {
            _store.Dispose();
            SQLiteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch { }
        }

        private void Seed(params string[] keys) =>
            _store.SaveEvaluation(keys.Select(k => new NewAlert("Realm-A", k, AlertKind.Below, $"msg {k}", 100)).ToList(),
                new HashSet<string>(), Now);

        [Fact]
        public void Refresh_LoadsUnreadCountAndBanner()
        {
            var vm = new AlertsViewModel(_store);
            Assert.False(vm.HasUnread);
            Assert.Equal(string.Empty, vm.BannerText);

            Seed("1", "2", "3");
            vm.Refresh();
            Assert.Equal(3, vm.UnreadCount);
            Assert.True(vm.HasUnread);
            Assert.Equal("3 new alerts", vm.BannerText);
            Assert.Equal(3, vm.Alerts.Count);

            _store.MarkAllAlertsRead();
            Seed("4");
            vm.Refresh();
            Assert.Equal("1 new alert", vm.BannerText);
        }

        [Fact]
        public void MarkAllRead_ClearsBannerKeepsList()
        {
            Seed("1", "2");
            var vm = new AlertsViewModel(_store);
            vm.Refresh();

            vm.MarkAllReadCommand.Execute(null);

            Assert.Equal(0, vm.UnreadCount);
            Assert.False(vm.HasUnread);
            Assert.Equal(2, vm.Alerts.Count);
            Assert.All(vm.Alerts, a => Assert.True(a.IsRead));
        }

        [Fact]
        public void NullStore_BannerEmpty_NoThrow()
        {
            var vm = new AlertsViewModel(null);
            vm.Refresh();
            vm.MarkAllReadCommand.Execute(null);
            Assert.Empty(vm.Alerts);
            Assert.Equal(string.Empty, vm.BannerText);
        }

        // ---- MainViewModel integration ----

        private static ItemRow Row(string key, string name)
        {
            var row = new ItemRow(key, new Dictionary<string, long?> { ["minBuyout"] = 100 }) { Scope = "Realm-A" };
            row.SetItemNameProvider(new Names(name));
            return row;
        }

        private sealed class Names : IItemNameProvider
        {
            private readonly string _n; public Names(string n) { _n = n; }
            public bool TryGetName(string itemKey, out string name) { name = _n; return true; }
        }

        private MainViewModel Main(IEnumerable<ItemRow> rows)
        {
            var loader = new FakeLoader { Handler = _ => Task.FromResult(new LoadResult(new ParseResult(new List<Dataset>(), 0), rows.ToList())) };
            return new MainViewModel(loader, new FakeDialogs(), _store, null, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(5));
        }

        private string File_()
        {
            var f = Path.Combine(_dir, "AppData.lua");
            File.WriteAllText(f, "x");
            return f;
        }

        [Fact]
        public async Task Load_RefreshesAlerts()
        {
            using var vm = Main(new[] { Row("1", "Iron Sword") });
            Seed("1");
            Assert.Equal(0, vm.Alerts.UnreadCount);       // not refreshed yet

            await vm.LoadAsync(File_(), true);
            Assert.Equal(1, vm.Alerts.UnreadCount);
        }

        [Fact]
        public async Task OpenAlert_SelectsMatchingItem()
        {
            using var vm = Main(new[] { Row("1", "Iron Sword"), Row("3", "Copper Bar") });
            Seed("3");
            await vm.LoadAsync(File_(), true);

            vm.OpenAlert(vm.Alerts.Alerts[0]);
            Assert.Equal("3", vm.SelectedItem!.ItemKey);
        }

        [Fact]
        public async Task OpenAlert_ItemGone_DoesNotThrow_AndKeepsSelection()
        {
            using var vm = Main(new[] { Row("1", "Iron Sword") });
            Seed("999");
            await vm.LoadAsync(File_(), true);
            vm.SelectedItem = vm.FilteredItems[0];

            vm.OpenAlert(vm.Alerts.Alerts[0]);
            Assert.Equal("1", vm.SelectedItem!.ItemKey);
            Assert.Contains("no longer", vm.BottomStatusText, StringComparison.OrdinalIgnoreCase);
        }
    }
}
