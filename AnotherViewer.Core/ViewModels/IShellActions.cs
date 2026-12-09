namespace AnotherViewer.Core.ViewModels
{
    /// <summary>Things the view models ask the desktop to do: clipboard and the default browser.</summary>
    public interface IShellActions
    {
        void CopyText(string text);
        void OpenUrl(string url);
    }

    /// <summary>Used when no desktop is attached (tests, headless): does nothing.</summary>
    public sealed class NoShellActions : IShellActions
    {
        public void CopyText(string text) { }
        public void OpenUrl(string url) { }
    }
}
