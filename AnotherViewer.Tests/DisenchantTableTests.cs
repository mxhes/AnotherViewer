using System;
using System.IO;
using System.Linq;
using AnotherViewer.Core.Disenchant;
using Xunit;

namespace AnotherViewer.Tests
{
    public class DisenchantTableTests
    {
        // Hand-written fixture with made-up numbers (not TSM data).
        private const string Lua = @"
local Disenchant = {}
local DATA = {}
DATA.Vanilla = {
	[""i:1111""] = { -- Vanilla Dust { not a brace for us }
		sourceInfo = {
			{class = Disenchant.ITEM_CLASSES.ARMOR, quality = 2, minItemLevel = 1, maxItemLevel = 5, matRate = 0.5, minAmount = 1, maxAmount = 2, amountOfMats = 9.5},
		},
	},
}
DATA.Forever = {
	-- Dust
	[""i:9001""] = { -- Test Dust
		minLevel = 1,
		maxLevel = 99,
		sourceInfo = {
			{class = Disenchant.ITEM_CLASSES.ARMOR, quality = 2, minItemLevel = 10, maxItemLevel = 20, matRate = 0.75, minAmount = 1, maxAmount = 2, amountOfMats = 1.25},
			{class = Disenchant.ITEM_CLASSES.WEAPON, quality = 3, minItemLevel = 21, maxItemLevel = 30, matRate = 0.1, minAmount = 1, maxAmount = 1, amountOfMats = 0.5},
		},
	},
	[""i:9002""] = { -- Test Essence
		sourceInfo = {
			{class = Disenchant.ITEM_CLASSES.PROFESSION, quality = 2, minItemLevel = 1, maxItemLevel = 99, matRate = 1, minAmount = 1, maxAmount = 1, amountOfMats = 7},
			{class = Disenchant.ITEM_CLASSES.ARMOR, quality = 2, minItemLevel = 10, maxItemLevel = 20, matRate = 0.1, minAmount = 1, maxAmount = 1, amountOfMats = 0.1},
		},
	},
}
DATA.BCC = {
	[""i:2222""] = { -- BCC Dust
		sourceInfo = {
			{class = Disenchant.ITEM_CLASSES.WEAPON, quality = 4, minItemLevel = 1, maxItemLevel = 5, matRate = 0.5, minAmount = 1, maxAmount = 2, amountOfMats = 8.5},
		},
	},
}
";

        private const string NonDe = @"
local NonDisenchantable = {}
NonDisenchantable.All = {
	[""i:5001""] = true,
	[""i:5002""] = true,
}
";

        [Fact]
        public void Parse_ReadsOnlyTheForeverSection()
        {
            var t = DisenchantTable.Parse(Lua, null);
            Assert.Equal(3, t.Sources.Count);
            Assert.DoesNotContain(t.Sources, s => s.MaterialId == 1111 || s.MaterialId == 2222);
            Assert.Equal(new[] { 9001, 9002 }, t.Sources.Select(s => s.MaterialId).Distinct().OrderBy(x => x));
            Assert.False(t.IsEmpty);
        }

        [Fact]
        public void Parse_MapsArmorTo4AndWeaponTo2_IgnoresProfession()
        {
            var t = DisenchantTable.Parse(Lua, null);
            var armor = t.Sources.First(s => s.MaterialId == 9001 && s.ClassId == 4);
            Assert.Equal(new DisenchantSource(9001, 4, 2, 10, 20, 1.25), armor);
            var weapon = t.Sources.Single(s => s.ClassId == 2);
            Assert.Equal(new DisenchantSource(9001, 2, 3, 21, 30, 0.5), weapon);
            Assert.DoesNotContain(t.Sources, s => s.AmountOfMats == 7);
        }

        [Fact]
        public void Parse_ReadsNonDisenchantableIds()
        {
            var t = DisenchantTable.Parse(Lua, NonDe);
            Assert.Equal(new[] { 5001, 5002 }, t.NonDisenchantable.OrderBy(x => x));
        }

        [Fact]
        public void Parse_NoForeverSection_IsEmpty()
        {
            Assert.True(DisenchantTable.Parse("DATA.Vanilla = {}", null).IsEmpty);
        }

        [Fact]
        public void Load_MissingInstall_ReturnsNullAndSaysWhere()
        {
            var root = Path.Combine(Path.GetTempPath(), "de-" + Guid.NewGuid().ToString("N"));
            var appData = Path.Combine(root, "_forever_", "Interface", "AddOns", "TradeSkillMaster_AppHelper", "AppData.lua");
            var t = DisenchantTable.Load(appData, out var lookedIn);
            Assert.Null(t);
            Assert.Contains("TradeSkillMaster", lookedIn);
        }

        [Fact]
        public void Load_ReadsFilesFromTheInstall()
        {
            var root = Path.Combine(Path.GetTempPath(), "de-" + Guid.NewGuid().ToString("N"));
            try
            {
                var addons = Path.Combine(root, "_forever_", "Interface", "AddOns");
                var data = Path.Combine(addons, "TradeSkillMaster", "LibTSMData");
                Directory.CreateDirectory(Path.Combine(data, "Destroy"));
                Directory.CreateDirectory(Path.Combine(data, "Item"));
                File.WriteAllText(Path.Combine(data, "Destroy", "Disenchant.lua"), Lua);
                File.WriteAllText(Path.Combine(data, "Item", "NonDisenchantable.lua"), NonDe);
                var appData = Path.Combine(addons, "TradeSkillMaster_AppHelper", "AppData.lua");

                var t = DisenchantTable.Load(appData, out _);
                Assert.NotNull(t);
                Assert.Equal(3, t!.Sources.Count);
                Assert.Contains(5001, t.NonDisenchantable);
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void Load_NullPath_ReturnsNull()
        {
            Assert.Null(DisenchantTable.Load(null, out _));
        }
    }
}
