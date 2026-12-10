using System.Data.SQLite;
using System.Globalization;

namespace AnotherViewer.Core.Ledger
{
    /// <summary>One net-worth sample: gold plus inventory value for a realm-faction scope on a local day.</summary>
    public sealed record NetWorthPoint(string Scope, DateOnly Day, long Gold, long ItemsValue, int ItemCount, int UnpricedCount, DateTimeOffset TakenUtc);

    /// <summary>
    /// TSM accounting records, gold logs and daily net-worth points, kept in the same SQLite file as the price history.
    /// Imports are idempotent and run in one transaction each, so the viewer and the collector may import the same file.
    /// <see cref="HistoryStore.ClearAll"/> and thinning never touch these tables.
    /// </summary>
    public sealed class LedgerStore
    {
        private readonly HistoryStore _store;

        public LedgerStore(HistoryStore store)
        {
            _store = store;
            using var connection = _store.OpenConnection();
            using var command = new SQLiteCommand(@"
                CREATE TABLE IF NOT EXISTS ledger_record (
                  realm        TEXT    NOT NULL,
                  kind         INTEGER NOT NULL,
                  item_string  TEXT    NOT NULL,
                  stack_size   INTEGER NOT NULL,
                  quantity     INTEGER NOT NULL,
                  price        INTEGER NOT NULL,
                  other_player TEXT    NOT NULL,
                  player       TEXT    NOT NULL,
                  time         INTEGER NOT NULL,
                  source       TEXT    NOT NULL,
                  occurrence   INTEGER NOT NULL,
                  PRIMARY KEY (realm, kind, item_string, stack_size, quantity, price, other_player, player, time, source, occurrence)
                );
                CREATE INDEX IF NOT EXISTS ix_ledger_record_time ON ledger_record (realm, time);
                CREATE TABLE IF NOT EXISTS ledger_gold (
                  owner  TEXT    NOT NULL,
                  minute INTEGER NOT NULL,
                  copper INTEGER NOT NULL,
                  PRIMARY KEY (owner, minute)
                ) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS ledger_networth (
                  scope       TEXT    NOT NULL,
                  day         TEXT    NOT NULL,
                  gold        INTEGER NOT NULL,
                  items_value INTEGER NOT NULL,
                  item_count  INTEGER NOT NULL,
                  unpriced    INTEGER NOT NULL,
                  taken_utc   INTEGER NOT NULL,
                  PRIMARY KEY (scope, day)
                ) WITHOUT ROWID;", connection);
            command.ExecuteNonQuery();
        }

        /// <summary>Adds records not stored yet; returns how many rows were added. The k-th identical record of one call gets occurrence k.</summary>
        public int ImportRecords(IEnumerable<LedgerRecord> records)
        {
            using var connection = _store.OpenConnection();
            using var transaction = connection.BeginTransaction();
            using var command = new SQLiteCommand(@"
                INSERT OR IGNORE INTO ledger_record
                  (realm, kind, item_string, stack_size, quantity, price, other_player, player, time, source, occurrence)
                VALUES (@realm, @kind, @item, @stack, @qty, @price, @other, @player, @time, @source, @occ)", connection, transaction);
            var realm = command.Parameters.Add("@realm", System.Data.DbType.String);
            var kind = command.Parameters.Add("@kind", System.Data.DbType.Int32);
            var item = command.Parameters.Add("@item", System.Data.DbType.String);
            var stack = command.Parameters.Add("@stack", System.Data.DbType.Int32);
            var qty = command.Parameters.Add("@qty", System.Data.DbType.Int32);
            var price = command.Parameters.Add("@price", System.Data.DbType.Int64);
            var other = command.Parameters.Add("@other", System.Data.DbType.String);
            var player = command.Parameters.Add("@player", System.Data.DbType.String);
            var time = command.Parameters.Add("@time", System.Data.DbType.Int64);
            var source = command.Parameters.Add("@source", System.Data.DbType.String);
            var occ = command.Parameters.Add("@occ", System.Data.DbType.Int32);

            var seen = new Dictionary<LedgerRecord, int>();
            int added = 0;
            foreach (var r in records)
            {
                seen.TryGetValue(r, out int k);
                seen[r] = k + 1;
                realm.Value = r.Realm;
                kind.Value = (int)r.Kind;
                item.Value = r.ItemString;
                stack.Value = r.StackSize;
                qty.Value = r.Quantity;
                price.Value = r.Price;
                other.Value = r.OtherPlayer;
                player.Value = r.Player;
                time.Value = r.Time;
                source.Value = r.Source;
                occ.Value = k;
                added += command.ExecuteNonQuery();
            }
            transaction.Commit();
            return added;
        }

        /// <summary>Adds gold-log points of an owner (a character name or "Warbank") not stored yet; returns how many were added.</summary>
        public int ImportGoldLog(string owner, IEnumerable<(long Minute, long Copper)> points)
        {
            using var connection = _store.OpenConnection();
            using var transaction = connection.BeginTransaction();
            using var command = new SQLiteCommand(
                "INSERT OR IGNORE INTO ledger_gold (owner, minute, copper) VALUES (@owner, @minute, @copper)", connection, transaction);
            command.Parameters.AddWithValue("@owner", owner);
            var minute = command.Parameters.Add("@minute", System.Data.DbType.Int64);
            var copper = command.Parameters.Add("@copper", System.Data.DbType.Int64);
            int added = 0;
            foreach (var (m, c) in points)
            {
                minute.Value = m;
                copper.Value = c;
                added += command.ExecuteNonQuery();
            }
            transaction.Commit();
            return added;
        }

        /// <summary>Stores the point, replacing the one of the same scope and day.</summary>
        public void SaveNetWorth(NetWorthPoint point)
        {
            using var connection = _store.OpenConnection();
            using var command = new SQLiteCommand(@"
                INSERT INTO ledger_networth (scope, day, gold, items_value, item_count, unpriced, taken_utc)
                VALUES (@scope, @day, @gold, @value, @count, @unpriced, @taken)
                ON CONFLICT (scope, day) DO UPDATE SET gold = excluded.gold, items_value = excluded.items_value,
                  item_count = excluded.item_count, unpriced = excluded.unpriced, taken_utc = excluded.taken_utc", connection);
            command.Parameters.AddWithValue("@scope", point.Scope);
            command.Parameters.AddWithValue("@day", point.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@gold", point.Gold);
            command.Parameters.AddWithValue("@value", point.ItemsValue);
            command.Parameters.AddWithValue("@count", point.ItemCount);
            command.Parameters.AddWithValue("@unpriced", point.UnpricedCount);
            command.Parameters.AddWithValue("@taken", point.TakenUtc.ToUnixTimeSeconds());
            command.ExecuteNonQuery();
        }

        public IReadOnlyList<LedgerRecord> GetRecords(string realm, long fromTime)
        {
            var list = new List<LedgerRecord>();
            using var connection = _store.OpenConnection();
            using var command = new SQLiteCommand(@"
                SELECT kind, realm, item_string, stack_size, quantity, price, other_player, player, time, source
                FROM ledger_record WHERE realm = @realm AND time >= @from ORDER BY time, rowid", connection);
            command.Parameters.AddWithValue("@realm", realm);
            command.Parameters.AddWithValue("@from", fromTime);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                list.Add(new LedgerRecord((LedgerKind)reader.GetInt32(0), reader.GetString(1), reader.GetString(2),
                    reader.GetInt32(3), reader.GetInt32(4), reader.GetInt64(5), reader.GetString(6), reader.GetString(7),
                    reader.GetInt64(8), reader.GetString(9)));
            return list;
        }

        public IReadOnlyList<(long Minute, long Copper)> GetGoldLog(string owner)
        {
            var list = new List<(long, long)>();
            using var connection = _store.OpenConnection();
            using var command = new SQLiteCommand("SELECT minute, copper FROM ledger_gold WHERE owner = @owner ORDER BY minute", connection);
            command.Parameters.AddWithValue("@owner", owner);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                list.Add((reader.GetInt64(0), reader.GetInt64(1)));
            return list;
        }

        public IReadOnlyList<NetWorthPoint> GetNetWorth(string scope)
        {
            var list = new List<NetWorthPoint>();
            using var connection = _store.OpenConnection();
            using var command = new SQLiteCommand(
                "SELECT day, gold, items_value, item_count, unpriced, taken_utc FROM ledger_networth WHERE scope = @scope ORDER BY day", connection);
            command.Parameters.AddWithValue("@scope", scope);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                list.Add(new NetWorthPoint(scope, DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    reader.GetInt64(1), reader.GetInt64(2), reader.GetInt32(3), reader.GetInt32(4),
                    DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(5))));
            return list;
        }
    }
}
