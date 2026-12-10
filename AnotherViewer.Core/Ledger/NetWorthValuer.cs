namespace AnotherViewer.Core.Ledger
{
    /// <summary>
    /// Values inventory from the history database: the newest stored <c>marketValue</c> of the realm scope, else the newest
    /// <c>regionMarketValue</c> of the region scope, else the vendor sell price, else unpriced. Both the viewer and the
    /// collector use this, so the same data gives the same number whichever process writes the net-worth point.
    /// </summary>
    public sealed class NetWorthValuer
    {
        private readonly HistoryStore _store;
        private readonly IItemMetaProvider? _meta;
        private readonly Dictionary<string, Dictionary<string, long>> _realmValues = new(StringComparer.Ordinal);
        private Dictionary<string, long>? _regionValues;

        public NetWorthValuer(HistoryStore store, IItemMetaProvider? meta)
        {
            _store = store;
            _meta = meta;
        }

        /// <summary>Total value of <paramref name="count"/> items of the TSM item string, and whether any price was found.</summary>
        public (long value, bool priced) Value(string scope, string tsmItemString, int count)
        {
            if (!ItemKeys.TryGetItemId(tsmItemString, out int id))
                return (0, false);
            string key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);

            if (!_realmValues.TryGetValue(scope, out var realm))
                _realmValues[scope] = realm = _store.QueryLatestValues(scope, "marketValue");
            if (realm.TryGetValue(key, out var v) && v > 0)
                return (v * count, true);

            _regionValues ??= LoadRegionValues();
            if (_regionValues.TryGetValue(key, out v) && v > 0)
                return (v * count, true);

            if (_meta != null && _meta.TryGetMeta(key, out var meta) && meta.SellPrice > 0)
                return (meta.SellPrice * count, true);

            return (0, false);
        }

        private Dictionary<string, long> LoadRegionValues()
        {
            var regionScope = _store.ListSeries().FirstOrDefault(s => s.field == "regionMarketValue").scope;
            return regionScope == null ? new Dictionary<string, long>() : _store.QueryLatestValues(regionScope, "regionMarketValue");
        }
    }
}
