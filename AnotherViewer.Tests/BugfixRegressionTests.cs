using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class PriceFormatterTests
    {
        [Theory]
        [InlineData(0, "0c")]
        [InlineData(5, "5c")]
        [InlineData(580, "5s 80c")]
        [InlineData(10000, "1g 0s 0c")]
        [InlineData(123456, "12g 34s 56c")]
        [InlineData(-580, "-5s 80c")]
        public void Format_DropsLeadingZeroUnits(long copper, string expected) =>
            Assert.Equal(expected, PriceFormatter.Format(copper));

        [Fact]
        public void Format_HandlesExtremeValues()
        {
            Assert.StartsWith("-", PriceFormatter.Format(long.MinValue));
            Assert.Equal("922337203685477g 58s 7c", PriceFormatter.Format(long.MaxValue));
        }
    }

    public class ItemSortTests
    {
        private static ItemRow Row(string key, long? minBuyout, string? name = null)
        {
            var values = new Dictionary<string, long?>();
            if (minBuyout.HasValue) values["minBuyout"] = minBuyout;
            var row = new ItemRow(key, values);
            if (name != null)
                row.SetItemNameProvider(new FixedNames(name));
            return row;
        }

        private sealed class FixedNames : IItemNameProvider
        {
            private readonly string _name;
            public FixedNames(string name) { _name = name; }
            public bool TryGetName(string itemKey, out string name) { name = _name; return true; }
        }

        [Fact]
        public void Numeric_NullsStayLast_InBothDirections()
        {
            var rows = new[] { Row("1", null), Row("2", 50), Row("3", 10), Row("4", null), Row("5", 30) };

            Assert.Equal(new[] { "3", "5", "2", "1", "4" }, ItemSort.Sort(rows, "MinBuyout", false).Select(r => r.ItemKey));
            Assert.Equal(new[] { "2", "5", "3", "1", "4" }, ItemSort.Sort(rows, "MinBuyout", true).Select(r => r.ItemKey));
        }

        [Fact]
        public void ItemKey_SortsNumerically_VariantKeysLast()
        {
            var rows = new[] { Row("100", 1), Row("9", 1), Row("i:5::i1", 1), Row("20", 1) };
            Assert.Equal(new[] { "9", "20", "100", "i:5::i1" }, ItemSort.Sort(rows, "ItemKey", false).Select(r => r.ItemKey));
        }

        [Fact]
        public void Name_IsCaseInsensitive_AndUnknownPathKeepsOrder()
        {
            var a = Row("1", 1, "banana"); var b = Row("2", 1, "Apple");
            Assert.Equal(new[] { "2", "1" }, ItemSort.Sort(new[] { a, b }, "Name", false).Select(r => r.ItemKey));
            Assert.Equal(new[] { "1", "2" }, ItemSort.Sort(new[] { a, b }, "Bogus", false).Select(r => r.ItemKey));
            Assert.False(ItemSort.CanSort("Bogus"));
            Assert.True(ItemSort.CanSort("RegionSalePercent"));
        }

        [Fact]
        public void Sort_IsStable_ForEqualKeys()
        {
            var rows = new[] { Row("a1", 5), Row("a2", 5), Row("a3", 5) };
            Assert.Equal(new[] { "a1", "a2", "a3" }, ItemSort.Sort(rows, "MinBuyout", false).Select(r => r.ItemKey));
        }
    }

    public class HistoryCsvTests : IDisposable
    {
        private readonly string _db = Path.Combine(Path.GetTempPath(), $"TsmCsv_{Guid.NewGuid():N}.db");
        private readonly HistoryStore _store;
        public HistoryCsvTests() { _store = new HistoryStore(_db); }
        public void Dispose()
        {
            _store.Dispose(); SQLiteConnection.ClearAllPools();
            foreach (var f in new[] { _db, _db + "-wal", _db + "-shm" }) try { File.Delete(f); } catch { }
        }

        [Fact]
        public void Write_UsesFieldScopes_ConvertsGold_AndEscapes()
        {
            _store.InsertDatasetValues(new List<Dataset>
            {
                new("T", "Normal-Horde", 1_800_000_000, new[] { "minBuyout", "numAuctions" },
                    new() { new DatasetRow("i:1,2", new long[] { 12345, 7 }) }),
                new("R", "Forever-EU", 1_800_000_000, new[] { "regionMarketValue" },
                    new() { new DatasetRow("i:1,2", new long[] { 20000 }) })
            });
            var item = new ItemRow("i:1,2", new Dictionary<string, long?>
                { ["minBuyout"] = 1, ["numAuctions"] = 1, ["regionMarketValue"] = 1 }) { Scope = "Normal-Horde" };
            item.FieldScopes["regionMarketValue"] = "Forever-EU";

            using var sw = new StringWriter();
            int n = HistoryCsv.Write(sw, _store, item);
            var lines = sw.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

            Assert.Equal(3, n);
            Assert.Equal("item_key,scope,field,download_time_utc,download_time_unix,value,value_scaled", lines[0]);
            Assert.Contains("\"i:1,2\",Normal-Horde,minBuyout,2027-01-15T08:00:00Z,1800000000,12345,1.2345", lines[1]);
            Assert.Contains("\"i:1,2\",Forever-EU,regionMarketValue", lines[2]);              // catalog order: prices first
            Assert.Contains("numAuctions", lines[3]); Assert.EndsWith(",7,", lines[3]);        // counts have no gold value
        }
    }

    public class RateScalingTests
    {
        [Theory]
        [InlineData("regionSoldPerDay", 1000.0)]
        [InlineData("regionSalePercent", 1000.0)]
        [InlineData("minBuyout", 1.0)]
        [InlineData("numAuctions", 1.0)]
        public void Divisor_MatchesTsmTooltipUnits(string field, double expected) =>
            Assert.Equal(expected, FieldCatalog.Divisor(field));

        [Fact]
        public void ItemRow_ShowsValuesLikeTheInGameTooltip()
        {
            // Giant Egg (12207) from AppData.lua: sale 653, sold/day 1907388 -> 0.653 and 1907.388
            var row = new ItemRow("12207", new Dictionary<string, long?>
                { ["regionSalePercent"] = 653, ["regionSoldPerDay"] = 1907388 });
            Assert.Equal((653 / 1000.0).ToString("0.000"), row.RegionSaleRateText);
            Assert.Equal((1907388 / 1000.0).ToString("0.###"), row.RegionSoldPerDayText);
            Assert.Equal(string.Empty, new ItemRow("1", new Dictionary<string, long?>()).RegionSaleRateText);
        }
    }
}

