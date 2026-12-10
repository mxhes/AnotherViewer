using System;
using System.Data.SQLite;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using AnotherViewer.Core;

namespace AnotherViewer.Tests
{
    public class CollectorStatusTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "tsmv_stat_" + Guid.NewGuid().ToString("N"));
        private readonly string _file;
        private readonly HistoryStore _store;

        public CollectorStatusTests()
        {
            Directory.CreateDirectory(_dir);
            _file = Path.Combine(_dir, "AppData.lua");
            _store = new HistoryStore(Path.Combine(_dir, "history.db"));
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

        private SnapshotCollector NewCollector(string? file = null) =>
            new SnapshotCollector(file ?? _file, _store, NullLogger.Instance);

        private long Points()
        {
            using var c = new SQLiteConnection($"Data Source={Path.Combine(_dir, "history.db")};Read Only=True");
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master";
            // count rows of every user table the collector wrote
            long total = 0;
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'";
            var names = new System.Collections.Generic.List<string>();
            using (var r = cmd.ExecuteReader()) while (r.Read()) names.Add(r.GetString(0));
            foreach (var n in names)
            {
                cmd.CommandText = $"SELECT COUNT(*) FROM \"{n}\"";
                total += (long)cmd.ExecuteScalar()!;
            }
            return total;
        }

        private static CollectorStatus Snap(int h, int m, int items = 3)
        {
            var s = new CollectorStatus();
            s.Snapshot(new DateTimeOffset(2026, 12, 10, h, m, 0, TimeSpan.Zero), items);
            return s;
        }

        [Fact]
        public void Tooltip_ShowsTheLastSnapshotTime()
        {
            var s = new CollectorStatus();
            var at = new DateTimeOffset(2026, 12, 10, 14, 5, 0, TimeSpan.Zero);
            s.Snapshot(at, 5);
            Assert.Equal($"AnotherViewer collector – last snapshot {at.ToLocalTime():HH:mm}", TrayText.Tooltip(s));
        }

        [Fact]
        public void Tooltip_WaitingAndPaused()
        {
            var s = new CollectorStatus();
            s.Waiting();
            Assert.Equal("AnotherViewer collector – waiting for AppData.lua", TrayText.Tooltip(s));
            s.Paused = true;
            Assert.Equal("AnotherViewer collector – paused", TrayText.Tooltip(s));
        }

        [Fact]
        public void Tooltip_NeverExceeds63Chars()
        {
            var s = Snap(9, 0);
            Assert.True(TrayText.Tooltip(s).Length <= 63);
            s.Paused = true;
            Assert.True(TrayText.Tooltip(s).Length <= 63);
            Assert.Equal(63, TrayText.Truncate(new string('x', 100), 63).Length);
        }

        [Fact]
        public void StatusLine_TodayYesterdayAndErrors()
        {
            var now = DateTimeOffset.Now;
            var s = new CollectorStatus();
            Assert.Equal("No snapshot yet", TrayText.StatusLine(s, now));

            s.Snapshot(now, 42);
            Assert.Equal($"Last snapshot {now.ToLocalTime():HH:mm} (42 items)", TrayText.StatusLine(s, now));

            var yesterday = now.AddDays(-1);
            s.Snapshot(yesterday, 7);
            Assert.Equal($"Last snapshot {yesterday.ToLocalTime():dd.MM. HH:mm} (7 items)", TrayText.StatusLine(s, now));

            s.Failed("boom");
            Assert.Equal("Last check failed: boom", TrayText.StatusLine(s, now));
            s.Failed(new string('e', 100));
            Assert.Equal("Last check failed: " + new string('e', 59) + "…", TrayText.StatusLine(s, now));

            s.Waiting();
            Assert.Equal("AppData.lua not found", TrayText.StatusLine(s, now));
        }

        [Fact]
        public void CollectIfChanged_WhilePaused_CollectsNothing_ThenCollectsAfterUnpause()
        {
            File.WriteAllText(_file, Lua(1796746705, "100"));
            var c = NewCollector();
            c.Paused = true;
            Assert.False(c.CollectIfChanged());
            Assert.Equal(0, Points());
            Assert.True(c.Status.Paused);

            c.Paused = false;
            Assert.True(c.CollectIfChanged());
            Assert.True(Points() > 0);
        }

        [Fact]
        public void CollectIfChanged_UpdatesStatus()
        {
            File.WriteAllText(_file, Lua(1796746705, "100"));
            var c = NewCollector();
            Assert.True(c.CollectIfChanged());
            Assert.NotNull(c.Status.LastSnapshot);
            Assert.Null(c.Status.LastError);
            Assert.False(c.Status.WaitingForFile);
            Assert.True(c.Status.LastItemCount >= 1);
        }

        [Fact]
        public void CollectIfChanged_Failure_SetsLastError()
        {
            var c = NewCollector(Path.Combine(_dir, "missing.lua"));
            Assert.False(c.CollectIfChanged());
            Assert.False(string.IsNullOrEmpty(c.Status.LastError));
        }

        [Fact]
        public async Task RequestCheck_WakesRunImmediately()
        {
            string second = Path.Combine(_dir, "second.lua");
            File.WriteAllText(second, Lua(1796746705, "100"));
            var c = NewCollector(Path.Combine(_dir, "missing.lua"));
            using var cts = new CancellationTokenSource();
            var run = Task.Run(() => c.Run(TimeSpan.FromMinutes(10), cts.Token));
            Thread.Sleep(300);
            c.Reconfigure(second);
            c.RequestCheck();

            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (Points() == 0 && DateTime.UtcNow < deadline) Thread.Sleep(50);
            cts.Cancel();
            await run.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(Points() > 0);
        }
    }
}
