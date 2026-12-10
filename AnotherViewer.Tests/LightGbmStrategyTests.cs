using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnotherViewer.Core.Training;
using AnotherViewer.Research;

namespace AnotherViewer.Tests
{
    public class LightGbmStrategyTests
    {
        private const long T0 = 1_800_000_000;
        private static readonly BacktestOptions Options =
            new(TopK: 5, TestFraction: 0.3, EmbargoHours: 6, MinSoldPerDay: 1, MinAuctions: 3, MinBuyoutCopper: 0);

        /// <summary>Items with a deal above 25% return +30%, the rest -5%; everything else about them is identical noise.</summary>
        private static List<TrainingExample> Synthetic(int snapshots, int itemsPerSnapshot, int seed = 7)
        {
            var rng = new Random(seed);
            var list = new List<TrainingExample>();
            for (int s = 0; s < snapshots; s++)
                for (int k = 0; k < itemsPerSnapshot; k++)
                {
                    var f = new double[TrainingFeatures.Count];
                    Array.Fill(f, double.NaN);
                    double deal = rng.NextDouble() * 0.5;
                    f[TrainingFeatures.DealMarket] = deal;
                    f[TrainingFeatures.Z24h] = rng.NextDouble() * 4 - 2;   // pure noise
                    f[TrainingFeatures.SoldPerDay] = 5;
                    f[TrainingFeatures.NumAuctions] = 10;
                    list.Add(new TrainingExample(T0 + s * 3600L, "i:" + k, 10000, f, deal > 0.25 ? 0.30 : -0.05));
                }
            return list;
        }

        [Fact]
        public void LearnsTheFeatureThatPredictsTheOutcome()
        {
            var gbm = new LightGbmStrategy(Options);
            var report = BacktestRunner.Run(Synthetic(60, 60), new IStrategy[] { gbm }, Options);

            Assert.True(gbm.TrainedRows > 0);
            Assert.Equal(TrainingFeatures.Names[TrainingFeatures.DealMarket], gbm.Importances[0].feature);
            Assert.True(report.Strategies[0].MeanReturn > 0.29, $"mean return was {report.Strategies[0].MeanReturn}");
            Assert.True(report.Strategies[0].MeanLift > 0.1);
        }

        [Fact]
        public void IsDeterministic()
        {
            var data = Synthetic(40, 50);
            double Run() => BacktestRunner.Run(data, new IStrategy[] { new LightGbmStrategy(Options) }, Options).Strategies[0].MeanReturn;
            Assert.Equal(Run(), Run());
        }

        [Fact]
        public void WithTooLittleData_ScoresNothingInsteadOfGuessing()
        {
            var gbm = new LightGbmStrategy(Options);
            var data = Synthetic(3, 20);
            gbm.Fit(data);
            Assert.Equal(0, gbm.TrainedRows);
            Assert.Null(gbm.Score(data[0]));
        }

        [Fact]
        public void IgnoresIneligibleRows()
        {
            var gbm = new LightGbmStrategy(Options);
            var data = Synthetic(60, 60);
            gbm.Fit(data);
            var illiquid = data[0] with { Features = (double[])data[0].Features.Clone() };
            illiquid.Features[TrainingFeatures.SoldPerDay] = 0.1;
            Assert.Null(gbm.Score(illiquid));
            Assert.NotNull(gbm.Score(data[0]));
        }

        private static List<TrainingExample> WithMissingValues(List<TrainingExample> data)
        {
            // Every 4th row has no z-score, every 5th no deal: the export must treat unknowns like the trained model does
            for (int i = 0; i < data.Count; i++)
            {
                if (i % 4 == 0) data[i].Features[TrainingFeatures.Z24h] = double.NaN;
                if (i % 5 == 0) data[i].Features[TrainingFeatures.DealMarket] = double.NaN;
            }
            return data;
        }

        [Fact]
        public void ExportedModel_PredictsLikeTheTrainedOne_AndSurvivesSaveLoad()
        {
            var data = WithMissingValues(Synthetic(60, 60));
            var gbm = new LightGbmStrategy(Options);
            gbm.Fit(data);
            var model = gbm.ExportModel(horizonHours: 6, trainedSnapshots: 60)!;
            Assert.NotEmpty(model.Trees);

            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"model_{Guid.NewGuid():N}.json");
            try
            {
                model.Save(path);
                var loaded = TreeModel.TryLoad(path, out var problem);
                Assert.Null(problem);
                Assert.NotNull(loaded);
                Assert.Equal(6, loaded!.HorizonHours);

                foreach (var e in data.Take(400))
                {
                    double direct = gbm.PredictDirect(e)!.Value;
                    Assert.Equal(direct, loaded.Predict(e.Features), 4);
                }
            }
            finally { System.IO.File.Delete(path); }
        }

        [Fact]
        public void TryLoad_ExplainsWhyAFileIsRejected()
        {
            var dir = System.IO.Path.GetTempPath();
            Assert.Null(TreeModel.TryLoad(System.IO.Path.Combine(dir, "nope-" + Guid.NewGuid() + ".json"), out var missing));
            Assert.Contains("no model", missing);

            var bad = System.IO.Path.Combine(dir, $"bad_{Guid.NewGuid():N}.json");
            try
            {
                System.IO.File.WriteAllText(bad, "{ not json");
                Assert.Null(TreeModel.TryLoad(bad, out var broken));
                Assert.NotNull(broken);

                new TreeModel { FeatureNames = new[] { "other" } }.Save(bad);
                Assert.Null(TreeModel.TryLoad(bad, out var different));
                Assert.Contains("different feature set", different);
            }
            finally { System.IO.File.Delete(bad); }
        }

        [Fact]
        public void Covers_MatchesTheTrainingFilter()
        {
            var model = new TreeModel { MinSoldPerDay = 1, MinAuctions = 3, MinBuyoutCopper = 5000 };
            var ok = Synthetic(1, 1)[0];
            Assert.True(model.Covers(ok));
            var thin = ok with { Features = (double[])ok.Features.Clone() };
            thin.Features[TrainingFeatures.NumAuctions] = 1;
            Assert.False(model.Covers(thin));
            Assert.False(model.Covers(ok with { BuyoutCopper = 100 }));
        }
    }
}
