using System;
using System.Collections.Generic;

namespace AnotherViewer.Core.Models
{
    /// <summary>
    /// Represents a row in the merged item table
    /// </summary>
    public class ItemRow
    {
        /// <summary>
        /// Gets or sets the item key
        /// </summary>
        public string ItemKey { get; set; }

        /// <summary>
        /// Gets or sets the field values for this item
        /// </summary>
        public Dictionary<string, long?> Values { get; set; }

        /// <summary>
        /// Gets or sets the item ID (nullable)
        /// </summary>
        public int? ItemId { get; set; }

        /// <summary>
        /// Gets the formatted name for display
        /// </summary>
        public string Name => GetItemName(ItemKey);

        /// <summary>
        /// Gets or sets the realm scope this row belongs to (e.g. "Normal-Horde")
        /// </summary>
        public string Scope { get; set; } = string.Empty;

        /// <summary>
        /// Maps the dataset tags (and their download times) that contributed to this row
        /// </summary>
        public Dictionary<string, long> SourceDatasets { get; } = new Dictionary<string, long>();

        /// <summary>
        /// Maps each field to the scope of the dataset it came from (region fields come from the region
        /// scope, e.g. "Forever-EU"). History is stored under that scope, so charts must query with it.
        /// </summary>
        public Dictionary<string, string> FieldScopes { get; } = new Dictionary<string, string>();

        /// <summary>
        /// Minimum buyout price in copper
        /// </summary>
        public long? MinBuyout => GetValue("minBuyout");

        /// <summary>
        /// Number of auctions
        /// </summary>
        public long? NumAuctions => GetValue("numAuctions");

        /// <summary>
        /// Recent market value in copper
        /// </summary>
        public long? MarketValueRecent => GetValue("marketValueRecent");

        /// <summary>
        /// Market value in copper
        /// </summary>
        public long? MarketValue => GetValue("marketValue");

        /// <summary>
        /// TSM's own long-term historical figure in copper
        /// </summary>
        public long? Historical => GetValue("historical");

        /// <summary>
        /// Region market value in copper
        /// </summary>
        public long? RegionMarketValue => GetValue("regionMarketValue");

        /// <summary>Region sales per day, raw as stored (TSM value x 1000); used for sorting.</summary>
        public long? RegionSoldPerDay => GetValue("regionSoldPerDay");

        /// <summary>Region sale rate, raw as stored (TSM value x 1000); used for sorting.</summary>
        public long? RegionSalePercent => GetValue("regionSalePercent");

        /// <summary>Region average daily sold as TSM shows it in game (raw / 1000).</summary>
        public string RegionSoldPerDayText => ScaledText("regionSoldPerDay", "0.###");

        /// <summary>Region sale rate as TSM shows it in game (raw / 1000, e.g. 0.653).</summary>
        public string RegionSaleRateText => ScaledText("regionSalePercent", "0.000");

        private string ScaledText(string field, string format)
        {
            var v = GetValue(field);
            return v.HasValue ? (v.Value / FieldCatalog.Divisor(field)).ToString(format) : string.Empty;
        }

        /// <summary>Quality/class/vendor price from the item data download; null when unknown.</summary>
        public ItemMeta? Meta { get; set; }

        /// <summary>Item quality 0 (poor) to 8, or null when unknown.</summary>
        public int? Quality => Meta?.Quality;

        /// <summary>Item class id (see <see cref="AnotherViewer.Core.ItemClasses"/>), or null when unknown.</summary>
        public int? ClassId => Meta == null || Meta.ClassId < 0 ? null : Meta.ClassId;

        /// <summary>Item subclass id within the class, or null when unknown.</summary>
        public int? SubclassId => Meta == null || Meta.SubclassId < 0 ? null : Meta.SubclassId;

        /// <summary>Vendor sell price in copper, or null when unknown.</summary>
        public long? VendorSellPrice => Meta?.SellPrice;

        /// <summary>Item level from the item data download; null when unknown (older item data has none).</summary>
        public int? ItemLevel => Meta == null || Meta.ItemLevel <= 0 ? null : Meta.ItemLevel;

        private IItemNameProvider? _itemNameProvider;

        /// <summary>
        /// Initializes a new instance of the ItemRow class
        /// </summary>
        /// <param name="itemKey">The item key</param>
        /// <param name="values">Dictionary of field values</param>
        public ItemRow(string itemKey, Dictionary<string, long?> values)
        {
            ItemKey = itemKey;
            Values = values ?? new Dictionary<string, long?>();

            // Try to parse item ID from item key
            if (int.TryParse(itemKey, out int itemId))
            {
                ItemId = itemId;
            }
        }

        /// <summary>
        /// Sets the item name provider for this row
        /// </summary>
        /// <param name="itemNameProvider">The item name provider to use</param>
        /// <summary>The provider that names this row (and any other item), when one is set.</summary>
        public IItemNameProvider? NameProvider => _itemNameProvider;

        public void SetItemNameProvider(IItemNameProvider? itemNameProvider)
        {
            _itemNameProvider = itemNameProvider;
        }

        /// <summary>
        /// Gets the value for a specific field
        /// </summary>
        /// <param name="fieldName">The field name</param>
        /// <returns>The field value or null if not found</returns>
        public long? GetValue(string fieldName)
        {
            return Values.TryGetValue(fieldName, out long? value) ? value : null;
        }

        /// <summary>
        /// Sets the value for a specific field
        /// </summary>
        /// <param name="fieldName">The field name</param>
        /// <param name="value">The field value</param>
        public void SetValue(string fieldName, long? value)
        {
            Values[fieldName] = value;
        }

        private string GetItemName(string itemKey)
        {
            // Try to get name from the configured provider if available
            if (_itemNameProvider != null && _itemNameProvider.TryGetName(itemKey, out string name))
                return name;

            // Fallback to default behavior - use item ID or key
            return ItemId.HasValue ? $"Item {ItemId.Value}" : itemKey;
        }
    }
}