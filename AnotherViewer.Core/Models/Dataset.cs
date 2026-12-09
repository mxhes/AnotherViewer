using System;
using System.Collections.Generic;

namespace AnotherViewer.Core.Models
{
    /// <summary>
    /// Represents a dataset from the TSM AppData.lua file
    /// </summary>
    public record Dataset(string Tag, string Scope, long DownloadTime,
                          string[] Fields, List<DatasetRow> Rows)
    {
        /// <summary>The TSM app version (APP_INFO dataset only).</summary>
        public string? Version { get; init; }
    }

    /// <summary>
    /// Represents a row in a dataset
    /// </summary>
    public record DatasetRow(string ItemKey, long[] Values);   // Values aligned to Fields
}