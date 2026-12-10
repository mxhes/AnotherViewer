namespace AnotherViewer.Core.Models
{
    /// <summary>Static item data from the game tables: quality 0-8, item class/subclass, vendor sell price in copper, item level (0 = unknown).</summary>
    public sealed record ItemMeta(int Quality, int ClassId, int SubclassId, long SellPrice, int ItemLevel = 0);
}
