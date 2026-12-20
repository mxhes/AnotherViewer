using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class ItemDetailPersonalRowsTests
    {
        private static ItemRow Item() => new("3822", new Dictionary<string, long?> { ["minBuyout"] = 500 }) { Scope = "Normal-Horde" };

        [Fact]
        public void Show_AppendsThePersonalRowsForTheItem()
        {
            var vm = new ItemDetailViewModel(null, new FakeDialogs())
            {
                PersonalRows = key => new[] { new FieldOverviewRow { Field = "My sales", FormattedValue = "key " + key } }
            };

            vm.Show(Item());

            var row = vm.Overview.Single(r => r.Field == "My sales");
            Assert.Equal("key 3822", row.FormattedValue);
        }

        [Fact]
        public void Show_WhenThePersonalRowsThrow_StillShowsTheItem()
        {
            var vm = new ItemDetailViewModel(null, new FakeDialogs()) { PersonalRows = _ => throw new InvalidOperationException("boom") };

            vm.Show(Item());

            Assert.Contains(vm.Overview, r => r.Field == "minBuyout");
            Assert.DoesNotContain(vm.Overview, r => r.Field == "My sales");
        }
    }
}
