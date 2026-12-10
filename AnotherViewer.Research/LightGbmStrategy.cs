using AnotherViewer.Core.Training;
using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Trainers.LightGbm;

namespace AnotherViewer.Research
{
    /// <summary>Settings of <see cref="LightGbmStrategy"/>. Deliberately small and heavily regularised: the data is noisy.</summary>
    /// <param name="EmbargoHours">Gap between the training and the validation part (use the label horizon).</param>
    /// <param name="ValidationFraction">Share of the newest training snapshots used for early stopping.</param>
    /// <param name="MinTrainRows">Fewer eligible labeled rows than this and the strategy refuses to train (it scores nothing).</param>
    public sealed record LightGbmOptions(
        int EmbargoHours = 24, double ValidationFraction = 0.2, int MinTrainRows = 500,
        int NumberOfLeaves = 15, int MinLeafRows = 200, double LearningRate = 0.05,
        int MaxIterations = 300, int EarlyStoppingRounds = 20, int Seed = 1);

    /// <summary>
    /// Ranks candidates by the return a LightGBM regression predicts for them. Trained only on rows the backtest would
    /// consider (same eligibility filter) and on the capped return, so one wild listing cannot dominate the fit.
    /// </summary>
    public sealed class LightGbmStrategy : IStrategy
    {
        private sealed class Row
        {
            [VectorType(TrainingFeatures.Count)] public float[] Features { get; set; } = Array.Empty<float>();
            public float Label { get; set; }
        }

        private sealed class Prediction { public float Score { get; set; } }

        private readonly BacktestOptions _backtest;
        private readonly LightGbmOptions _options;
        private readonly MLContext _ml;
        private PredictionEngine<Row, Prediction>? _engine;
        private ITransformer? _model;

        public LightGbmStrategy(BacktestOptions backtest, LightGbmOptions? options = null)
        {
            _backtest = backtest;
            _options = options ?? new LightGbmOptions(EmbargoHours: backtest.EmbargoHours);
            _ml = new MLContext(seed: _options.Seed);
        }

        public string Name => "lightgbm";

        /// <summary>Gain-based importance per feature, normalised to sum to 1; empty until trained.</summary>
        public IReadOnlyList<(string feature, double importance)> Importances { get; private set; } = Array.Empty<(string, double)>();

        public int TrainedRows { get; private set; }
        public int BestIterations { get; private set; }

        public void Fit(IReadOnlyList<TrainingExample> train)
        {
            _engine = null; _model = null; TrainedRows = 0; Importances = Array.Empty<(string, double)>();

            var rows = train.Where(e => e.HasLabel && BacktestRunner.Eligible(e, _backtest)).ToList();
            if (rows.Count < _options.MinTrainRows)
                return;

            // Newest snapshots validate; a gap of one horizon keeps validation outcomes out of the training labels
            var anchors = rows.Select(e => e.Time).Distinct().OrderBy(t => t).ToList();
            int validAnchors = Math.Max(1, (int)(anchors.Count * _options.ValidationFraction));
            long validStart = anchors[anchors.Count - validAnchors];
            long trainEnd = validStart - _options.EmbargoHours * 3600L;
            var fit = rows.Where(e => e.Time <= trainEnd).ToList();
            var valid = rows.Where(e => e.Time >= validStart).ToList();
            if (fit.Count < _options.MinTrainRows / 2 || valid.Count == 0)
            {
                fit = rows; valid = new List<TrainingExample>();   // too little history to hold anything out
            }

            var trainer = _ml.Regression.Trainers.LightGbm(new LightGbmRegressionTrainer.Options
            {
                LabelColumnName = nameof(Row.Label),
                FeatureColumnName = nameof(Row.Features),
                NumberOfLeaves = _options.NumberOfLeaves,
                MinimumExampleCountPerLeaf = _options.MinLeafRows,
                LearningRate = _options.LearningRate,
                NumberOfIterations = _options.MaxIterations,
                EarlyStoppingRound = valid.Count > 0 ? _options.EarlyStoppingRounds : 0,
                Seed = _options.Seed,
                NumberOfThreads = 1,   // single thread: the same data trains the same model every time
            });

            var fitData = ToData(fit);
            var model = valid.Count > 0 ? trainer.Fit(fitData, ToData(valid)) : trainer.Fit(fitData);
            _model = model;
            _engine = _ml.Model.CreatePredictionEngine<Row, Prediction>(model);
            TrainedRows = fit.Count;
            Importances = ReadImportances(model.Model);
        }

        /// <summary>The trained trees as a file model the viewer can evaluate; null until <see cref="Fit"/> has trained one.</summary>
        public TreeModel? ExportModel(int horizonHours, int trainedSnapshots)
        {
            if (_model is not RegressionPredictionTransformer<LightGbmRegressionModelParameters> transformer)
                return null;
            var ensemble = transformer.Model.TrainedTreeEnsemble;
            var model = new TreeModel
            {
                FeatureNames = TrainingFeatures.Names.ToArray(),
                HorizonHours = horizonHours,
                TrainedUtc = DateTime.UtcNow,
                TrainedRows = TrainedRows,
                TrainedSnapshots = trainedSnapshots,
                ReturnCap = _backtest.ReturnCap,
                MinSoldPerDay = _backtest.MinSoldPerDay,
                MinAuctions = _backtest.MinAuctions,
                MinBuyoutCopper = _backtest.MinBuyoutCopper,
                Bias = ensemble.Bias,
            };
            for (int i = 0; i < ensemble.Trees.Count; i++)
            {
                var t = ensemble.Trees[i];
                model.Trees.Add(new TreeModel.Tree
                {
                    Feature = t.NumericalSplitFeatureIndexes.ToArray(),
                    Threshold = t.NumericalSplitThresholds.ToArray(),
                    Left = t.LeftChild.ToArray(),
                    Right = t.RightChild.ToArray(),
                    Leaf = t.LeafValues.ToArray(),
                    Weight = ensemble.TreeWeights[i],
                });
            }
            return model;
        }

        /// <summary>The same prediction the saved model gives, straight from the trained transformer (for checking the export).</summary>
        public double? PredictDirect(TrainingExample example) =>
            _engine == null ? null : _engine.Predict(ToRow(example, 0)).Score;

        public double? Score(TrainingExample example)
        {
            if (_engine == null || !BacktestRunner.Eligible(example, _backtest))
                return null;
            return _engine.Predict(ToRow(example, 0)).Score;
        }

        private IDataView ToData(List<TrainingExample> rows) =>
            _ml.Data.LoadFromEnumerable(rows.Select(e => ToRow(e, (float)Math.Min(e.NetReturn!.Value, _backtest.ReturnCap))));

        // An unknown feature becomes a fixed low value instead of NaN, so the saved model (which has no special missing-value
        // rule) walks its trees exactly as the trained one did.
        private static Row ToRow(TrainingExample e, float label) =>
            new() { Features = e.Features.Select(v => double.IsNaN(v) ? TreeModel.MissingValueDefault : (float)v).ToArray(), Label = label };

        private static IReadOnlyList<(string, double)> ReadImportances(LightGbmRegressionModelParameters model)
        {
            var gains = new VBuffer<float>();
            model.GetFeatureWeights(ref gains);
            var values = gains.DenseValues().ToArray();
            double total = values.Sum(v => (double)v);
            return TrainingFeatures.Names
                .Select((name, i) => (name, i < values.Length && total > 0 ? values[i] / total : 0.0))
                .OrderByDescending(x => x.Item2).ToList();
        }
    }
}
