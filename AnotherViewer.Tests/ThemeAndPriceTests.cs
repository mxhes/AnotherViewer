using System.Text.Json;
using Xunit;
using AnotherViewer.Core;

namespace AnotherViewer.Tests
{
    public class PricePartsTests
    {
        [Theory]
        [InlineData(1_234_567, false, 123UL, 45UL, 67UL)]
        [InlineData(5_025, false, 0UL, 50UL, 25UL)]
        [InlineData(7, false, 0UL, 0UL, 7UL)]
        [InlineData(-10_100, true, 1UL, 1UL, 0UL)]
        [InlineData(0, false, 0UL, 0UL, 0UL)]
        public void Parts_SplitCopperIntoGoldSilverCopper(long copper, bool negative, ulong gold, ulong silver, ulong cop)
        {
            var p = PriceFormatter.Parts(copper);
            Assert.Equal(new PriceParts(negative, gold, silver, cop), p);
        }

        [Fact]
        public void Parts_LongMinValue_DoesNotOverflow()
        {
            var p = PriceFormatter.Parts(long.MinValue);
            Assert.True(p.Negative);
            Assert.Equal((ulong)long.MaxValue + 1, p.Gold * 10000 + p.Silver * 100 + p.Copper);
        }

        [Theory]
        [InlineData(1_234_567)]
        [InlineData(5_025)]
        [InlineData(7)]
        [InlineData(-10_100)]
        public void Format_StillAgreesWithTheParts(long copper)
        {
            // the coloured cells and the plain text (copy, export, tooltips) must show the same amount
            var p = PriceFormatter.Parts(copper);
            var text = PriceFormatter.Format(copper);
            Assert.Equal(p.Negative, text.StartsWith("-"));
            if (p.Gold > 0) Assert.Contains($"{p.Gold}g", text);
            Assert.EndsWith($"{p.Copper}c", text);
        }
    }

    public class ThemeChoiceTests
    {
        [Theory]
        [InlineData("Dark", ThemeChoice.Dark)]
        [InlineData("dark", ThemeChoice.Dark)]
        [InlineData(" LIGHT ", ThemeChoice.Light)]
        [InlineData("System", ThemeChoice.System)]
        [InlineData("", ThemeChoice.System)]
        [InlineData(null, ThemeChoice.System)]
        [InlineData("neon", ThemeChoice.System)]
        public void Parse_IsForgiving_AndDefaultsToFollowingWindows(string? text, ThemeChoice expected) =>
            Assert.Equal(expected, ThemeChoices.Parse(text));

        [Theory]
        [InlineData(ThemeChoice.Dark, false, true)]
        [InlineData(ThemeChoice.Light, true, false)]
        [InlineData(ThemeChoice.System, true, true)]
        [InlineData(ThemeChoice.System, false, false)]
        public void IsDark_FollowsTheModeOrTheSystem(ThemeChoice mode, bool systemDark, bool expected) =>
            Assert.Equal(expected, ThemeChoices.IsDark(mode, systemDark));

        [Theory]
        [InlineData("{\"TsmAppDataPath\":\"x\",\"Theme\":5}")]
        [InlineData("{\"TsmAppDataPath\":\"x\",\"Theme\":{\"a\":1}}")]
        [InlineData("{\"TsmAppDataPath\":\"x\",\"Theme\":null}")]
        public void WrongTypeInTheThemeSetting_NeverResetsTheOtherSettings(string json)
        {
            var settings = JsonSerializer.Deserialize<Settings>(json)!;
            Assert.Equal("x", settings.TsmAppDataPath);
            Assert.Equal(ThemeChoice.System, ThemeChoices.Parse(settings.Theme));
        }

        [Fact]
        public void Settings_DefaultsToFollowingWindows() =>
            Assert.Equal(ThemeChoice.System, ThemeChoices.Parse(new Settings().Theme));
    }
}
