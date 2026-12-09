using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.Models;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Result of parsing a TSM AppData.lua file.
    /// </summary>
    /// <param name="Datasets">Successfully parsed datasets.</param>
    /// <param name="SkippedRowCount">Number of malformed rows that were skipped.</param>
    public record ParseResult(List<Dataset> Datasets, int SkippedRowCount);

    /// <summary>
    /// Parser for TSM AppData.lua files.
    /// Uses a small hand-written scanner (no Lua interpreter): each LoadData call is located by
    /// marker, the data payload is brace-matched, and rows are split on commas while respecting
    /// quoted strings.
    /// </summary>
    public static class AppDataParser
    {
        private const string LoadDataMarker = "LoadData(";

        /// <summary>
        /// Parses a TSM AppData.lua file and returns the datasets plus a skipped-row count.
        /// </summary>
        /// <param name="filePath">Path to the AppData.lua file</param>
        /// <param name="logger">Optional logger for logging operations</param>
        public static ParseResult ParseFile(string filePath, ILogger? logger = null)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                throw new FileNotFoundException("AppData.lua file not found", filePath);

            string content;
            try
            {
                // FileShare.ReadWrite: the TSM desktop app may be writing the file concurrently.
                content = ReadFileWithRetry(filePath, logger);
            }
            catch (IOException ex)
            {
                throw new InvalidOperationException($"Failed to read TSM file: {ex.Message}", ex);
            }

            return ParseContent(content, logger);
        }

        /// <summary>
        /// Parses AppData.lua content that is already in memory. Exposed for tests.
        /// </summary>
        public static ParseResult ParseContent(string content, ILogger? logger = null)
        {
            var datasets = new List<Dataset>();
            var skippedRows = 0;

            if (string.IsNullOrEmpty(content))
                return new ParseResult(datasets, skippedRows);

            // Each LoadData call is on its own line in the real file, but scan the whole
            // content so a line-oriented file and a concatenated file both work.
            int searchStart = 0;
            while (true)
            {
                int marker = content.IndexOf(LoadDataMarker, searchStart, StringComparison.Ordinal);
                if (marker < 0)
                    break;

                int tagStart = marker + LoadDataMarker.Length;
                if (tagStart < content.Length && content[tagStart] == '"')
                {
                    int tagEnd = content.IndexOf('"', tagStart + 1);
                    if (tagEnd > tagStart)
                    {
                        var tag = content.Substring(tagStart + 1, tagEnd - tagStart - 1);

                        int scopeStart = tagEnd + 1;
                        // Expect ,"
                        if (scopeStart + 1 < content.Length && content[scopeStart] == ',' && content[scopeStart + 1] == '"')
                        {
                            int scopeEnd = content.IndexOf('"', scopeStart + 2);
                            if (scopeEnd > scopeStart)
                            {
                                var scope = content.Substring(scopeStart + 2, scopeEnd - scopeStart - 2);

                                try
                                {
                                    var dataset = ParseCallBody(tag, scope, content, scopeEnd + 1, logger, out int datasetSkipped);
                                    skippedRows += datasetSkipped;
                                    if (dataset != null)
                                        datasets.Add(dataset);
                                }
                                catch (Exception ex)
                                {
                                    logger?.LogWarning(ex, $"Failed to parse dataset {tag} (scope {scope})");
                                }

                                searchStart = scopeEnd + 1;
                                continue;
                            }
                        }
                    }
                }

                searchStart = marker + LoadDataMarker.Length;
            }

            if (logger != null)
                logger.LogInformation($"Parsed {datasets.Count} datasets. Skipped {skippedRows} malformed rows.");

            return new ParseResult(datasets, skippedRows);
        }

        /// <summary>
        /// Reads a file with retry logic for concurrent access (plan §2.4: 3 retries, 500 ms delay).
        /// </summary>
        private static string ReadFileWithRetry(string filePath, ILogger? logger)
        {
            const int maxRetries = 3;
            const int delayMs = 500;

            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var reader = new StreamReader(fs, System.Text.Encoding.UTF8);
                    return reader.ReadToEnd();
                }
                catch (IOException) when (attempt < maxRetries)
                {
                    logger?.LogWarning($"File read attempt {attempt + 1} failed. Retrying in {delayMs} ms...");
                    System.Threading.Thread.Sleep(delayMs);
                }
            }
        }

        /// <summary>
        /// Parses one LoadData call body starting after the scope string.
        /// Handles both the regular format ({downloadTime=...,fields={...},data={...}})
        /// and the APP_INFO format ({version=...,lastSync=...,...}).
        /// </summary>
        private static Dataset? ParseCallBody(string tag, string scope, string content, int bodyStart, ILogger? logger, out int skippedRows)
        {
            skippedRows = 0;
            // Find the first '{' of the Lua table.
            int tableStart = content.IndexOf('{', bodyStart);
            if (tableStart < 0)
                return null;

            int tableEnd = MatchBrace(content, tableStart);
            if (tableEnd < 0)
            {
                logger?.LogWarning($"Unbalanced braces in dataset {tag}; skipping.");
                return null;
            }

            // Table body is content[tableStart+1 .. tableEnd-1].
            var body = content.Substring(tableStart + 1, tableEnd - tableStart - 1);

            if (tag == "APP_INFO")
                return ParseAppInfo(tag, scope, body);

            return ParseDataset(tag, scope, body, logger, out skippedRows);
        }

        /// <summary>
        /// Returns the index of the '}' matching the '{' at startIndex, or -1 if unbalanced.
        /// Braces inside quoted strings are ignored.
        /// </summary>
        private static int MatchBrace(string content, int startIndex)
        {
            int depth = 0;
            bool inQuotes = false;
            char quoteChar = '\0';

            for (int i = startIndex; i < content.Length; i++)
            {
                char c = content[i];

                if (inQuotes)
                {
                    if (c == quoteChar)
                        inQuotes = false;
                    continue;
                }

                if (c == '"' || c == '\'')
                {
                    inQuotes = true;
                    quoteChar = c;
                }
                else if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0)
                        return i;
                }
            }

            return -1;
        }

        private static Dataset ParseDataset(string tag, string scope, string body, ILogger? logger, out int skippedRows)
        {
            skippedRows = 0;

            // downloadTime=<unix>
            long downloadTime = 0;
            int timeIdx = body.IndexOf("downloadTime=", StringComparison.Ordinal);
            if (timeIdx >= 0)
            {
                int p = timeIdx + "downloadTime=".Length;
                int end = p;
                while (end < body.Length && char.IsAsciiDigit(body[end]))
                    end++;
                if (end > p && long.TryParse(body.Substring(p, end - p), out long t))
                    downloadTime = t;
            }

            // fields={"a","b",...}
            var fields = Array.Empty<string>();
            int fieldsIdx = body.IndexOf("fields=", StringComparison.Ordinal);
            if (fieldsIdx >= 0)
            {
                int braceStart = body.IndexOf('{', fieldsIdx);
                if (braceStart >= 0)
                {
                    int braceEnd = MatchBrace(body, braceStart);
                    if (braceEnd > braceStart)
                        fields = ParseQuotedStrings(body.Substring(braceStart + 1, braceEnd - braceStart - 1));
                }
            }

            // The first field names the item key column. Row values exclude the key, so drop
            // that name to keep Fields aligned with DatasetRow.Values.
            if (fields.Length > 0)
                fields = fields[1..];

            // data={{...},{...}} or data={}
            var rows = new List<DatasetRow>();
            int dataIdx = body.IndexOf("data=", StringComparison.Ordinal);
            if (dataIdx >= 0)
            {
                int braceStart = body.IndexOf('{', dataIdx);
                if (braceStart >= 0)
                {
                    int braceEnd = MatchBrace(body, braceStart);
                    if (braceEnd > braceStart)
                    {
                        var dataSection = body.Substring(braceStart + 1, braceEnd - braceStart - 1);
                        skippedRows = ParseDataRows(dataSection, fields, tag, logger, out rows);
                    }
                }
            }

            return new Dataset(tag, scope, downloadTime, fields, rows);
        }

        private static Dataset ParseAppInfo(string tag, string scope, string body)
        {
            // Plan §2.1: parse only lastSync and version from APP_INFO.
            long lastSync = 0;
            int syncIdx = body.IndexOf("lastSync=", StringComparison.Ordinal);
            if (syncIdx >= 0)
            {
                int p = syncIdx + "lastSync=".Length;
                int end = p;
                while (end < body.Length && char.IsAsciiDigit(body[end]))
                    end++;
                if (end > p && long.TryParse(body.Substring(p, end - p), out long t))
                    lastSync = t;
            }

            string version = string.Empty;
            int verIdx = body.IndexOf("version=", StringComparison.Ordinal);
            if (verIdx >= 0)
            {
                int p = verIdx + "version=".Length;
                if (p < body.Length && body[p] == '"')
                {
                    int end = body.IndexOf('"', p + 1);
                    if (end > p)
                        version = body.Substring(p + 1, end - p - 1);
                }
            }

            var fields = new[] { "lastSync" };
            var row = new DatasetRow("APP_INFO", new long[] { lastSync });
            return new Dataset(tag, scope, lastSync, fields, new List<DatasetRow> { row }) { Version = version };
        }

        /// <summary>
        /// Splits the data section into rows and decodes each row. Malformed rows are skipped and counted.
        /// </summary>
        private static int ParseDataRows(string dataSection, string[] fields, string tag, ILogger? logger, out List<DatasetRow> rows)
        {
            rows = new List<DatasetRow>();
            int skipped = 0;

            foreach (var rowText in SplitTopLevelGroups(dataSection))
            {
                try
                {
                    var values = SplitRowValues(rowText);
                    if (values.Count == 0)
                    {
                        skipped++;
                        continue;
                    }

                    // First column is the item key: plain decimal ID or a quoted variant string.
                    var itemKey = values[0];
                    if (itemKey.Length >= 2 &&
                        ((itemKey[0] == '"' && itemKey[^1] == '"') || (itemKey[0] == '\'' && itemKey[^1] == '\'')))
                    {
                        itemKey = itemKey.Substring(1, itemKey.Length - 2);
                    }

                    var decoded = new long[values.Count - 1];
                    for (int i = 1; i < values.Count; i++)
                    {
                        decoded[i - 1] = Base36.Decode(values[i]);
                    }

                    rows.Add(new DatasetRow(itemKey, decoded));
                }
                catch (Exception ex) when (ex is FormatException or OverflowException)
                {
                    // Plan §2.4: malformed rows are skipped and counted; never crash.
                    skipped++;
                    logger?.LogDebug($"Skipped malformed row in {tag}: {ex.Message}");
                }
            }

            return skipped;
        }

        /// <summary>
        /// Splits a data section like {{a},{b},{c}} into the inner group texts (without braces).
        /// </summary>
        private static IEnumerable<string> SplitTopLevelGroups(string dataSection)
        {
            int depth = 0;
            bool inQuotes = false;
            char quoteChar = '\0';
            int groupStart = -1;

            for (int i = 0; i < dataSection.Length; i++)
            {
                char c = dataSection[i];

                if (inQuotes)
                {
                    if (c == quoteChar)
                        inQuotes = false;
                    continue;
                }

                switch (c)
                {
                    case '"' or '\'':
                        inQuotes = true;
                        quoteChar = c;
                        break;
                    case '{':
                        if (depth == 0)
                            groupStart = i + 1;
                        depth++;
                        break;
                    case '}':
                        depth--;
                        if (depth == 0 && groupStart >= 0)
                        {
                            yield return dataSection.Substring(groupStart, i - groupStart);
                            groupStart = -1;
                        }
                        break;
                }
            }
        }

        /// <summary>
        /// Splits one row's inner text on commas, respecting quoted strings.
        /// </summary>
        private static List<string> SplitRowValues(string rowText)
        {
            var values = new List<string>();
            var current = new System.Text.StringBuilder();
            bool inQuotes = false;
            char quoteChar = '\0';

            for (int i = 0; i < rowText.Length; i++)
            {
                char c = rowText[i];

                if (inQuotes)
                {
                    current.Append(c);
                    if (c == quoteChar)
                        inQuotes = false;
                    continue;
                }

                if (c == '"' || c == '\'')
                {
                    inQuotes = true;
                    quoteChar = c;
                    current.Append(c);
                }
                else if (c == ',')
                {
                    values.Add(current.ToString().Trim());
                    current.Clear();
                }
                else
                {
                    current.Append(c);
                }
            }

            if (current.Length > 0)
                values.Add(current.ToString().Trim());

            return values;
        }

        /// <summary>
        /// Extracts all double-quoted strings from a fields list.
        /// </summary>
        private static string[] ParseQuotedStrings(string list)
        {
            var result = new List<string>();
            int i = 0;
            while (i < list.Length)
            {
                int start = list.IndexOf('"', i);
                if (start < 0)
                    break;
                int end = list.IndexOf('"', start + 1);
                if (end < 0)
                    break;
                result.Add(list.Substring(start + 1, end - start - 1));
                i = end + 1;
            }
            return result.ToArray();
        }
    }
}