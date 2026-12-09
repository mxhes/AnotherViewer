using System.Linq;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Alerts;

namespace AnotherViewer.Tests
{
    public class ToastPlannerTests
    {
        private static NewAlert[] Alerts(int n) =>
            Enumerable.Range(1, n).Select(i => new NewAlert("Realm-A", i.ToString(), AlertKind.Below, $"message {i}", i)).ToArray();

        [Fact]
        public void Empty_NoToasts() => Assert.Empty(ToastPlanner.Plan(Alerts(0)));

        [Fact]
        public void FiveAlerts_FiveToasts()
        {
            var toasts = ToastPlanner.Plan(Alerts(5));
            Assert.Equal(5, toasts.Count);
            Assert.Equal("message 1", toasts[0].Body);
        }

        [Fact]
        public void EightAlerts_FiveToastsPlusSummaryOfThree()
        {
            var toasts = ToastPlanner.Plan(Alerts(8));
            Assert.Equal(6, toasts.Count);
            Assert.Contains("3", toasts[5].Title);
            Assert.DoesNotContain("message 6", toasts.Take(5).Select(t => t.Body));
        }

        [Fact]
        public void ToastsEnabled_DefaultsToTrue() => Assert.True(new Settings().ToastsEnabled);
    }
}
