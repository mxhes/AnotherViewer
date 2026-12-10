using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace AnotherViewer.Core.Disenchant
{
    /// <summary>One way a material comes out of disenchanting: item class/quality/level range and the expected amount.</summary>
    public sealed record DisenchantSource(int MaterialId, int ClassId, int Quality, int MinItemLevel, int MaxItemLevel, double AmountOfMats);

    /// <summary>
    /// TSM's disenchant tables, read at runtime from the user's own install (read-only). The data files are
    /// TSM's property: nothing from them is copied into this application.
    /// </summary>
    public sealed class DisenchantTable
    {
        private static readonly Regex MaterialKey = new(@"\[\s*""i:(\d+)""\s*\]\s*=\s*\{", RegexOptions.Compiled);
        private static readonly Regex IdKey = new(@"\[\s*""i:(\d+)""\s*\]", RegexOptions.Compiled);
        private static readonly Regex Entry = new(
            @"\{\s*class\s*=\s*Disenchant\.ITEM_CLASSES\.(\w+)\s*,\s*quality\s*=\s*(\d+)\s*,\s*minItemLevel\s*=\s*(\d+)\s*,\s*maxItemLevel\s*=\s*(\d+)\s*,[^{}]*?amountOfMats\s*=\s*([\d.]+)",
            RegexOptions.Compiled);

        public IReadOnlyList<DisenchantSource> Sources { get; }
        public IReadOnlySet<int> NonDisenchantable { get; }
        public bool IsEmpty => Sources.Count == 0;

        private DisenchantTable(IReadOnlyList<DisenchantSource> sources, IReadOnlySet<int> nonDe)
        {
            Sources = sources;
            NonDisenchantable = nonDe;
        }

        /// <summary>Parses the text of Disenchant.lua (section <c>DATA.Forever</c>) and, optionally, NonDisenchantable.lua.</summary>
        public static DisenchantTable Parse(string disenchantLua, string? nonDisenchantableLua)
        {
            var sources = new List<DisenchantSource>();
            string? forever = ExtractTable(disenchantLua, "DATA.Forever");
            if (forever != null)
            {
                var materials = MaterialKey.Matches(forever);
                for (int i = 0; i < materials.Count; i++)
                {
                    int id = int.Parse(materials[i].Groups[1].Value, CultureInfo.InvariantCulture);
                    int start = materials[i].Index + materials[i].Length - 1;
                    int end = MatchBrace(forever, start);
                    if (end < 0) break;
                    string body = forever.Substring(start, end - start + 1);
                    foreach (Match m in Entry.Matches(body))
                    {
                        int cls = m.Groups[1].Value switch { "ARMOR" => 4, "WEAPON" => 2, _ => -1 };
                        if (cls < 0) continue;
                        if (!int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int q) ||
                            !int.TryParse(m.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int min) ||
                            !int.TryParse(m.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int max) ||
                            !double.TryParse(m.Groups[5].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double amount))
                            continue;
                        sources.Add(new DisenchantSource(id, cls, q, min, max, amount));
                    }
                }
            }

            var nonDe = new HashSet<int>();
            if (nonDisenchantableLua != null)
            {
                foreach (Match m in IdKey.Matches(StripComments(nonDisenchantableLua)))
                    nonDe.Add(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
            }
            return new DisenchantTable(sources, nonDe);
        }

        /// <summary>
        /// Reads the tables from <c>&lt;flavour&gt;\Interface\AddOns\TradeSkillMaster\LibTSMData</c>. Returns null if
        /// Disenchant.lua is missing or unreadable; <paramref name="lookedIn"/> is the folder that was searched.
        /// </summary>
        public static DisenchantTable? Load(string? appDataPath, out string lookedIn)
        {
            lookedIn = string.Empty;
            var flavour = WowPaths.FlavourDirectory(appDataPath);
            if (flavour == null)
                return null;

            var data = Path.Combine(flavour.FullName, "Interface", "AddOns", "TradeSkillMaster", "LibTSMData");
            lookedIn = data;
            try
            {
                var de = Path.Combine(data, "Destroy", "Disenchant.lua");
                if (!File.Exists(de))
                    return null;
                var non = Path.Combine(data, "Item", "NonDisenchantable.lua");
                return Parse(File.ReadAllText(de), File.Exists(non) ? File.ReadAllText(non) : null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static string? ExtractTable(string lua, string name)
        {
            var m = Regex.Match(lua, Regex.Escape(name) + @"\s*=\s*\{");
            if (!m.Success) return null;
            int start = m.Index + m.Length - 1;
            int end = MatchBrace(lua, start);
            return end < 0 ? null : lua.Substring(start, end - start + 1);
        }

        /// <summary>Index of the brace closing the one at <paramref name="start"/>; strings and comments are skipped.</summary>
        private static int MatchBrace(string s, int start)
        {
            int depth = 0;
            for (int i = start; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"' || c == '\'')
                {
                    for (i++; i < s.Length && s[i] != c; i++)
                        if (s[i] == '\\') i++;
                }
                else if (c == '-' && i + 1 < s.Length && s[i + 1] == '-')
                {
                    while (i < s.Length && s[i] != '\n') i++;
                }
                else if (c == '{') depth++;
                else if (c == '}' && --depth == 0) return i;
            }
            return -1;
        }

        private static string StripComments(string s) => Regex.Replace(s, @"--[^\r\n]*", string.Empty);
    }
}
