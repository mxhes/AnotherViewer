using System.Collections.Generic;
using System.Linq;

namespace AnotherViewer.Core
{
    /// <summary>The game's item classes (the "ClassID" column of the Item table).</summary>
    public static class ItemClasses
    {
        public static IReadOnlyList<(int Id, string Name)> All { get; } = new List<(int, string)>
        {
            (0, "Consumable"), (1, "Container"), (2, "Weapon"), (3, "Gem"), (4, "Armor"), (5, "Reagent"),
            (6, "Projectile"), (7, "Trade Goods"), (8, "Item Enhancement"), (9, "Recipe"), (10, "Money"),
            (11, "Quiver"), (12, "Quest"), (13, "Key"), (14, "Permanent"), (15, "Miscellaneous"),
            (16, "Glyph"), (17, "Battle Pet"), (18, "WoW Token"), (19, "Profession"),
        };

        public static string NameOf(int id)
        {
            foreach (var c in All)
                if (c.Id == id) return c.Name;
            return $"Class {id}";
        }
    }
}
