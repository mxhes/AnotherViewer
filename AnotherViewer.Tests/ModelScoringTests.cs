using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.Training;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class ModelScoringTests : IDisposable
    {
        private const long T0 = 1_800_000_000;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), $"TsmModel_{Guid.NewGuid():N}");
        private readonly string _db;
        private readonly string _modelPath;
        private readonly HistoryStore _store;

        public ModelScoringTests()
        {
            Directory.CreateDirectory(_dir);
            _db = Path.Combine(_dir, "h.db");
            _modelPath = Path.Combine(_dir, "model.json");
            _store = new HistoryStore(_db);
        }

        public void Dispose()
        {
            _store.Dispose();
            SQLiteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch { }
        }

        /// <summary>Deal above 30% scores +20%, otherwise -5%.</summary>
        private static TreeModel DealModel() => new()
        {
            FeatureNames = TrainingFeatures.Names.ToArray(),
            HorizonHours = 24,
            TrainedUtc = new DateTime(2027, 1, 5, 0, 0, 0, DateTimeKind.Utc),
            TrainedRows = 1234,
            MinAuctions = 3,
            Trees =
            {
                new TreeModel.Tree
                {
                    Feature = new[] { TrainingFeatures.DealMarket }, Threshold = new[] { 0.3f },
                    Left = new[] { ~0 }, Right = new[] { ~1 }, Leaf = new[] { -0.05, 0.20 },
                }
            }
        };

        /// <summary>Hourly history for two items; i:1 is a 50% deal, i:2 a 10% deal with only one auction.</summary>
        private void SeedHistory(int hours = 30)
        {
            var sets = new List<Dataset>();
            for (int h = 0; h < hours; h++)
                sets.Add(new Dataset("AUCTIONDB_NON_COMMODITY_DATA", "Realm-A", T0 + h * 3600L,
                    new[] { "minBuyout", "marketValue", "numAuctions" },
                    new List<DatasetRow>
                    {
                        new("i:1", new long[] { 10000, 20000, 10 }),
                        new("i:2", new long[] { 18000, 20000, 1 }),
                    }));
            _store.InsertDatasetValues(sets);
        }

        private static ItemRow Row(string key, long buyout, long market, long auctions) =>
            new(key, new Dictionary<string, long?> { ["minBuyout"] = buyout, ["marketValue"] = market, ["numAuctions"] = auctions });

        [Fact]
        public void ScoreLatest_ScoresCoveredItemsOnly()
        {
            SeedHistory();
            var scores = ModelScorer.ScoreLatest(_store, "Realm-A", null, DealModel());
            Assert.Equal(0.20, scores["i:1"], 9);
            Assert.DoesNotContain("i:2", scores.Keys);   // one auction: outside what the model was trained on
        }

        [Fact]
        public void ScoreLatest_WithoutHistory_IsEmpty()
        {
            Assert.Empty(ModelScorer.ScoreLatest(_store, "Realm-A", null, DealModel()));
        }

        [Fact]
        public async Task ViewModel_ShowsModelScores_WhenAModelFileExists()
        {
            SeedHistory();
            DealModel().Save(_modelPath);
            var vm = new AnalysisViewModel(_store, modelPath: _modelPath) { OnlyProfitable = false, MinSoldPerDay = 0, MinMarketGold = 0, HideFlagged = false };
            int columnEvents = 0;
            vm.ColumnsChanged += (_, _) => columnEvents++;

            await vm.UpdateAsync(new[] { Row("i:1", 10000, 20000, 10), Row("i:2", 18000, 20000, 1) }, "Realm-A");

            Assert.True(vm.HasModel);
            Assert.Contains("24h", vm.ModelInfo);
            Assert.Equal(0.20, vm.Rows.Single(r => r.ItemKey == "i:1").ModelReturn!.Value, 9);
            Assert.Equal(20.0, vm.Rows.Single(r => r.ItemKey == "i:1").ModelReturnPercent!.Value, 9);
            Assert.Null(vm.Rows.Single(r => r.ItemKey == "i:2").ModelReturn);
            Assert.True(columnEvents > 0);   // the grid is told to show the column
            Assert.True(vm.SortBy("ModelReturn"));
        }

        [Fact]
        public async Task ViewModel_WithoutAModelFile_ShowsNothingAndSaysNothing()
        {
            SeedHistory();
            var vm = new AnalysisViewModel(_store, modelPath: _modelPath) { OnlyProfitable = false, MinSoldPerDay = 0, MinMarketGold = 0, HideFlagged = false };
            await vm.UpdateAsync(new[] { Row("i:1", 10000, 20000, 10) }, "Realm-A");
            Assert.False(vm.HasModel);
            Assert.Equal(string.Empty, vm.ModelInfo);
            Assert.All(vm.Rows, r => Assert.Null(r.ModelReturn));
        }

        [Fact]
        public async Task ViewModel_WithADamagedModelFile_ExplainsAndKeepsWorking()
        {
            SeedHistory();
            File.WriteAllText(_modelPath, "{ broken");
            var vm = new AnalysisViewModel(_store, modelPath: _modelPath) { OnlyProfitable = false, MinSoldPerDay = 0, MinMarketGold = 0, HideFlagged = false };
            await vm.UpdateAsync(new[] { Row("i:1", 10000, 20000, 10) }, "Realm-A");
            Assert.False(vm.HasModel);
            Assert.Contains("not used", vm.ModelInfo);
            Assert.Single(vm.Rows);
        }

        [Fact]
        public async Task ViewModel_PicksUpANewModelFileOnTheNextUpdate()
        {
            SeedHistory();
            var vm = new AnalysisViewModel(_store, modelPath: _modelPath) { OnlyProfitable = false, MinSoldPerDay = 0, MinMarketGold = 0, HideFlagged = false };
            var items = new[] { Row("i:1", 10000, 20000, 10) };
            await vm.UpdateAsync(items, "Realm-A");
            Assert.False(vm.HasModel);

            DealModel().Save(_modelPath);
            await vm.UpdateAsync(items, "Realm-A");
            Assert.True(vm.HasModel);

            var retrained = DealModel();
            retrained.Trees[0].Leaf = new[] { -0.05, 0.50 };
            retrained.Save(_modelPath);
            File.SetLastWriteTimeUtc(_modelPath, DateTime.UtcNow.AddMinutes(1));
            await vm.UpdateAsync(items, "Realm-A");
            Assert.Equal(0.50, vm.Rows.Single().ModelReturn!.Value, 9);
        }
    }
}
