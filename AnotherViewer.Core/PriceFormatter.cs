using System;

namespace AnotherViewer.Core
{
    /// <summary>A copper amount split into its coins, for drawing each coin in its own colour.</summary>
    public readonly record struct PriceParts(bool Negative, ulong Gold, ulong Silver, ulong Copper);

    /// <summary>Formats copper amounts as gold/silver/copper, leaving out leading zero units.</summary>
    public static class PriceFormatter
    {
        public static PriceParts Parts(long copper)
        {
            // Math.Abs overflows for long.MinValue; clamp instead
            ulong abs = copper == long.MinValue ? (ulong)long.MaxValue + 1 : (ulong)Math.Abs(copper);
            return new PriceParts(copper < 0, abs / 10000, abs % 10000 / 100, abs % 100);
        }

        public static string Format(long copper)
        {
            var (negative, gold, silver, cop) = Parts(copper);
            var sign = negative ? "-" : string.Empty;

            if (gold > 0) return $"{sign}{gold}g {silver}s {cop}c";
            if (silver > 0) return $"{sign}{silver}s {cop}c";
            return $"{sign}{cop}c";
        }
    }
}
