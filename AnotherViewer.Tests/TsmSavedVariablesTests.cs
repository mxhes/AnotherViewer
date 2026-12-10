using System;
using System.IO;
using System.Linq;
using AnotherViewer.Core.Ledger;
using Xunit;

namespace AnotherViewer.Tests
{
    public class TsmSavedVariablesTests
    {
        // A small hand-made file in the shape of TradeSkillMaster.lua (invented names).
        internal static string Fixture(string? salesRows = null)
        {
            salesRows ??= "i:3822,1,5,1200,Stranger,Main,1700000100,Auction\\n"
                        + "i:3822,1,3,1000,Bank,Main,1700000200,Auction\\n"
                        + "i:2589,1,20,50,Merchant,Main,1700000300,Vendor";
            return "TradeSkillMasterDB = {\n"
                + "[\"_syncOwner\"] = {\n[\"x\"] = {\n[\"deep\"] = \"}\",\n},\n},\n"
                + "[\"r@Normal@internalData@csvSales\"] = \"itemString,stackSize,quantity,price,otherPlayer,player,time,source\\n" + salesRows + "\",\n"
                + "[\"r@Normal@internalData@csvBuys\"] = \"itemString,stackSize,quantity,price,otherPlayer,player,time,source\\ni:2589,1,4,40,Merchant,Main,1700000400,Vendor\",\n"
                + "[\"r@Normal@internalData@csvExpired\"] = \"itemString,stackSize,quantity,player,time\\ni:3822,1,2,Main,1700000500\",\n"
                + "[\"r@Normal@internalData@csvCancelled\"] = \"itemString,stackSize,quantity,player,time\",\n"
                + "[\"r@Normal@internalData@csvIncome\"] = \"type,amount,otherPlayer,player,time\\nMoney Transfer,5000,Bank,Main,1700000600\",\n"
                + "[\"r@Normal@internalData@csvExpense\"] = \"type,amount,otherPlayer,player,time\\nRepair Bill,300,,Main,1700000700\",\n"
                + "[\"s@Main - Horde - Normal@internalData@money\"] = 123456,\n"
                + "[\"s@Main - Horde - Normal@internalData@goldLog\"] = \"minute,copper\\n29915372,10000\\n29915374,0\",\n"
                + "[\"s@Main - Horde - Normal@internalData@bagQuantity\"] = {\n[\"i:6948\"] = 1,\n},\n"
                + "[\"s@Main - Horde - Normal@internalData@auctionQuantity\"] = {\n[\"i:7912\"] = 15,\n[\"i:3822\"] = 2,\n},\n"
                + "[\"s@Bank - Horde - Normal@internalData@money\"] = 900,\n"
                + "[\"s@Bank - Horde - Normal@internalData@bankQuantity\"] = {\n[\"i:11967::1:12726\"] = 4,\n},\n"
                + "[\"g@ @internalData@warbankMoney\"] = 0,\n"
                + "[\"g@ @internalData@warbankQuantity\"] = {\n},\n"
                + "}\n";
        }

        [Fact]
        public void Parse_ReadsKnownRecipes()
        {
            var crafts = "[\"f@Horde - Normal@internalData@crafts\"] = {\n"
                + "[\"c:1249958\"] = {\n[\"mats\"] = {\n[\"i:2770\"] = 2,\n},\n[\"players\"] = {\n[\"Main\"] = true,\n[\"Bank\"] = true,\n},\n},\n"
                + "[\"c:77\"] = {\n[\"players\"] = {\n[\"Bank\"] = true,\n},\n},\n},\n"
                + "[\"f@Alliance - Normal@internalData@crafts\"] = {\n[\"c:5\"] = {\n[\"players\"] = {\n[\"Elf\"] = true,\n},\n},\n},\n";
            var content = Fixture();
            content = content.Substring(0, content.LastIndexOf('}')) + crafts + "}\n";

            var data = TsmSavedVariables.Parse(content);

            var horde = data.KnownRecipes["Horde - Normal"];
            Assert.Equal(new[] { 77, 1249958 }, horde.Keys.OrderBy(k => k));
            Assert.Equal(new[] { "Bank", "Main" }, horde[1249958].OrderBy(n => n));
            Assert.Equal(new[] { "Elf" }, data.KnownRecipes["Alliance - Normal"][5]);
            Assert.Equal(0, data.SkippedEntries);
        }

