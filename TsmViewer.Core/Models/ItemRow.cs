using System;
using System.Collections.Generic;
using System.Linq;

namespace TsmViewer.Core.Models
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
        /// Gets the formatted price for display
        /// </summary>
        public string PriceFormatted => FormatPrice(GetValue("price"));

        /// <summary>
        /// Gets the quantity value for display
        /// </summary>
        public long? Quantity => GetValue("quantity");

        /// <summary>
        /// Gets or sets the realm scope this row belongs to (e.g. "Normal-Horde")
        /// </summary>
        public string Scope { get; set; } = string.Empty;

        /// <summary>
        /// Maps the dataset tags (and their download times) that contributed to this row
        /// </summary>
        public Dictionary<string, long> SourceDatasets { get; } = new Dictionary<string, long>();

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

        /// <summary>
        /// Region sales per day (raw value; scaling unverified, see plan §2.3)
        /// </summary>
        public long? RegionSoldPerDay => GetValue("regionSoldPerDay");

        /// <summary>
        /// Region sale percent (raw value; scaling unverified, see plan §2.3)
        /// </summary>
        public long? RegionSalePercent => GetValue("regionSalePercent");

        private IItemNameProvider _itemNameProvider;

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
        public void SetItemNameProvider(IItemNameProvider itemNameProvider)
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
            if (_itemNameProvider != null)
            {
                if (_itemNameProvider.TryGetName(itemKey, out string name))
                {
                    return name;
                }
            }

            // Fallback to default behavior - use item ID or key
            if (int.TryParse(itemKey, out int itemId))
            {
                return $"Item {itemId}";
            }

            return itemKey;
        }

        private string FormatPrice(long? price)
        {
            if (!price.HasValue) return "N/A";

            // Convert to gold/silver/copper format
            var copper = price.Value;
            var gold = copper / 10000;
            copper %= 10000;
            var silver = copper / 100;
            copper %= 100;

            return $"{gold}g {silver}s {copper}c";
        }
    }
}