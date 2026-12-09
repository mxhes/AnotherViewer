using System;

namespace AnotherViewer.Core
{
    /// <summary>How old a data timestamp is, in words, and whether that counts as stale.</summary>
    public static class DataAge
    {
        public const long StaleAfterSeconds = 86400;

        public static bool IsStale(long newestUnix, DateTimeOffset now) =>
            newestUnix > 0 && newestUnix < now.ToUnixTimeSeconds() - StaleAfterSeconds;

        /// <summary>"Data is 5 h old"; empty when there is no timestamp.</summary>
        public static string Describe(long newestUnix, DateTimeOffset now)
        {
            if (newestUnix <= 0)
                return string.Empty;

            long age = Math.Max(0, now.ToUnixTimeSeconds() - newestUnix);
            if (age < 60) return "Data is just now";
            if (age < 3600) return $"Data is {age / 60} min old";
            if (age < 48 * 3600) return $"Data is {age / 3600} h old";
            return $"Data is {age / 86400} days old";
        }
    }
}
