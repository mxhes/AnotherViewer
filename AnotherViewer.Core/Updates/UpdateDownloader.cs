using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace AnotherViewer.Core.Updates
{
    /// <summary>Downloads a release and gets it ready to be swapped in.</summary>
    public interface IUpdatePreparer
    {
        /// <summary>
        /// Downloads and verifies the release and unpacks it; returns the staging folder (it holds app\, collector\ and
        /// Update-Install.ps1). Throws <see cref="InvalidDataException"/> when the download fails verification.
        /// </summary>
        Task<string> PrepareAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken cancellationToken);

        /// <summary>True when an earlier run already finished this version (verified and unpacked completely).</summary>
        bool TryGetPrepared(UpdateInfo info, out string stagingPath);
    }

    /// <summary>
    /// Downloads the release zip and its checksum into %LOCALAPPDATA%\AnotherViewer\updates\&lt;version&gt;, compares the
    /// SHA-256, unpacks into "staging" (refusing entries that would land outside it) and writes the file "ready" last, so
    /// a folder left half-written by a crash is never mistaken for a finished one. Any failure deletes the folder.
    /// </summary>
    public sealed class UpdateDownloader : IUpdatePreparer
    {
        public static string DefaultRoot => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnotherViewer", "updates");

        private static readonly HttpClient SharedClient = CreateClient();
        private readonly HttpClient _http;
        private readonly string _root;
        private readonly string _repository;
        private readonly TimeSpan _stallTimeout;
        private readonly IReadOnlyList<string> _trustedKeys;
        private const string ReadyMarker = "signature-verified";

        /// <param name="stallTimeout">How long a connection may deliver nothing before the download is given up (default 2 minutes).</param>
        public UpdateDownloader(HttpClient? http = null, string? rootDirectory = null, string repository = UpdateChecker.DefaultRepository,
            TimeSpan? stallTimeout = null,
            IReadOnlyList<string>? trustedKeys = null)
        {
            _trustedKeys = trustedKeys ?? UpdateSignature.TrustedKeys;
            _stallTimeout = stallTimeout ?? TimeSpan.FromMinutes(2);
            _http = http ?? SharedClient;
            _root = rootDirectory ?? DefaultRoot;
            _repository = repository;
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AnotherViewer-Updater/1.0");
            return client;
        }

        private string VersionDirectory(UpdateInfo info) => Path.Combine(_root, info.Version.ToString());

        public bool TryGetPrepared(UpdateInfo info, out string stagingPath)
        {
            var dir = VersionDirectory(info);
            stagingPath = Path.Combine(dir, "staging");
            // a folder prepared before signatures existed (its marker lacks the verified flag) is never reused
            return IsVerifiedReady(Path.Combine(dir, "ready")) && File.Exists(Path.Combine(stagingPath, "app", "AnotherViewer.App.exe"));
        }

        private static bool IsVerifiedReady(string readyFile)
        {
            try { return File.Exists(readyFile) && File.ReadAllText(readyFile).Contains(ReadyMarker, StringComparison.Ordinal); }
            catch (IOException) { return false; }
        }

        public async Task<string> PrepareAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            if (!UpdateChecker.IsAllowedDownloadUrl(info.ZipUrl, _repository) || !UpdateChecker.IsAllowedDownloadUrl(info.ChecksumUrl, _repository))
                throw new InvalidDataException("The update is not hosted in this project's releases.");
            if (info.SignatureUrl == null)
                throw new UpdateSignatureException();   // unsigned release: refused before anything is downloaded
            if (!UpdateChecker.IsAllowedDownloadUrl(info.SignatureUrl, _repository))
                throw new InvalidDataException("The update is not hosted in this project's releases.");

            var dir = VersionDirectory(info);
            DeleteQuietly(dir);
            Directory.CreateDirectory(dir);
            try
            {
                var zipName = Path.GetFileName(info.ZipUrl.AbsolutePath);
                var expected = ParseChecksum(await GetTextAsync(info.ChecksumUrl, cancellationToken).ConfigureAwait(false), zipName);

                var zipPath = Path.Combine(dir, zipName + ".part");
                var actual = await DownloadAsync(info.ZipUrl, zipPath, progress, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The downloaded update does not match its checksum.");

                string signature;
                try
                {
                    signature = await GetTextAsync(info.SignatureUrl, cancellationToken).ConfigureAwait(false);
                }
                catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    throw new UpdateSignatureException();   // the release lists a .sig that is not there
                }
                using (var signed = File.OpenRead(zipPath))
                    if (!UpdateSignature.Verify(signed, signature, _trustedKeys))
                        throw new UpdateSignatureException();

                var staging = Path.Combine(dir, "staging");
                using (var stream = File.OpenRead(zipPath))
                    ExtractSafely(stream, staging);
                if (!File.Exists(Path.Combine(staging, "app", "AnotherViewer.App.exe")))
                    throw new InvalidDataException("The update does not contain the viewer.");

                File.Delete(zipPath);
                File.WriteAllText(Path.Combine(dir, "ready"), info.Version + " " + ReadyMarker);
                progress?.Report(1.0);
                return staging;
            }
            catch
            {
                DeleteQuietly(dir);
                throw;
            }
        }

        /// <summary>The hash of the line naming <paramref name="zipName"/> ("&lt;64 hex&gt;  &lt;file&gt;"), lower-case.</summary>
        public static string ParseChecksum(string text, string zipName)
        {
            foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Trim().Split(new[] { ' ', '\t', '*' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && parts[1] == zipName && parts[0].Length == 64 && parts[0].All(Uri.IsHexDigit))
                    return parts[0].ToLowerInvariant();
            }
            throw new InvalidDataException("The checksum file does not list the update.");
        }

        public static string Sha256Hex(Stream stream) => Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();

        /// <summary>Unpacks the zip into <paramref name="destination"/>; an entry that would land outside it is an error.</summary>
        public static void ExtractSafely(Stream zip, string destination)
        {
            var root = Path.GetFullPath(destination);
            var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
            // check every entry before writing any
            var targets = archive.Entries.Select(e => (Entry: e, Path: Path.GetFullPath(Path.Combine(root, e.FullName)))).ToList();
            foreach (var (entry, path) in targets)
                if (!path.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"The update contains an unsafe path: {entry.FullName}");

            Directory.CreateDirectory(root);
            foreach (var (entry, path) in targets)
            {
                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                {
                    Directory.CreateDirectory(path);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path, overwrite: true);
            }
        }

        private async Task<string> GetTextAsync(Uri url, CancellationToken ct)
        {
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stall.CancelAfter(_stallTimeout);
            try
            {
                using var response = await _http.GetAsync(url, stall.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync(stall.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException("The server did not answer in time.");
            }
        }

        /// <summary>Saves the file and returns its SHA-256 (lower-case hex), hashing while it is written.</summary>
        private async Task<string> DownloadAsync(Uri url, string path, IProgress<double>? progress, CancellationToken ct)
        {
            // the stall timer restarts after every chunk: a slow but moving download is fine, a silent one is given up
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stall.CancelAfter(_stallTimeout);
            try
            {
                using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                long? length = response.Content.Headers.ContentLength;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var network = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
                await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await network.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
                {
                    stall.CancelAfter(_stallTimeout);
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), stall.Token).ConfigureAwait(false);
                    total += read;
                    if (length is > 0)
                        progress?.Report(Math.Min(0.99, total / (double)length.Value));
                }
                return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException("The download stopped delivering data.");
            }
        }

        private static void DeleteQuietly(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* best effort */ }
        }
    }
}
