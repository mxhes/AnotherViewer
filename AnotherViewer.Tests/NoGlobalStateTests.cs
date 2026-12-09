using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class ItemTableBuilderInstanceTests
    {
        private sealed class Names : IItemNameProvider
        {
            public bool TryGetName(string itemKey, out string name) { name = "Name " + itemKey; return true; }
        }

        private static List<Dataset> Data() => new()
        {
            new("AUCTIONDB_NON_COMMODITY_DATA", "Realm-A", 1000, new[] { "itemString", "minBuyout" },
                new List<DatasetRow> { new("15510", new long[] { 500 }) })
        };

        [Fact]
        public void ABuilder_UsesItsOwnNameProvider_AndOtherBuildersAreUnaffected()
        {
            var named = new ItemTableBuilder(new Names()).BuildItemTable(Data());
            var plain = new ItemTableBuilder().BuildItemTable(Data());

            Assert.Equal("Name 15510", named.Single().Name);
            Assert.NotEqual("Name 15510", plain.Single().Name);   // nothing leaked from the first builder
        }
    }

    public class SettingsManagerInstanceTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "av-settings-" + Guid.NewGuid().ToString("N"));
        private string FilePath => Path.Combine(_dir, "settings.json");
        public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

        [Fact]
        public void SaveThenLoad_RoundTripsThroughTheGivenFile()
        {
            var a = new SettingsManager(FilePath);
            a.Current.TsmAppDataPath = @"C:\x\AppData.lua";
            a.Current.Theme = "Dark";
            a.Save();

            var b = new SettingsManager(FilePath);
            b.Load();
            Assert.Equal(@"C:\x\AppData.lua", b.Current.TsmAppDataPath);
            Assert.Equal("Dark", b.Current.Theme);
        }

        [Fact]
        public void ManagersAreIndependent()
        {
            var a = new SettingsManager(FilePath);
            var b = new SettingsManager(FilePath);
            a.Current.Theme = "Dark";
            Assert.Equal("System", b.Current.Theme);
        }

        [Fact]
        public void WithoutAFile_SavingDoesNothing()
        {
            var inMemory = new SettingsManager(null);
            inMemory.Current.Theme = "Dark";
            inMemory.Save();
            inMemory.Load();
            Assert.Equal("Dark", inMemory.Current.Theme);   // load with no file keeps what is in memory
            Assert.False(Directory.Exists(_dir));
        }

        [Fact]
        public void ACorruptFile_FallsBackToDefaults()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(FilePath, "{ not json");
            var m = new SettingsManager(FilePath);
            m.Current.Theme = "Dark";
            m.Load();
            Assert.Equal("System", m.Current.Theme);
        }
    }

    public class MainViewModelSettingsTests
    {
        [Fact]
        public async Task Initialize_OpensTheFileFromTheSettingsItWasGiven()
        {
            var file = Path.GetTempFileName();
            try
            {
                var settings = new SettingsManager(null);
                settings.Current.TsmAppDataPath = file;
                string? opened = null;
                var loader = new FakeLoader
                {
                    Handler = path =>
                    {
                        opened = path;
                        return Task.FromResult(new LoadResult(new ParseResult(new List<Dataset>(), 0), new List<ItemRow>()));
                    }
                };
                var vm = new MainViewModel(loader, new FakeDialogs(), null, settings: settings);

                await vm.InitializeAsync();

                Assert.Equal(file, opened);
            }
            finally { File.Delete(file); }
        }
    }
}