        [Fact]
        public void Parse_ReadsAllRecordKinds()
        {
            var data = TsmSavedVariables.Parse(Fixture());
            Assert.Equal(3, data.Records.Count(r => r.Kind == LedgerKind.Sale));
            Assert.Single(data.Records, r => r.Kind == LedgerKind.Buy);
            Assert.Single(data.Records, r => r.Kind == LedgerKind.Expired);
            Assert.DoesNotContain(data.Records, r => r.Kind == LedgerKind.Cancelled);
            Assert.Single(data.Records, r => r.Kind == LedgerKind.Income);
            Assert.Single(data.Records, r => r.Kind == LedgerKind.Expense);
            Assert.Equal(0, data.SkippedEntries);

            var vendor = data.Records.Single(r => r.Kind == LedgerKind.Sale && r.Source == "Vendor");
            Assert.Equal("Normal", vendor.Realm);
            Assert.Equal("i:2589", vendor.ItemString);
            Assert.Equal(20, vendor.Quantity);
            Assert.Equal(1, vendor.StackSize);
            Assert.Equal(50, vendor.Price);
            Assert.Equal("Merchant", vendor.OtherPlayer);
            Assert.Equal("Main", vendor.Player);
            Assert.Equal(1700000300, vendor.Time);

            var expired = data.Records.Single(r => r.Kind == LedgerKind.Expired);
            Assert.Equal(0, expired.Price);
            Assert.Equal("", expired.Source);
            Assert.Equal(2, expired.Quantity);

            var transfer = data.Records.Single(r => r.Kind == LedgerKind.Income);
            Assert.Equal("", transfer.ItemString);
            Assert.Equal(5000, transfer.Price);
            Assert.Equal("Money Transfer", transfer.Source);
            Assert.Equal("Bank", transfer.OtherPlayer);
            var repair = data.Records.Single(r => r.Kind == LedgerKind.Expense);
            Assert.Equal("Repair Bill", repair.Source);
            Assert.Equal(300, repair.Price);
        }

        [Fact]
        public void Parse_ReadsCharactersGoldAndInventory()
        {
            var data = TsmSavedVariables.Parse(Fixture());
            Assert.Equal(2, data.Characters.Count);
            var main = data.Characters.Single(c => c.Name == "Main");
            Assert.Equal("Horde", main.Faction);
            Assert.Equal("Normal", main.Realm);
            Assert.Equal(123456, main.Money);
            Assert.Equal(new[] { (29915372L, 10000L), (29915374L, 0L) }, main.GoldLog.ToArray());
            Assert.Equal(15, main.Inventory["Auction"]["i:7912"]);
            Assert.Equal(1, main.Inventory["Bags"]["i:6948"]);
            var bank = data.Characters.Single(c => c.Name == "Bank");
            Assert.Equal(4, bank.Inventory["Bank"]["i:11967::1:12726"]);
            Assert.Equal(0, data.WarbankMoney);
            Assert.Empty(data.WarbankInventory);
        }

        [Fact]
        public void Parse_SkipsAMalformedRow_AndKeepsTheRest()
        {
            var data = TsmSavedVariables.Parse(Fixture("i:3822,1,5,1200,Stranger\\ni:2589,1,20,50,Merchant,Main,1700000300,Vendor"));
            Assert.Equal(1, data.SkippedEntries);
            Assert.Single(data.Records, r => r.Kind == LedgerKind.Sale);
            Assert.Single(data.Records, r => r.Kind == LedgerKind.Buy);
        }

        [Fact]
        public void Parse_HandlesEscapesInStrings()
        {
            var data = TsmSavedVariables.Parse(Fixture("i:3822,1,5,1200,O\\\"Neil,Main,1700000100,Ven\\\\dor"));
            var sale = data.Records.Single(r => r.Kind == LedgerKind.Sale);
            Assert.Equal("O\"Neil", sale.OtherPlayer);
            Assert.Equal("Ven\\dor", sale.Source);
        }

        [Fact]
        public void Parse_TruncatedFile_DoesNotThrow()
        {
            var full = Fixture();
            var cut = full.Substring(0, full.IndexOf("csvExpired", StringComparison.Ordinal) + 40);
            var data = TsmSavedVariables.Parse(cut);
            Assert.Equal(3, data.Records.Count(r => r.Kind == LedgerKind.Sale));
            Assert.Single(data.Records, r => r.Kind == LedgerKind.Buy);
            Assert.DoesNotContain(data.Records, r => r.Kind == LedgerKind.Expired);
        }

        [Fact]
        public void Parse_EmptyContent_GivesNothing()
        {
            var data = TsmSavedVariables.Parse("");
            Assert.Empty(data.Records);
            Assert.Empty(data.Characters);
        }

        [Fact]
        public void FindFile_PrefersTheConfiguredPath_ThenTheNewestAccount()
        {
            var root = Path.Combine(Path.GetTempPath(), "tsm-find-" + Guid.NewGuid().ToString("N"));
            try
            {
                var appData = Path.Combine(root, "_forever_", "Interface", "AddOns", "TradeSkillMaster_AppHelper", "AppData.lua");
                Directory.CreateDirectory(Path.GetDirectoryName(appData)!);
                File.WriteAllText(appData, "");
                string Make(string account, DateTime utc)
                {
                    var dir = Path.Combine(root, "_forever_", "WTF", "Account", account, "SavedVariables");
                    Directory.CreateDirectory(dir);
                    var p = Path.Combine(dir, "TradeSkillMaster.lua");
                    File.WriteAllText(p, "x");
                    File.SetLastWriteTimeUtc(p, utc);
                    return p;
                }
                Make("A", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                var b = Make("B", new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));

                Assert.Equal(b, TsmSavedVariables.FindFile(appData, null));
                Assert.Equal(b, TsmSavedVariables.FindFile(appData, ""));

                var custom = Path.Combine(root, "custom.lua");
                File.WriteAllText(custom, "x");
                Assert.Equal(custom, TsmSavedVariables.FindFile(appData, custom));
                Assert.Equal(b, TsmSavedVariables.FindFile(appData, Path.Combine(root, "missing.lua")));
                Assert.Null(TsmSavedVariables.FindFile(null, null));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }
    }
}
