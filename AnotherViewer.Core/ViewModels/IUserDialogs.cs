using System.Collections.Generic;

namespace AnotherViewer.Core.ViewModels
{
    /// <summary>Everything the view models need from the user interface (replaced by fakes in tests).</summary>
    public interface IUserDialogs
    {
        void Info(string message, string title);
        void Warning(string message, string title);
        void Error(string message, string title);
        bool Confirm(string message, string title);

        /// <summary>Returns the chosen path, or null if cancelled.</summary>
        string? PickOpenFile(string filter);
        string? PickSaveFile(string filter, string defaultFileName);

        /// <summary>Lets the user choose among several detected data files; null if cancelled.</summary>
        string? ChooseFile(IReadOnlyList<string> candidates);

        /// <summary>Asks for one line of text; null if cancelled.</summary>
        string? PromptText(string prompt, string title, string initial);

        /// <summary>Shows the settings dialog; true if the user accepted changes.</summary>
        bool ShowSettings();
    }
}
