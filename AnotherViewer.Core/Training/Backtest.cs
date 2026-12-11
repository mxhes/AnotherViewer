using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using AnotherViewer.Core.Analysis;

namespace AnotherViewer.Core.Training
{
    /// <summary>A way of ranking candidate flips. Trainable models implement <see cref="Fit"/>; simple rules ignore it.</summary>
    public interface IStrategy
    {
        string Name { get; }
        /// <summary>Learns from rows that end before the test period starts (rows without a label are not passed).</summary>
        void Fit(IReadOnlyList<TrainingExample> train);
        /// <summary>Higher is better; null means "not a candidate".</summary>
        double? Score(TrainingExample example);
    }

    /// <summary>A rule that needs no training: scores by one feature or a formula over the features.</summary>
    public sealed class RuleStrategy : IStrategy
    {
        private readonly Func<TrainingExample, double?> _score;
        public RuleStrategy(string name, Func<TrainingExample, double?> score) { Name = name; _score = score; }
        public string Name { get; }
        public void Fit(IReadOnlyList<TrainingExample> train) { }
        public double? Score(TrainingExample example) => _score(example);

        private static double? Finite(double v) => double.IsNaN(v) || double.IsInfinity(v) ? null : v;

        /// <summary>The reference rules a trained model has to beat.</summary>
        public static IReadOnlyList<IStrategy> Baselines(int seed = 12345)
        {
            var rng = new Random(seed);
            return new IStrategy[]
            {
                new RuleStrategy("deal% (market value)", e => Finite(e.Feature(TrainingFeatures.DealMarket))),
                new RuleStrategy("flip profit/day", e => Finite(e.Feature(TrainingFeatures.FlipProfitPerDay))),
                new RuleStrategy("mean reversion (-z24h)", e => Finite(-e.Feature(TrainingFeatures.Z24h))),
                new RuleStrategy("random", _ => rng.NextDouble()),
            };
        }
    }

    /// <summary>
    /// Backtest settings.
    /// </summary>
    /// <param name="TopK">How many items are "bought" at each anchor.</param>
    /// <param name="TestFraction">Share of the anchors, latest first, held out for testing.</param>
    /// <param name="EmbargoHours">
    /// Gap between the last training anchor and the first test anchor. Must be at least the label horizon, otherwise
    /// a training label would already contain prices from the test period.
    /// </param>
    /// <param name="MinSoldPerDay">Candidates must sell at least this many per day region-wide.</param>
    /// <param name="MinAuctions">Candidates must have at least this many auctions (thin markets are not flippable).</param>
    /// <param name="MinBuyoutCopper">Candidates must cost at least this much (cheap items give silly percentages).</param>
    /// <param name="ReturnCap">Realized returns are capped here so one mispriced listing cannot make a strategy look great.</param>
    public sealed record BacktestOptions(
        int TopK = 20, double TestFraction = 0.3, int EmbargoHours = 24,
        double MinSoldPerDay = 1.0, int MinAuctions = 3, long MinBuyoutCopper = 5000, double ReturnCap = 2.0);

    public sealed record StrategyResult(
        string Name, int Anchors, int Picks, double MeanReturn, double MedianReturn, double HitRate,
        double Over10PercentRate, double MeanLift, double StdError, double MeanAfterDeposit = double.NaN);

    public sealed record BacktestReport(
        int TrainAnchors, int TestAnchors, int TrainRows, int TestRows, int UnlabeledTestRows,
        StrategyResult Universe, IReadOnlyList<StrategyResult> Strategies, BacktestOptions Options)
    {
        public string ToText()
        {
            var sb = new StringBuilder();
            var ci = CultureInfo.InvariantCulture;
            sb.AppendLine(string.Create(ci, $"Train: {TrainRows} rows over {TrainAnchors} snapshots | Test: {TestRows} rows over {TestAnchors} snapshots ({UnlabeledTestRows} without an outcome, excluded)"));
            sb.AppendLine(string.Create(ci, $"Each snapshot: buy the top {Options.TopK} by score among items with >= {Options.MinSoldPerDay:0.#} sold/day, >= {Options.MinAuctions} auctions, >= {Options.MinBuyoutCopper / 10000.0:0.##}g price."));
            sb.AppendLine(string.Create(ci, $"Return = sell price after the 5% cut / buy price - 1, capped at +{Options.ReturnCap * 100:0}%. 'lift' = mean return minus the average candidate's."));
            sb.AppendLine("'after dep.' = mean return minus the expected lost deposit (20% of vendor value x chance the item does not sell; n/a without item data).");
            sb.AppendLine();
            sb.AppendLine(string.Create(ci, $"{"strategy",-28}{"picks",7}{"mean",9}{"median",9}{"win%",7}{">10%",7}{"lift",9}{"+-se",8}{"after dep.",12}"));
            foreach (var r in new[] { Universe }.Concat(Strategies))
                sb.AppendLine(string.Create(ci, $"{r.Name,-28}{r.Picks,7}{Pct(r.MeanReturn),9}{Pct(r.MedianReturn),9}{Pct0(r.HitRate),7}{Pct0(r.Over10PercentRate),7}{Pct(r.MeanLift),9}{Pct(r.StdError),8}{Pct(r.MeanAfterDeposit),12}"));
            sb.AppendLine();
            sb.AppendLine("Caution: snapshots are hours apart and their outcomes overlap, so 'se' is optimistic. A lift is only believable");
            sb.AppendLine("once the test period spans many days and the strategy beats the baselines in most of them.");
            return sb.ToString();

            string Pct0(double v) => double.IsNaN(v) ? "n/a" : (v * 100).ToString("0", ci) + "%";
            string Pct(double v) => double.IsNaN(v) ? "n/a" : (v * 100).ToString("0.0", ci) + "%";
        }
    }

