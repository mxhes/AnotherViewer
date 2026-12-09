using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Extensions.Logging;
using AnotherViewer.Core.ViewModels;

namespace AnotherViewer.App
{
    public sealed class WpfShellActions : IShellActions
    {
        private readonly ILogger? _logger;

        public WpfShellActions(ILogger? logger = null) => _logger = logger;

        public void CopyText(string text)
        {
            try
            {
                Clipboard.SetText(text);
            }
            catch (COMException ex)
            {
                // Another program holds the clipboard open; losing one copy is not worth a crash dialog
                _logger?.LogWarning(ex, "Could not write to the clipboard");
            }
        }

        public void OpenUrl(string url)
        {
            // Only web links the app built itself are ever opened
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                return;
            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Could not open {Url}", url);
            }
        }
    }
}
