using System.IO;
using System.Linq;
using Xunit;
using AnotherViewer.Core.Crafting;

namespace AnotherViewer.Tests
{
    public class RecipesConverterTests
    {
        private const string EffectHeader = "ID,DifficultyID,EffectIndex,Effect,EffectItemType,EffectBasePointsF,SpellID";
        private const string ReagentHeader = "ID,SpellID,Reagent_0,Reagent_1,Reagent_2,ReagentCount_0,ReagentCount_1,ReagentCount_2";
        private const string AbilityHeader = "ID,SkillLine,Spell";
        private const string LineHeader = "DisplayName_lang,ID,CategoryID";
        private const string NameHeader = "ID,Name_lang";

        private static StringReader T(string header, params string[] rows) => new(header + "\n" + string.Join("\n", rows) + "\n");

        private static System.Collections.Generic.List<Recipe> Build(
            string[] effects, string[] reagents, string[] abilities, string[] lines, string[] names) =>
            RecipesConverter.Build(T(EffectHeader, effects), T(ReagentHeader, reagents), T(AbilityHeader, abilities), T(LineHeader, lines), T(NameHeader, names));

        // spell 100 makes item 2840 from 2 x 2770 and 1 x 2771; taught by Blacksmithing (164, category 11)
        private static readonly string[] Effect = { "1,0,0,24,2840,1,100" };
        private static readonly string[] Reagents = { "1,100,2770,2771,0,2,1,0" };
        private static readonly string[] Abilities = { "1,164,100" };
        private static readonly string[] Lines = { "Blacksmithing,164,11" };
        private static readonly string[] Names = { "100,Smelt Copper" };

        [Fact]
        public void Build_JoinsProductMaterialsProfessionAndName()
        {
            var r = Build(Effect, Reagents, Abilities, Lines, Names).Single();

            Assert.Equal(100, r.SpellId);
            Assert.Equal("Smelt Copper", r.Name);
            Assert.Equal(164, r.ProfessionId);
            Assert.Equal("Blacksmithing", r.Profession);
            Assert.Equal(2840, r.ProductItemId);
            Assert.Equal(1, r.ProductCount);
            Assert.Equal(new[] { new RecipeMaterial(2770, 2), new RecipeMaterial(2771, 1) }, r.Materials);
        }

        [Fact]
        public void Build_Cooldowns_AreTakenFromTheLongerOfRecoveryAndCategoryTime_IgnoringShortOnes()
        {
            const string header = "DifficultyID,CategoryRecoveryTime,RecoveryTime,StartRecoveryTime,AuraSpellID,SpellID";
            Recipe Build1(string row) => RecipesConverter.Build(T(EffectHeader, Effect), T(ReagentHeader, Reagents), T(AbilityHeader, Abilities),
                T(LineHeader, Lines), T(NameHeader, Names), T(header, row)).Single();

            Assert.Equal(345600, Build1("0,0,345600000,1500,0,100").CooldownSeconds);        // own recovery time: 4 days
            Assert.Equal(86400, Build1("0,86400000,0,1500,0,100").CooldownSeconds);          // category recovery time: 1 day
            Assert.Equal(0, Build1("0,0,1500,1500,0,100").CooldownSeconds);                  // global cooldown only
            Assert.Equal(0, Build1("0,0,345600000,0,0,999").CooldownSeconds);                // another spell
            Assert.Equal(0, Build1("2,0,345600000,0,0,100").CooldownSeconds);                // other difficulty
        }

        [Fact]
        public void Build_ZeroBasePoints_CountsAsOne() =>
            Assert.Equal(1, Build(new[] { "1,0,0,24,2840,0,100" }, Reagents, Abilities, Lines, Names).Single().ProductCount);

        [Fact]
        public void Build_RoundsFractionalBasePoints() =>
            Assert.Equal(3, Build(new[] { "1,0,0,24,2840,2.6,100" }, Reagents, Abilities, Lines, Names).Single().ProductCount);

        [Fact]
        public void Build_KeepsLargeQuantities() =>
            Assert.Equal(200, Build(new[] { "1,0,0,24,2840,200,100" }, Reagents, Abilities, Lines, Names).Single().ProductCount);

        [Fact]
        public void Build_SpellWithTwoCreateEffects_IsSkipped() =>
            Assert.Empty(Build(new[] { "1,0,0,24,2840,1,100", "2,0,1,24,2841,1,100" }, Reagents, Abilities, Lines, Names));

        [Fact]
        public void Build_NonCreateEffects_AreIgnored()
        {
            // effect 6 (apply aura) next to the create effect does not count as a second product
            var r = Build(new[] { "1,0,0,24,2840,1,100", "2,0,1,6,0,0,100" }, Reagents, Abilities, Lines, Names);
            Assert.Single(r);
        }

        [Fact]
        public void Build_OtherDifficulties_AreIgnored() =>
            Assert.Empty(Build(new[] { "1,5,0,24,2840,1,100" }, Reagents, Abilities, Lines, Names));

        [Fact]
        public void Build_NoReagents_NoRecipe() =>
            Assert.Empty(Build(Effect, new[] { "1,100,0,0,0,0,0,0" }, Abilities, Lines, Names));

        [Fact]
        public void Build_NoSkillLineAbility_NoRecipe() =>
            Assert.Empty(Build(Effect, Reagents, new[] { "1,164,999" }, Lines, Names));

        [Fact]
        public void Build_NonProfessionSkillLine_GivesOther()
        {
            var r = Build(Effect, Reagents, Abilities, new[] { "Swords,164,6" }, Names).Single();
            Assert.Equal(0, r.ProfessionId);
            Assert.Equal("Other", r.Profession);
        }

        [Fact]
        public void Build_SecondarySkillLine_CountsAsAProfession()
        {
            var r = Build(Effect, Reagents, new[] { "1,129,100" }, new[] { "First Aid,129,9" }, Names).Single();
            Assert.Equal("First Aid", r.Profession);
            Assert.Equal(129, r.ProfessionId);
        }

        [Fact]
        public void Build_DntSkillLine_IsIgnored()
        {
            var r = Build(Effect, Reagents, new[] { "1,200,100", "2,164,100" },
                new[] { "Test Profession [DNT],200,11", "Blacksmithing,164,11" }, Names).Single();
            Assert.Equal("Blacksmithing", r.Profession);
        }

        [Fact]
        public void Build_DuplicateAbilityRows_GiveOneRecipe() =>
            Assert.Single(Build(Effect, Reagents, new[] { "1,164,100", "2,164,100" }, Lines, Names));

        [Fact]
        public void Build_MissingName_FallsBackToTheSpellId() =>
            Assert.Equal("Spell 100", Build(Effect, Reagents, Abilities, Lines, new[] { "5,Other" }).Single().Name);

        [Fact]
        public void Build_ColumnOrderDoesNotMatter()
        {
            var r = RecipesConverter.Build(
                T("SpellID,EffectBasePointsF,EffectItemType,Effect,DifficultyID", "100,4,2840,24,0"),
                T("ReagentCount_0,Reagent_0,SpellID", "3,2770,100"),
                T("Spell,SkillLine", "100,164"),
                T("ID,CategoryID,DisplayName_lang", "164,11,Blacksmithing"),
                T("Name_lang,ID", "Smelt Copper,100")).Single();
            Assert.Equal(4, r.ProductCount);
            Assert.Equal(new[] { new RecipeMaterial(2770, 3) }, r.Materials);
        }
    }
}
