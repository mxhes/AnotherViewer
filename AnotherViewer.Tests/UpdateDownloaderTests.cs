using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core.Updates;

namespace AnotherViewer.Tests
{
    public class UpdateDownloaderTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "av-upd-dl-" + Guid.NewGuid().ToString("N"));
        public UpdateDownloaderTests() { Directory.CreateDirectory(_root); }
        public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

        private const string ZipName = "AnotherViewer-v1.2.0-win-x64.zip";
        private static readonly Uri ZipUrl = new($"https://github.com/mxhes/AnotherViewer/releases/download/v1.2.0/{ZipName}");
        private static readonly Uri ShaUrl = new(ZipUrl + ".sha256");
        private static AppVersion Version { get { AppVersion.TryParse("1.2.0", out var v); return v; } }
        private static readonly Uri SigUrl = new(ZipUrl + ".sig");
        private static UpdateInfo Info(Uri? zip = null, Uri? sig = null) => new(Version, zip ?? ZipUrl, ShaUrl, "notes", sig ?? SigUrl);

        // throwaway keys made at runtime; the maintainer's real key is never involved
        private static readonly (string Private, string Public) Key = UpdateSignature.CreateKeyPair();
        private static string SignText(byte[] zip, string? privateKey = null)
        {
            using var ms = new MemoryStream(zip);
            return UpdateSignature.Sign(ms, privateKey ?? Key.Private);
        }

        private static byte[] MakeZip(params (string Name, string Content)[] entries)
        {
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                foreach (var (name, content) in entries)
                {
                    var e = zip.CreateEntry(name);
                    using var w = new StreamWriter(e.Open());
                    w.Write(content);
                }
            return ms.ToArray();
        }

        private static byte[] GoodZip() => MakeZip(("app/AnotherViewer.App.exe", "viewer"), ("collector/AnotherViewer.Collector.exe", "collector"), ("Update-Install.ps1", "script"));

        private static string Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly Dictionary<string, byte[]> _files;
            public List<string> Requested { get; } = new();
            public FakeHandler(Dictionary<string, byte[]> files) { _files = files; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                var url = request.RequestUri!.ToString();
                Requested.Add(url);
                return Task.FromResult(_files.TryGetValue(url, out var bytes)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                    : new HttpResponseMessage(HttpStatusCode.NotFound));
            }
        }

        private (UpdateDownloader Downloader, FakeHandler Handler) Make(byte[] zip, string? checksumText = null, string? sigText = null, bool withSig = true,
            IReadOnlyList<string>? trusted = null)
        {
            var sha = checksumText ?? $"{Hex(zip)}  {ZipName}";
            var files = new Dictionary<string, byte[]> { [ZipUrl.ToString()] = zip, [ShaUrl.ToString()] = Encoding.ASCII.GetBytes(sha) };
            if (withSig)
                files[SigUrl.ToString()] = Encoding.ASCII.GetBytes(sigText ?? SignText(zip));
            var handler = new FakeHandler(files);
            return (new UpdateDownloader(new HttpClient(handler), _root, trustedKeys: trusted ?? new[] { Key.Public }), handler);
        }

        [Fact]
        public async Task Prepare_ValidSignature_Extracts()
        {
            var (downloader, handler) = Make(GoodZip());
            var staging = await downloader.PrepareAsync(Info(), null, CancellationToken.None);
            Assert.True(File.Exists(Path.Combine(staging, "app", "AnotherViewer.App.exe")));
            Assert.Contains(SigUrl.ToString(), handler.Requested);
        }

        [Fact]
        public async Task Prepare_MissingSig_Refuses_AndLeavesNothingStaged()
        {
            var (downloader, _) = Make(GoodZip(), withSig: false);
            var ex = await Assert.ThrowsAsync<UpdateSignatureException>(() => downloader.PrepareAsync(Info(), null, CancellationToken.None));
            Assert.Equal(UpdateSignatureException.RefusalText, ex.Message);
            Assert.Empty(Directory.GetFileSystemEntries(_root));

            // and a release without a sig asset at all (SignatureUrl null)
            var (d2, _) = Make(GoodZip());
            await Assert.ThrowsAsync<UpdateSignatureException>(() => d2.PrepareAsync(new UpdateInfo(Version, ZipUrl, ShaUrl, "n", null), null, CancellationToken.None));
            Assert.Empty(Directory.GetFileSystemEntries(_root));
        }

        [Fact]
        public async Task Prepare_SwappedZip_Refuses()
        {
            var original = GoodZip();
            var swapped = MakeZip(("app/AnotherViewer.App.exe", "evil"));
            // the attacker replaces the zip and its checksum, but can only reuse the original signature
            var (downloader, _) = Make(swapped, sigText: SignText(original));
            await Assert.ThrowsAsync<UpdateSignatureException>(() => downloader.PrepareAsync(Info(), null, CancellationToken.None));
            Assert.Empty(Directory.GetFileSystemEntries(_root));
        }

        [Fact]
        public async Task Prepare_GarbageSig_Refuses_NotCrash()
        {
            var (downloader, _) = Make(GoodZip(), sigText: "%%%garbage%%%");
            await Assert.ThrowsAsync<UpdateSignatureException>(() => downloader.PrepareAsync(Info(), null, CancellationToken.None));
            Assert.Empty(Directory.GetFileSystemEntries(_root));
        }

        [Fact]
        public async Task Prepare_NoTrustedKeys_RefusesEverything()
        {
            var (downloader, _) = Make(GoodZip(), trusted: Array.Empty<string>());
            await Assert.ThrowsAsync<UpdateSignatureException>(() => downloader.PrepareAsync(Info(), null, CancellationToken.None));
            Assert.Empty(Directory.GetFileSystemEntries(_root));
        }

        [Fact]
        public void TryGetPrepared_FolderFromBeforeSignatures_IsNotReused()
        {
            var versionDir = Path.Combine(_root, "1.2.0");
            Directory.CreateDirectory(Path.Combine(versionDir, "staging", "app"));
            File.WriteAllText(Path.Combine(versionDir, "staging", "app", "AnotherViewer.App.exe"), "unverified");
            File.WriteAllText(Path.Combine(versionDir, "ready"), "1.2.0");   // what an older viewer wrote
            var (downloader, _) = Make(GoodZip());
            Assert.False(downloader.TryGetPrepared(Info(), out _));
        }

        [Fact]
        public async Task Prepare_VerifiesExtractsAndMarksReady()
        {
            var (downloader, _) = Make(GoodZip());

            var staging = await downloader.PrepareAsync(Info(), null, CancellationToken.None);

            Assert.True(File.Exists(Path.Combine(staging, "app", "AnotherViewer.App.exe")));
            Assert.True(File.Exists(Path.Combine(staging, "collector", "AnotherViewer.Collector.exe")));
            Assert.True(File.Exists(Path.Combine(staging, "Update-Install.ps1")));
            Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(staging)!, "ready")));
            Assert.True(downloader.TryGetPrepared(Info(), out var again));
            Assert.Equal(staging, again);
        }

        [Fact]
        public async Task Prepare_WrongChecksum_Throws_DeletesTheFolder_AndExtractsNothing()
        {
            var (downloader, _) = Make(GoodZip(), new string('a', 64) + "  " + ZipName);

            await Assert.ThrowsAsync<InvalidDataException>(() => downloader.PrepareAsync(Info(), null, CancellationToken.None));

            Assert.Empty(Directory.GetFileSystemEntries(_root));
        }

        [Theory]
        [InlineData("")]
        [InlineData("not a checksum")]
        [InlineData("abc123  AnotherViewer-v1.2.0-win-x64.zip")]
        public async Task Prepare_MalformedChecksumFile_Throws(string text)
        {
            var (downloader, _) = Make(GoodZip(), text);
            await Assert.ThrowsAsync<InvalidDataException>(() => downloader.PrepareAsync(Info(), null, CancellationToken.None));
            Assert.Empty(Directory.GetFileSystemEntries(_root));
        }

        [Theory]
        [InlineData("..\\evil.txt")]
        [InlineData("../evil.txt")]
        [InlineData("app/../../evil.txt")]
        [InlineData("C:\\evil.txt")]
        [InlineData("/evil.txt")]
        public async Task Prepare_EntryEscapingTheFolder_Throws_AndWritesNothingOutside(string entryName)
        {
            var zip = MakeZip(("app/AnotherViewer.App.exe", "viewer"), (entryName, "boom"));
            var (downloader, _) = Make(zip);

            await Assert.ThrowsAsync<InvalidDataException>(() => downloader.PrepareAsync(Info(), null, CancellationToken.None));

            Assert.Empty(Directory.GetFileSystemEntries(_root));
            Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), "evil.txt")));
            Assert.False(File.Exists("C:\\evil.txt"));
        }

        [Fact]
        public async Task Prepare_ZipWithoutTheViewerExe_Throws()
        {
            var (downloader, _) = Make(MakeZip(("collector/AnotherViewer.Collector.exe", "c")));
            await Assert.ThrowsAsync<InvalidDataException>(() => downloader.PrepareAsync(Info(), null, CancellationToken.None));
            Assert.Empty(Directory.GetFileSystemEntries(_root));
        }

        [Fact]
        public async Task TryGetPrepared_FolderWithoutTheReadyMarker_IsNotReused_AndPrepareStartsClean()
        {
            var versionDir = Path.Combine(_root, "1.2.0");
            Directory.CreateDirectory(Path.Combine(versionDir, "staging", "app"));
            File.WriteAllText(Path.Combine(versionDir, "staging", "app", "AnotherViewer.App.exe"), "half written");
            var (downloader, _) = Make(GoodZip());

            Assert.False(downloader.TryGetPrepared(Info(), out _));
            var staging = await downloader.PrepareAsync(Info(), null, CancellationToken.None);

            Assert.Equal("viewer", File.ReadAllText(Path.Combine(staging, "app", "AnotherViewer.App.exe")));
            Assert.True(downloader.TryGetPrepared(Info(), out _));
        }

        [Fact]
        public async Task Prepare_UrlOutsideTheRepositoryReleases_IsRejectedBeforeAnyRequest()
        {
            var (downloader, handler) = Make(GoodZip());
            var elsewhere = new Uri("https://evil.example.com/" + ZipName);

            await Assert.ThrowsAsync<InvalidDataException>(() => downloader.PrepareAsync(Info(elsewhere), null, CancellationToken.None));

            Assert.Empty(handler.Requested);
        }

        [Fact]
        public async Task Prepare_ReportsProgressUpToOne()
        {
            var (downloader, _) = Make(GoodZip());
            var reports = new List<double>();

            await downloader.PrepareAsync(Info(), new SyncProgress(reports.Add), CancellationToken.None);

            Assert.NotEmpty(reports);
            Assert.Equal(1.0, reports.Last(), 6);
            Assert.All(reports, r => Assert.InRange(r, 0.0, 1.0));
        }

        private sealed class SyncProgress : IProgress<double>
        {
            private readonly Action<double> _on;
            public SyncProgress(Action<double> on) { _on = on; }
            public void Report(double value) => _on(value);
        }

        private sealed class StallContent : HttpContent
        {
            protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => Task.CompletedTask;
            protected override bool TryComputeLength(out long length) { length = 1000; return true; }
            protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new StallStream());
        }

        // a connection that sends nothing and never closes
        private sealed class StallStream : Stream
        {
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return 0;
            }
        }

        private sealed class StallHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
                Task.FromResult(request.RequestUri!.ToString().EndsWith(".sha256")
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string(Convert.ToChar("a"), 64) + "  " + ZipName) }
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StallContent() });
        }

        [Fact]
        public async Task Prepare_AStalledDownload_TimesOut_InsteadOfHangingForever()
        {
            var downloader = new UpdateDownloader(new HttpClient(new StallHandler()), _root, stallTimeout: TimeSpan.FromMilliseconds(300));

            var work = downloader.PrepareAsync(Info(), null, CancellationToken.None);

            var finished = await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(10)));
            Assert.Same(work, finished);
            await Assert.ThrowsAsync<TimeoutException>(() => work);
            Assert.Empty(Directory.GetFileSystemEntries(_root));
        }

        [Fact]
        public async Task Prepare_Cancelled_LeavesNothingBehind()
        {
            var (downloader, _) = Make(GoodZip());
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => downloader.PrepareAsync(Info(), null, cts.Token));

            Assert.Empty(Directory.GetFileSystemEntries(_root));
        }

        [Fact]
        public void ParseChecksum_TakesTheHashOfTheNamedZip()
        {
            var hash = new string('b', 64);
            Assert.Equal(hash, UpdateDownloader.ParseChecksum($"{hash.ToUpperInvariant()}  {ZipName}\n", ZipName));
            Assert.Equal(hash, UpdateDownloader.ParseChecksum($"{new string('c', 64)}  other.zip\n{hash}  {ZipName}\n", ZipName));
            Assert.Throws<InvalidDataException>(() => UpdateDownloader.ParseChecksum($"{hash}  other.zip", ZipName));
        }
    }
}
