using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace AnotherViewer.Core.Crafting
{
    /// <summary>
    /// The compact recipe file (recipes.csv): one line per recipe, materials as "itemId:count" pairs joined by ';'.
    /// Reading never throws on bad lines; they are skipped.
    /// </summary>
    public static class RecipeCsv
    {
        public const string Header = "spell,name,professionId,profession,product,count,materials,cooldown";

        public static IReadOnlyList<Recipe> Read(TextReader reader)
        {
            var result = new List<Recipe>();
            var seen = new HashSet<int>();
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                // line by line: a stray quote can only damage its own line
                var recipe = line.Length == 0 ? null : Parse(SplitLine(line));
                if (recipe != null && seen.Add(recipe.SpellId))
                    result.Add(recipe);
            }
            return result;
        }

        /// <summary>Writes the header and the recipes; returns how many recipes were written.</summary>
        public static int Write(TextWriter writer, IEnumerable<Recipe> recipes)
        {
            writer.Write(Header);
            writer.Write('\n');
            int count = 0;
            foreach (var r in recipes)
            {
                var materials = string.Join(";", r.Materials.Select(m => $"{m.ItemId}:{m.Count}"));
                writer.Write(string.Join(",", new[]
                {
                    r.SpellId.ToString(CultureInfo.InvariantCulture), Quote(r.Name),
                    r.ProfessionId.ToString(CultureInfo.InvariantCulture), Quote(r.Profession),
                    r.ProductItemId.ToString(CultureInfo.InvariantCulture), r.ProductCount.ToString(CultureInfo.InvariantCulture),
                    materials, r.CooldownSeconds.ToString(CultureInfo.InvariantCulture)
                }));
                writer.Write('\n');
                count++;
            }
            return count;
        }

        /// <summary>Splits one line; an unterminated quote makes the line unusable (empty list).</summary>
        private static List<string> SplitLine(string line)
        {
            var fields = new List<string>();
            var sb = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (quoted)
                {
                    if (ch != '"') sb.Append(ch);
                    else if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else quoted = false;
                }
                else if (ch == '"') quoted = true;
                else if (ch == ',') { fields.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(ch);
            }
            if (quoted)
                return new List<string>();
            fields.Add(sb.ToString());
            return fields;
        }

        private static Recipe? Parse(List<string> f)
        {
            if (f.Count < 7)
                return null;
            if (!TryInt(f[0], out int spell) || !TryInt(f[2], out int professionId) || !TryInt(f[4], out int product) || !TryInt(f[5], out int count))
                return null;
            if (count < 1 || product <= 0)
                return null;

            var materials = new List<RecipeMaterial>();
            foreach (var part in f[6].Split(';', System.StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = part.Split(':');
                if (pair.Length != 2 || !TryInt(pair[0], out int item) || !TryInt(pair[1], out int n) || item <= 0 || n < 1)
                    return null;   // a damaged material makes the whole recipe untrustworthy
                materials.Add(new RecipeMaterial(item, n));
            }
            if (materials.Count == 0)
                return null;

            // the cooldown column is optional: files written before it existed have 7 fields
            int cooldown = f.Count > 7 && TryInt(f[7], out int c) && c > 0 ? c : 0;
            return new Recipe(spell, f[1], professionId, f[3], product, count, materials, cooldown);
        }

        private static bool TryInt(string text, out int value) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        private static string Quote(string text)
        {
            text = text.Replace("\r", " ").Replace("\n", " ");   // one recipe per line
            if (text.IndexOfAny(new[] { ',', '"' }) < 0)
                return text;
            var sb = new StringBuilder("\"");
            sb.Append(text.Replace("\"", "\"\""));
            return sb.Append('"').ToString();
        }
    }
}
