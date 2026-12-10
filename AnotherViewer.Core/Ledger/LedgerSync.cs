using Microsoft.Extensions.Logging;

namespace AnotherViewer.Core.Ledger
{
    public sealed record LedgerImportResult(string File, int RecordsAdded, int GoldPointsAdded, IReadOnlyList<NetWorthPoint> NetWorth);

    /// <summary>
    /// Imports TSM's accounting data into <c>history.db</c> when <c>TradeSkillMaster.lua</c> changed (compared by last write
    /// time) and stores one net-worth point per realm-faction, dated by the file's local write day. Never throws.
    /// </summary>
    public sealed class LedgerSync
    {
        private readonly HistoryStore _store;
        private readonly SettingsManager _settings;
        private readonly ILogger? _logger;
        private readonly LedgerStore _ledger;
        private string? _lastFile;
        private DateTime _lastWriteUtc;

        public LedgerSync(HistoryStore store, SettingsManager settings, ILogger? logger)
        {
            _store = store;
            _settings = settings;
            _logger = logger;
            _ledger = new LedgerStore(store);
        }

        /// <summary>The newest file contents parsed by this instance (for the viewer's owner and inventory lists), or null.</summary>
        public TsmSavedData? LastData { get; private set; }

        /// <summary>When the file was last imported (its write time), or null.</summary>
        public DateTime? LastImportedFileTimeUtc => _lastFile == null ? null : _lastWriteUtc;

        public LedgerImportResult? ImportIfChanged(string? appDataPath)
        {
            try
            {
                var file = TsmSavedVariables.FindFile(appDataPath, _settings.Current.TsmSavedVariablesPath);
                if (file == null)
                    return null;
                var writeUtc = File.GetLastWriteTimeUtc(file);
                if (file == _lastFile && writeUtc == _lastWriteUtc)
                    return null;

                var data = TsmSavedVariables.ReadFile(file);
                int added = _ledger.ImportRecords(data.Records);
                int goldAdded = 0;
                foreach (var c in data.Characters)
                    goldAdded += _ledger.ImportGoldLog(c.Name, c.GoldLog);
                goldAdded += _ledger.ImportGoldLog("Warbank", data.WarbankGoldLog);

                var valuer = new NetWorthValuer(_store, new CsvItemMetaProvider(_settings.Current.ItemMetaCsvPath));
                var day = DateOnly.FromDateTime(writeUtc.ToLocalTime());
                var taken = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());   // stored in whole seconds
                var points = new List<NetWorthPoint>();
                foreach (var group in data.Characters.GroupBy(c => (c.Realm, c.Faction)))
                {
                    string scope = $"{group.Key.Realm}-{group.Key.Faction}";
                    long gold = group.Sum(c => c.Money) + data.WarbankMoney;

                    var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                    void Add(string itemString, int n)
                    {
                        string key = ItemKeys.TryGetItemId(itemString, out int id) ? id.ToString() : itemString;
                        counts[key] = counts.GetValueOrDefault(key) + n;
                    }
                    foreach (var c in group)
                        foreach (var location in c.Inventory.Values)
                            foreach (var (item, n) in location)
                                Add(item, n);
                    foreach (var (item, n) in data.WarbankInventory)
                        Add(item, n);

                    long total = 0;
                    int unpriced = 0;
                    foreach (var (key, n) in counts)
                    {
                        var (value, priced) = valuer.Value(scope, key, n);
                        total += value;
                        if (!priced)
                            unpriced++;
                    }

                    var point = new NetWorthPoint(scope, day, gold, total, counts.Count, unpriced, taken);
                    _ledger.SaveNetWorth(point);
                    points.Add(point);
                }

                _lastFile = file;
                _lastWriteUtc = writeUtc;
                LastData = data;
                _logger?.LogInformation("Ledger imported from {File}: {Records} new records, {Gold} gold points, {Skipped} entries skipped",
                    file, added, goldAdded, data.SkippedEntries);
                return new LedgerImportResult(file, added, goldAdded, points);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Ledger import failed");
                return null;
            }
        }
    }
}
