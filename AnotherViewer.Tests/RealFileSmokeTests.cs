using System.Linq;
using Xunit;

namespace AnotherViewer.Tests
{
    /// <summary>Plan step 4: parse the real AppData.lua if this machine has one. Read-only.</summary>
    public class RealFileSmokeTests
    {
        [Fact]
        public void RealFile_ParsesAndMergesWithoutErrors()
        {
            var path = Core.PathLocator.FindAppDataFile();
            if (path == null) return; // no WoW install on this machine

            var result = Core.AppDataParser.ParseFile(path);
            Assert.NotEmpty(result.Datasets);

            var rows = new Core.ItemTableBuilder().BuildItemTable(result.Datasets);
            Assert.NotEmpty(rows);
            Assert.DoesNotContain(rows, r => r.ItemKey == "APP_INFO");
            // Region data must attach to realm rows rather than create its own scope
            Assert.DoesNotContain(rows, r => r.Scope.StartsWith("Forever-"));
            Assert.Contains(rows, r => r.MinBuyout.HasValue && r.RegionMarketValue.HasValue);
        }
    }
}
