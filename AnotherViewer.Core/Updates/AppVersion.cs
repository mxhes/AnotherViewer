using System;
using System.Globalization;
using System.Reflection;

namespace AnotherViewer.Core.Updates
{
    /// <summary>
    /// A version "major.minor.patch" with an optional prerelease label ("-dev", "-beta.1"). A prerelease sorts below the
    /// same numbers without one. Local builds report 0.0.0-dev, so every release is newer than a build from source.
    /// </summary>
    public readonly record struct AppVersion(int Major, int Minor, int Patch, string? Pre) : IComparable<AppVersion>
    {
        public bool IsPrerelease => Pre != null;

        /// <summary>Parses "1.2.3", "v1.2.3", "1.2.3-beta.1" and "1.2.3+build"; build metadata after '+' is ignored.</summary>
        public static bool TryParse(string? text, out AppVersion version)
        {
            version = default;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            var s = text.Trim();
            if (s.StartsWith('v') || s.StartsWith('V'))
                s = s[1..];
            int plus = s.IndexOf('+');
            if (plus >= 0)
                s = s[..plus];
            string? pre = null;
            int dash = s.IndexOf('-');
            if (dash >= 0)
            {
                pre = s[(dash + 1)..];
                s = s[..dash];
                if (pre.Length == 0)
                    return false;
            }
            var parts = s.Split('.');
            if (parts.Length != 3
                || !TryNumber(parts[0], out int major) || !TryNumber(parts[1], out int minor) || !TryNumber(parts[2], out int patch))
                return false;
            version = new AppVersion(major, minor, patch, pre);
            return true;
        }

        private static bool TryNumber(string text, out int value) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

        /// <summary>The version this build was stamped with (see Directory.Build.props); 0.0.0-dev when unknown.</summary>
        public static AppVersion Current { get; } = ReadCurrent();

        private static AppVersion ReadCurrent()
        {
            var text = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            return TryParse(text, out var v) ? v : new AppVersion(0, 0, 0, "dev");
        }

        public bool IsNewerThan(AppVersion other) => CompareTo(other) > 0;

        public int CompareTo(AppVersion other)
        {
            int c = Major.CompareTo(other.Major);
            if (c != 0) return c;
            c = Minor.CompareTo(other.Minor);
            if (c != 0) return c;
            c = Patch.CompareTo(other.Patch);
            if (c != 0) return c;
            if (Pre == null && other.Pre == null) return 0;
            if (Pre == null) return 1;
            if (other.Pre == null) return -1;
            return string.CompareOrdinal(Pre, other.Pre);
        }

        public override string ToString() => Pre == null ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{Pre}";
    }
}
