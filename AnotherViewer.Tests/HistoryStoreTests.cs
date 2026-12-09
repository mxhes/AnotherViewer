using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class HistoryStoreTests : IDisposable
    {
        private readonly string _testDbPath;
        private readonly Core.HistoryStore _store;

        public HistoryStoreTests()
        {
            // Use a unique temp path per test run to avoid cross-test contamination
            _testDbPath = Path.Combine(Path.GetTempPath(), $"AnotherViewerTests_{Guid.NewGuid()}.db");
            _store = new Core.HistoryStore(_testDbPath);
        }

        public void Dispose()
        {
            _store?.Dispose();
            System.Data.SQLite.SQLiteConnection.ClearAllPools();
            foreach (var path in new[] { _testDbPath, _testDbPath + "-wal", _testDbPath + "-shm" })
            {
                if (File.Exists(path))
                {
                    try { File.Delete(path); } catch { }
                }
            }
        }

        [Fact]
        public void InsertDatasetValues_NullList_DoesNotThrow()
        {
            _store.InsertDatasetValues(null!);
            // Should not throw
        }

        [Fact]
        public void InsertDatasetValues_EmptyList_DoesNotThrow()
        {
            _store.InsertDatasetValues(new List<Dataset>());
            // Should not throw
        }

        [Fact]
        public void InsertDatasetValues_SingleDataset_StoresData()
        {
            var datasets = new List<Dataset>
            {
                new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", 1796746705,
                    new[] { "itemString", "minBuyout" },
                    new List<DatasetRow>
                    {
                        new DatasetRow("15510", new long[] { 15510, 100 })
                    })
            };

            _store.InsertDatasetValues(datasets);

            var points = _store.QueryHistory("Normal-Horde", "15510", "minBuyout", 0);
            Assert.Single(points);
            Assert.Equal(1796746705, points[0].downloadTime);
            Assert.Equal(100, points[0].value);
        }

        [Fact]
        public void InsertDatasetValues_MultipleDatasets_StoresAllData()
        {
            var datasets = new List<Dataset>
            {
                new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", 1796746705,
                    new[] { "itemString", "minBuyout" },
                    new List<DatasetRow>
                    {
                        new DatasetRow("15510", new long[] { 15510, 100 })
                    }),
                new Dataset("AUCTIONDB_COMMODITY_HISTORICAL", "Normal-Horde", 1796746705,
                    new[] { "itemString", "historical" },
                    new List<DatasetRow>
                    {
                        new DatasetRow("15510", new long[] { 15510, 500 })
                    })
            };

            _store.InsertDatasetValues(datasets);

            var minBuyoutPoints = _store.QueryHistory("Normal-Horde", "15510", "minBuyout", 0);
            var historicalPoints = _store.QueryHistory("Normal-Horde", "15510", "historical", 0);

            Assert.Single(minBuyoutPoints);
            Assert.Single(historicalPoints);
            Assert.Equal(100, minBuyoutPoints[0].value);
            Assert.Equal(500, historicalPoints[0].value);
        }

        [Fact]
        public void QueryHistory_NoData_ReturnsEmpty()
        {
            var points = _store.QueryHistory("Normal-Horde", "99999", "minBuyout", 0);
            Assert.Empty(points);
        }

        [Fact]
        public void QueryHistory_FiltersByFromTime()
        {
            var datasets = new List<Dataset>
            {
                new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", 1796746705,
                    new[] { "itemString", "minBuyout" },
                    new List<DatasetRow>
                    {
                        new DatasetRow("15510", new long[] { 15510, 100 })
                    })
            };

            _store.InsertDatasetValues(datasets);

            // Query with fromTime after the download time should return empty
            var points = _store.QueryHistory("Normal-Horde", "15510", "minBuyout", 1796746706);
            Assert.Empty(points);

            // Query with fromTime before the download time should return the point
            var points2 = _store.QueryHistory("Normal-Horde", "15510", "minBuyout", 1796746704);
            Assert.Single(points2);
        }

        [Fact]
        public void ClearAll_ReturnsTheSpaceToTheFileSystem()
        {
            var rows = Enumerable.Range(1, 3000)
                .Select(i => new DatasetRow(i.ToString(), new long[] { i, 1000 + i * 7 }))
                .ToList();
            for (int snapshot = 0; snapshot < 5; snapshot++)
            {
                _store.InsertDatasetValues(new List<Dataset>
                {
                    new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", 1796746705 + snapshot * 3600,
                        new[] { "itemString", "minBuyout" },
                        rows.Select(r => new DatasetRow(r.ItemKey, new long[] { r.Values[0], r.Values[1] + snapshot * 13 })).ToList())
                });
            }
            long Size() => new[] { _testDbPath, _testDbPath + "-wal" }.Where(File.Exists).Sum(f => new FileInfo(f).Length);
            long before = Size();
            Assert.True(before > 200_000, $"test data too small ({before} bytes)");

            _store.ClearAll();

            Assert.True(Size() < before / 4, $"file did not shrink: {before} -> {Size()} bytes");
        }

        [Fact]
        public void ClearAll_RemovesAllData()
        {
            var datasets = new List<Dataset>
            {
                new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", 1796746705,
                    new[] { "itemString", "minBuyout" },
                    new List<DatasetRow>
                    {
                        new DatasetRow("15510", new long[] { 15510, 100 })
                    })
            };

            _store.InsertDatasetValues(datasets);
            _store.ClearAll();

            var points = _store.QueryHistory("Normal-Horde", "15510", "minBuyout", 0);
            Assert.Empty(points);
        }

        [Fact]
        public void InsertDatasetValues_DuplicatePrimaryKey_IgnoresDuplicate()
        {
            var datasets = new List<Dataset>
            {
                new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", 1796746705,
                    new[] { "itemString", "minBuyout" },
                    new List<DatasetRow>
                    {
                        new DatasetRow("15510", new long[] { 15510, 100 })
                    })
            };

            _store.InsertDatasetValues(datasets);
            _store.InsertDatasetValues(datasets); // Insert again - should be ignored

            var points = _store.QueryHistory("Normal-Horde", "15510", "minBuyout", 0);
            Assert.Single(points); // Should still be one point
        }
    }
}