namespace AnotherViewer.Tests
{
    public class HistoryMigrationTests
    {
        [Fact]
        public void LegacyPointsTable_IsMigrated_WithoutLosingData()
        {
            var db = Path.Combine(Path.GetTempPath(), $"TsmMig_{Guid.NewGuid():N}.db");
            try
            {
                using (var c = new SQLiteConnection($"Data Source={db}"))
                {
                    c.Open();
                    foreach (var sql in new[]
                    {
                        "CREATE TABLE points (scope TEXT NOT NULL, item_key TEXT NOT NULL, field TEXT NOT NULL, download_time INTEGER NOT NULL, value INTEGER NOT NULL, PRIMARY KEY (scope,item_key,field,download_time)) WITHOUT ROWID;",
                        "INSERT INTO points VALUES ('Normal-Horde','12207','minBuyout',100,208),('Normal-Horde','12207','minBuyout',200,204),('Forever-EU','12207','regionSale',100,295);"
                    })
                        using (var cmd = new SQLiteCommand(sql, c)) cmd.ExecuteNonQuery();
                }

                using (var store = new HistoryStore(db))
                {
                    Assert.Equal(new[] { (100L, 208L), (200L, 204L) },
                        store.QueryHistory("Normal-Horde", "12207", "minBuyout", 0).ToArray());
                    Assert.Single(store.QueryHistory("Forever-EU", "12207", "regionSale", 0));
                    Assert.Equal(3, store.CountPoints());
                }

                // opening again (e.g. the collector after the viewer) is a no-op
                using (var again = new HistoryStore(db))
                    Assert.Equal(3, again.CountPoints());

                SQLiteConnection.ClearAllPools();
                using var check = new SQLiteConnection($"Data Source={db}");
                check.Open();
                using var q = new SQLiteCommand("SELECT COUNT(*) FROM sqlite_master WHERE name='points'", check);
                Assert.Equal(0L, Convert.ToInt64(q.ExecuteScalar()));
            }
            finally
            {
                SQLiteConnection.ClearAllPools();
                foreach (var f in new[] { db, db + "-wal", db + "-shm" }) try { File.Delete(f); } catch { }
            }
        }
    }
}
