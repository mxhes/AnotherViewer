using System;
using System.Threading;
using Xunit;
using AnotherViewer.Core;

namespace AnotherViewer.Tests
{
    public class DataAgeTests
    {
        private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

        [Theory]
        [InlineData(30, "Data is just now")]
        [InlineData(5 * 60, "Data is 5 min old")]
        [InlineData(59 * 60, "Data is 59 min old")]
        [InlineData(60 * 60, "Data is 1 h old")]
        [InlineData(5 * 3600 + 1800, "Data is 5 h old")]
        [InlineData(47 * 3600, "Data is 47 h old")]
        [InlineData(48 * 3600, "Data is 2 days old")]
        [InlineData(10 * 86400 + 5, "Data is 10 days old")]
        public void Describe_PicksTheReadableUnit(int ageSeconds, string expected) =>
            Assert.Equal(expected, DataAge.Describe(Now.ToUnixTimeSeconds() - ageSeconds, Now));

        [Fact]
        public void Describe_NoData_IsEmpty() => Assert.Equal(string.Empty, DataAge.Describe(0, Now));

        [Fact]
        public void Describe_TimestampInTheFuture_CountsAsJustNow() =>
            Assert.Equal("Data is just now", DataAge.Describe(Now.ToUnixTimeSeconds() + 600, Now));

        [Theory]
        [InlineData(86400, false)]
        [InlineData(86401, true)]
        [InlineData(0, false)]
        public void IsStale_IsMoreThan24Hours(int ageSeconds, bool expected) =>
            Assert.Equal(expected, ageSeconds == 0 ? DataAge.IsStale(0, Now) : DataAge.IsStale(Now.ToUnixTimeSeconds() - ageSeconds, Now));
    }

    public class CollectorProbeTests
    {
        [Fact]
        public void Probe_SeesAMutexHeldByAnotherThread_AndNotificationOfItsRelease()
        {
            var name = @"Local\AnotherViewer.Tests." + Guid.NewGuid().ToString("N");
            var probe = new MutexCollectorProbe(name);
            Assert.False(probe.IsRunning());

            using var held = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var owner = new Thread(() =>
            {
                using var mutex = new Mutex(true, name);
                held.Set();
                release.Wait();
            });
            owner.Start();
            Assert.True(held.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(probe.IsRunning());

            release.Set();
            owner.Join();
            Assert.False(probe.IsRunning());
        }
    }
}
