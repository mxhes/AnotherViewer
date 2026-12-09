using System;
using Xunit;
using Xunit.Abstractions;

namespace TsmViewer.Tests
{
    public class DbgTests2
    {
        private readonly ITestOutputHelper _out;
        public DbgTests2(ITestOutputHelper output) { _out = output; }

        [Fact]
        public void Dump2()
        {
            var line2 = "select(2, ...).LoadData(\"AUCTIONDB_NON_COMMODITY_DATA\",\"Normal-Horde\",[[return {downloadTime=1796746705,fields={\"itemString\",\"minBuyout\"},data={{15510,D4}}]]) --<x>\n";
            _out.WriteLine("LINE2: " + line2.Substring(0, 80));
            var r = Core.AppDataParser.ParseContent(line2);
            _out.WriteLine($"single-line datasets: {r.Datasets.Count}");
            foreach (var d in r.Datasets) _out.WriteLine($"  tag='{d.Tag}' rows={d.Rows.Count}");

            var two = line2 + line2;
            var r2 = Core.AppDataParser.ParseContent(two);
            _out.WriteLine($"two-line datasets: {r2.Datasets.Count}");
            Assert.True(true);
        }
    }
}
