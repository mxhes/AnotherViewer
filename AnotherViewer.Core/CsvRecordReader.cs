using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Minimal streaming CSV reader: quoted fields, "" escapes and line breaks inside quotes
    /// (the wago.tools table export has multi-line descriptions). Blank lines are skipped.
    /// </summary>
    internal static class CsvRecordReader
    {
        public static IEnumerable<List<string>> Read(TextReader reader)
        {
            var fields = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;
            bool hasContent = false;
            int c;

            while ((c = reader.Read()) != -1)
            {
                char ch = (char)c;
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (reader.Peek() == '"') { reader.Read(); sb.Append('"'); }
                        else inQuotes = false;
                    }
                    else sb.Append(ch);
                }
                else if (ch == '"') { inQuotes = true; hasContent = true; }
                else if (ch == ',') { fields.Add(sb.ToString()); sb.Clear(); hasContent = true; }
                else if (ch == '\r') { /* handled with \n */ }
                else if (ch == '\n')
                {
                    if (hasContent || sb.Length > 0)
                    {
                        fields.Add(sb.ToString());
                        yield return fields;
                        fields = new List<string>();
                        sb.Clear();
                        hasContent = false;
                    }
                }
                else { sb.Append(ch); hasContent = true; }
            }

            if (hasContent || sb.Length > 0)
            {
                fields.Add(sb.ToString());
                yield return fields;
            }
        }
    }
}
