using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnotherViewer.Core.Training
{
    /// <summary>
    /// A trained gradient-boosted tree model in a small JSON file the viewer can read without any machine-learning
    /// library. The research tool trains and writes it; this class only evaluates it. A missing (NaN) feature is
    /// replaced by <see cref="MissingValue"/> before the trees are walked, exactly as it was during training.
    /// </summary>
    public sealed class TreeModel
    {
        public const int CurrentVersion = 1;
        /// <summary>Stand-in for an unknown feature; far below any real value so trees can split it off.</summary>
        public const float MissingValueDefault = -999f;

        public sealed class Tree
        {
            /// <summary>Per inner node: the feature tested, the threshold (go left when value &lt;= threshold) and the children (a negative child c is leaf ~c).</summary>
            public int[] Feature { get; set; } = Array.Empty<int>();
            public float[] Threshold { get; set; } = Array.Empty<float>();
            public int[] Left { get; set; } = Array.Empty<int>();
            public int[] Right { get; set; } = Array.Empty<int>();
            public double[] Leaf { get; set; } = Array.Empty<double>();
            public double Weight { get; set; } = 1;

            public double Evaluate(float[] x)
            {
                if (Left.Length == 0)
                    return Leaf.Length > 0 ? Leaf[0] * Weight : 0;
                int node = 0;
                while (node >= 0)
                    node = x[Feature[node]] <= Threshold[node] ? Left[node] : Right[node];
                return Leaf[~node] * Weight;
            }
        }

        public int Version { get; set; } = CurrentVersion;
        public string[] FeatureNames { get; set; } = Array.Empty<string>();
        /// <summary>How long after the snapshot the predicted return is measured.</summary>
        public int HorizonHours { get; set; }
        public DateTime TrainedUtc { get; set; }
        public int TrainedRows { get; set; }
        public int TrainedSnapshots { get; set; }
        /// <summary>Training targets were capped at this return, so predictions never exceed roughly this.</summary>
        public double ReturnCap { get; set; }
        public float MissingValue { get; set; } = MissingValueDefault;
        /// <summary>Candidates the model was trained on; others are outside what it has seen and get no score.</summary>
        public double MinSoldPerDay { get; set; }
        public int MinAuctions { get; set; }
        public long MinBuyoutCopper { get; set; }
        public double Bias { get; set; }
        public List<Tree> Trees { get; set; } = new();

        /// <summary>Predicted net return (0.1 = +10%) for one feature vector in <see cref="TrainingFeatures"/> order.</summary>
        public double Predict(IReadOnlyList<double> features)
        {
            var x = new float[FeatureNames.Length];
            for (int i = 0; i < x.Length; i++)
            {
                double v = i < features.Count ? features[i] : double.NaN;
                x[i] = double.IsNaN(v) ? MissingValue : (float)v;
            }
            double sum = Bias;
            foreach (var tree in Trees)
                sum += tree.Evaluate(x);
            return sum;
        }

        /// <summary>True for the kind of candidate the model was trained on.</summary>
        public bool Covers(TrainingExample e)
        {
            double sold = e.Feature(TrainingFeatures.SoldPerDay);
            double auctions = e.Feature(TrainingFeatures.NumAuctions);
            return e.BuyoutCopper >= MinBuyoutCopper
                   && (MinSoldPerDay <= 0 || (!double.IsNaN(sold) && sold >= MinSoldPerDay))
                   && (MinAuctions <= 0 || (!double.IsNaN(auctions) && auctions >= MinAuctions));
        }

        private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            // Scratch file first so a reader never sees a half-written model
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
        }

        /// <summary>Reads a model; null with a reason when the file is missing, damaged or made for different features.</summary>
        public static TreeModel? TryLoad(string path, out string? problem)
        {
            problem = null;
            try
            {
                if (!File.Exists(path)) { problem = "no model file"; return null; }
                var model = JsonSerializer.Deserialize<TreeModel>(File.ReadAllText(path), Json);
                if (model == null) { problem = "empty model file"; return null; }
                if (model.Version != CurrentVersion) { problem = $"model version {model.Version} is not supported"; return null; }
                if (!model.FeatureNames.SequenceEqual(TrainingFeatures.Names))
                { problem = "the model was trained on a different feature set; train it again"; return null; }
                if (model.Trees.Any(t => t.Leaf.Length == 0 || t.Feature.Length != t.Left.Length || t.Left.Length != t.Right.Length
                                         || t.Threshold.Length != t.Feature.Length))
                { problem = "the model file is damaged"; return null; }
                return model;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                problem = ex.Message;
                return null;
            }
        }
    }
}
