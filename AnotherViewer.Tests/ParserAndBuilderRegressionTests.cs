using System.Collections.Generic;
using System.Linq;
using AnotherViewer.Core.Models;
using Xunit;

namespace AnotherViewer.Tests
{
    public class ParserAndBuilderRegressionTests
    {
        private const string Data =
            "select(2, ...).LoadData(\"AUCTIONDB_NON_COMMODITY_DATA\",\"Normal-Horde\",[[return {downloadTime=1796746705,fields={\"itemString\",\"minBuyout\",\"numAuctions\",\"marketValueRecent\"},data={{15510,D4,26,HN},{25,ZZ!,1,1},{\"i:285282::i1\",1,2,3}}}]]) --<X>\n";

        [Fact]
        public void Parser_FieldsAlignWithValues_AndKnownRowDecodes()
        {
            var d = Core.AppDataParser.ParseContent(Data).Datasets[0];
            Assert.Equal(new[] { "minBuyout", "numAuctions", "marketValueRecent" }, d.Fields);
            Assert.Equal(new long[] { 472, 78, 635 }, d.Rows[0].Values);
        }

        [Fact]
        public void Parser_CountsSkippedRows()
        {
            var r = Core.AppDataParser.ParseContent(Data);
            Assert.Equal(1, r.SkippedRowCount);
            Assert.Equal(2, r.Datasets[0].Rows.Count);
        }

        [Fact]
        public void Parser_StoresAppInfoVersion()
        {
            var c = "select(2, ...).LoadData(\"APP_INFO\",\"Global\",[[return {version=\"1.0.16\",lastSync=1796747265,message={id=0,msg=\"\"},news={}}]]) --<A>\n";
            var d = Core.AppDataParser.ParseContent(c).Datasets.Single();
            Assert.Equal("1.0.16", d.Version);
            Assert.Equal(1796747265, d.Rows[0].Values[0]);
        }

        [Fact]
        public void Builder_Item15510_HasRealValues_AndAppInfoIsNotAnItem()
        {
            var c = "select(2, ...).LoadData(\"APP_INFO\",\"Global\",[[return {version=\"1\",lastSync=5}]]) --<A>\n" + Data;
            Core.ItemTableBuilder.SetItemNameProvider(null!);
            var rows = Core.ItemTableBuilder.BuildItemTable(Core.AppDataParser.ParseContent(c).Datasets);
            Assert.DoesNotContain(rows, r => r.ItemKey == "APP_INFO");
            var row = rows.Single(r => r.ItemKey == "15510");
            Assert.Equal(472, row.MinBuyout);
            Assert.Equal(78, row.NumAuctions);
            Assert.Equal(635, row.MarketValueRecent);
        }

        [Fact]
        public void Builder_RegionDataJoinsOntoRealmRows_NotSeparateRows()
        {
            var ds = new List<Dataset>
            {
                new("AUCTIONDB_NON_COMMODITY_DATA", "Normal-Horde", 1, new[] { "minBuyout" },
                    new() { new DatasetRow("15510", new long[] { 100 }) }),
                new("AUCTIONDB_REGION_STAT", "Forever-EU", 1, new[] { "regionMarketValue" },
                    new() { new DatasetRow("15510", new long[] { 900 }) })
            };
            var rows = Core.ItemTableBuilder.BuildItemTable(ds);
            var row = Assert.Single(rows);
            Assert.Equal("Normal-Horde", row.Scope);
            Assert.Equal(100, row.MinBuyout);
            Assert.Equal(900, row.RegionMarketValue);
            Assert.Equal("Normal-Horde", row.FieldScopes["minBuyout"]);
            Assert.Equal("Forever-EU", row.FieldScopes["regionMarketValue"]);
        }
    }
}
