using System;

namespace AnotherViewer.Core
{
    public enum ThemeChoice { System, Light, Dark }

    public static class ThemeChoices
    {
        /// <summary>Forgiving: anything unknown or empty means "follow Windows".</summary>
        public static ThemeChoice Parse(string? text) =>
            Enum.TryParse<ThemeChoice>(text?.Trim(), ignoreCase: true, out var mode) && Enum.IsDefined(mode) ? mode : ThemeChoice.System;

        public static bool IsDark(ThemeChoice mode, bool systemIsDark) => mode switch
        {
            ThemeChoice.Dark => true,
            ThemeChoice.Light => false,
            _ => systemIsDark
        };
    }
}
