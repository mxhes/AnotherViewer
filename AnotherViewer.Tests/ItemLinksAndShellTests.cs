using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class ItemLinksTests
    {
        [Theory]
        [InlineData("15510", "https://www.wowhead.com/forever/item=15510")]
        [InlineData("i:123", "https://www.wowhead.com/forever/item=123")]
        [InlineData("i:123::i1", "https://www.wowhead.com/forever/item=123")]
        public void WowheadUrl_UsesTheBaseItemId(string key, string expected) =>
            Assert.Equal(expected, ItemLinks.WowheadUrl(key));

        [Theory]
        [InlineData("p:42")]
        [InlineData("")]
        [InlineData("garbage")]
        public void WowheadUrl_NotAnItem_IsNull(string key) => Assert.Null(ItemLinks.WowheadUrl(key));
    }

    public class ItemShellCommandTests
    {
        private sealed class FakeShell : IShellActions
        {
            public List<string> Copied = new();
            public List<string> Opened = new();
            public void CopyText(string text) => Copied.Add(text);
            public void OpenUrl(string url) => Opened.Add(url);
        }

        private sealed class Names : IItemNameProvider
        {
            public bool TryGetName(string itemKey, out string name) { name = "Iron Sword"; return true; }
        }

        private static ItemRow Row(string key)
        {
            var row = new ItemRow(key, new Dictionary<string, long?> { ["minBuyout"] = 100 }) { Scope = "Realm-A" };
            row.SetItemNameProvider(new Names());
            return row;
        }

        private static MainViewModel Vm(FakeShell shell) =>
            new(new FakeLoader(), new FakeDialogs(), null, null, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(5), null, shell);

        [Fact]
        public void CopyName_PutsTheItemNameOnTheClipboard()
        {
            var shell = new FakeShell();
            Vm(shell).CopyItemNameCommand.Execute(Row("15510"));
            Assert.Equal(new[] { "Iron Sword" }, shell.Copied);
        }

        [Fact]
        public void CopyLink_PutsTheWowheadUrlOnTheClipboard()
        {
            var shell = new FakeShell();
            Vm(shell).CopyItemLinkCommand.Execute(Row("15510"));
            Assert.Equal(new[] { "https://www.wowhead.com/forever/item=15510" }, shell.Copied);
        }

        [Fact]
        public void OpenOnWowhead_OpensTheUrl()
        {
            var shell = new FakeShell();
            Vm(shell).OpenOnWowheadCommand.Execute(Row("i:123::i1"));
            Assert.Equal(new[] { "https://www.wowhead.com/forever/item=123" }, shell.Opened);
        }

        [Fact]
        public void LinkCommands_AreDisabled_ForNonItemRows()
        {
            var shell = new FakeShell();
            var vm = Vm(shell);
            var pet = Row("p:42");
            Assert.False(vm.CopyItemLinkCommand.CanExecute(pet));
            Assert.False(vm.OpenOnWowheadCommand.CanExecute(pet));
            vm.OpenOnWowheadCommand.Execute(pet);
            Assert.Empty(shell.Opened);
            Assert.True(vm.CopyItemNameCommand.CanExecute(pet));   // a name is still a name
        }
    }
}
