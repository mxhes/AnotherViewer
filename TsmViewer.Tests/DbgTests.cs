using System;
using System.IO;
using Xunit;
using Xunit.Abstractions;

namespace TsmViewer.Tests
{
    public class DbgTests
    {
        private readonly ITestOutputHelper _out;
        public DbgTests(ITestOutputHelper output) { _out = output; }

        [Fact]
        public void Dump()
        {
            var fixture =
                "select(2, ...).LoadData(\"APP_INFO\",\"Global\",[[return {version=\"1.0.16\",lastSync=1796747265,message={id=0,msg=\"\"},news={}}]]) --<APP_INFO,Global,1796747265>\n" +
                "select(2, ...).LoadData(\"AUCTIONDB_NON_COMMODITY_DATA\",\"Normal-Horde\",[[return {downloadTime=1796746705,fields={\"itemString\",\"minBuyout\",\"numAuctions\",\"marketValueRecent\"},data={{15510,D4,26,HN},{\"i:285282::i1\",1,2,3},{25,9LC,Q,9LU}}]]) --<AUCTIONDB_NON_COMMODITY_DATA,Normal-Horde,1796746705>\n";
            var r = Core.AppDataParser.ParseContent(fixture);
            _out.WriteLine($"Datasets: {r.Datasets.Count}, skipped: {r.SkippedRowCount}");
            foreach (var d in r.Datasets)
                _out.WriteLine($"  tag='{d.Tag}' scope='{d.Scope}' time={d.DownloadTime} rows={d.Rows.Count} fields=[{string.Join(",", d.Fields)}]");
            Assert.True(true);
        }
    }
}
