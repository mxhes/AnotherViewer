using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using AnotherViewer.Core;

namespace AnotherViewer.App
{
    /// <summary>Applies the Light or Dark brush dictionary (live) and keeps window title bars in step.</summary>
    public static class ThemeManager
    {
        private static ThemeChoice _mode = ThemeChoice.System;
        private static bool _hooked;

        public static bool IsDark { get; private set; }

        /// <summary>Raised after the brushes were swapped, so code-built visuals (the chart) can redraw.</summary>
        public static event EventHandler? Changed;

        public static void Apply(ThemeChoice mode)
        {
            _mode = mode;
            if (!_hooked)
            {
                _hooked = true;
                // fires for every Windows setting change (mouse, keyboard, wallpaper...): only a light/dark switch matters
                SystemEvents.UserPreferenceChanged += (_, e) =>
                {
                    if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
                        Application.Current?.Dispatcher.BeginInvoke(new Action(() => { if (_mode == ThemeChoice.System) Refresh(onlyIfChanged: true); }));
                };
            }
            Refresh(onlyIfChanged: false);
        }

        private static bool _applied;

        private static void Refresh(bool onlyIfChanged)
        {
            bool dark = ThemeChoices.IsDark(_mode, SystemIsDark());
            var app = Application.Current;
            if (app == null) return;
            if (onlyIfChanged && _applied && dark == IsDark)
                return;   // nothing to swap: skip rebuilding every grid and chart
            _applied = true;

            var uri = new Uri($"pack://application:,,,/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Absolute);
            var dictionaries = app.Resources.MergedDictionaries;
            if (dictionaries.Count > 0)
                dictionaries[0] = new ResourceDictionary { Source = uri };
            else
                dictionaries.Add(new ResourceDictionary { Source = uri });

            IsDark = dark;
            foreach (Window window in app.Windows)
                ApplyTitleBar(window);
            Changed?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>Gives a window the theme's background and text colour and a matching title bar.</summary>
        public static void Attach(Window window)
        {
            window.SetResourceReference(Control_BackgroundProperty, "WindowBrush");
            window.SetResourceReference(Control_ForegroundProperty, "TextBrush");
            window.SourceInitialized += (_, _) => ApplyTitleBar(window);
            if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
                ApplyTitleBar(window);
        }

        private static readonly DependencyProperty Control_BackgroundProperty = System.Windows.Controls.Control.BackgroundProperty;
        private static readonly DependencyProperty Control_ForegroundProperty = System.Windows.Controls.Control.ForegroundProperty;

        private static bool SystemIsDark()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
            }
            catch
            {
                return false;
            }
        }

        private static void ApplyTitleBar(Window window)
        {
            try
            {
                var handle = new WindowInteropHelper(window).Handle;
                if (handle == IntPtr.Zero) return;
                int dark = IsDark ? 1 : 0;
                DwmSetWindowAttribute(handle, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref dark, sizeof(int));
            }
            catch
            {
                // older Windows without the attribute: the title bar simply stays as it is
            }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
