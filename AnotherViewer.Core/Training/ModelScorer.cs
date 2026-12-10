using System;
using System.Collections.Generic;
using System.Linq;

namespace AnotherViewer.Core.Training
{
    /// <summary>Applies a saved <see cref="TreeModel"/> to the newest snapshot in the history.</summary>
    public static class ModelScorer
    {
        /// <summary>Where the research tool writes the model and the viewer looks for it.</summary>
        public static string DefaultModelPath { get; } = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TsmViewer", "model.json");

        /// <summary>
        /// The predicted net return (0.1 = +10% after the AH cut, over the model's horizon) per item key for the newest
        /// snapshot of <paramref name="realmScope"/>. Items outside what the model was trained on get no entry.
        /// </summary>
        public static Dictionary<string, double> ScoreLatest(HistoryStore store, string realmScope, string? regionScope, TreeModel model,
            SeriesCache? cache = null)
        {
            var scores = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var row in TrainingDataBuilder.BuildLatest(store, realmScope, regionScope, cache))
                if (model.Covers(row))
                    scores[row.ItemKey] = model.Predict(row.Features);
            return scores;
        }

        /// <summary>
        /// Scores every item of the snapshot just stored: for each realm scope in <paramref name="datasets"/> (one with a
        /// minBuyout field), using the region statistics dataset if there is one. Keyed by (scope, item key).
        /// </summary>
        public static Dictionary<(string scope, string itemKey), double> ScoreSnapshot(
            HistoryStore store, IEnumerable<Models.Dataset> datasets, TreeModel model, SeriesCache? cache = null)
        {
            var list = datasets.ToList();
            string? region = list.FirstOrDefault(d => d.Fields.Contains("regionMarketValue"))?.Scope;
            var result = new Dictionary<(string, string), double>();
            foreach (var scope in list.Where(d => d.Fields.Contains("minBuyout")).Select(d => d.Scope).Distinct(StringComparer.Ordinal))
                foreach (var (itemKey, score) in ScoreLatest(store, scope, region, model, cache))
                    result[(scope, itemKey)] = score;
            return result;
        }
    }
}
