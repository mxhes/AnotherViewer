using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Builds item tables by merging datasets from the same scope
    /// </summary>
    public static class ItemTableBuilder
    {
        private static IItemNameProvider? _itemNameProvider;
        private static IItemMetaProvider? _itemMetaProvider;
        private static ILogger? _logger;

        /// <summary>Sets the provider for quality/class/vendor price (null = no metadata).</summary>
        public static void SetItemMetaProvider(IItemMetaProvider? provider)
        {
            _itemMetaProvider = provider;
        }

        /// <summary>
        /// Sets the item name provider to use for displaying item names
        /// </summary>
        /// <param name="itemNameProvider">The item name provider</param>
        public static void SetItemNameProvider(IItemNameProvider? itemNameProvider)
        {
            _itemNameProvider = itemNameProvider;
        }

        /// <summary>
        /// Sets the logger to use for logging operations
        /// </summary>
        /// <param name="logger">The logger to use</param>
        public static void SetLogger(ILogger? logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// Merges datasets into a table with one row per (realm scope, item key).
        /// Realm-scoped datasets are merged per scope; region-scoped datasets
        /// (tag starts with AUCTIONDB_REGION_) are joined onto every realm scope by item key
        /// and override same-named realm values. If no realm datasets exist, region datasets
        /// are grouped by their own scope instead.
        /// </summary>
        /// <param name="datasets">List of datasets to merge</param>
        /// <returns>List of merged item rows</returns>
        public static List<ItemRow> BuildItemTable(List<Dataset> datasets)
        {
            if (datasets == null || datasets.Count == 0)
                return new List<ItemRow>();

            // APP_INFO is metadata, not item data
            var data = datasets.Where(d => d.Tag != "APP_INFO").ToList();
            var regionDatasets = data.Where(IsRegionDataset).ToList();
            var realmDatasets = data.Where(d => !IsRegionDataset(d)).ToList();

            var itemRows = new List<ItemRow>();

            if (realmDatasets.Count == 0)
            {
                foreach (var group in regionDatasets.GroupBy(d => d.Scope))
                    itemRows.AddRange(BuildScope(group.Key, group.ToList(), new List<Dataset>()));
                return itemRows;
            }

            foreach (var group in realmDatasets.GroupBy(d => d.Scope))
            {
                // A scope whose datasets are all empty (e.g. an empty commodity dataset) is not a realm
                if (group.All(d => d.Rows.Count == 0))
                    continue;
                itemRows.AddRange(BuildScope(group.Key, group.ToList(), regionDatasets));
            }

            return itemRows;
        }

        private sealed class RowBuilder
        {
            public Dictionary<string, long?> Values { get; } = new();
            public Dictionary<string, long> Sources { get; } = new();
            public Dictionary<string, string> FieldScopes { get; } = new();
        }

        private static List<ItemRow> BuildScope(string scope, List<Dataset> primary, List<Dataset> region)
        {
            // key -> accumulated values; insertion order preserved by the parallel list
            var builders = new Dictionary<string, RowBuilder>();
            var order = new List<string>();

            void Apply(Dataset dataset, bool overrideExisting)
            {
                foreach (var row in dataset.Rows)
                {
                    if (!builders.TryGetValue(row.ItemKey, out var builder))
                    {
                        builder = new RowBuilder();
                        builders[row.ItemKey] = builder;
                        order.Add(row.ItemKey);
                    }

                    // Values[0] belongs to the first field (the item key column), which the parser
                    // keeps in Fields but not in the decoded values when the layouts line up.
                    int count = Math.Min(row.Values.Length, dataset.Fields.Length);
                    for (int i = 0; i < count; i++)
                    {
                        var fieldName = dataset.Fields[i];
                        if (overrideExisting || !builder.Values.ContainsKey(fieldName))
                        {
                            builder.Values[fieldName] = row.Values[i];
                            builder.FieldScopes[fieldName] = dataset.Scope;
                        }
                    }

                    builder.Sources[dataset.Tag] = dataset.DownloadTime;
                }
            }

            foreach (var dataset in primary)
                Apply(dataset, overrideExisting: false);
            foreach (var dataset in region)
                Apply(dataset, overrideExisting: true);

            var result = new List<ItemRow>(order.Count);
            foreach (var key in order)
            {
                var builder = builders[key];
                var itemRow = new ItemRow(key, builder.Values) { Scope = scope };
                foreach (var source in builder.Sources)
                    itemRow.SourceDatasets[source.Key] = source.Value;
                foreach (var fieldScope in builder.FieldScopes)
                    itemRow.FieldScopes[fieldScope.Key] = fieldScope.Value;
                itemRow.SetItemNameProvider(_itemNameProvider);
                if (_itemMetaProvider != null && _itemMetaProvider.TryGetMeta(key, out var meta))
                    itemRow.Meta = meta;
                result.Add(itemRow);
            }

            _logger?.LogDebug("Built {Count} rows for scope {Scope}", result.Count, scope);
            return result;
        }

        private static bool IsRegionDataset(Dataset dataset)
        {
            return dataset.Tag.StartsWith("AUCTIONDB_REGION_", StringComparison.Ordinal);
        }
    }
}
