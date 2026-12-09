using System;
using Xunit;

namespace AnotherViewer.Tests
{
    public class Base36Tests
    {
        [Theory]
        // Known-good decodes from the implementation plan (§2.3)
        [InlineData("55K", 6680)]
        [InlineData("6FU", 8346)]
        [InlineData("0", 0)]
        [InlineData("D4", 472)]        // row 15510,D4,26,HN -> minBuyout 472
        [InlineData("26", 78)]         // row 15510,D4,26,HN -> numAuctions 78
        [InlineData("HN", 635)]         // row 15510,D4,26,HN -> marketValueRecent 635
        public void Decode_KnownValues(string input, long expected)
        {
            Assert.Equal(expected, Core.Base36.Decode(input));
        }

        [Theory]
        [InlineData("55k")]  // lowercase is accepted (case-insensitive)
        [InlineData("6fu")]
        [InlineData("zzzzzzzzzzz")]
        public void Decode_IsCaseInsensitive(string input)
        {
            Assert.Equal(Core.Base36.Decode(input.ToUpperInvariant()), Core.Base36.Decode(input));
        }

        [Theory]
        [InlineData("55-")]
        [InlineData("hello world")]
        [InlineData("12_34")]
        [InlineData("abc!")]
        public void Decode_Throws_OnInvalidCharacters(string input)
        {
            Assert.Throws<FormatException>(() => Core.Base36.Decode(input));
        }

        [Fact]
        public void Decode_EmptyString_ReturnsZero()
        {
            Assert.Equal(0, Core.Base36.Decode(""));
        }

        [Fact]
        public void Decode_Throws_OnOverflow()
        {
            // long.MaxValue in base-36 is 13 characters; one more digit overflows.
            var overflow = Core.Base36.Encode(long.MaxValue) + "1";
            Assert.Throws<OverflowException>(() => Core.Base36.Decode(overflow));
        }

        [Fact]
        public void Decode_HandlesValuesNear220Billion()
        {
            // Plan §2.3: values reach about 2.2e11, which overflows int but fits long.
            const long value = 220_000_000_000;
            var encoded = Core.Base36.Encode(value);
            Assert.Equal(value, Core.Base36.Decode(encoded));
        }

        [Fact]
        public void TryDecode_ReturnsFalse_OnInvalidInput()
        {
            Assert.False(Core.Base36.TryDecode("bad-input", out long result));
            Assert.Equal(0, result);
        }

        [Fact]
        public void TryDecode_ReturnsFalse_OnOverflow()
        {
            var overflow = Core.Base36.Encode(long.MaxValue) + "1";
            Assert.False(Core.Base36.TryDecode(overflow, out _));
        }

        [Fact]
        public void TryDecode_ReturnsTrue_ForValidInput()
        {
            Assert.True(Core.Base36.TryDecode("55K", out long result));
            Assert.Equal(6680, result);
        }

        [Fact]
        public void EncodeDecode_RoundTrips_ForLongRange()
        {
            long[] values = { 0, 1, 35, 36, 6680, 8346, 2_200_000_000_000, long.MaxValue };
            foreach (var value in values)
            {
                Assert.Equal(value, Core.Base36.Decode(Core.Base36.Encode(value)));
            }
        }
    }
}