using Xunit;
using AnotherViewer.Core.Updates;

namespace AnotherViewer.Tests
{
    public class AppVersionTests
    {
        private static AppVersion V(string text)
        {
            Assert.True(AppVersion.TryParse(text, out var v), text);
            return v;
        }

        [Theory]
        [InlineData("v1.2.3", 1, 2, 3, null)]
        [InlineData("1.2.3", 1, 2, 3, null)]
        [InlineData("1.2.3+abc123", 1, 2, 3, null)]
        [InlineData("1.2.3-beta.1", 1, 2, 3, "beta.1")]
        [InlineData("0.0.0-dev", 0, 0, 0, "dev")]
        [InlineData("1.2.3-beta.1+sha", 1, 2, 3, "beta.1")]
        public void TryParse_Accepts(string text, int major, int minor, int patch, string? pre)
        {
            var v = V(text);
            Assert.Equal(new AppVersion(major, minor, patch, pre), v);
            Assert.Equal(pre != null, v.IsPrerelease);
        }

        [Theory]
        [InlineData("1.2")]
        [InlineData("v1.2.3.4")]
        [InlineData("latest")]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("1.2.x")]
        [InlineData("-1.2.3")]
        public void TryParse_Rejects(string? text) => Assert.False(AppVersion.TryParse(text, out _));

        [Fact]
        public void IsNewerThan_ComparesNumbersNotText() => Assert.True(V("1.10.0").IsNewerThan(V("1.9.0")));

        [Fact]
        public void IsNewerThan_ReleaseBeatsItsOwnPrerelease()
        {
            Assert.True(V("1.2.3").IsNewerThan(V("1.2.3-beta")));
            Assert.False(V("1.2.3-beta").IsNewerThan(V("1.2.3")));
        }

        [Fact]
        public void IsNewerThan_EqualIsNotNewer() => Assert.False(V("1.2.3").IsNewerThan(V("1.2.3")));

        [Fact]
        public void IsNewerThan_AnyReleaseBeatsTheDevVersion() => Assert.True(V("1.1.0").IsNewerThan(V("0.0.0-dev")));

        [Fact]
        public void ToString_ShowsNumbersAndPrerelease()
        {
            Assert.Equal("1.2.3", V("v1.2.3+x").ToString());
            Assert.Equal("0.0.0-dev", V("0.0.0-dev").ToString());
        }

        [Fact]
        public void Current_IsParseable() => Assert.True(AppVersion.Current.Major >= 0);
    }
}
