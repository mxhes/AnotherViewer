using System.IO;

namespace AnotherViewer.Core
{
    internal static class WowPaths
    {
        /// <summary>
        /// For …\&lt;flavour&gt;\Interface\AddOns\TradeSkillMaster_AppHelper\AppData.lua returns the
        /// &lt;flavour&gt; directory (e.g. _retail_, _forever_), or null.
        /// </summary>
        public static DirectoryInfo? FlavourDirectory(string? appDataPath)
        {
            if (string.IsNullOrEmpty(appDataPath))
                return null;

            var dir = new FileInfo(appDataPath).Directory;
            for (int i = 0; i < 3 && dir != null; i++)   // AppHelper -> AddOns -> Interface -> <flavour>
                dir = dir.Parent;
            return dir;
        }
    }
}
