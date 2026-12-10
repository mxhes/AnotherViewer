using System.Collections.Generic;

namespace AnotherViewer.Core.Crafting
{
    /// <summary>One material of a recipe: an item id and how many of it one craft uses.</summary>
    public sealed record RecipeMaterial(int ItemId, int Count);

    /// <summary>
    /// A crafting recipe: the spell that makes <see cref="ProductCount"/> of <see cref="ProductItemId"/> from the materials.
    /// A profession id of 0 means no real profession ("Other").
    /// </summary>
    public sealed record Recipe(
        int SpellId,
        string Name,
        int ProfessionId,
        string Profession,
        int ProductItemId,
        int ProductCount,
        IReadOnlyList<RecipeMaterial> Materials,
        int CooldownSeconds = 0)
    {
        /// <summary>True when the recipe can only be crafted once per cooldown (Mooncloth, transmutes, ...).</summary>
        public bool HasCooldown => CooldownSeconds > 0;
        /// <summary>The cooldown in days.</summary>
        public double CooldownDays => CooldownSeconds / 86400.0;
    }
}
