using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace TsmViewer.Core
{
    public sealed record NamesDownloadResult(int NameCount, string? BuildVersion, long BytesDownloaded, string Path);

    /// <summary>
    /// Downloads the ItemSparse table from wago.tools for the user's own game build and stores a compact
    /// "id,name" CSV. This is the only network access in the application and only runs when the user
    /// asks for it. Nothing about the user or their files is sent: just a fixed URL plus the public build number.
    /// </summary>
    public sealed class ItemNamesDownloader
    {
        public static readonly Uri Endpoint = new("https://wago.tools/db2/ItemSparse/csv");

        /// <summary>Upper bound for the download; the real table is far smaller.</summary>
        public const long MaxBytes = 400L * 1024 * 1024;

        private static readonly Regex BuildPattern = new(@"^\d+\.\d+\.\d+\.\d+$", RegexOptions.Compiled);

        private static readonly HttpClient SharedClient = CreateClient();

        private readonly HttpClient _http;

        public ItemNamesDownloader(HttpClient? http = null)
        {
            _http = http ?? SharedClient;
        }

        public static string DefaultDestination => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TsmViewer", "item_names.csv");

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };   // cancellation token + caller timeout instead
            client.DefaultRequestHeaders.UserAgent.ParseAdd("TsmViewer-ItemNames/1.0");   // generic; no personal details
            return client;
        }

        /// <summary>Builds the download URL; the build must look like 1.60.1.71346 (it ends up in the query string).</summary>
        public static Uri BuildUri(string? buildVersion)
        {
            if (string.IsNullOrEmpty(buildVersion))
                return Endpoint;
            if (!BuildPattern.IsMatch(buildVersion))
                throw new ArgumentException("Build version must look like 1.2.3.45678.", nameof(buildVersion));
            return new Uri(Endpoint + "?build=" + buildVersion);
        }

        /// <summary>
        /// Reads the installed game's build version (e.g. 1.60.1.71346) from Blizzard's .build.info next to
        /// or above the flavour folder, picking the row for that flavour. Returns null if it can't be told.
        /// </summary>
        public static string? ResolveBuildVersion(string? appDataPath)
        {
            var flavour = WowPaths.FlavourDirectory(appDataPath);
            if (flavour == null)
                return null;

            string? infoPath = new[] { flavour.FullName, flavour.Parent?.FullName }
                .Where(d => d != null)
                .Select(d => Path.Combine(d!, ".build.info"))
                .FirstOrDefault(File.Exists);
            if (infoPath == null)
                return null;

            try
            {
                var lines = File.ReadAllLines(infoPath).Where(l => l.Length > 0).ToList();
                if (lines.Count < 2)
                    return null;

                var columns = lines[0].Split('|').Select(c => c.Split('!')[0]).ToList();
                int versionCol = columns.IndexOf("Version");
                int productCol = columns.IndexOf("Product");
                if (versionCol < 0)
                    return null;

                var rows = lines.Skip(1).Select(l => l.Split('|')).Where(r => r.Length > versionCol).ToList();
                if (rows.Count == 0)
                    return null;

                string[]? chosen = null;
                var product = ProductForFlavour(flavour.Name);
                if (productCol >= 0 && product != null)
                    chosen = rows.FirstOrDefault(r => r.Length > productCol && r[productCol] == product);
                chosen ??= rows.Count == 1 ? rows[0] : null;

                var version = chosen?[versionCol];
                return version != null && BuildPattern.IsMatch(version) ? version : null;
            }
            catch (IOException)
            {
                return null;
            }
        }

        private static string? ProductForFlavour(string folder) => folder switch
        {
            "_retail_" => "wow",
            "_classic_" => "wow_classic",
            "_classic_era_" => "wow_classic_era",
            "_forever_" => "wowf",
            "_ptr_" => "wowt",
            "_xptr_" => "wowxptr",
            "_beta_" => "wow_beta",
            "_classic_ptr_" => "wow_classic_ptr",
            "_classic_era_ptr_" => "wow_classic_era_ptr",
            "_anniversary_" => "wow_anniversary",
            _ => null
        };

        /// <summary>
        /// Streams the table, keeps only item ID and name, and writes the compact CSV atomically
        /// (a failed or cancelled download leaves any existing file untouched).
        /// </summary>
        public async Task<NamesDownloadResult> DownloadAsync(string? buildVersion, string destination,
            IProgress<long>? progress = null, CancellationToken cancellationToken = default)
        {
            var uri = BuildUri(buildVersion);

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            if (string.Equals(response.Content.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The server returned a web page instead of the CSV table.");

            var directory = Path.GetDirectoryName(Path.GetFullPath(destination));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var tempPath = destination + ".tmp";

            try
            {
                long bytes;
                int count;
                await using (var network = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                {
                    var counting = new CountingStream(network, MaxBytes, progress, cancellationToken);
                    using var reader = new StreamReader(counting, new UTF8Encoding(false), true);
                    using var writer = new StreamWriter(tempPath, false, new UTF8Encoding(false));
                    count = await Task.Run(() => ConvertToCompactCsv(reader, writer), cancellationToken).ConfigureAwait(false);
                    bytes = counting.BytesRead;
                }

                if (count == 0)
                    throw new InvalidDataException("The downloaded table contained no item names.");

                File.Move(tempPath, destination, overwrite: true);
                return new NamesDownloadResult(count, buildVersion, bytes, destination);
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best effort */ }
            }
        }

        /// <summary>
        /// Converts a wago.tools ItemSparse table to "id,name". Returns the number of names written.
        /// Throws <see cref="InvalidDataException"/> if the ID or name column is missing.
        /// </summary>
        public static int ConvertToCompactCsv(TextReader source, TextWriter destination)
        {
            int idCol = -1, nameCol = -1, count = 0;
            var seen = new System.Collections.Generic.HashSet<int>();
            bool first = true;

            destination.Write("id,name\n");
            foreach (var fields in CsvRecordReader.Read(source))
            {
                if (first)
                {
                    first = false;
                    idCol = IndexOf(fields, "ID");
                    nameCol = IndexOf(fields, "Display_lang");
                    if (nameCol < 0) nameCol = IndexOf(fields, "Name_lang");
                    if (idCol < 0 || nameCol < 0)
                        throw new InvalidDataException("The table has no ID/Display_lang columns; the format may have changed.");
                    continue;
                }

                if (fields.Count <= Math.Max(idCol, nameCol))
                    continue;
                if (!int.TryParse(fields[idCol].Trim(), out int id))
                    continue;
                var name = fields[nameCol].Trim();
                if (name.Length == 0 || !seen.Add(id))
                    continue;

                destination.Write(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                destination.Write(',');
                destination.Write(Escape(name));
                destination.Write('\n');
                count++;
            }

            if (first)
                throw new InvalidDataException("The downloaded file was empty.");
            return count;
        }

        private static int IndexOf(System.Collections.Generic.List<string> header, string name) =>
            header.FindIndex(h => h.Trim().Trim('﻿').Equals(name, StringComparison.OrdinalIgnoreCase));

        private static string Escape(string s) =>
            s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

        /// <summary>Read-only wrapper that counts bytes, reports progress and enforces a size limit.</summary>
        private sealed class CountingStream : Stream
        {
            private readonly Stream _inner;
            private readonly long _limit;
            private readonly IProgress<long>? _progress;
            private readonly CancellationToken _token;
            private long _lastReported;

            public long BytesRead { get; private set; }

            public CountingStream(Stream inner, long limit, IProgress<long>? progress, CancellationToken token)
            {
                _inner = inner; _limit = limit; _progress = progress; _token = token;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                _token.ThrowIfCancellationRequested();
                int n = _inner.Read(buffer, offset, count);
                BytesRead += n;
                if (BytesRead > _limit)
                    throw new InvalidDataException("The download is larger than expected and was stopped.");
                if (BytesRead - _lastReported >= 512 * 1024)
                {
                    _lastReported = BytesRead;
                    _progress?.Report(BytesRead);
                }
                return n;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
