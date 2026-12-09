using System.Collections.Generic;
using System.Linq;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>One entry of a class filter drop-down; <c>Id == null</c> means "all classes".</summary>
    public sealed record ClassChoice(int? Id, string Name)
    {
        public static ClassChoice All { get; } = new(null, "All classes");

        /// <summary>"All classes" followed by the classes present in the data, ordered by class id.</summary>
        public static IReadOnlyList<ClassChoice> Build(IEnumerable<int?> classIds) =>
            new[] { All }
                .Concat(classIds.Where(c => c.HasValue).Select(c => c!.Value).Distinct().OrderBy(c => c)
                    .Select(c => new ClassChoice(c, ItemClasses.NameOf(c))))
                .ToList();
    }
}
