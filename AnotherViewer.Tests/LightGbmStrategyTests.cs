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
    }
}
