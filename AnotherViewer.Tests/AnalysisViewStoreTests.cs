using System.Linq;
using System.Text.Json;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class AnalysisViewStoreTests
    {
        private static AnalysisView View(string name, int? cls = null, params string[] hidden) =>
            new(name, 12, 2.5, false, true, cls, "SoldPerDay", true, hidden);

        [Fact]
        public void Settings_FromAnOldFileWithoutViewFields_HasNoViews()
        {
            var settings = JsonSerializer.Deserialize<Settings>("{\"TsmAppDataPath\":\"x\"}")!;
            Assert.Equal("x", settings.TsmAppDataPath);
            Assert.Empty(settings.AnalysisViews);
            Assert.Equal(string.Empty, settings.LastAnalysisView);

            var state = new SettingsAnalysisViewStore(settings, () => { }).Load();
            Assert.Empty(state.UserViews);
            Assert.Null(state.LastView);
        }

        [Fact]
        public void RoundTrip_KeepsUserViewsAndLastView()
        {
            var settings = new Settings();
            int saved = 0;
            var store = new SettingsAnalysisViewStore(settings, () => saved++);
            store.Save(new AnalysisViewState(new[] { View("One", null, "Flags", "Trend"), View("Two", 3) }, "Two"));
            Assert.Equal(1, saved);

            var reloaded = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
            var state = new SettingsAnalysisViewStore(reloaded, () => { }).Load();

            Assert.Equal("Two", state.LastView);
            Assert.Equal(2, state.UserViews.Count);
            Assert.True(View("One", null, "Flags", "Trend").SameSetup(state.UserViews[0]));
            Assert.Equal("One", state.UserViews[0].Name);
            Assert.Equal(3, state.UserViews[1].ClassId);
        }

        [Fact]
        public void Load_SkipsBadEntriesAlone()
        {
            const string json = """
            {
              "TsmAppDataPath": "keep-me",
              "ToastsEnabled": false,
              "LastAnalysisView": "Good",
              "AnalysisViews": [
                {"Name":"Good","MinSoldPerDay":7,"MinMarketGold":1,"OnlyProfitable":true,"HideFlagged":true,"ClassId":null,"SortPath":"FlipProfit","SortDescending":true,"HiddenColumns":["Flags"]},
                null,
                "a string",
                {"Name":42,"MinSoldPerDay":"lots"},
                {"Name":"default","MinSoldPerDay":1,"MinMarketGold":1,"OnlyProfitable":true,"HideFlagged":true,"ClassId":null,"SortPath":"FlipProfit","SortDescending":true,"HiddenColumns":[]},
                {"Name":"GOOD","MinSoldPerDay":99,"MinMarketGold":1,"OnlyProfitable":true,"HideFlagged":true,"ClassId":null,"SortPath":"FlipProfit","SortDescending":true,"HiddenColumns":[]},
                {"Name":"Odd","MinSoldPerDay":1,"MinMarketGold":1,"OnlyProfitable":true,"HideFlagged":true,"ClassId":null,"SortPath":"Nope","SortDescending":false,"HiddenColumns":["Nope","Trend"]}
              ]
            }
            """;
            var settings = JsonSerializer.Deserialize<Settings>(json)!;
            Assert.Equal("keep-me", settings.TsmAppDataPath);   // one bad entry did not reset the file
            Assert.False(settings.ToastsEnabled);

            var state = new SettingsAnalysisViewStore(settings, () => { }).Load();

            Assert.Equal(new[] { "Good", "Odd" }, state.UserViews.Select(v => v.Name));
            Assert.Equal(7, state.UserViews[0].MinSoldPerDay);
            Assert.Equal("FlipProfit", state.UserViews[1].SortPath);
            Assert.Equal(new[] { "Trend" }, state.UserViews[1].HiddenColumns);
            Assert.Equal("Good", state.LastView);
        }

        [Theory]
        [InlineData("{\"TsmAppDataPath\":\"x\",\"AnalysisViews\":{}}")]
        [InlineData("{\"TsmAppDataPath\":\"x\",\"AnalysisViews\":\"nope\"}")]
        [InlineData("{\"TsmAppDataPath\":\"x\",\"AnalysisViews\":5,\"LastAnalysisView\":5}")]
        [InlineData("{\"TsmAppDataPath\":\"x\",\"LastAnalysisView\":{\"a\":[1,2]}}")]
        [InlineData("{\"TsmAppDataPath\":\"x\",\"LastAnalysisView\":null,\"AnalysisViews\":null}")]
        public void WrongTypesInTheNewFields_NeverResetTheOtherSettings(string json)
        {
            var settings = JsonSerializer.Deserialize<Settings>(json)!;
            Assert.Equal("x", settings.TsmAppDataPath);
            var state = new SettingsAnalysisViewStore(settings, () => { }).Load();
            Assert.Empty(state.UserViews);
            Assert.Null(state.LastView);
        }

        [Fact]
        public void Load_BlankLastView_IsNull()
        {
            var settings = new Settings { LastAnalysisView = "   " };
            Assert.Null(new SettingsAnalysisViewStore(settings, () => { }).Load().LastView);
        }

        [Fact]
        public void Save_NullLastView_StoresAnEmptyString()
        {
            var settings = new Settings { LastAnalysisView = "Old" };
            new SettingsAnalysisViewStore(settings, () => { }).Save(new AnalysisViewState(System.Array.Empty<AnalysisView>(), null));
            Assert.Equal(string.Empty, settings.LastAnalysisView);
        }

        [Fact]
        public void MemoryStore_RoundTrips_AndCountsSaves()
        {
            var store = new MemoryAnalysisViewStore();
            Assert.Empty(store.Load().UserViews);
            store.Save(new AnalysisViewState(new[] { View("A") }, "A"));
            Assert.Equal(1, store.SaveCalls);
            Assert.Equal("A", store.Load().LastView);
            Assert.Single(store.Load().UserViews);
        }
    }
}
