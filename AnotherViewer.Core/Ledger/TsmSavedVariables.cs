using System.Globalization;
using System.Text;

namespace AnotherViewer.Core.Ledger
{
    public enum LedgerKind { Sale, Buy, Expired, Cancelled, Income, Expense }

    /// <summary>
    /// One accounting record from TSM. Sale/Buy: <c>Price</c> is per item (already after the auction house cut for
    /// auction sales). Expired/Cancelled: <c>Price</c> 0, other player and source empty. Income/Expense: no item,
    /// <c>Price</c> is the amount and <c>Source</c> the record's type ("Money Transfer", "Repair Bill", ...).
    /// </summary>
    public sealed record LedgerRecord(LedgerKind Kind, string Realm, string ItemString, int StackSize, int Quantity,
        long Price, string OtherPlayer, string Player, long Time, string Source);

    /// <summary>A character of the TSM account: gold now, gold log and inventory per location (Bags, Bank, Mail, Auction).</summary>
    public sealed record TsmCharacter(string Name, string Faction, string Realm, long Money,
        IReadOnlyList<(long Minute, long Copper)> GoldLog,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Inventory);

    public sealed record TsmSavedData(IReadOnlyList<LedgerRecord> Records, IReadOnlyList<TsmCharacter> Characters,
        long WarbankMoney, IReadOnlyDictionary<string, int> WarbankInventory,
        IReadOnlyList<(long Minute, long Copper)> WarbankGoldLog, int SkippedEntries,
        IReadOnlyDictionary<string, IReadOnlyDictionary<int, IReadOnlySet<string>>> KnownRecipes);

    /// <summary>
    /// Read-only reader for TSM's <c>TradeSkillMaster.lua</c> SavedVariables file. A small scanner (no Lua
    /// interpreter): each top-level <c>["scope@name@section@key"] = value</c> entry is located, only the keys the
    /// ledger needs are decoded, everything else is skipped. Malformed entries are skipped and counted, never fatal;
    /// a truncated file yields what was complete.
    /// </summary>
    public static class TsmSavedVariables
    {
        private static readonly Dictionary<string, string> InventoryKeys = new(StringComparer.Ordinal)
        {
            ["bagQuantity"] = "Bags", ["bankQuantity"] = "Bank", ["mailQuantity"] = "Mail", ["auctionQuantity"] = "Auction",
        };

