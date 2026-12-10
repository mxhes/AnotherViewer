using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Ledger;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class LedgerStoreTests : IDisposable
    {
        private readonly string _db = Path.Combine(Path.GetTempPath(), $"TsmLedger_{Guid.NewGuid():N}.db");
        private readonly HistoryStore _history;
        private readonly LedgerStore _ledger;

        public LedgerStoreTests()
        {
            _history = new HistoryStore(_db);
            _ledger = new LedgerStore(_history);
        }

        public void Dispose()
        {
            _history.Dispose();
            SQLiteConnection.ClearAllPools();
            foreach (var f in new[] { _db, _db + "-wal", _db + "-shm" })
                try { File.Delete(f); } catch { }
        }

        private static LedgerRecord Sale(long time, string item = "i:3822", long price = 1000, string buyer = "Stranger") =>
            new(LedgerKind.Sale, "Normal", item, 1, 5, price, buyer, "Main", time, "Auction");

        [Fact]
        public void ImportRecords_Twice_AddsNothingTheSecondTime()
        {
            var records = new[] { Sale(1), Sale(2), Sale(3) };
            Assert.Equal(3, _ledger.ImportRecords(records));
            Assert.Equal(0, _ledger.ImportRecords(records));
            Assert.Equal(3, _ledger.GetRecords("Normal", 0).Count);
        }

        [Fact]
        public void ImportRecords_IdenticalRecords_KeepsBoth_Once()
        {
            var records = new[] { Sale(1), Sale(1) };
            Assert.Equal(2, _ledger.ImportRecords(records));
            Assert.Equal(0, _ledger.ImportRecords(records));
            Assert.Equal(2, _ledger.GetRecords("Normal", 0).Count);
        }

        [Fact]
        public void ImportRecords_AfterTsmTrimmed_KeepsTheOldRows()
        {
            LedgerRecord a = Sale(1), b = Sale(2), c = Sale(3), d = Sale(4);
            _ledger.ImportRecords(new[] { a, b, c });
            Assert.Equal(1, _ledger.ImportRecords(new[] { b, c, d }));
            Assert.Equal(new long[] { 1, 2, 3, 4 }, _ledger.GetRecords("Normal", 0).Select(r => r.Time).ToArray());
        }

        [Fact]
        public void ImportRecords_RoundTripsAllFields_AndFiltersByRealmAndTime()
        {
            var other = new LedgerRecord(LedgerKind.Expense, "Other", "", 0, 0, 300, "", "Main", 50, "Repair Bill");
            var mine = new LedgerRecord(LedgerKind.Buy, "Normal", "i:11967::1:12726", 2, 7, 45, "Merchant", "Main", 100, "Vendor");
            _ledger.ImportRecords(new[] { mine, other, Sale(10) });
            var got = _ledger.GetRecords("Normal", 50);
            Assert.Equal(mine, Assert.Single(got));
            Assert.Equal(other, Assert.Single(_ledger.GetRecords("Other", 0)));
        }

        [Fact]
        public void ImportGoldLog_IsIdempotent()
        {
            var points = new[] { (10L, 500L), (12L, 0L) };
            Assert.Equal(2, _ledger.ImportGoldLog("Main", points));
            Assert.Equal(0, _ledger.ImportGoldLog("Main", points));
            Assert.Equal(1, _ledger.ImportGoldLog("Main", new[] { (12L, 0L), (14L, 9L) }));
            Assert.Equal(new[] { (10L, 500L), (12L, 0L), (14L, 9L) }, _ledger.GetGoldLog("Main").ToArray());
            Assert.Empty(_ledger.GetGoldLog("Bank"));
        }

        [Fact]
        public void SaveNetWorth_ReplacesTheSameDay()
        {
            var day = new DateOnly(2026, 12, 10);
            _ledger.SaveNetWorth(new NetWorthPoint("Normal-Horde", day, 100, 200, 5, 1, DateTimeOffset.FromUnixTimeSeconds(1000)));
            _ledger.SaveNetWorth(new NetWorthPoint("Normal-Horde", day, 150, 250, 6, 0, DateTimeOffset.FromUnixTimeSeconds(2000)));
            _ledger.SaveNetWorth(new NetWorthPoint("Normal-Horde", day.AddDays(-1), 1, 2, 3, 4, DateTimeOffset.FromUnixTimeSeconds(500)));
            var points = _ledger.GetNetWorth("Normal-Horde");
            Assert.Equal(2, points.Count);
            Assert.Equal(day.AddDays(-1), points[0].Day);
            Assert.Equal(new NetWorthPoint("Normal-Horde", day, 150, 250, 6, 0, DateTimeOffset.FromUnixTimeSeconds(2000)), points[1]);
            Assert.Empty(_ledger.GetNetWorth("Elsewhere"));
        }

        [Fact]
        public void ClearAllAndThin_DoNotTouchLedgerTables()
        {
            _ledger.ImportRecords(new[] { Sale(1), Sale(2) });
            _ledger.ImportGoldLog("Main", new[] { (10L, 500L) });
            _ledger.SaveNetWorth(new NetWorthPoint("Normal-Horde", new DateOnly(2026, 12, 10), 1, 2, 3, 4, DateTimeOffset.UnixEpoch));

            _history.ClearAll();
            _history.Thin(new RetentionPolicy(), DateTimeOffset.UtcNow.AddYears(10));

            Assert.Equal(2, _ledger.GetRecords("Normal", 0).Count);
            Assert.Single(_ledger.GetGoldLog("Main"));
            Assert.Single(_ledger.GetNetWorth("Normal-Horde"));
        }

        [Fact]
        public void QueryLatestValues_ReturnsTheNewestPerItem()
        {
            Dataset Make(long t, string item, long value) => new("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", t,
                new[] { "marketValue" }, new List<DatasetRow> { new DatasetRow(item, new[] { value }) });
            _history.InsertDatasetValues(new List<Dataset> { Make(100, "1", 10), Make(200, "1", 20), Make(150, "2", 7) });
            var latest = _history.QueryLatestValues("Normal-Horde", "marketValue");
            Assert.Equal(20, latest["1"]);
            Assert.Equal(7, latest["2"]);
            Assert.Empty(_history.QueryLatestValues("Normal-Horde", "minBuyout"));
        }
    }
}
