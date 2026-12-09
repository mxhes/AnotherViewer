using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core
{
    public sealed record LoadResult(ParseResult Parse, List<ItemRow> Items);

    public interface IItemDataLoader
    {
        Task<LoadResult> LoadAsync(string filePath);
    }

    /// <summary>
    /// Parses the AppData file, builds the item table with names and saves a snapshot into the history
    /// store, all off the calling (UI) thread.
    /// </summary>
    public sealed class ItemDataLoader : IItemDataLoader
    {
        private readonly HistoryStore? _store;
        private readonly ILogger? _logger;
        private readonly SettingsManager _settings;

        public ItemDataLoader(HistoryStore? store, ILogger? logger, SettingsManager settings)
        {
            _store = store;
            _logger = logger;
            _settings = settings;
        }

        public Task<LoadResult> LoadAsync(string filePath)
        {
            var csvPath = _settings.Current.ItemNamesCsvPath;
            var useClientCache = _settings.Current.UseWowClientCache;
            var metaPath = _settings.Current.ItemMetaCsvPath;

            return Task.Run(() =>
            {
                var parse = AppDataParser.ParseFile(filePath, _logger);
                if (parse.Datasets.Count == 0)
                    throw new InvalidDataException("No TSM datasets were found in this file.");

                // Names: WoW client cache first (offline, partial), then the optional CSV
                var providers = new List<IItemNameProvider?>();
                var metaProviders = new List<IItemMetaProvider?>();
                if (!string.IsNullOrEmpty(metaPath))
                    metaProviders.Add(new CsvItemMetaProvider(metaPath));   // complete class data first
                if (useClientCache)
                {
                    var cache = new WowClientCacheNameProvider(WowClientCacheNameProvider.FindCacheFile(filePath), _logger);
                    providers.Add(cache);
                    metaProviders.Add(cache);   // then the client's own records (items the tables lack)
                }
                if (!string.IsNullOrEmpty(csvPath))
                    providers.Add(new CsvItemNameProvider(csvPath));
                var builder = new ItemTableBuilder(
                    new CompositeItemNameProvider(providers),
                    metaProviders.Count == 0 ? null : new CompositeItemMetaProvider(metaProviders),
                    _logger);
                var items = builder.BuildItemTable(parse.Datasets);

                // A failure to save the snapshot must not prevent the table from showing
                try
                {
                    _store?.InsertDatasetValues(parse.Datasets);
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Failed to save history snapshot");
                }

                return new LoadResult(parse, items);
            });
        }
    }
}
