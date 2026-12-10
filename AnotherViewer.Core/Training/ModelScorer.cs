using System;
using System.Collections.Generic;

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
        public static Dictionary<string, double> ScoreLatest(HistoryStore store, string realmScope, string? regionScope, TreeModel model)
        {
            var scores = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var row in TrainingDataBuilder.BuildLatest(store, realmScope, regionScope))
                if (model.Covers(row))
                    scores[row.ItemKey] = model.Predict(row.Features);
            return scores;
        }
    }
}
