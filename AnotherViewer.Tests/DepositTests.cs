using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.Training;

namespace AnotherViewer.Tests
{
    public class DepositTests
    {
        [Theory]
        [InlineData(1000L, 200L)]
        [InlineData(7L, 1L)]
        [InlineData(0L, 0L)]
        public void ForUnit_IsAShareOfVendorValue(long vendor, long expected) =>
            Assert.Equal(expected, AuctionDeposit.ForUnit(vendor));

        [Fact]
        public void ForUnit_IsZeroWithoutVendorValue() => Assert.Equal(0, AuctionDeposit.ForUnit(null));

        [Theory]
        [InlineData(200L, 0.5, 100.0)]
        [InlineData(200L, 1.0, 0.0)]
        [InlineData(200L, null, 200.0)]      // unknown sale rate: the whole deposit counts
        [InlineData(200L, 3.0, 0.0)]         // clamped
        [InlineData(0L, 0.2, 0.0)]
        public void ExpectedLoss_ScalesWithTheChanceOfNotSelling(long deposit, double? saleRate, double expected) =>
            Assert.Equal(expected, AuctionDeposit.ExpectedLoss(deposit, saleRate), 9);

        private static ItemRow Item(long? vendor, long? salePercent)
        {
            var row = new ItemRow("1", new Dictionary<string, long?>
            {
                ["minBuyout"] = 50000, ["marketValue"] = 100000, ["regionSoldPerDay"] = 50000, ["numAuctions"] = 20,
                ["regionSalePercent"] = salePercent
            }) { Scope = "Realm-A" };
            if (vendor != null) row.Meta = new ItemMeta(1, 15, 0, vendor.Value);
            return row;
        }

        [Fact]
        public void Analyze_ChargesOnlyTheDepositLostOnUnsoldStock()
        {
            var a = AnalysisEngine.Analyze(Item(vendor: 1000, salePercent: 500), null);   // 50% sale rate
            Assert.Equal(45000, a.FlipProfit);
            Assert.Equal(200, a.Deposit);
            Assert.Equal(44900, a.ProfitAfterDeposit);
        }

        [Fact]
        public void Analyze_WithoutASaleRate_ChargesTheWholeDeposit()
        {
            var a = AnalysisEngine.Analyze(Item(vendor: 1000, salePercent: null), null);
            Assert.Equal(44800, a.ProfitAfterDeposit);
        }

        [Fact]
        public void Analyze_WithoutVendorValue_HasNoDepositAndKeepsFlipProfit()
        {
            var a = AnalysisEngine.Analyze(Item(vendor: null, salePercent: 500), null);
            Assert.Null(a.Deposit);
            Assert.Equal(a.FlipProfit, a.ProfitAfterDeposit);
        }

        private sealed class ByScore : IStrategy
        {
            public string Name => "score";
            public void Fit(IReadOnlyList<TrainingExample> train) { }
            public double? Score(TrainingExample e) => e.Feature(TrainingFeatures.DealMarket);
        }

        private static List<TrainingExample> Rows()
        {
            const long t0 = 1_700_000_000, hour = 3600;
            var list = new List<TrainingExample>();
            for (int h = 0; h < 100; h++)
                for (int k = 0; k < 4; k++)
                {
                    var f = new double[TrainingFeatures.Count];
                    Array.Fill(f, double.NaN);
                    f[TrainingFeatures.DealMarket] = k;
                    list.Add(new TrainingExample(t0 + h * hour, "i:" + k, 10000, f, k == 3 ? 0.30 : -0.05));
                }
            return list;
        }

        private static readonly BacktestOptions Loose = new(TopK: 1, MinSoldPerDay: 0, MinAuctions: 0, MinBuyoutCopper: 0);

        [Fact]
        public void Backtest_SubtractsTheExpectedDepositFromThePicks()
        {
            // The winner (i:3) has a 1000 copper vendor value: deposit 200 on a 10000 buy, sale rate unknown -> 2%
            var report = BacktestRunner.Run(Rows(), new[] { new ByScore() }, Loose, key => key == "i:3" ? 1000 : null);
            Assert.Equal(0.30, report.Strategies[0].MeanReturn, 9);
            Assert.Equal(0.28, report.Strategies[0].MeanAfterDeposit, 9);
        }

        [Fact]
        public void Backtest_WithoutVendorData_ReportsNoDepositFigure()
        {
            var report = BacktestRunner.Run(Rows(), new[] { new ByScore() }, Loose);
            Assert.True(double.IsNaN(report.Strategies[0].MeanAfterDeposit));
        }
    }
}
