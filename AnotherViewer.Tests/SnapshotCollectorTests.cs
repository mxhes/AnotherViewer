using System;
using System.Data.SQLite;
using System.IO;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Alerts;

namespace AnotherViewer.Tests
{
    public class SnapshotCollectorTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "tsmv_col_" + Guid.NewGuid().ToString("N"));
        private readonly string _file;
        private readonly string _db;
        private readonly HistoryStore _store;

        public SnapshotCollectorTests()
        {
            Directory.CreateDirectory(_dir);
            _file = Path.Combine(_dir, "AppData.lua");
            _db = Path.Combine(_dir, "history.db");
            _store = new HistoryStore(_db);
        }

        public void Dispose()
        {
            _store.Dispose();
            SQLiteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch { }
        }

        private static string Lua(long time, string minBuyout) =>
            "select(2, ...).LoadData(\"APP_INFO\",\"Global\",[[return {version=\"1\",lastSync=5}]]) --<A>\n" +
            $"select(2, ...).LoadData(\"AUCTIONDB_NON_COMMODITY_DATA\",\"Normal-Horde\",[[return {{downloadTime={time},fields={{\"itemString\",\"minBuyout\",\"numAuctions\"}},data={{{{15510,{minBuyout},26}}}}}}]]) --<X>\n";

        [Fact]
        public void Run_ReturnsPromptly_WhenCancelledWhileWaiting()
        {
            File.WriteAllText(_file, Lua(1796746705, "100"));
            var collector = new SnapshotCollector(_file, _store, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            using var cts = new System.Threading.CancellationTokenSource();

            var run = System.Threading.Tasks.Task.Run(() => collector.Run(TimeSpan.FromMinutes(30), cts.Token));
            System.Threading.Thread.Sleep(300);          // let it settle into the wait
            cts.Cancel();

            Assert.True(run.Wait(TimeSpan.FromSeconds(5)), "Run did not stop after cancellation");
        }

        [Fact]
        public void Run_StillCollectsANewSnapshot_BeforeCancellation()
        {
            File.WriteAllText(_file, Lua(1796746705, "100"));
            var collector = new SnapshotCollector(_file, _store, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            using var cts = new System.Threading.CancellationTokenSource();

            var run = System.Threading.Tasks.Task.Run(() => collector.Run(TimeSpan.FromMilliseconds(200), cts.Token));
            // Generous ceilings: a late file-system event can put Run into its 3 s quiet-period wait first,
            // and a loaded CI runner is slow. They only matter when something is actually wrong.
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (CountPoints() == 0 && DateTime.UtcNow < deadline) System.Threading.Thread.Sleep(50);
            cts.Cancel();

            Assert.True(run.Wait(TimeSpan.FromSeconds(30)));
            Assert.True(CountPoints() > 0);
        }

        [Fact]
        public void Run_AlreadyCancelled_ReturnsImmediately()
        {
            File.WriteAllText(_file, Lua(1796746705, "100"));
            var collector = new SnapshotCollector(_file, _store, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            using var cts = new System.Threading.CancellationTokenSource();
            cts.Cancel();

            var run = System.Threading.Tasks.Task.Run(() => collector.Run(TimeSpan.FromMinutes(30), cts.Token));
            Assert.True(run.Wait(TimeSpan.FromSeconds(5)));
        }

        private long CountPoints()
        {
            using var c = new SQLiteConnection($"Data Source={_db}");
            c.Open();
            using var cmd = new SQLiteCommand("SELECT COUNT(*) FROM samples", c);
            return (long)cmd.ExecuteScalar()!;
        }

        [Fact]
        public void CollectIfChanged_StoresSnapshot_ThenIgnoresUnchangedFile()
        {
            File.WriteAllText(_file, Lua(1000, "D4"));
            var collector = new SnapshotCollector(_file, _store, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

            Assert.True(collector.CollectIfChanged());
            Assert.Equal(2, CountPoints());              // minBuyout + numAuctions, APP_INFO excluded
            Assert.False(collector.CollectIfChanged());  // same download time -> nothing new
            Assert.Equal(2, CountPoints());
        }

        [Fact]
        public void CollectIfChanged_NewDownloadTime_AddsAnotherSnapshot()
        {
            File.WriteAllText(_file, Lua(1000, "D4"));
            var collector = new SnapshotCollector(_file, _store, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            collector.CollectIfChanged();

            File.WriteAllText(_file, Lua(2000, "E0"));
            Assert.True(collector.CollectIfChanged());
            Assert.Equal(4, CountPoints());
            Assert.Equal(2, _store.QueryHistory("Normal-Horde", "15510", "minBuyout", 0).Count);
        }

        [Fact]
        public void CollectIfChanged_MissingOrEmptyFile_ReturnsFalseWithoutThrowing()
        {
            var collector = new SnapshotCollector(_file, _store, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            Assert.False(collector.CollectIfChanged());     // file does not exist
            File.WriteAllText(_file, "");
            Assert.False(collector.CollectIfChanged());     // no datasets (partial write)
            Assert.Equal(0, CountPoints());
        }

        [Fact]
        public void TwoStores_CanWriteTheSameDatabase()
        {
            File.WriteAllText(_file, Lua(1000, "D4"));
            using var second = new HistoryStore(_db);
            var a = new SnapshotCollector(_file, _store, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            var b = new SnapshotCollector(_file, second, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            Assert.True(a.CollectIfChanged());
            Assert.True(b.CollectIfChanged());              // duplicate rows are ignored, not an error
            Assert.Equal(2, CountPoints());
        }

        private sealed class RecordingNotifier : IAlertNotifier
        {
            public System.Collections.Generic.List<IReadOnlyList<NewAlert>> Calls { get; } = new();
            public bool Throw { get; set; }
            public void Notify(IReadOnlyList<NewAlert> alerts)
            {
                Calls.Add(alerts);
                if (Throw) throw new InvalidOperationException("toast failed");
            }
        }

        private SnapshotCollector NewCollector(RecordingNotifier? notifier = null) =>
            new(_file, _store, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance) { Notifier = notifier };

        [Fact]
        public void Collector_WithWatchRule_StoresAlertOnce()
        {
            _store.UpsertWatch(new WatchRule("Normal-Horde", "15510", 1000, null, true));
            var collector = NewCollector();

            File.WriteAllText(_file, Lua(1000, "D4"));      // 472 copper, below the 1000 threshold
            Assert.True(collector.CollectIfChanged());
            File.WriteAllText(_file, Lua(2000, "D5"));      // still below: no second alert
            Assert.True(collector.CollectIfChanged());

            var alert = Assert.Single(_store.GetAlerts(10, false));
            Assert.Equal("15510", alert.ItemKey);
            Assert.Equal(AlertKind.Below, alert.Kind);
            Assert.Equal(472, alert.Value);
        }

        [Fact]
        public void Collector_NotifierGetsNewAlertsOnly()
        {
            _store.UpsertWatch(new WatchRule("Normal-Horde", "15510", 1000, null, true));
            var notifier = new RecordingNotifier();
            var collector = NewCollector(notifier);

            File.WriteAllText(_file, Lua(1000, "D4"));
            collector.CollectIfChanged();
            File.WriteAllText(_file, Lua(2000, "D5"));
            collector.CollectIfChanged();

            var call = Assert.Single(notifier.Calls);
            Assert.Equal("15510", Assert.Single(call).ItemKey);
        }

        [Fact]
        public void Collector_NotifierThrows_SnapshotStillStored_ReturnsTrue()
        {
            _store.UpsertWatch(new WatchRule("Normal-Horde", "15510", 1000, null, true));
            var collector = NewCollector(new RecordingNotifier { Throw = true });

            File.WriteAllText(_file, Lua(1000, "D4"));
            Assert.True(collector.CollectIfChanged());
            Assert.Equal(2, CountPoints());
            Assert.Single(_store.GetAlerts(10, false));
        }

        [Fact]
        public void Collector_NoRules_NoAlertsNoNotifierCall()
        {
            var notifier = new RecordingNotifier();
            var collector = NewCollector(notifier);

            File.WriteAllText(_file, Lua(1000, "D4"));
            Assert.True(collector.CollectIfChanged());
            Assert.Empty(_store.GetAlerts(10, false));
            Assert.Empty(notifier.Calls);
        }
    }
}
