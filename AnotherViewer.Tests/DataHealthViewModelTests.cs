using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class DataHealthViewModelTests : IDisposable
    {
        private const long Day0 = 1_796_774_400;   // a UTC midnight
        private readonly string _dir = Path.Combine(Path.GetTempPath(), $"AnotherViewerHealth_{Guid.NewGuid()}");
        private readonly HistoryStore _store;
        private readonly SettingsManager _settings = new(null);
        private readonly FakeDialogs _dialogs = new();
        private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

        public DataHealthViewModelTests()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Directory.CreateDirectory(_dir);
            _store = new HistoryStore(Path.Combine(_dir, "history.db"));
        }

        public void Dispose()
        {
            CultureInfo.CurrentCulture = _culture;
            System.Data.SQLite.SQLiteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }

        private void Add(long time) =>
            _store.InsertDatasetValues(new List<Dataset>
            {
                new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", time,
                    new[] { "itemString", "minBuyout" }, new List<DatasetRow> { new DatasetRow("100", new long[] { 1, 500 }) })
            });

        private DataHealthViewModel Create(HistoryStore? store = null, bool useStore = true) =>
            new(useStore ? store ?? _store : null, _settings, _dialogs, today: () => DateTimeOffset.FromUnixTimeSeconds(Day0).UtcDateTime.Date.AddDays(2));

        [Fact]
        public async Task Refresh_ShowsCountsAndTheNewestDaysFirst()
        {
            Add(Day0 + 3600);
            Add(Day0 + 7200);
            Add(Day0 + 86400 + 3600);
            var vm = Create();

            await vm.RefreshAsync();

            Assert.Contains("Snapshots: 3", vm.Summary);
            Assert.Contains("Longest gap: 23.0 hours", vm.Summary);
            Assert.Contains("Database size:", vm.Summary);
            Assert.Equal(3, vm.Days.Count);   // the two days with data and today, which has none yet
            Assert.EndsWith(": 0 snapshots", vm.Days[0]);
            Assert.EndsWith(": 1 snapshot", vm.Days[1]);
            Assert.EndsWith(": 2 snapshots", vm.Days[2]);
            Assert.False(vm.IsBusy);
        }

        [Fact]
        public async Task Refresh_WithoutSnapshots_SaysSo()
        {
            var vm = Create();
            await vm.RefreshAsync();
            Assert.StartsWith("No snapshots stored yet", vm.Summary);
            Assert.Empty(vm.Days);
        }

        [Fact]
        public async Task Refresh_WithoutAStore_ExplainsInsteadOfThrowing()
        {
            var vm = Create(useStore: false);
            await vm.RefreshAsync();
            Assert.Contains("could not be opened", vm.Summary);
        }

        [Fact]
        public void Thinning_WarnsAboutHourlyDataUnlessFullHistoryIsKept()
        {
            _settings.Current.KeepFullHistory = false;
            var on = DataHealthViewModel.DescribeThinning(_settings.Current);
            Assert.Contains("Thinning is on", on);
            Assert.Contains("7 days", on);
            Assert.Contains("Keep full history", on);

            _settings.Current.KeepFullHistory = true;
            Assert.Contains("Thinning is off", DataHealthViewModel.DescribeThinning(_settings.Current));
        }

        [Fact]
        public async Task Backup_CopiesTheDatabaseToTheChosenFile()
        {
            Add(Day0 + 3600);
            string target = Path.Combine(_dir, "saved.db");
            _dialogs.SavePath = target;
            var vm = Create();

            await vm.BackupAsync();

            Assert.True(File.Exists(target));
            Assert.Contains("Backup saved", vm.BackupStatus);
            Assert.False(vm.IsBusy);
        }

        [Fact]
        public async Task Backup_Cancelled_DoesNothing()
        {
            _dialogs.SavePath = null;
            var vm = Create();
            await vm.BackupAsync();
            Assert.Equal(string.Empty, vm.BackupStatus);
        }

        [Fact]
        public async Task Backup_ToAnUnwritablePath_ReportsTheFailure()
        {
            Add(Day0 + 3600);
            _dialogs.SavePath = Path.Combine(_dir, "history.db", "x.db");   // a file where a folder would be needed
            var vm = Create();
            await vm.BackupAsync();
            Assert.StartsWith("Backup failed", vm.BackupStatus);
        }
    }
}
