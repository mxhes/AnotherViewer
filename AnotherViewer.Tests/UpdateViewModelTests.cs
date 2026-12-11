using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core;
using AnotherViewer.Core.Updates;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.Tests
{
    public class UpdateViewModelTests
    {
        private static AppVersion V(string s) { Assert.True(AppVersion.TryParse(s, out var v)); return v; }
        private static readonly AppVersion Current = V("1.1.0");
        private static UpdateInfo Info() => new(V("1.2.0"), new Uri("https://github.com/mxhes/AnotherViewer/releases/download/v1.2.0/a.zip"),
            new Uri("https://github.com/mxhes/AnotherViewer/releases/download/v1.2.0/a.zip.sha256"), "notes",
            new Uri("https://github.com/mxhes/AnotherViewer/releases/download/v1.2.0/a.zip.sig"));

        private sealed class FakeSource : IUpdateSource
        {
            public UpdateInfo? Result = Info();
            public Exception? Throw;
            public int Calls;
            public Task<UpdateInfo?> CheckAsync(AppVersion current, CancellationToken ct)
            {
                Calls++;
                if (Throw != null) throw Throw;
                return Task.FromResult(Result);
            }
        }

        private sealed class FakePreparer : IUpdatePreparer
        {
            public int Calls;
            public bool AlreadyPrepared;
            public Exception? Throw;
            public TaskCompletionSource<string>? Gate;          // when set, PrepareAsync waits on it (or on cancellation)
            public bool SawCancellation;
            public Task<string> PrepareAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken ct)
            {
                Calls++;
                if (Throw != null) throw Throw;
                if (Gate == null) return Task.FromResult(@"C:\staging");
                ct.Register(() => { SawCancellation = true; Gate.TrySetCanceled(); });
                return Gate.Task;
            }
            public bool TryGetPrepared(UpdateInfo info, out string stagingPath) { stagingPath = @"C:\staging"; return AlreadyPrepared; }
        }

        private sealed class FakeApplier : IUpdateApplier
        {
            public bool CanApply { get; set; } = true;
            public Exception? Throw;
            public List<(string Staging, bool Restart)> Applied { get; } = new();
            public void Apply(string stagingPath, bool restart)
            {
                if (Throw != null) throw Throw;
                Applied.Add((stagingPath, restart));
            }
        }

        private sealed class FakeShell : IShellActions
        {
            public List<string> Opened { get; } = new();
            public void CopyText(string text) { }
            public void OpenUrl(string url) => Opened.Add(url);
        }

        private sealed class Rig
        {
            public FakeSource Source = new();
            public FakePreparer Preparer = new();
            public FakeApplier Applier = new();
            public FakeShell Shell = new();
            public SettingsManager Settings = new(null);
            public UpdateViewModel Vm;
            public int Shutdowns;
            public Rig(bool auto = false, bool check = true, bool canApply = true)
            {
                Settings.Current.AutoInstallUpdates = auto;
                Settings.Current.CheckForUpdates = check;
                Applier.CanApply = canApply;
                Vm = new UpdateViewModel(Source, Preparer, Applier, Shell, Settings, Current);
                Vm.ShutdownRequested += () => Shutdowns++;
            }
        }

        [Fact]
        public async Task Found_ShowsBannerWithUpdateNow()
        {
            var rig = new Rig();
            await rig.Vm.CheckAsync(false);

            Assert.Equal(UpdateState.Available, rig.Vm.State);
            Assert.True(rig.Vm.ShowBanner);
            Assert.Equal("Version 1.2.0 is available - Update now", rig.Vm.BannerText);
        }

        [Fact]
        public async Task Found_WhenTheInstallCannotBeUpdated_OffersTheReleasePage()
        {
            var rig = new Rig(canApply: false);
            await rig.Vm.CheckAsync(false);

            Assert.Equal("Version 1.2.0 is available - view release", rig.Vm.BannerText);
            await rig.Vm.UpdateNowCommand.ExecuteAsync(null);
            Assert.Equal(new[] { "https://github.com/mxhes/AnotherViewer/releases/latest" }, rig.Shell.Opened);
            Assert.Empty(rig.Applier.Applied);
            Assert.Equal(0, rig.Preparer.Calls);
        }

        [Fact]
        public async Task BackgroundCheck_WhenDisabled_AsksNobody_ButAUserCheckStillWorks()
        {
            var rig = new Rig(check: false);
            await rig.Vm.CheckAsync(false);
            Assert.Equal(0, rig.Source.Calls);
            Assert.Equal(UpdateState.Idle, rig.Vm.State);

            await rig.Vm.CheckAsync(true);
            Assert.Equal(1, rig.Source.Calls);
            Assert.Equal(UpdateState.Available, rig.Vm.State);
        }

        [Fact]
        public async Task AutoMode_DownloadsInTheBackground_AndAppliesWithoutRestartWhenTheViewerCloses()
        {
            var rig = new Rig(auto: true);
            await rig.Vm.CheckAsync(false);

            Assert.Equal(UpdateState.Ready, rig.Vm.State);
            Assert.Empty(rig.Applier.Applied);

            rig.Vm.OnViewerClosing();
            Assert.Equal(new[] { (@"C:\staging", false) }, rig.Applier.Applied);
        }

        [Fact]
        public async Task AutoMode_WhenTheInstallCannotBeUpdated_DownloadsNothing()
        {
            var rig = new Rig(auto: true, canApply: false);
            await rig.Vm.CheckAsync(false);

            Assert.Equal(0, rig.Preparer.Calls);
            Assert.Equal(UpdateState.Available, rig.Vm.State);
        }

        [Fact]
        public async Task ManualMode_UpdateNow_AppliesWithRestart_AndAsksTheWindowToClose()
        {
            var rig = new Rig();
            await rig.Vm.CheckAsync(false);

            await rig.Vm.UpdateNowCommand.ExecuteAsync(null);

            Assert.Equal(new[] { (@"C:\staging", true) }, rig.Applier.Applied);
            Assert.Equal(1, rig.Shutdowns);
        }

        [Fact]
        public async Task UpdateNow_ThenTheViewerClosing_AppliesOnlyOnce()
        {
            var rig = new Rig(auto: true);
            await rig.Vm.CheckAsync(false);
            await rig.Vm.UpdateNowCommand.ExecuteAsync(null);

            rig.Vm.OnViewerClosing();

            Assert.Single(rig.Applier.Applied);
            Assert.True(rig.Applier.Applied[0].Restart);
        }

        [Fact]
        public async Task ClosingDuringADownload_CancelsIt_AndAppliesNothing()
        {
            var rig = new Rig(auto: true);
            rig.Preparer.Gate = new TaskCompletionSource<string>();
            var check = rig.Vm.CheckAsync(false);
            Assert.Equal(UpdateState.Downloading, rig.Vm.State);

            rig.Vm.OnViewerClosing();
            await check;

            Assert.True(rig.Preparer.SawCancellation);
            Assert.Empty(rig.Applier.Applied);
            Assert.NotEqual(UpdateState.Ready, rig.Vm.State);
        }

        [Fact]
        public async Task SecondCheckWhileDownloading_DoesNotRestartTheDownload()
        {
            var rig = new Rig(auto: true);
            rig.Preparer.Gate = new TaskCompletionSource<string>();
            var first = rig.Vm.CheckAsync(false);

            await rig.Vm.CheckAsync(false);

            Assert.Equal(1, rig.Preparer.Calls);
            rig.Preparer.Gate.SetResult(@"C:\staging");
            await first;
            Assert.Equal(UpdateState.Ready, rig.Vm.State);
        }

        [Fact]
        public async Task AFinishedEarlierDownload_IsReused()
        {
            var rig = new Rig(auto: true);
            rig.Preparer.AlreadyPrepared = true;
            await rig.Vm.CheckAsync(false);

            Assert.Equal(0, rig.Preparer.Calls);
            Assert.Equal(UpdateState.Ready, rig.Vm.State);
        }

        [Fact]
        public async Task FailedVerification_ShowsFailed_WithoutThrowing_OrApplying()
        {
            var rig = new Rig();
            rig.Preparer.Throw = new InvalidDataException("bad checksum");
            await rig.Vm.CheckAsync(false);

            await rig.Vm.UpdateNowCommand.ExecuteAsync(null);

            Assert.Equal(UpdateState.Failed, rig.Vm.State);
            Assert.Contains("failed", rig.Vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(rig.Applier.Applied);
            Assert.Equal(0, rig.Shutdowns);
        }

        [Fact]
        public async Task UnsignedUpdate_ShowsTheRefusal_Fails_AndNeverApplies()
        {
            var rig = new Rig();
            rig.Preparer.Throw = new UpdateSignatureException(UpdateSignatureException.RefusalText);
            await rig.Vm.CheckAsync(false);

            await rig.Vm.UpdateNowCommand.ExecuteAsync(null);

            Assert.Equal(UpdateState.Failed, rig.Vm.State);
            Assert.Equal(UpdateSignatureException.RefusalText, rig.Vm.StatusMessage);
            Assert.Empty(rig.Applier.Applied);
            Assert.Equal(0, rig.Shutdowns);
        }

        [Fact]
        public async Task RefusedVersion_IsNotDownloadedAgainAtTheNextCheck()
        {
            var rig = new Rig(auto: true);
            rig.Preparer.Throw = new UpdateSignatureException(UpdateSignatureException.RefusalText);
            await rig.Vm.CheckAsync(false);
            await rig.Vm.CheckAsync(false);

            Assert.Equal(1, rig.Preparer.Calls);
            Assert.Equal(UpdateSignatureException.RefusalText, rig.Vm.StatusMessage);
            Assert.Empty(rig.Applier.Applied);
            rig.Vm.OnViewerClosing();
            Assert.Empty(rig.Applier.Applied);   // nothing staged, nothing swapped on close
        }

        [Fact]
        public async Task UpdateNow_WhenTheApplierThrows_ShowsFailed_DoesNotClose_AndCanBeRetried()
        {
            var rig = new Rig();
            rig.Applier.Throw = new InvalidOperationException("cannot start the updater");
            await rig.Vm.CheckAsync(false);

            await rig.Vm.UpdateNowCommand.ExecuteAsync(null);   // must not throw

            Assert.Equal(UpdateState.Failed, rig.Vm.State);
            Assert.Contains("failed", rig.Vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, rig.Shutdowns);

            rig.Applier.Throw = null;
            await rig.Vm.UpdateNowCommand.ExecuteAsync(null);
            Assert.Single(rig.Applier.Applied);
            Assert.Equal(1, rig.Shutdowns);
        }

        [Fact]
        public async Task ClosingInAutoMode_WhenTheApplierThrows_DoesNotThrow()
        {
            var rig = new Rig(auto: true);
            rig.Applier.Throw = new InvalidOperationException("cannot start the updater");
            await rig.Vm.CheckAsync(false);

            var ex = Record.Exception(() => rig.Vm.OnViewerClosing());

            Assert.Null(ex);
        }

        [Fact]
        public async Task BackgroundCheck_FindingNothing_StaysSilent()
        {
            var rig = new Rig();
            rig.Source.Result = null;
            await rig.Vm.CheckAsync(false);

            Assert.Equal(UpdateState.Idle, rig.Vm.State);
            Assert.False(rig.Vm.ShowBanner);
            Assert.Equal(string.Empty, rig.Vm.StatusMessage);
        }

        [Fact]
        public async Task UserCheck_FindingNothing_SaysSo()
        {
            var rig = new Rig();
            rig.Source.Result = null;
            await rig.Vm.CheckAsync(true);

            Assert.Contains("1.1.0", rig.Vm.StatusMessage);
            Assert.False(rig.Vm.ShowBanner);
        }

        [Fact]
        public async Task SourceThrowing_IsTreatedAsNothingFound()
        {
            var rig = new Rig();
            rig.Source.Throw = new InvalidOperationException("boom");

            await rig.Vm.CheckAsync(false);

            Assert.Equal(UpdateState.Idle, rig.Vm.State);
        }
    }
}
