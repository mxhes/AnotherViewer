namespace AnotherViewer.Core.ViewModels
{
    public static class ItemLinks
    {
        /// <summary>Wowhead page of an item key (variant keys map to the base item); null for pets and anything that is not an item.</summary>
        public static string? WowheadUrl(string? itemKey) =>
            ItemKeys.TryGetItemId(itemKey, out var id) && id > 0 ? $"https://www.wowhead.com/forever/item={id}" : null;
    }
}
