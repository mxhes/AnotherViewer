using AnotherViewer.Core.Models;

namespace AnotherViewer.Core
{
    /// <summary>
    /// What the viewer knows about an item, for its hover tooltip. Only data the app has: name, quality, item level, class,
    /// vendor price and TSM's prices. The game's stats, requirements and descriptions are not part of the item download.
    /// </summary>
    public sealed record ItemTooltipInfo(
        string Name, int? Quality, string? QualityName, int? ItemLevel, string? ClassName, long? VendorSellPrice,
        int? ItemId, long? MinBuyout, long? MarketValue, long? RegionMarketValue)
    {
        public static ItemTooltipInfo From(ItemRow item) => new(
            item.Name, item.Quality, ItemQuality.NameOf(item.Quality), item.ItemLevel,
            item.ClassId is int c ? ItemClasses.NameOf(c) : null,
            item.VendorSellPrice is > 0 ? item.VendorSellPrice : null,
            item.ItemId,
            Positive(item.MinBuyout), Positive(item.MarketValue), Positive(item.RegionMarketValue));

        private static long? Positive(long? v) => v is > 0 ? v : null;
    }
}
