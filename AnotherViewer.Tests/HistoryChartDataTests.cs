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
    public class HistoryChartDataTests : IDisposable
    {
        private readonly string _db = Path.Combine(Path.GetTempPath(), $"TsmChart_{Guid.NewGuid():N}.db");
        private readonly HistoryStore _store;

        public HistoryChartDataTests() { _store = new HistoryStore(_db); }

        public void Dispose()
        {
            _store.Dispose();
            SQLiteConnection.ClearAllPools();
            foreach (var f in new[] { _db, _db + "-wal", _db + "-shm" })
                try { File.Delete(f); } catch { }
        }

        private void Add(string field, params (long time, long value)[] points)
        {
            _store.InsertDatasetValues(points.Select(p => new Dataset("T", "Normal-Horde", p.time, new[] { field },
                new List<DatasetRow> { new("15510", new long[] { p.value }) })).ToList());
        }

        [Fact]
        public void FieldCatalog_ClassifiesNamesAndOrders()
        {
            Assert.True(FieldCatalog.IsPrice("minBuyout"));
            Assert.True(FieldCatalog.IsPrice("regionSale"));
            Assert.False(FieldCatalog.IsPrice("numAuctions"));
            Assert.False(FieldCatalog.IsPrice("regionSoldPerDay"));
            Assert.Equal("Market Value Recent", FieldCatalog.DisplayName("marketValueRecent"));
            Assert.Equal(new[] { "minBuyout", "marketValue", "numAuctions", "zzUnknown" },
                FieldCatalog.Sort(new[] { "zzUnknown", "numAuctions", "marketValue", "minBuyout" }));
        }

        [Fact]
        public void Timeframe_FromTime()
        {
            var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
            Assert.Equal(0, HistoryTimeframes.FromTime(HistoryTimeframe.All, now));
            Assert.Equal(1_800_000_000 - 86400, HistoryTimeframes.FromTime(HistoryTimeframe.Last24Hours, now));
            Assert.Equal(1_800_000_000 - 30 * 86400L, HistoryTimeframes.FromTime(HistoryTimeframe.Last30Days, now));
        }

        [Fact]
        public void Build_ConvertsPricesToGold_AndCountsStayRaw_InCatalogOrder()
        {
            Add("numAuctions", (100, 63), (200, 70));
            Add("minBuyout", (100, 25000), (200, 30000));

            var series = HistoryChartData.Build(_store, "Normal-Horde", "15510",
                new[] { "numAuctions", "minBuyout" }, 0, normalize: false);

            Assert.Equal(new[] { "minBuyout", "numAuctions" }, series.Select(s => s.Field));
            Assert.Equal(ChartAxis.Gold, series[0].Axis);
            Assert.Equal(new[] { 2.5, 3.0 }, series[0].Points.Select(p => p.Value));
            Assert.Equal(ChartAxis.Count, series[1].Axis);
            Assert.Equal(new[] { 63.0, 70.0 }, series[1].Points.Select(p => p.Value));
            Assert.Equal("Min Buyout", series[0].Title);
        }

        [Fact]
        public void Build_Normalize_IndexesToHundredAtFirstNonZeroPoint()
        {
            Add("minBuyout", (100, 0), (200, 200), (300, 300));       // first non-zero is 200
            Add("marketValue", (100, 50), (200, 100));

            var series = HistoryChartData.Build(_store, "Normal-Horde", "15510",
                new[] { "minBuyout", "marketValue" }, 0, normalize: true);

            Assert.All(series, s => Assert.Equal(ChartAxis.Index, s.Axis));
            Assert.Equal(new[] { 0.0, 100.0, 150.0 }, series.Single(s => s.Field == "minBuyout").Points.Select(p => p.Value));
            Assert.Equal(new[] { 100.0, 200.0 }, series.Single(s => s.Field == "marketValue").Points.Select(p => p.Value));
        }

        [Fact]
        public void Build_Normalize_DropsAllZeroSeries_AndMissingFieldsAreSkipped()
        {
            Add("minBuyout", (100, 0), (200, 0));
            var series = HistoryChartData.Build(_store, "Normal-Horde", "15510",
                new[] { "minBuyout", "marketValue" }, 0, normalize: true);
            Assert.Empty(series);
        }

        [Fact]
        public void Build_UsesPerFieldScope_ForRegionFields()
        {
            Add("minBuyout", (100, 10000));
            _store.InsertDatasetValues(new List<Dataset>
            {
                new("AUCTIONDB_REGION_STAT", "Forever-EU", 100, new[] { "regionMarketValue" },
                    new List<DatasetRow> { new("15510", new long[] { 50000 }) })
            });

            var fieldScopes = new Dictionary<string, string> { ["regionMarketValue"] = "Forever-EU" };
            var series = HistoryChartData.Build(_store, "Normal-Horde", "15510",
                new[] { "minBuyout", "regionMarketValue" }, 0, false, fieldScopes);
            Assert.Equal(new[] { "minBuyout", "regionMarketValue" }, series.Select(s => s.Field));

            // without the mapping the region field is not found under the realm scope
            Assert.Single(HistoryChartData.Build(_store, "Normal-Horde", "15510",
                new[] { "minBuyout", "regionMarketValue" }, 0, false));
        }

        [Fact]
        public void Build_RespectsFromTime_AndScope()
        {
            Add("minBuyout", (100, 10000), (200, 20000), (300, 30000));
            var recent = HistoryChartData.Build(_store, "Normal-Horde", "15510", new[] { "minBuyout" }, 200, false);
            Assert.Equal(new[] { 2.0, 3.0 }, recent.Single().Points.Select(p => p.Value));
            Assert.Empty(HistoryChartData.Build(_store, "Other-Realm", "15510", new[] { "minBuyout" }, 0, false));
        }
    }
}
