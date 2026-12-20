namespace AnotherViewer.Core
{
    /// <summary>Display colours for item quality, darkened a little so they stay readable on a light background.</summary>
    public static class ItemQuality
    {
        /// <summary>
        /// "#RRGGBB" for the quality, or null for common (1), unknown or out-of-range qualities
        /// (the normal text colour is used then).
        /// </summary>
        /// <summary>The game's name of the quality ("Epic"), or null when unknown or out of range.</summary>
        public static string? NameOf(int? quality) => quality switch
        {
            0 => "Poor",
            1 => "Common",
            2 => "Uncommon",
            3 => "Rare",
            4 => "Epic",
            5 => "Legendary",
            6 => "Artifact",
            7 => "Heirloom",
            8 => "WoW Token",
            _ => null,
        };

        public static string? ColorHex(int? quality) => quality switch
        {
            0 => "#9D9D9D",
            2 => "#1A9A00",
            3 => "#0070DD",
            4 => "#A335EE",
            5 => "#FF8000",
            6 => "#B8A15A",
            7 or 8 => "#00A6D6",
            _ => null,
        };
    }
}
