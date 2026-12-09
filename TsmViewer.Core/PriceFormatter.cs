using System;

namespace TsmViewer.Core
{
    /// <summary>Formats copper amounts as gold/silver/copper, leaving out leading zero units.</summary>
    public static class PriceFormatter
    {
        public static string Format(long copper)
        {
            var sign = copper < 0 ? "-" : string.Empty;
            // Math.Abs overflows for long.MinValue; clamp instead
            ulong abs = copper == long.MinValue ? (ulong)long.MaxValue + 1 : (ulong)Math.Abs(copper);

            ulong gold = abs / 10000;
            ulong silver = abs % 10000 / 100;
            ulong cop = abs % 100;

            if (gold > 0) return $"{sign}{gold}g {silver}s {cop}c";
            if (silver > 0) return $"{sign}{silver}s {cop}c";
            return $"{sign}{cop}c";
        }
    }
}
