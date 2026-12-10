namespace AnotherViewer.Core.Updates
{
    /// <summary>Hands a prepared update to whatever swaps the files after the viewer has closed.</summary>
    public interface IUpdateApplier
    {
        /// <summary>False when this viewer does not run from an installed location (a developer build): it must never be overwritten.</summary>
        bool CanApply { get; }

        /// <summary>Starts the swap of the staged release; the caller closes the viewer afterwards. <paramref name="restart"/> opens the new viewer when done.</summary>
        void Apply(string stagingPath, bool restart);
    }
}
