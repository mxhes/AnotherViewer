using System;
using System.Collections.Generic;

namespace AnotherViewer.Core.Training
{
    /// <summary>One time-ordered series (unix seconds, raw values) with the lookups the training code needs.</summary>
    public sealed class TimeSeries
    {
        public long[] Times { get; }
        public long[] Values { get; }

        public TimeSeries(IReadOnlyList<(long downloadTime, long value)> points)
        {
            Times = new long[points.Count];
            Values = new long[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                Times[i] = points[i].downloadTime;
                Values[i] = points[i].value;
            }
        }

        public int Count => Times.Length;

        /// <summary>Index of the last point at or before <paramref name="time"/>, or -1.</summary>
        public int IndexAtOrBefore(long time)
        {
            int i = Array.BinarySearch(Times, time);
            return i >= 0 ? i : ~i - 1;
        }

        /// <summary>Index of the first point at or after <paramref name="time"/>, or -1.</summary>
        public int IndexAtOrAfter(long time)
        {
            int i = Array.BinarySearch(Times, time);
            if (i < 0) i = ~i;
            return i < Times.Length ? i : -1;
        }

        /// <summary>Index of the point exactly at <paramref name="time"/>, or -1.</summary>
        public int IndexAt(long time)
        {
            int i = Array.BinarySearch(Times, time);
            return i >= 0 ? i : -1;
        }

        /// <summary>The newest value at or before <paramref name="time"/> that is no older than <paramref name="maxAgeSeconds"/>.</summary>
        public long? ValueAsOf(long time, long maxAgeSeconds)
        {
            int i = IndexAtOrBefore(time);
            return i >= 0 && time - Times[i] <= maxAgeSeconds ? Values[i] : null;
        }
    }
}
