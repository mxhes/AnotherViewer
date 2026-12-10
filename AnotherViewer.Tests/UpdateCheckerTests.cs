using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using AnotherViewer.Core.Updates;

namespace AnotherViewer.Tests
{
    public class UpdateCheckerTests
    {
        private const string Repo = "mxhes/AnotherViewer";
        private static readonly AppVersion Current = Parse("1.1.0");

        private static AppVersion Parse(string s) { Assert.True(AppVersion.TryParse(s, out var v)); return v; }

        private static string Url(string tag, string file) => $"https://github.com/{Repo}/releases/download/{tag}/{file}";

        private static string Release(string tag = "v1.2.0", bool draft = false, bool prerelease = false, string body = "Notes here",
            bool zip = true, bool sha = true, bool sig = true, string? zipUrl = null, string? shaUrl = null)
        {
            var assets = new List<object>();
            if (zip) assets.Add(new { name = $"AnotherViewer-{tag}-win-x64.zip", browser_download_url = zipUrl ?? Url(tag, $"AnotherViewer-{tag}-win-x64.zip") });
            if (sha) assets.Add(new { name = $"AnotherViewer-{tag}-win-x64.zip.sha256", browser_download_url = shaUrl ?? Url(tag, $"AnotherViewer-{tag}-win-x64.zip.sha256") });
            if (sig) assets.Add(new { name = $"AnotherViewer-{tag}-win-x64.zip.sig", browser_download_url = Url(tag, $"AnotherViewer-{tag}-win-x64.zip.sig") });
            return JsonSerializer.Serialize(new { tag_name = tag, draft, prerelease, body, assets });
        }

        [Fact]
        public void NewerRelease_IsOffered_WithAssetsAndNotes()
        {
            var info = UpdateChecker.ParseRelease(Release(), Current, Repo);

            Assert.NotNull(info);
            Assert.Equal(Parse("1.2.0"), info!.Version);
            Assert.Equal(new Uri(Url("v1.2.0", "AnotherViewer-v1.2.0-win-x64.zip")), info.ZipUrl);
            Assert.Equal(new Uri(Url("v1.2.0", "AnotherViewer-v1.2.0-win-x64.zip.sha256")), info.ChecksumUrl);
            Assert.Equal("Notes here", info.Notes);
        }

        [Fact]
        public void Check_ReadsTheSigAsset() =>
            Assert.Equal(new Uri(Url("v1.2.0", "AnotherViewer-v1.2.0-win-x64.zip.sig")), UpdateChecker.ParseRelease(Release(), Current, Repo)!.SignatureUrl);

        [Fact]
        public void Check_NoSigAsset_SignatureUrlNull() =>
            Assert.Null(UpdateChecker.ParseRelease(Release(sig: false), Current, Repo)!.SignatureUrl);

        [Fact] public void SameVersion_IsIgnored() => Assert.Null(UpdateChecker.ParseRelease(Release("v1.1.0"), Current, Repo));
        [Fact] public void OlderVersion_IsIgnored() => Assert.Null(UpdateChecker.ParseRelease(Release("v1.0.0"), Current, Repo));
        [Fact] public void PrereleaseFlag_IsIgnored() => Assert.Null(UpdateChecker.ParseRelease(Release(prerelease: true), Current, Repo));
        [Fact] public void Draft_IsIgnored() => Assert.Null(UpdateChecker.ParseRelease(Release(draft: true), Current, Repo));

        [Theory]
        [InlineData("v1.2")]
        [InlineData("latest")]
        [InlineData("v1.2.0-beta")]
        public void UnusableTags_AreIgnored(string tag) => Assert.Null(UpdateChecker.ParseRelease(Release(tag), Current, Repo));

        [Fact] public void MissingChecksumAsset_IsIgnored() => Assert.Null(UpdateChecker.ParseRelease(Release(sha: false), Current, Repo));
        [Fact] public void MissingZipAsset_IsIgnored() => Assert.Null(UpdateChecker.ParseRelease(Release(zip: false), Current, Repo));

        [Theory]
        [InlineData("https://evil.example.com/mxhes/AnotherViewer/releases/download/v1.2.0/AnotherViewer-v1.2.0-win-x64.zip")]
        [InlineData("https://github.com/someone/else/releases/download/v1.2.0/AnotherViewer-v1.2.0-win-x64.zip")]
        [InlineData("http://github.com/mxhes/AnotherViewer/releases/download/v1.2.0/AnotherViewer-v1.2.0-win-x64.zip")]
        public void AssetOutsideTheRepositoryReleases_IsIgnored(string zipUrl) =>
            Assert.Null(UpdateChecker.ParseRelease(Release(zipUrl: zipUrl), Current, Repo));

        [Fact]
        public void DevBuild_IsOfferedEveryRelease() =>
            Assert.NotNull(UpdateChecker.ParseRelease(Release("v1.0.0"), Parse("0.0.0-dev"), Repo));

        [Fact] public void InvalidJson_GivesNull() => Assert.Null(UpdateChecker.ParseRelease("not json {", Current, Repo));
        [Fact] public void JsonOfTheWrongShape_GivesNull() => Assert.Null(UpdateChecker.ParseRelease("[1,2,3]", Current, Repo));

        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
            public HttpRequestMessage? Last { get; private set; }
            public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) { _respond = respond; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                Last = request;
                return Task.FromResult(_respond(request));
            }
        }

        private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        [Fact]
        public async Task Check_AsksTheLatestReleaseEndpoint_WithAGenericUserAgentAndNoCredentials()
        {
            var handler = new FakeHandler(_ => Ok(Release()));
            var info = await new UpdateChecker(new HttpClient(handler)).CheckAsync(Current, CancellationToken.None);

            Assert.NotNull(info);
            Assert.Equal("https://api.github.com/repos/mxhes/AnotherViewer/releases/latest", handler.Last!.RequestUri!.ToString());
            Assert.Contains("AnotherViewer-Updater/1.0", handler.Last.Headers.UserAgent.ToString());
            Assert.Null(handler.Last.Headers.Authorization);
        }

        [Theory]
        [InlineData(HttpStatusCode.Forbidden)]
        [InlineData(HttpStatusCode.InternalServerError)]
        [InlineData(HttpStatusCode.NotFound)]
        public async Task Check_HttpErrors_GiveNull(HttpStatusCode code)
        {
            var handler = new FakeHandler(_ => new HttpResponseMessage(code));
            Assert.Null(await new UpdateChecker(new HttpClient(handler)).CheckAsync(Current, CancellationToken.None));
        }

        [Fact]
        public async Task Check_NetworkException_GivesNull()
        {
            var handler = new FakeHandler(_ => throw new HttpRequestException("offline"));
            Assert.Null(await new UpdateChecker(new HttpClient(handler)).CheckAsync(Current, CancellationToken.None));
        }

        [Fact]
        public async Task Check_Garbage_GivesNull()
        {
            var handler = new FakeHandler(_ => Ok("<html>rate limited</html>"));
            Assert.Null(await new UpdateChecker(new HttpClient(handler)).CheckAsync(Current, CancellationToken.None));
        }

        [Fact]
        public async Task Check_Cancellation_IsRethrown()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var handler = new FakeHandler(_ => Ok(Release()));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new UpdateChecker(new HttpClient(handler)).CheckAsync(Current, cts.Token));
        }
    }
}
