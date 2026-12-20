using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Alerts;
using AnotherViewer.Core.Analysis;
using AnotherViewer.Core.Models;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    /// <summary>Regression tests for the fixes from the 2026-12-20 whole-project review.</summary>
    public class CodeReviewFixesTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "tsmv_review_" + Guid.NewGuid().ToString("N"));

        public CodeReviewFixesTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { SQLiteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

        [Fact]
        public void VendorAlert_HasItsOwnToastTitle()
        {
            var toasts = ToastPlanner.Plan(new[] { new NewAlert("Realm-A", "1", AlertKind.Vendor, "below vendor", 1) });
            Assert.Equal("TSM alert: below vendor price", toasts[0].Title);
        }

        [Fact]
        public void MinMarketFilter_UsesTheRegionValue_WhenTheRealmHasNone()
        {
            var values = new Dictionary<string, long?> { ["minBuyout"] = 5000, ["regionMarketValue"] = 50000 };
            var row = AnalysisEngine.Analyze(new ItemRow("1", values) { Scope = "Realm-A" }, null);
            Assert.Single(new AnalysisFilter(MinMarketValueCopper: 10000).Apply(new[] { row }));
        }

        [Fact]
        public void SettingsUpdate_RereadsTheFile_SoAnotherProgramsChangeIsKept()
        {
            var path = Path.Combine(_dir, "settings.json");
            var collector = new SettingsManager(path);
            collector.Load();

            var viewer = new SettingsManager(path);
            viewer.Load();
            viewer.Current.TsmAppDataPath = @"C:\WoW\AppData.lua";
            viewer.Save();

            collector.Update(s => s.ToastsEnabled = !s.ToastsEnabled);

            var check = new SettingsManager(path);
            check.Load();
            Assert.Equal(@"C:\WoW\AppData.lua", check.Current.TsmAppDataPath);
            Assert.Equal(!new Settings().ToastsEnabled, check.Current.ToastsEnabled);
        }

        [Fact]
        public async Task OpeningAnotherFileDuringALoad_LoadsThatFileAfterwards()
        {
            var first = Path.Combine(_dir, "first.lua");
            var second = Path.Combine(_dir, "second.lua");
            File.WriteAllText(first, "x");
            File.WriteAllText(second, "y");
            var gate = new TaskCompletionSource<LoadResult>();
            var loaded = new List<string>();
            var loader = new FakeLoader
            {
                Handler = path =>
                {
                    loaded.Add(path);
                    return loaded.Count == 1 ? gate.Task : Task.FromResult(new LoadResult(new ParseResult(new List<Dataset>(), 0), new List<ItemRow>()));
                },
            };
            var vm = new MainViewModel(loader, new FakeDialogs(), null, null, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(5));

            var running = vm.LoadAsync(first, false);
            await vm.LoadAsync(second, true);   // File > Open while the first load runs
            gate.SetResult(new LoadResult(new ParseResult(new List<Dataset>(), 0), new List<ItemRow>()));
            await running;
            for (int i = 0; i < 40 && vm.CurrentFilePath != second; i++)
                await Task.Delay(25);

            Assert.Equal(new[] { first, second }, loaded);
            Assert.Equal(second, vm.CurrentFilePath);
        }
    }
}
