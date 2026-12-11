using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AnotherViewer.Core.Updates
{
    /// <summary>A newer release that can be installed: its version, the files to download and its release notes. <paramref name="SignatureUrl"/> is null
    /// when the release carries no .sig file; such an update is refused when it is downloaded.</summary>
    public sealed record UpdateInfo(AppVersion Version, Uri ZipUrl, Uri ChecksumUrl, string Notes, Uri? SignatureUrl);

    /// <summary>Finds out whether a newer release exists.</summary>
    public interface IUpdateSource
    {
        /// <summary>The newer release, or null when there is none or it could not be found out. Only cancellation throws.</summary>
        Task<UpdateInfo?> CheckAsync(AppVersion current, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Asks GitHub for the repository's latest release (one unauthenticated request with a generic user agent; nothing
    /// about the user is sent). A release is offered only when it is newer, is not a draft or prerelease, is tagged
    /// exactly vX.Y.Z and carries the zip and its .sha256 file (and, to be installable, its .sig file) from this repository's release downloads.
    /// </summary>
    public sealed class UpdateChecker : IUpdateSource
    {
        public const string DefaultRepository = "mxhes/AnotherViewer";
        private static readonly HttpClient SharedClient = CreateClient();
        private readonly HttpClient _http;
        private readonly string _repository;

        public UpdateChecker(HttpClient? http = null, string repository = DefaultRepository)
        {
            _http = http ?? SharedClient;
            _repository = repository;
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };   // the caller's token and a timeout below instead
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AnotherViewer-Updater/1.0");   // generic; no personal details
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        public async Task<UpdateInfo?> CheckAsync(AppVersion current, CancellationToken cancellationToken)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{_repository}/releases/latest");
                if (request.Headers.UserAgent.Count == 0)
                    request.Headers.UserAgent.ParseAdd("AnotherViewer-Updater/1.0");
                using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    return null;
                var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                return ParseRelease(json, current, _repository);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                return null;   // offline, rate limited, a timeout or a damaged answer: nothing to offer
            }
        }

        public static UpdateInfo? ParseRelease(string json, AppVersion current, string repository)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return null;
                if (Flag(root, "draft") || Flag(root, "prerelease"))
                    return null;
                if (!root.TryGetProperty("tag_name", out var tagElement) || tagElement.ValueKind != JsonValueKind.String)
                    return null;
                var tag = tagElement.GetString() ?? string.Empty;
                if (!tag.StartsWith('v') || !AppVersion.TryParse(tag, out var version) || version.IsPrerelease)
                    return null;
                if (!version.IsNewerThan(current))
                    return null;

                var zipName = $"AnotherViewer-{tag}-win-x64.zip";
                var zip = AssetUrl(root, zipName, repository);
                var sha = AssetUrl(root, zipName + ".sha256", repository);
                if (zip == null || sha == null)
                    return null;
                var sig = AssetUrl(root, zipName + ".sig", repository);
                var notes = root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String ? body.GetString() ?? string.Empty : string.Empty;
                return new UpdateInfo(version, zip, sha, notes, sig);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>Only https downloads from this repository's releases on github.com are ever fetched.</summary>
        public static bool IsAllowedDownloadUrl(Uri url, string repository) =>
            url.Scheme == Uri.UriSchemeHttps
            && string.Equals(url.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            && url.AbsolutePath.StartsWith($"/{repository}/releases/download/", StringComparison.OrdinalIgnoreCase);

        private static bool Flag(JsonElement root, string name) =>
            root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

        private static Uri? AssetUrl(JsonElement root, string name, string repository)
        {
            if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object
                    || !asset.TryGetProperty("name", out var n) || n.GetString() != name
                    || !asset.TryGetProperty("browser_download_url", out var u) || u.ValueKind != JsonValueKind.String)
                    continue;
                if (Uri.TryCreate(u.GetString(), UriKind.Absolute, out var url) && IsAllowedDownloadUrl(url, repository))
                    return url;
            }
            return null;
        }
    }
}
