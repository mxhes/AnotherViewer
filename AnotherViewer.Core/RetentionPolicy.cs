using System;

namespace AnotherViewer.Core
{
    /// <summary>
    /// How long history is kept at full resolution before it is thinned.
    /// Per series (scope + item + field): everything newer than <see cref="FullResolutionDays"/> is kept;
    /// older than that, one point per UTC day (the latest); older than <see cref="DailyDays"/>, one point
    /// per week (the latest). Nothing is ever deleted outright, so long-term trends stay available.
    /// </summary>
    public sealed record RetentionPolicy(int FullResolutionDays = 7, int DailyDays = 90)
    {
        public const long SecondsPerDay = 86400;
        public const long SecondsPerWeek = 7 * SecondsPerDay;

        /// <summary>
        /// The policy the collector should apply for these settings: null (never thin) when
        /// <see cref="Settings.KeepFullHistory"/> is on, the defaults when the configured day counts are invalid.
        /// </summary>
        public static RetentionPolicy? FromSettings(Settings settings)
        {
            if (settings.KeepFullHistory)
                return null;
            var policy = new RetentionPolicy(settings.HistoryFullResolutionDays, settings.HistoryDailyDays);
            return policy.IsValid ? policy : new RetentionPolicy();
        }

        public bool IsValid => FullResolutionDays >= 1 && DailyDays > FullResolutionDays;

        /// <summary>Points older than this (aligned to a day boundary) are thinned to daily.</summary>
        public long FullResolutionCutoff(DateTimeOffset now) =>
            Floor(now.ToUnixTimeSeconds() - FullResolutionDays * SecondsPerDay, SecondsPerDay);

        /// <summary>Points older than this (aligned to a week boundary) are thinned to weekly.</summary>
        public long DailyCutoff(DateTimeOffset now) =>
            Math.Min(
                Floor(now.ToUnixTimeSeconds() - DailyDays * SecondsPerDay, SecondsPerWeek),
                FullResolutionCutoff(now));

        private static long Floor(long value, long step) => value - ((value % step) + step) % step;
    }

    /// <summary>What a thinning run removed.</summary>
    public sealed record ThinResult(long DeletedDaily, long DeletedWeekly, bool Vacuumed)
    {
        public long Total => DeletedDaily + DeletedWeekly;
    }
}
