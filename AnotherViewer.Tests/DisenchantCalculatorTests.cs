using System.Collections.Generic;
using AnotherViewer.Core.Disenchant;
using AnotherViewer.Core.Models;
using Xunit;

namespace AnotherViewer.Tests
{
    public class DisenchantCalculatorTests
    {
        // All numbers are made up.
        private const string Lua = @"
DATA.Forever = {
	[""i:9001""] = {
		sourceInfo = {
			{class = Disenchant.ITEM_CLASSES.ARMOR, quality = 2, minItemLevel = 10, maxItemLevel = 20, matRate = 0.75, minAmount = 1, maxAmount = 2, amountOfMats = 1.5},
			{class = Disenchant.ITEM_CLASSES.WEAPON, quality = 2, minItemLevel = 10, maxItemLevel = 20, matRate = 0.75, minAmount = 1, maxAmount = 2, amountOfMats = 1},
		},
	},
	[""i:9002""] = {
		sourceInfo = {
			{class = Disenchant.ITEM_CLASSES.ARMOR, quality = 2, minItemLevel = 10, maxItemLevel = 20, matRate = 0.1, minAmount = 1, maxAmount = 1, amountOfMats = 0.1},
		},
	},
}";
        private const string NonDe = @"NonDisenchantable.All = { [""i:777""] = true, }";

        private static readonly DisenchantTable Table = DisenchantTable.Parse(Lua, NonDe);

        private static ItemRow Row(int id, long? buyout = null, long? market = null, int cls = 4, int quality = 2, int ilvl = 15)
        {
            var r = new ItemRow(id.ToString(), new Dictionary<string, long?> { ["minBuyout"] = buyout, ["marketValue"] = market });
            r.Meta = new ItemMeta(quality, cls, 0, 0, ilvl);
            return r;
        }

        private static Dictionary<int, ItemRow> Realm(params ItemRow[] rows)
        {
            var d = new Dictionary<int, ItemRow>();
            foreach (var r in rows) d[r.ItemId!.Value] = r;
            return d;
        }

        [Fact]
        public void Value_SumsAmountTimesPrice_ForTheMatchingEntry()
        {
            var item = Row(100);
            var res = DisenchantCalculator.Value(item, Table, Realm(Row(9001, market: 1000), Row(9002, market: 5555)));
            Assert.NotNull(res);
            // 1.5 * 1000 + 0.1 * 5555 = 2055.5 -> 2056
            Assert.Equal(2056, res!.Value);
            Assert.Equal(2, res.Materials.Count);
            Assert.Equal((9001, 1.5, 1000L), res.Materials[0]);
        }

        [Fact]
        public void Value_UsesMarketThenMinBuyout()
        {
            var realm = Realm(Row(9001, buyout: 800, market: 0), Row(9002, buyout: 300, market: 400));
            var res = DisenchantCalculator.Value(Row(100), Table, realm)!;
            Assert.Equal(800L, res.Materials[0].Price);
            Assert.Equal(400L, res.Materials[1].Price);
        }

        [Theory]
        [InlineData(10)]
        [InlineData(20)]
        public void Value_MatchesAtBothItemLevelBounds(int ilvl)
        {
            var res = DisenchantCalculator.Value(Row(100, ilvl: ilvl), Table, Realm(Row(9001, market: 10), Row(9002, market: 10)));
            Assert.NotNull(res);
        }

        [Theory]
        [InlineData(9)]
        [InlineData(21)]
        public void Value_OutsideEveryRange_IsNull(int ilvl)
        {
            Assert.Null(DisenchantCalculator.Value(Row(100, ilvl: ilvl), Table, Realm(Row(9001, market: 10), Row(9002, market: 10))));
        }

        [Fact]
        public void Value_AnyMaterialUnpriced_IsNull()
        {
            Assert.Null(DisenchantCalculator.Value(Row(100), Table, Realm(Row(9001, market: 10))));
            Assert.Null(DisenchantCalculator.Value(Row(100), Table, Realm(Row(9001, market: 10), Row(9002, buyout: 0, market: 0))));
        }

        [Fact]
        public void Value_NonDisenchantable_IsNull()
        {
            Assert.Null(DisenchantCalculator.Value(Row(777), Table, Realm(Row(9001, market: 10), Row(9002, market: 10))));
        }

        [Fact]
        public void Value_WrongClassOrNoItemLevel_IsNull()
        {
            var realm = Realm(Row(9001, market: 10), Row(9002, market: 10));
            Assert.Null(DisenchantCalculator.Value(Row(100, cls: 7), Table, realm));
            Assert.Null(DisenchantCalculator.Value(Row(100, ilvl: 0), Table, realm));
            Assert.Null(DisenchantCalculator.Value(Row(100, quality: 5), Table, realm));
            var noMeta = new ItemRow("100", new Dictionary<string, long?>());
            Assert.Null(DisenchantCalculator.Value(noMeta, Table, realm));
        }

        [Fact]
        public void Value_WeaponUsesWeaponEntries()
        {
            var res = DisenchantCalculator.Value(Row(100, cls: 2), Table, Realm(Row(9001, market: 1000)))!;
            Assert.Equal(1000, res.Value);
            Assert.Single(res.Materials);
        }

        [Fact]
        public void Profit_AppliesTheCutAndIsNullWhenNotPositive()
        {
            var r = new DisenchantResult(10000, new List<(int, double, long)>());
            Assert.Equal(500, DisenchantCalculator.Profit(r, 9000));
            Assert.Null(DisenchantCalculator.Profit(r, 9500));
            Assert.Null(DisenchantCalculator.Profit(r, 0));
            Assert.Null(DisenchantCalculator.Profit(null, 100));
        }
    }
}