        public static TsmSavedData ReadFile(string path)
        {
            const int maxRetries = 3;
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var reader = new StreamReader(fs, Encoding.UTF8);
                    return Parse(reader.ReadToEnd());
                }
                catch (IOException) when (attempt < maxRetries)
                {
                    Thread.Sleep(500);   // TSM may be writing the file (logout)
                }
            }
        }

        /// <summary>The configured path if it exists; else the newest TradeSkillMaster.lua of any account next to the AppData file's flavour folder; else null.</summary>
        public static string? FindFile(string? appDataPath, string? configuredPath)
        {
            if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
                return configuredPath;

            var flavour = WowPaths.FlavourDirectory(appDataPath);
            if (flavour == null)
                return null;
            var accounts = Path.Combine(flavour.FullName, "WTF", "Account");
            if (!Directory.Exists(accounts))
                return null;

            string? best = null;
            DateTime bestTime = DateTime.MinValue;
            try
            {
                foreach (var account in Directory.EnumerateDirectories(accounts))
                {
                    var candidate = Path.Combine(account, "SavedVariables", "TradeSkillMaster.lua");
                    if (!File.Exists(candidate))
                        continue;
                    var time = File.GetLastWriteTimeUtc(candidate);
                    if (best == null || time > bestTime)
                    {
                        best = candidate;
                        bestTime = time;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return best;
        }

        private sealed class CharacterBuilder
        {
            public string Name = "", Faction = "", Realm = "";
            public long Money;
            public IReadOnlyList<(long, long)> GoldLog = Array.Empty<(long, long)>();
            public Dictionary<string, IReadOnlyDictionary<string, int>> Inventory = new();
        }

        public static TsmSavedData Parse(string content)
        {
            var records = new List<LedgerRecord>();
            var characters = new Dictionary<string, CharacterBuilder>(StringComparer.Ordinal);
            long warbankMoney = 0;
            IReadOnlyDictionary<string, int> warbankInventory = new Dictionary<string, int>();
            IReadOnlyList<(long, long)> warbankGold = Array.Empty<(long, long)>();
            int skipped = 0;
            var known = new Dictionary<string, IReadOnlyDictionary<int, IReadOnlySet<string>>>(StringComparer.Ordinal);

            if (!string.IsNullOrEmpty(content))
            {
                var scan = new LuaScanner(content, content.IndexOf('{') + 1);
                if (content.IndexOf('{') >= 0)
                {
                    while (scan.NextEntry(out var key, out var value, ref skipped))
                    {
                        var parts = key.Split('@');
                        if (parts.Length != 4)
                            continue;
                        string scope = parts[0], name = parts[1], section = parts[2], field = parts[3];
                        if (section != "internalData")
                            continue;

                        if (scope == "r")
                        {
                            LedgerKind? kind = field switch
                            {
                                "csvSales" => LedgerKind.Sale,
                                "csvBuys" => LedgerKind.Buy,
                                "csvExpired" => LedgerKind.Expired,
                                "csvCancelled" => LedgerKind.Cancelled,
                                "csvIncome" => LedgerKind.Income,
                                "csvExpense" => LedgerKind.Expense,
                                _ => null,
                            };
                            if (kind != null && value.Kind == LuaKind.String)
                                ReadCsv(kind.Value, name, value.Text, records, ref skipped);
                        }
                        else if (scope == "s")
                        {
                            if (!TryParseCharacterKey(name, out var charName, out var faction, out var realm))
                                continue;
                            if (field != "money" && field != "goldLog" && !InventoryKeys.ContainsKey(field))
                                continue;
                            if (!characters.TryGetValue(name, out var c))
                                characters[name] = c = new CharacterBuilder { Name = charName, Faction = faction, Realm = realm };
                            if (field == "money")
                                c.Money = value.AsLong();
                            else if (field == "goldLog" && value.Kind == LuaKind.String)
                                c.GoldLog = ReadGoldLog(value.Text, ref skipped);
                            else if (InventoryKeys.TryGetValue(field, out var location) && value.Kind == LuaKind.Table)
                                c.Inventory[location] = ReadQuantities(value.Text, ref skipped);
                        }
                        else if (scope == "f")
                        {
                            if (field == "crafts" && value.Kind == LuaKind.Table)
                                known[name] = ReadCrafts(value.Text, ref skipped);
                        }
                        else if (scope == "g")
                        {
                            if (field == "warbankMoney")
                                warbankMoney = value.AsLong();
                            else if (field == "warbankQuantity" && value.Kind == LuaKind.Table)
                                warbankInventory = ReadQuantities(value.Text, ref skipped);
                            else if (field == "warbankGoldLog" && value.Kind == LuaKind.String)
                                warbankGold = ReadGoldLog(value.Text, ref skipped);
                        }
                    }
                }
            }

            var chars = characters.Values
                .Select(c => new TsmCharacter(c.Name, c.Faction, c.Realm, c.Money, c.GoldLog, c.Inventory))
                .ToList();
            return new TsmSavedData(records, chars, warbankMoney, warbankInventory, warbankGold, skipped, known);
        }

        private static bool TryParseCharacterKey(string key, out string name, out string faction, out string realm)
        {
            name = faction = realm = "";
            var parts = key.Split(" - ");
            if (parts.Length < 3)
                return false;
            realm = parts[^1];
            faction = parts[^2];
            name = string.Join(" - ", parts.Take(parts.Length - 2));
            return name.Length > 0;
        }

        private static IEnumerable<string[]> CsvRows(string csv)
        {
            bool first = true;
            foreach (var raw in csv.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (first)
                {
                    first = false;   // header
                    continue;
                }
                if (line.Length == 0)
                    continue;
                yield return line.Split(',');
            }
        }

        private static void ReadCsv(LedgerKind kind, string realm, string csv, List<LedgerRecord> into, ref int skipped)
        {
            foreach (var f in CsvRows(csv))
            {
                LedgerRecord? record = null;
                switch (kind)
                {
                    case LedgerKind.Sale:
                    case LedgerKind.Buy:
                        if (f.Length == 8 && int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var stack) && int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var qty)
                            && long.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var price) && long.TryParse(f[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out var time))
                            record = new LedgerRecord(kind, realm, f[0], stack, qty, price, f[4], f[5], time, f[7]);
                        break;
                    case LedgerKind.Expired:
                    case LedgerKind.Cancelled:
                        if (f.Length == 5 && int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out stack) && int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out qty) && long.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out time))
                            record = new LedgerRecord(kind, realm, f[0], stack, qty, 0, "", f[3], time, "");
                        break;
                    default:   // Income, Expense
                        if (f.Length == 5 && long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount) && long.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out time))
                            record = new LedgerRecord(kind, realm, "", 0, 0, amount, f[2], f[3], time, f[0]);
                        break;
                }
                if (record != null)
                    into.Add(record);
                else
                    skipped++;
            }
        }

        private static IReadOnlyList<(long, long)> ReadGoldLog(string csv, ref int skipped)
        {
            var list = new List<(long, long)>();
            foreach (var f in CsvRows(csv))
            {
                if (f.Length == 2 && long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minute) && long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var copper))
                    list.Add((minute, copper));
                else
                    skipped++;
            }
            return list;
        }

        // ["c:<spellId>"] = { ..., ["players"] = { ["Name"] = true, }, }
        private static Dictionary<int, IReadOnlySet<string>> ReadCrafts(string tableSource, ref int skipped)
        {
            var result = new Dictionary<int, IReadOnlySet<string>>();
            var scan = new LuaScanner(tableSource, tableSource.IndexOf('{') + 1);
            while (scan.NextEntry(out var key, out var value, ref skipped))
            {
                if (value.Kind != LuaKind.Table || !key.StartsWith("c:", StringComparison.Ordinal)
                    || !int.TryParse(key.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out int spell))
                    continue;
                var players = new HashSet<string>(StringComparer.Ordinal);
                var inner = new LuaScanner(value.Text, value.Text.IndexOf('{') + 1);
                int ignored = 0;
                while (inner.NextEntry(out var field, out var fieldValue, ref ignored))
                {
                    if (field != "players" || fieldValue.Kind != LuaKind.Table)
                        continue;
                    var names = new LuaScanner(fieldValue.Text, fieldValue.Text.IndexOf('{') + 1);
                    while (names.NextEntry(out var name, out var flag, ref ignored))
                        if (flag.Kind == LuaKind.Bool && flag.Text == "true")
                            players.Add(name);
                }
                result[spell] = players;
            }
            return result;
        }

        private static Dictionary<string, int> ReadQuantities(string tableSource, ref int skipped)
        {
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            var scan = new LuaScanner(tableSource, tableSource.IndexOf('{') + 1);
            while (scan.NextEntry(out var key, out var value, ref skipped))
            {
                if (value.Kind == LuaKind.Number && value.AsLong() is > 0 and var n)
                    result[key] = (int)Math.Min(n, int.MaxValue);
            }
            return result;
        }

        private enum LuaKind { String, Number, Bool, Table, Other }

        private readonly record struct LuaValue(LuaKind Kind, string Text)
        {
            public long AsLong()
            {
                if (Kind != LuaKind.Number)
                    return 0;
                if (long.TryParse(Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l))
                    return l;
                return double.TryParse(Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (long)Math.Round(d) : 0;
            }
        }

        /// <summary>Walks the entries of one Lua table body: <c>["key"] = value,</c>. Tables come back as their raw source text.</summary>
        private sealed class LuaScanner
        {
            private readonly string _s;
            private int _i;

            public LuaScanner(string s, int start)
            {
                _s = s;
                _i = Math.Max(0, start);
            }

            /// <summary>Reads the next entry. Returns false at the closing brace or the end (also for a truncated file).</summary>
            public bool NextEntry(out string key, out LuaValue value, ref int skipped)
            {
                key = "";
                value = default;
                while (true)
                {
                    SkipSeparators();
                    if (_i >= _s.Length || _s[_i] == '}')
                        return false;

                    if (_s[_i] != '[' || _i + 1 >= _s.Length || _s[_i + 1] != '"')
                    {
                        skipped++;   // unexpected syntax: resynchronise at the next line
                        int nl = _s.IndexOf('\n', _i);
                        if (nl < 0)
                            return false;
                        _i = nl + 1;
                        continue;
                    }

                    _i++;
                    if (!TryReadString(out key))
                        return false;
                    if (_i >= _s.Length || _s[_i] != ']')
                        return false;
                    _i++;
                    SkipWhitespace();
                    if (_i >= _s.Length || _s[_i] != '=')
                        return false;
                    _i++;
                    SkipWhitespace();
                    if (_i >= _s.Length)
                        return false;

                    char c = _s[_i];
                    if (c == '"')
                    {
                        if (!TryReadString(out var text))
                            return false;
                        value = new LuaValue(LuaKind.String, text);
                        return true;
                    }
                    if (c == '{')
                    {
                        int end = MatchBrace(_i);
                        if (end < 0)
                            return false;
                        value = new LuaValue(LuaKind.Table, _s.Substring(_i, end - _i + 1));
                        _i = end + 1;
                        return true;
                    }

                    int start = _i;
                    while (_i < _s.Length && _s[_i] != ',' && _s[_i] != '\n' && _s[_i] != '}')
                        _i++;
                    var token = _s.Substring(start, _i - start).Trim();
                    var kind = token is "true" or "false" ? LuaKind.Bool
                        : token.Length > 0 && (char.IsDigit(token[0]) || token[0] == '-') ? LuaKind.Number : LuaKind.Other;
                    value = new LuaValue(kind, token);
                    return true;
                }
            }

            private void SkipWhitespace()
            {
                while (_i < _s.Length && char.IsWhiteSpace(_s[_i]))
                    _i++;
            }

            private void SkipSeparators()
            {
                while (_i < _s.Length && (char.IsWhiteSpace(_s[_i]) || _s[_i] == ','))
                    _i++;
            }

            /// <summary>Reads a quoted string; <c>_i</c> is on the opening quote. False when the closing quote is missing.</summary>
            private bool TryReadString(out string text)
            {
                text = "";
                if (_i >= _s.Length || _s[_i] != '"')
                    return false;
                var sb = new StringBuilder();
                int i = _i + 1;
                while (i < _s.Length)
                {
                    char c = _s[i];
                    if (c == '"')
                    {
                        text = sb.ToString();
                        _i = i + 1;
                        return true;
                    }
                    if (c == '\\' && i + 1 < _s.Length)
                    {
                        char n = _s[++i];
                        sb.Append(n switch { 'n' => '\n', 't' => '\t', 'r' => '\r', _ => n });
                    }
                    else
                        sb.Append(c);
                    i++;
                }
                return false;   // truncated
            }

            /// <summary>Index of the brace closing the one at <paramref name="open"/>, honouring strings; -1 when missing.</summary>
            private int MatchBrace(int open)
            {
                int depth = 0;
                for (int i = open; i < _s.Length; i++)
                {
                    char c = _s[i];
                    if (c == '"')
                    {
                        i++;
                        while (i < _s.Length && _s[i] != '"')
                        {
                            if (_s[i] == '\\')
                                i++;
                            i++;
                        }
                    }
                    else if (c == '{')
                        depth++;
                    else if (c == '}' && --depth == 0)
                        return i;
                }
                return -1;
            }
        }
    }
}
