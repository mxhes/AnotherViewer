using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class ItemTableBuilderTests : IDisposable
    {
        public ItemTableBuilderTests()
        {
            // Reset the static provider/logger before each test
            Core.ItemTableBuilder.SetItemNameProvider(null!);
            Core.ItemTableBuilder.SetLogger(null);
        }

        public void Dispose()
        {
            Core.ItemTableBuilder.SetItemNameProvider(null!);
            Core.ItemTableBuilder.SetLogger(null);
        }

        [Fact]
        public void BuildItemTable_EmptyList_ReturnsEmpty()
        {
            var rows = Core.ItemTableBuilder.BuildItemTable(new List<Dataset>());
            Assert.Empty(rows);
        }

        [Fact]
        public void BuildItemTable_NullList_ReturnsEmpty()
        {
            var rows = Core.ItemTableBuilder.BuildItemTable(null!);
            Assert.Empty(rows);
        }

        [Fact]
        public void BuildItemTable_SingleDataset_CreatesOneRowPerItemKey()
        {
            var datasets = new List<Dataset>
            {
                new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", 1796746705,
                    new[] { "itemString", "minBuyout", "numAuctions" },
                    new List<DatasetRow>
                    {
                        new DatasetRow("15510", new long[] { 15510, 100, 5 }),
                        new DatasetRow("285282", new long[] { 285282, 200, 10 })
                    })
            };

            var rows = Core.ItemTableBuilder.BuildItemTable(datasets);
            Assert.Equal(2, rows.Count);
            Assert.Contains(rows, r => r.ItemKey == "15510");
            Assert.Contains(rows, r => r.ItemKey == "285282");
        }

        [Fact]
        public void BuildItemTable_MergesFieldsFromMultipleDatasets()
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

            var rows = Core.ItemTableBuilder.BuildItemTable(datasets);
            Assert.Single(rows);
            var row = rows[0];
            Assert.Equal(100, row.GetValue("minBuyout"));
            Assert.Equal(500, row.GetValue("historical"));
        }

        [Fact]
        public void BuildItemTable_RegionDatasetOverridesBaseValue()
        {
            var datasets = new List<Dataset>
            {
                new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", 1796746705,
                    new[] { "itemString", "marketValue" },
                    new List<DatasetRow>
                    {
                        new DatasetRow("15510", new long[] { 15510, 100 })
                    }),
                new Dataset("AUCTIONDB_REGION_MARKET_VALUE", "Normal-Horde", 1796746705,
                    new[] { "itemString", "marketValue" },
                    new List<DatasetRow>
                    {
                        new DatasetRow("15510", new long[] { 15510, 999 })
                    })
            };

            var rows = Core.ItemTableBuilder.BuildItemTable(datasets);
            Assert.Single(rows);
            // Region dataset should override the base value
            Assert.Equal(999, rows[0].GetValue("marketValue"));
        }

        [Fact]
        public void BuildItemTable_SetsScopeOnEachRow()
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

            var rows = Core.ItemTableBuilder.BuildItemTable(datasets);
            Assert.Single(rows);
            Assert.Equal("Normal-Horde", rows[0].Scope);
        }

        [Fact]
        public void BuildItemTable_RecordsSourceDatasets()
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

            var rows = Core.ItemTableBuilder.BuildItemTable(datasets);
            Assert.Single(rows);
            Assert.True(rows[0].SourceDatasets.ContainsKey("AUCTIONDB_NON_COMMODITY_DATA"));
            Assert.Equal(1796746705, rows[0].SourceDatasets["AUCTIONDB_NON_COMMODITY_DATA"]);
        }

        [Fact]
        public void BuildItemTable_GroupsByScope()
        {
            var datasets = new List<Dataset>
            {
                new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", 1796746705,
                    new[] { "itemString", "minBuyout" },
                    new List<DatasetRow>
                    {
                        new DatasetRow("15510", new long[] { 15510, 100 })
                    }),
                new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Alliance", 1796746705,
                    new[] { "itemString", "minBuyout" },
                    new List<DatasetRow>
                    {
                        new DatasetRow("15510", new long[] { 15510, 200 })
                    })
            };

            var rows = Core.ItemTableBuilder.BuildItemTable(datasets);
            Assert.Equal(2, rows.Count);
            Assert.Contains(rows, r => r.Scope == "Normal-Horde" && r.GetValue("minBuyout") == 100);
            Assert.Contains(rows, r => r.Scope == "Normal-Alliance" && r.GetValue("minBuyout") == 200);
        }
    }
}