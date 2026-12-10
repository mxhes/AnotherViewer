using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class AnalysisViewsTests
    {
        private static AnalysisView View(string name, params string[] hidden) =>
            new(name, 10, 1, true, true, null, "FlipProfit", true, hidden);

        [Fact]
        public void BuiltIn_ContainsDefaultQuickFlipsHighVolumeAndDips_InThatOrder()
        {
            Assert.Equal(new[] { "Default", "Quick flips", "High volume", "Dips", "Vendor flips", "Disenchant flips" }, AnalysisViews.BuiltIn.Select(v => v.Name));
            var d = AnalysisViews.Default;
            Assert.Same(AnalysisViews.BuiltIn[0], d);
            Assert.Equal("FlipProfit", d.SortPath);
            Assert.True(d.SortDescending);
            Assert.Equal(10, d.MinSoldPerDay);
            Assert.Equal(1, d.MinMarketGold);
            Assert.True(d.OnlyProfitable);
            Assert.True(d.HideFlagged);
            Assert.Empty(d.HiddenColumns);
        }

        [Fact]
        public void BuiltIn_AllValid()
        {
            foreach (var view in AnalysisViews.BuiltIn)
            {
                var clean = AnalysisViews.Sanitize(view);
                Assert.NotNull(clean);
                Assert.True(view.SameSetup(clean!), view.Name);
            }
        }

        [Fact]
        public void Dips_SortsZScoreAscending()
        {
            var dips = AnalysisViews.BuiltIn.Single(v => v.Name == "Dips");
            Assert.Equal("ZScore", dips.SortPath);
            Assert.False(dips.SortDescending);
        }

        [Fact]
        public void SameSetup_IgnoresNameAndHiddenOrder()
        {
            var a = View("A", "Flags", "Trend");
            var b = View("B", "Trend", "Flags");
            Assert.True(a.SameSetup(b));
            Assert.False(a.SameSetup(a with { MinSoldPerDay = 11 }));
            Assert.False(a.SameSetup(a with { HiddenColumns = new[] { "Flags" } }));
            Assert.False(a.SameSetup(a with { ClassId = 2 }));
        }

        [Fact]
        public void ValidateName_Trims_AndRejectsEmptyTooLongAndBuiltInsIgnoringCase()
        {
            var none = new List<AnalysisView>();
            Assert.False(AnalysisViews.ValidateName("  Quick FLIPS ", none, out _, out var err1));
            Assert.NotNull(err1);
            Assert.False(AnalysisViews.ValidateName("   ", none, out _, out _));
            Assert.False(AnalysisViews.ValidateName(null, none, out _, out _));
            Assert.False(AnalysisViews.ValidateName(new string('x', 41), none, out _, out _));
            Assert.True(AnalysisViews.ValidateName(new string('x', 40), none, out _, out _));
            Assert.True(AnalysisViews.ValidateName("  Mine ", none, out var cleaned, out var err2));
            Assert.Equal("Mine", cleaned);
            Assert.Null(err2);
        }

        [Fact]
        public void ValidateName_AllowsAnExistingUserNameSoTheCallerCanOfferOverwrite()
        {
            Assert.True(AnalysisViews.ValidateName("mine", new[] { View("Mine") }, out var cleaned, out _));
            Assert.Equal("mine", cleaned);
        }

        [Fact]
        public void Sanitize_DropsUnknownColumns_FallsBackOnUnknownSort_ClampsNegatives()
        {
            var dirty = new AnalysisView("Odd", -5, -1, false, false, null, "Gone", false, new[] { "Nope", "Flags", "Name", "Flags" });
            var clean = AnalysisViews.Sanitize(dirty)!;
            Assert.Equal(new[] { "Flags" }, clean.HiddenColumns);
            Assert.Equal("FlipProfit", clean.SortPath);
            Assert.True(clean.SortDescending);
            Assert.Equal(0, clean.MinSoldPerDay);
            Assert.Equal(0, clean.MinMarketGold);
        }

        [Fact]
        public void Sanitize_KeepsNameAndItemKeySortPaths_ButNotFlags()
        {
            Assert.Equal("Name", AnalysisViews.Sanitize(View("N") with { SortPath = "Name" })!.SortPath);
            Assert.Equal("ItemKey", AnalysisViews.Sanitize(View("K") with { SortPath = "ItemKey" })!.SortPath);
            Assert.Equal("FlipProfit", AnalysisViews.Sanitize(View("F") with { SortPath = "Flags" })!.SortPath);
        }

        [Fact]
        public void Sanitize_NullOrBadName_ReturnsNull()
        {
            Assert.Null(AnalysisViews.Sanitize(null));
            Assert.Null(AnalysisViews.Sanitize(View("   ")));
            Assert.Null(AnalysisViews.Sanitize(View(new string('x', 41))));
            Assert.Equal("Trimmed", AnalysisViews.Sanitize(View("  Trimmed "))!.Name);
        }

        [Fact]
        public void SanitizeAll_DropsNullsDuplicatesAndBuiltInNames_KeepingTheFirst()
        {
            var result = AnalysisViews.SanitizeAll(new AnalysisView?[]
            {
                View("Mine") with { MinSoldPerDay = 1 }, null, View("MINE") with { MinSoldPerDay = 2 },
                View("default"), View("Other")
            });
            Assert.Equal(new[] { "Mine", "Other" }, result.Select(v => v.Name));
            Assert.Equal(1, result[0].MinSoldPerDay);
        }

        [Fact]
        public void ColumnCatalog_MatchesTheGrid_AndExcludesName()
        {
            Assert.Equal(22, AnalysisColumns.All.Count);
            Assert.DoesNotContain(AnalysisColumns.All, c => c.Id == "Name");
            Assert.True(AnalysisColumns.IsKnown("Flags"));
            Assert.False(AnalysisColumns.IsKnown("Name"));
            Assert.Equal("Profit/day", AnalysisColumns.All.Single(c => c.Id == "ProfitPerDay").Header);
        }

        [Fact]
        public void IdForHeader_MapsEveryCatalogHeader_AndNotName()
        {
            foreach (var column in AnalysisColumns.All)
                Assert.Equal(column.Id, AnalysisColumns.IdForHeader(column.Header));
            Assert.Equal("Flags", AnalysisColumns.IdForHeader("Flags"));   // the grid's Flags column has no sort path of its own
            Assert.Null(AnalysisColumns.IdForHeader("Name"));
            Assert.Null(AnalysisColumns.IdForHeader(null));
            Assert.Null(AnalysisColumns.IdForHeader("Something else"));
        }

        [Fact]
        public void TheAnalysisGridInXaml_HasExactlyTheCatalogColumnsPlusName()
        {
            var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
            while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "AnotherViewer.sln")))
                dir = dir.Parent;
            Assert.NotNull(dir);

            var doc = System.Xml.Linq.XDocument.Load(System.IO.Path.Combine(dir!.FullName, "AnotherViewer.App", "MainWindow.xaml"));
            System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var grid = doc.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "AnalysisGrid");
            var headers = grid.Descendants().Where(e => e.Name.LocalName.EndsWith("Column")).Select(e => (string?)e.Attribute("Header")).ToList();

            Assert.Equal(new[] { "Name" }.Concat(AnalysisColumns.All.Select(c => c.Header)), headers);
        }
    }
}
