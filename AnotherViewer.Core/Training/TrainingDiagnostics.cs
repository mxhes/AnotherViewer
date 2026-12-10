using System;
using System.Collections.Generic;
using System.Linq;

namespace AnotherViewer.Core.Training
{
    /// <summary>Checks on the history a model is trained on.</summary>
    public static class TrainingDiagnostics
    {
        /// <summary>A gap between snapshots longer than this means the history was thinned (or not collected) there.</summary>
        public static readonly TimeSpan SparseGap = TimeSpan.FromHours(12);

        /// <summary>
        /// The share (0..1) of the time covered by <paramref name="snapshotTimes"/> (unix seconds) that lies in gaps longer
        /// than <see cref="SparseGap"/>. Thinned history (one point a day or a week) scores near 1 for its part of the span.
        /// The features need hourly data (6h/24h/72h lags and windows), so a high share means many rows are mostly empty.
        /// </summary>
        public static double SparseShare(IEnumerable<long> snapshotTimes)
        {
            var times = snapshotTimes.Distinct().OrderBy(t => t).ToList();
            if (times.Count < 2)
                return 0;
            long span = times[^1] - times[0];
            if (span <= 0)
                return 0;
            long sparse = 0, limit = (long)SparseGap.TotalSeconds;
            for (int i = 1; i < times.Count; i++)
            {
                long gap = times[i] - times[i - 1];
                if (gap > limit) sparse += gap;
            }
            return (double)sparse / span;
        }
    }
}
