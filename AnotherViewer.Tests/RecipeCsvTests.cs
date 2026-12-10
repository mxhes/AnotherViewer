using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core.Crafting;

namespace AnotherViewer.Tests
{
    public class RecipeCsvTests
    {
        private static Recipe Sample(int spell = 100, string name = "Copper Bar") =>
            new(spell, name, 164, "Blacksmithing", 2840, 1,
                new[] { new RecipeMaterial(2770, 1), new RecipeMaterial(2841, 2) });

        private static string Text(params Recipe[] recipes)
        {
            var w = new StringWriter();
            RecipeCsv.Write(w, recipes);
            return w.ToString();
        }

        [Fact]
        public void Cooldown_RoundTrips_AndOldSevenFieldFilesReadAsNoCooldown()
        {
            var back = RecipeCsv.Read(new StringReader(Text(Sample() with { CooldownSeconds = 345600 })));
            Assert.Equal(345600, back.Single().CooldownSeconds);

            var old = RecipeCsv.Read(new StringReader("spell,name,professionId,profession,product,count,materials\n100,Copper Bar,164,Blacksmithing,2840,1,2770:1\n"));
            Assert.Equal(0, old.Single().CooldownSeconds);
        }

        [Fact]
        public void RoundTrip_KeepsEveryField()
        {
            var tricky = Sample(7, "Elixir of \"Giants\", Greater") with { Profession = "Alchemy, Mining" };
            var back = RecipeCsv.Read(new StringReader(Text(Sample(), tricky)));

            Assert.Equal(2, back.Count);
            Assert.Equal(Sample().Name, back[0].Name);
            Assert.Equal(new[] { new RecipeMaterial(2770, 1), new RecipeMaterial(2841, 2) }, back[0].Materials);
            Assert.Equal("Elixir of \"Giants\", Greater", back[1].Name);
            Assert.Equal("Alchemy, Mining", back[1].Profession);
            Assert.Equal(164, back[0].ProfessionId);
            Assert.Equal(2840, back[0].ProductItemId);
            Assert.Equal(1, back[0].ProductCount);
        }

        [Fact]
        public void Write_ReturnsTheCount_AndWritesTheHeaderFirst()
        {
            var w = new StringWriter();
            Assert.Equal(2, RecipeCsv.Write(w, new[] { Sample(1), Sample(2) }));
            Assert.StartsWith(RecipeCsv.Header, w.ToString());
        }

        [Fact]
        public void Read_SkipsDamagedLines_KeepsTheGoodOnes()
        {
            var text = RecipeCsv.Header + "\n" +
                "1,Good,164,Blacksmithing,2840,1,2770:1\n" +
                "x,BadSpell,164,Blacksmithing,2840,1,2770:1\n" +
                "2,TooFew,164\n" +
                "3,ZeroCount,164,Blacksmithing,2840,0,2770:1\n" +
                "4,NoMaterials,164,Blacksmithing,2840,1,\n" +
                "5,BadMaterial,164,Blacksmithing,2840,1,abc:1\n" +
                "6,ZeroMaterialCount,164,Blacksmithing,2840,1,2770:0\n" +
                "\n" +
                "7,AlsoGood,164,Blacksmithing,2841,3,2770:1;2842:4\n";

            var recipes = RecipeCsv.Read(new StringReader(text));

            Assert.Equal(new[] { 1, 7 }, recipes.Select(r => r.SpellId));
            Assert.Equal(3, recipes[1].ProductCount);
            Assert.Equal(2, recipes[1].Materials.Count);
        }

        [Fact]
        public void Read_ASingleBadMaterialInALine_DropsOnlyThatLine()
        {
            var recipes = RecipeCsv.Read(new StringReader(
                "1,Mixed,164,Blacksmithing,2840,1,2770:1;oops\n2,Fine,164,Blacksmithing,2840,1,2770:1\n"));
            Assert.Equal(new[] { 2 }, recipes.Select(r => r.SpellId));
        }

        [Fact]
        public void Read_DuplicateSpell_FirstWins()
        {
            var recipes = RecipeCsv.Read(new StringReader(
                "1,First,164,Blacksmithing,2840,1,2770:1\n1,Second,164,Blacksmithing,2841,1,2770:1\n"));
            Assert.Single(recipes);
            Assert.Equal("First", recipes[0].Name);
        }

        [Fact]
        public void Read_EmptyInput_AndHeaderOnly_ReturnEmpty()
        {
            Assert.Empty(RecipeCsv.Read(new StringReader(string.Empty)));
            Assert.Empty(RecipeCsv.Read(new StringReader(RecipeCsv.Header + "\n")));
        }

        [Fact]
        public void Read_AStrayQuote_DamagesOnlyItsOwnLine()
        {
            var text = string.Join("\n", RecipeCsv.Header,
                "1,Good One,164,Blacksmithing,2840,1,2770:2",
                "2,Bad \"Name,164,Blacksmithing,2841,1,2770:2",
                "3,Good Two,164,Blacksmithing,2842,1,2771:1") + "\n";
            var recipes = RecipeCsv.Read(new StringReader(text));

            Assert.Equal(new[] { 1, 3 }, recipes.Select(r => r.SpellId));
        }
    }
}
