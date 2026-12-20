using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AnotherViewer.Core
{
    public sealed record NamesDownloadResult(int NameCount, string? BuildVersion, long BytesDownloaded, string Path,
        int MetaCount = 0, string? MetaPath = null);

    /// <summary>
    /// Downloads the ItemSparse table from wago.tools for the user's own game build and stores a compact
    /// "id,name" CSV. It only runs when the user asks for it (the update check in Updates/ is the app's other network
    /// access). Nothing about the user or their files is sent: just a fixed URL plus the public build number.
    /// </summary>
    public sealed class ItemNamesDownloader
    {
        public static readonly Uri Endpoint = new("https://wago.tools/db2/ItemSparse/csv");

        /// <summary>The Item table (class and subclass of every item).</summary>
        public static readonly Uri ItemEndpoint = new("https://wago.tools/db2/Item/csv");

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

        public static string DefaultMetaDestination => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TsmViewer", "item_meta.csv");

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };   // cancellation token + caller timeout instead
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AnotherViewer-ItemNames/1.0");   // generic; no personal details
            return client;
        }

        /// <summary>Builds the download URL; the build must look like 1.60.1.71346 (it ends up in the query string).</summary>
        public static Uri BuildUri(string? buildVersion) => BuildUri(buildVersion, Endpoint);

        /// <summary>Same as <see cref="BuildUri(string?)"/> for another table endpoint.</summary>
        public static Uri BuildUri(string? buildVersion, Uri endpoint)
        {
            if (string.IsNullOrEmpty(buildVersion))
                return endpoint;
            if (!BuildPattern.IsMatch(buildVersion))
                throw new ArgumentException("Build version must look like 1.2.3.45678.", nameof(buildVersion));
            return new Uri(endpoint + "?build=" + buildVersion);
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
        /// Streams the tables, keeps item ID and name (and, when the Item table could be read, quality, class
        /// and vendor price) and writes the compact CSVs atomically (a failed or cancelled download leaves any
        /// existing file untouched). The names file is the essential part: if only the metadata part fails the
        /// names are still saved and <see cref="NamesDownloadResult.MetaCount"/> is 0.
        /// </summary>
        public async Task<NamesDownloadResult> DownloadAsync(string? buildVersion, string destination,
            IProgress<long>? progress = null, CancellationToken cancellationToken = default)
        {
            var uri = BuildUri(buildVersion);

            var directory = Path.GetDirectoryName(Path.GetFullPath(destination));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var metaDestination = Path.Combine(directory ?? string.Empty, "item_meta.csv");
            var tempPath = destination + ".tmp";
            var metaTempPath = metaDestination + ".tmp";

            // Class/subclass come from the Item table; without it there is no metadata file (names are unaffected)
            Dictionary<int, (int Class, int Subclass)>? classes = null;
            try
            {
                classes = await DownloadClassTableAsync(BuildUri(buildVersion, ItemEndpoint), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // metadata is optional
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            if (string.Equals(response.Content.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The server returned a web page instead of the CSV table.");

            try
            {
                long bytes;
                int count, metaCount = 0;
                await using (var network = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                {
                    var counting = new CountingStream(network, MaxBytes, progress, cancellationToken);
                    using var reader = new StreamReader(counting, new UTF8Encoding(false), true);
                    using var writer = new StreamWriter(tempPath, false, new UTF8Encoding(false));
                    StreamWriter? metaWriter = classes == null ? null : new StreamWriter(metaTempPath, false, new UTF8Encoding(false));
                    try
                    {
                        (count, metaCount) = await Task.Run(() => ConvertTables(reader, writer, metaWriter, classes), cancellationToken).ConfigureAwait(false);
                    }
                    finally { metaWriter?.Dispose(); }
                    bytes = counting.BytesRead;
                }

                if (count == 0)
                    throw new InvalidDataException("The downloaded table contained no item names.");

                File.Move(tempPath, destination, overwrite: true);
                if (classes != null && metaCount > 0)
                    File.Move(metaTempPath, metaDestination, overwrite: true);
                else
                    metaCount = 0;
                return new NamesDownloadResult(count, buildVersion, bytes, destination, metaCount, metaCount > 0 ? metaDestination : null);
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best effort */ }
                try { if (File.Exists(metaTempPath)) File.Delete(metaTempPath); } catch { /* best effort */ }
            }
        }

        private async Task<Dictionary<int, (int Class, int Subclass)>> DownloadClassTableAsync(Uri uri, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (string.Equals(response.Content.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The server returned a web page instead of the CSV table.");

            await using var network = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var counting = new CountingStream(network, MaxBytes, null, cancellationToken);
            using var reader = new StreamReader(counting, new UTF8Encoding(false), true);
            return await Task.Run(() => ReadClassTable(reader), cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Reads a wago.tools Item table (columns ID, ClassID, SubclassID) into id -> (class, subclass).
        /// Throws <see cref="InvalidDataException"/> if the ID or ClassID column is missing.
        /// </summary>
        public static Dictionary<int, (int Class, int Subclass)> ReadClassTable(TextReader item)
        {
            var result = new Dictionary<int, (int Class, int Subclass)>();
            int idCol = -1, classCol = -1, subCol = -1;
            bool first = true;

            foreach (var fields in CsvRecordReader.Read(item))
            {
                if (first)
                {
                    first = false;
                    idCol = IndexOf(fields, "ID");
                    classCol = IndexOf(fields, "ClassID");
                    subCol = IndexOf(fields, "SubclassID");
                    if (idCol < 0 || classCol < 0)
                        throw new InvalidDataException("The Item table has no ID/ClassID columns; the format may have changed.");
                    continue;
                }

                if (fields.Count <= Math.Max(idCol, classCol))
                    continue;
                if (!int.TryParse(fields[idCol].Trim(), out int id) || !int.TryParse(fields[classCol].Trim(), out int cls))
                    continue;
                int sub = subCol >= 0 && fields.Count > subCol && int.TryParse(fields[subCol].Trim(), out int s) ? s : 0;
                result[id] = (cls, sub);
            }

            if (first)
                throw new InvalidDataException("The downloaded Item table was empty.");
            return result;
        }

        /// <summary>
        /// Converts a wago.tools ItemSparse table to "id,name". Returns the number of names written.
        /// Throws <see cref="InvalidDataException"/> if the ID or name column is missing.
        /// </summary>
        public static int ConvertToCompactCsv(TextReader source, TextWriter destination) =>
            ConvertTables(source, destination, null, null).Names;

        /// <summary>
        /// Converts a wago.tools ItemSparse table to "id,quality,class,subclass,sellprice,itemlevel". Items missing from
        /// <paramref name="classes"/> get class/subclass -1; a missing OverallQualityID, SellPrice or ItemLevel column gives 0.
        /// Returns the number of rows written. Throws <see cref="InvalidDataException"/> if the ID column is missing.
        /// </summary>
        public static int ConvertToMetaCsv(TextReader itemSparse, IReadOnlyDictionary<int, (int Class, int Subclass)> classes, TextWriter destination) =>
            ConvertTables(itemSparse, null, destination, classes).Meta;

        private static (int Names, int Meta) ConvertTables(TextReader source, TextWriter? names, TextWriter? meta,
            IReadOnlyDictionary<int, (int Class, int Subclass)>? classes)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            int idCol = -1, nameCol = -1, qualityCol = -1, priceCol = -1, levelCol = -1, nameCount = 0, metaCount = 0;
            var seenNames = new HashSet<int>();
            var seenMeta = new HashSet<int>();
            bool first = true;

            names?.Write("id,name\n");
            meta?.Write("id,quality,class,subclass,sellprice,itemlevel\n");
            foreach (var fields in CsvRecordReader.Read(source))
            {
                if (first)
                {
                    first = false;
                    idCol = IndexOf(fields, "ID");
                    nameCol = IndexOf(fields, "Display_lang");
                    if (nameCol < 0) nameCol = IndexOf(fields, "Name_lang");
                    qualityCol = IndexOf(fields, "OverallQualityID");
                    priceCol = IndexOf(fields, "SellPrice");
                    levelCol = IndexOf(fields, "ItemLevel");
                    if (idCol < 0 || (names != null && nameCol < 0))
                        throw new InvalidDataException("The table has no ID/Display_lang columns; the format may have changed.");
                    continue;
                }

                if (fields.Count <= idCol)
                    continue;
                if (!int.TryParse(fields[idCol].Trim(), out int id))
                    continue;

                if (names != null && nameCol >= 0 && fields.Count > nameCol)
                {
                    var name = fields[nameCol].Trim();
                    if (name.Length > 0 && seenNames.Add(id))
                    {
                        names.Write(id.ToString(inv));
                        names.Write(',');
                        names.Write(Escape(name));
                        names.Write('\n');
                        nameCount++;
                    }
                }

                if (meta != null && seenMeta.Add(id))
                {
                    int quality = qualityCol >= 0 && fields.Count > qualityCol && int.TryParse(fields[qualityCol].Trim(), out int q) ? q : 0;
                    long price = priceCol >= 0 && fields.Count > priceCol && long.TryParse(fields[priceCol].Trim(), out long p) ? p : 0;
                    int level = levelCol >= 0 && fields.Count > levelCol && int.TryParse(fields[levelCol].Trim(), out int lv) && lv > 0 ? lv : 0;
                    var (cls, sub) = classes != null && classes.TryGetValue(id, out var c) ? c : (-1, -1);
                    meta.Write($"{id.ToString(inv)},{quality.ToString(inv)},{cls.ToString(inv)},{sub.ToString(inv)},{price.ToString(inv)},{level.ToString(inv)}\n");
                    metaCount++;
                }
            }

            if (first)
                throw new InvalidDataException("The downloaded file was empty.");
            return (nameCount, metaCount);
        }

        private static int IndexOf(System.Collections.Generic.List<string> header, string name) =>
            header.FindIndex(h => h.Trim().Trim('﻿').Equals(name, StringComparison.OrdinalIgnoreCase));

        private static string Escape(string s) =>
            s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

        /// <summary>Read-only wrapper that counts bytes, reports progress and enforces a size limit.</summary>
        internal sealed class CountingStream : Stream
        {
            private readonly Stream _inner;
            private readonly long _limit;
            private readonly IProgress<long>? _progress;
            private readonly CancellationToken _token;
            private readonly CancellationTokenRegistration _abort;
            private long _lastReported;

            public long BytesRead { get; private set; }

            public CountingStream(Stream inner, long limit, IProgress<long>? progress, CancellationToken token)
            {
                _inner = inner; _limit = limit; _progress = progress; _token = token;
                // the reads are synchronous: closing the network stream is what unblocks one that is stuck on a stalled connection
                _abort = token.Register(static s => ((Stream)s!).Dispose(), inner);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    _abort.Dispose();
                base.Dispose(disposing);
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                _token.ThrowIfCancellationRequested();
                int n;
                try { n = _inner.Read(buffer, offset, count); }
                catch (Exception ex) when (_token.IsCancellationRequested && ex is IOException or ObjectDisposedException)
                {
                    throw new OperationCanceledException(_token);
                }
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
