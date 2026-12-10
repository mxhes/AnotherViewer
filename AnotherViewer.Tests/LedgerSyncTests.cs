using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Ledger;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Tests
{
    public class LedgerSyncTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "TsmLedgerSync_" + Guid.NewGuid().ToString("N"));
        private readonly string _lua;
        private readonly HistoryStore _history;
        private readonly SettingsManager _settings;
        private readonly LedgerSync _sync;
        private static readonly DateTime FileTime = new(2026, 12, 9, 23, 30, 0, DateTimeKind.Utc);

        public LedgerSyncTests()
        {
            Directory.CreateDirectory(_dir);
            _lua = Path.Combine(_dir, "TradeSkillMaster.lua");
            File.WriteAllText(_lua, TsmSavedVariablesTests.Fixture());
            File.SetLastWriteTimeUtc(_lua, FileTime);

            // prices: 3822 realm market 1000; 7912 only a region price 200; 6948 only a vendor price 5; 11967 nothing
            var meta = Path.Combine(_dir, "item_meta.csv");
            File.WriteAllText(meta, "id,quality,class,subclass,sellprice\n6948,1,15,0,5\n3822,1,7,0,99\n");

            _history = new HistoryStore(Path.Combine(_dir, "h.db"));
            Dataset Make(string scope, string field, string item, long value) => new("T", scope, 100,
                new[] { field }, new List<DatasetRow> { new DatasetRow(item, new[] { value }) });
            _history.InsertDatasetValues(new List<Dataset>
            {
                Make("Normal-Horde", "marketValue", "3822", 1000),
                Make("Region-Forever", "regionMarketValue", "7912", 200),
                Make("Region-Forever", "regionMarketValue", "3822", 5000),   // realm price wins for 3822
            });

            _settings = new SettingsManager(null);
            _settings.Current.TsmSavedVariablesPath = _lua;
            _settings.Current.ItemMetaCsvPath = meta;
            _sync = new LedgerSync(_history, _settings, null);
        }

        public void Dispose()
        {
            _history.Dispose();
            SQLiteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch { }
        }

        [Fact]
        public void ImportIfChanged_ImportsOnce_UntilTheFileChanges()
        {
            var first = _sync.ImportIfChanged(null);
            Assert.NotNull(first);
            Assert.Equal(_lua, first!.File);
            Assert.Equal(7, first.RecordsAdded);   // 3 sales, 1 buy, 1 expired, 1 income, 1 expense
            Assert.Equal(2, first.GoldPointsAdded);

            Assert.Null(_sync.ImportIfChanged(null));

            File.SetLastWriteTimeUtc(_lua, FileTime.AddMinutes(1));
            var again = _sync.ImportIfChanged(null);
            Assert.NotNull(again);
            Assert.Equal(0, again!.RecordsAdded);
            Assert.Equal(0, again.GoldPointsAdded);
            Assert.NotNull(_sync.LastData);
        }

        [Fact]
        public void NetWorth_UsesMarketThenRegionThenVendor_AndCountsUnpriced()
        {
            var result = _sync.ImportIfChanged(null)!;
            var point = Assert.Single(result.NetWorth);
            Assert.Equal("Normal-Horde", point.Scope);
            Assert.Equal(123456 + 900, point.Gold);
            Assert.Equal(2 * 1000 + 15 * 200 + 1 * 5, point.ItemsValue);
            Assert.Equal(4, point.ItemCount);
            Assert.Equal(1, point.UnpricedCount);
            Assert.Equal(point, Assert.Single(new LedgerStore(_history).GetNetWorth("Normal-Horde")));
        }

        [Fact]
        public void NetWorth_DayIsTheFilesLocalDay()
        {
            var point = Assert.Single(_sync.ImportIfChanged(null)!.NetWorth);
            Assert.Equal(DateOnly.FromDateTime(FileTime.ToLocalTime()), point.Day);
        }

        [Fact]
        public void MissingFile_ReturnsNull_WithoutThrowing()
        {
            _settings.Current.TsmSavedVariablesPath = Path.Combine(_dir, "nope.lua");
            Assert.Null(_sync.ImportIfChanged(null));
            Assert.Null(_sync.ImportIfChanged(Path.Combine(_dir, "no", "such", "AppData.lua")));
        }

        [Fact]
        public void Valuer_PricesByBaseItem_AndTreatsUnknownKeysAsUnpriced()
        {
            var valuer = new NetWorthValuer(_history, new CsvItemMetaProvider(_settings.Current.ItemMetaCsvPath));
            Assert.Equal((3000L, true), valuer.Value("Normal-Horde", "i:3822:0:1", 3));
            Assert.Equal((0L, false), valuer.Value("Normal-Horde", "p:77", 3));
        }
    }
}