    public static class BacktestRunner
    {
        /// <summary>
        /// Splits by time (latest anchors are the test set, with an embargo), fits each strategy on the earlier part,
        /// and scores the picks it would have made at every test anchor.
        /// </summary>
        public static BacktestReport Run(IReadOnlyList<TrainingExample> examples, IReadOnlyList<IStrategy> strategies, BacktestOptions options,
            Func<string, long?>? vendorPrice = null)
        {
            if (options.TopK < 1 || options.TestFraction <= 0 || options.TestFraction >= 1)
                throw new ArgumentException("TopK must be >= 1 and TestFraction between 0 and 1", nameof(options));

            // Only anchors whose outcome is known count: the newest snapshots have no future yet and must not become an empty test set
            var anchors = examples.Where(e => e.HasLabel).Select(e => e.Time).Distinct().OrderBy(t => t).ToList();
            if (anchors.Count == 0)
                throw new InvalidOperationException("No rows with a known outcome to backtest: the history is shorter than the horizon");
            long lastAnchor = anchors[^1];

            int testCount = Math.Max(1, (int)Math.Round(anchors.Count * options.TestFraction));
            long testStart = anchors[Math.Max(0, anchors.Count - testCount)];
            long trainEnd = testStart - options.EmbargoHours * 3600L;

            var train = examples.Where(e => e.Time <= trainEnd && e.HasLabel).ToList();
            var test = examples.Where(e => e.Time >= testStart && e.Time <= lastAnchor).ToList();
            var testLabeled = test.Where(e => e.HasLabel).ToList();

            var byAnchor = testLabeled.GroupBy(e => e.Time).OrderBy(g => g.Key)
                .Select(g => g.Where(e => Eligible(e, options)).ToList())
                .Where(l => l.Count > 0).ToList();

            // The average candidate at each anchor is the yardstick every strategy's lift is measured against
            var universeMeans = byAnchor.Select(l => l.Average(e => Capped(e, options))).ToList();
            var universe = Summarize("all candidates", byAnchor, universeMeans, picksOf: l => l, options, vendorPrice);

            var results = new List<StrategyResult>();
            foreach (var strategy in strategies)
            {
                strategy.Fit(train);
                results.Add(Summarize(strategy.Name, byAnchor, universeMeans,
                    l => l.Select(e => (e, s: strategy.Score(e))).Where(x => x.s.HasValue)
                          .OrderByDescending(x => x.s!.Value).Take(options.TopK).Select(x => x.e).ToList(), options, vendorPrice));
            }

            return new BacktestReport(
                anchors.Count(t => t <= trainEnd), anchors.Count(t => t >= testStart),
                train.Count, test.Count, test.Count - testLabeled.Count, universe, results, options);
        }

        public static bool Eligible(TrainingExample e, BacktestOptions o)
        {
            double sold = e.Feature(TrainingFeatures.SoldPerDay);
            double auctions = e.Feature(TrainingFeatures.NumAuctions);
            return e.BuyoutCopper >= o.MinBuyoutCopper
                   && (o.MinSoldPerDay <= 0 || (!double.IsNaN(sold) && sold >= o.MinSoldPerDay))
                   && (o.MinAuctions <= 0 || (!double.IsNaN(auctions) && auctions >= o.MinAuctions));
        }

        private static double Capped(TrainingExample e, BacktestOptions o) => Math.Min(e.NetReturn!.Value, o.ReturnCap);

        private static StrategyResult Summarize(string name, List<List<TrainingExample>> byAnchor, List<double> universeMeans,
            Func<List<TrainingExample>, List<TrainingExample>> picksOf, BacktestOptions o,
            Func<string, long?>? vendorPrice = null)
        {
            var anchorMeans = new List<double>();
            var lifts = new List<double>();
            var all = new List<double>();
            var afterDeposit = new List<double>();
            for (int i = 0; i < byAnchor.Count; i++)
            {
                var picks = picksOf(byAnchor[i]);
                if (picks.Count == 0) continue;
                var returns = picks.Select(e => Capped(e, o)).ToList();
                double mean = returns.Average();
                anchorMeans.Add(mean);
                lifts.Add(mean - universeMeans[i]);
                all.AddRange(returns);
                if (vendorPrice != null)
                    afterDeposit.AddRange(picks.Select(e => Capped(e, o) - DepositCost(e, vendorPrice)));
            }
            if (all.Count == 0)
                return new StrategyResult(name, 0, 0, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);

            all.Sort();
            double median = all.Count % 2 == 1 ? all[all.Count / 2] : (all[all.Count / 2 - 1] + all[all.Count / 2]) / 2;
            double stdErr = lifts.Count > 1 ? StdDev(lifts) / Math.Sqrt(lifts.Count) : double.NaN;
            return new StrategyResult(name, anchorMeans.Count, all.Count, anchorMeans.Average(), median,
                all.Count(r => r > 0) / (double)all.Count, all.Count(r => r > 0.10) / (double)all.Count,
                lifts.Average(), stdErr, afterDeposit.Count > 0 ? afterDeposit.Average() : double.NaN);
        }

        /// <summary>Expected lost deposit as a share of the buy price: deposit x (1 - sale rate) / buyout.</summary>
        internal static double DepositCost(TrainingExample e, Func<string, long?> vendorPrice)
        {
            long deposit = AuctionDeposit.ForUnit(vendorPrice(e.ItemKey));
            double rate = e.Feature(TrainingFeatures.SaleRate);
            return AuctionDeposit.ExpectedLoss(deposit, double.IsNaN(rate) ? null : rate) / e.BuyoutCopper;
        }

        private static double StdDev(List<double> v)
        {
            double m = v.Average();
            return Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / (v.Count - 1));
        }
    }
}
