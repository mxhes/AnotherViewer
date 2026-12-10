using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AnotherViewer.Core.Crafting
{
    /// <summary>
    /// Joins the wago.tools spell tables into recipes. Columns are found by their header names, so the order in the
    /// downloaded tables does not matter and unknown columns are ignored.
    /// </summary>
    public static class RecipesConverter
    {
        /// <summary>The "create item" spell effect.</summary>
        private const int CreateItemEffect = 24;
        /// <summary>Skill line categories that count as professions (primary professions and secondary skills such as First Aid).</summary>
        private static readonly HashSet<int> ProfessionCategories = new() { 9, 11 };

        public static List<Recipe> Build(TextReader spellEffect, TextReader spellReagents, TextReader skillLineAbility,
            TextReader skillLine, TextReader spellName, TextReader? spellCooldowns = null)
        {
            // spell -> cooldown in seconds (the longer of the spell's own and its category's recovery time)
            var cooldowns = new Dictionary<int, int>();
            if (spellCooldowns != null)
            {
                foreach (var row in Rows(spellCooldowns))
                {
                    if (Int(row, "SpellID") is not int cdSpell || (Int(row, "DifficultyID") ?? 0) != 0)
                        continue;
                    long ms = Math.Max(Int(row, "RecoveryTime") ?? 0, Int(row, "CategoryRecoveryTime") ?? 0);
                    // global-cooldown-sized values are not recipe cooldowns; only whole seconds >= 1 minute count
                    if (ms >= 60_000 && (!cooldowns.TryGetValue(cdSpell, out int old) || ms / 1000 > old))
                        cooldowns[cdSpell] = (int)Math.Min(ms / 1000, int.MaxValue);
                }
            }

            // spell -> product (spells with several create-item effects are not normal recipes)
            var products = new Dictionary<int, (int Item, int Count)>();
            var multiple = new HashSet<int>();
            foreach (var row in Rows(spellEffect))
            {
                if (Int(row, "Effect") != CreateItemEffect || Int(row, "EffectItemType") is not int item || item <= 0)
                    continue;
                if (Int(row, "DifficultyID") is int difficulty && difficulty != 0)
                    continue;
                if (Int(row, "SpellID") is not int spell)
                    continue;
                if (products.ContainsKey(spell)) { multiple.Add(spell); continue; }

                double points = Double(row, "EffectBasePointsF") ?? 0;
                products[spell] = (item, Math.Max(1, (int)Math.Round(points, MidpointRounding.AwayFromZero)));
            }
            foreach (var spell in multiple)
                products.Remove(spell);

            var materials = new Dictionary<int, List<RecipeMaterial>>();
            foreach (var row in Rows(spellReagents))
            {
                if (Int(row, "SpellID") is not int spell || !products.ContainsKey(spell))
                    continue;
                var list = new List<RecipeMaterial>();
                for (int i = 0; i < 8; i++)
                {
                    if (Int(row, "Reagent_" + i) is int id && id > 0 && Int(row, "ReagentCount_" + i) is int count && count > 0)
                        list.Add(new RecipeMaterial(id, count));
                }
                if (list.Count > 0)
                    materials[spell] = list;
            }

            var lines = new Dictionary<int, (string Name, int Category)>();
            foreach (var row in Rows(skillLine))
            {
                if (Int(row, "ID") is int id)
                    lines[id] = (Text(row, "DisplayName_lang"), Int(row, "CategoryID") ?? -1);
            }

            // spell -> first profession skill line; spells that have an ability row at all are recipes
            var hasAbility = new HashSet<int>();
            var profession = new Dictionary<int, (int Id, string Name)>();
            foreach (var row in Rows(skillLineAbility))
            {
                if (Int(row, "Spell") is not int spell)
                    continue;
                hasAbility.Add(spell);
                if (profession.ContainsKey(spell) || Int(row, "SkillLine") is not int line)
                    continue;
                if (lines.TryGetValue(line, out var info) && ProfessionCategories.Contains(info.Category)
                    && !info.Name.Contains("[DNT]", StringComparison.Ordinal))
                    profession[spell] = (line, info.Name);
            }

            var names = new Dictionary<int, string>();
            foreach (var row in Rows(spellName))
            {
                if (Int(row, "ID") is int id && !names.ContainsKey(id))
                    names[id] = Text(row, "Name_lang");
            }

            var result = new List<Recipe>();
            foreach (var (spell, product) in products.OrderBy(p => p.Key))
            {
                if (!materials.TryGetValue(spell, out var mats) || !hasAbility.Contains(spell))
                    continue;
                var (professionId, professionName) = profession.TryGetValue(spell, out var p) ? p : (0, "Other");
                var name = names.TryGetValue(spell, out var n) && n.Length > 0 ? n : "Spell " + spell.ToString(CultureInfo.InvariantCulture);
                result.Add(new Recipe(spell, name, professionId, professionName, product.Item, product.Count, mats,
                    cooldowns.TryGetValue(spell, out int cd) ? cd : 0));
            }
            return result;
        }

        private static IEnumerable<Dictionary<string, string>> Rows(TextReader reader)
        {
            List<string>? header = null;
            foreach (var fields in CsvRecordReader.Read(reader))
            {
                if (header == null) { header = fields; continue; }
                var row = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int i = 0; i < header.Count && i < fields.Count; i++)
                    row[header[i]] = fields[i];
                yield return row;
            }
        }

        private static string Text(Dictionary<string, string> row, string column) => row.TryGetValue(column, out var v) ? v : string.Empty;

        private static int? Int(Dictionary<string, string> row, string column) =>
            row.TryGetValue(column, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : null;

        private static double? Double(Dictionary<string, string> row, string column) =>
            row.TryGetValue(column, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : null;
    }
}
