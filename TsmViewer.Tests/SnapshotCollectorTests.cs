using System;
using System.Data.SQLite;
using System.IO;
using Xunit;
using TsmViewer.Core;

namespace TsmViewer.Tests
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
    }
}
