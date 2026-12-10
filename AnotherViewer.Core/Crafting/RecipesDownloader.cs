using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AnotherViewer.Core.Crafting
{
    public sealed record RecipesDownloadResult(int RecipeCount, string? BuildVersion, long BytesDownloaded, string Path);

    /// <summary>
    /// Downloads the six wago.tools tables that describe crafting recipes for the user's own game build and stores
    /// them as one compact recipe file. Only the build number is sent. The old file is replaced only after the new one
    /// was written completely.
    /// </summary>
    public sealed class RecipesDownloader
    {
        public static readonly string[] Tables = { "SpellEffect", "SpellReagents", "SkillLineAbility", "SkillLine", "SpellName", "SpellCooldowns" };

        private static readonly HttpClient SharedClient = CreateClient();
        private readonly HttpClient _http;

        public RecipesDownloader(HttpClient? http = null) { _http = http ?? SharedClient; }

        public static string DefaultDestination => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TsmViewer", "recipes.csv");

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };   // cancellation token + caller timeout instead
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AnotherViewer-Recipes/1.0");   // generic; no personal details
            return client;
        }

        /// <summary>The download address of one table for the given build (null = newest published).</summary>
        public static Uri Endpoint(string table, string? buildVersion) =>
            ItemNamesDownloader.BuildUri(buildVersion, new Uri($"https://wago.tools/db2/{table}/csv"));

        public async Task<RecipesDownloadResult> DownloadAsync(string? buildVersion, string destination,
            IProgress<long>? progress = null, CancellationToken cancellationToken = default)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(destination));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var tempPath = destination + ".tmp";

            try
            {
                long total = 0;
                var texts = new string[Tables.Length];
                for (int i = 0; i < Tables.Length; i++)
                {
                    long before = total;
                    IProgress<long>? step = progress == null ? null : new Progress<long>(b => progress.Report(before + b));
                    (texts[i], long bytes) = await FetchAsync(Endpoint(Tables[i], buildVersion), step, cancellationToken).ConfigureAwait(false);
                    total += bytes;
                }

                var recipes = await Task.Run(() => RecipesConverter.Build(
                    new StringReader(texts[0]), new StringReader(texts[1]), new StringReader(texts[2]),
                    new StringReader(texts[3]), new StringReader(texts[4]), new StringReader(texts[5])), cancellationToken).ConfigureAwait(false);
                if (recipes.Count == 0)
                    throw new InvalidDataException("The downloaded tables contained no crafting recipes.");

                using (var writer = new StreamWriter(tempPath, false, new UTF8Encoding(false)))
                    RecipeCsv.Write(writer, recipes);
                File.Move(tempPath, destination, overwrite: true);
                return new RecipesDownloadResult(recipes.Count, buildVersion, total, destination);
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best effort */ }
            }
        }

        /// <summary>The five tables total a few MB; anything near this size is not the table that was asked for.</summary>
        public const long MaxTableBytes = 50L * 1024 * 1024;

        private async Task<(string Text, long Bytes)> FetchAsync(Uri uri, IProgress<long>? progress, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (string.Equals(response.Content.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The server returned a web page instead of the CSV table.");

            await using var network = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var counting = new ItemNamesDownloader.CountingStream(network, MaxTableBytes, progress, cancellationToken);
            using var reader = new StreamReader(counting, new UTF8Encoding(false), true);
            var text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            return (text, counting.BytesRead);
        }
    }
}
