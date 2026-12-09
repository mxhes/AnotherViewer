using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Locates TSM AppData.lua files in WoW directories
    /// </summary>
    public static class PathLocator
    {
        private static readonly string[] WoWInstallations = { "_retail_", "_classic_", "_classic_era_", "_forever_" };
        private static readonly string AppHelperFolder = @"Interface\AddOns\TradeSkillMaster_AppHelper";

        /// <summary>
        /// Finds all TSM AppData.lua files in WoW directories
        /// </summary>
        /// <param name="logger">Optional logger for logging operations</param>
        /// <returns>List of paths to AppData.lua files</returns>
        public static List<string> FindAllAppDataFiles(ILogger? logger = null)
        {
            var appDataPaths = new List<string>();

            try
            {
                // Search in Program Files (x86)
                var programFilesPath = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                var wowPath = Path.Combine(programFilesPath, @"World of Warcraft");

                if (Directory.Exists(wowPath))
                {
                    // Use wildcard to find any WoW installation folders
                    var installationFolders = Directory.GetDirectories(wowPath, "*", SearchOption.TopDirectoryOnly)
                        .Where(dir => 
                        {
                            var folderName = Path.GetFileName(dir);
                            // Allow any folder name that might contain TSM data (not just the hardcoded ones)
                            return !string.IsNullOrEmpty(folderName) && 
                                   !folderName.StartsWith(".") && // Skip hidden folders
                                   Directory.Exists(Path.Combine(dir, AppHelperFolder));
                        })
                        .ToList();

                    foreach (var installation in installationFolders)
                    {
                        try
                        {
                            var appHelperPath = Path.Combine(installation, AppHelperFolder);
                            var appDataPath = Path.Combine(appHelperPath, "AppData.lua");

                            if (File.Exists(appDataPath))
                            {
                                appDataPaths.Add(appDataPath);
                                logger?.LogInformation($"Found TSM data file: {appDataPath}");
                            }
                        }
                        catch (Exception ex)
                        {
                            logger?.LogWarning($"Failed to check installation {installation}: {ex.Message}");
                            // Continue with other installations
                        }
                    }
                }
                else
                {
                    logger?.LogWarning($"WoW directory not found: {wowPath}");
                }
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Failed to locate TSM AppData files");
                throw;
            }

            return appDataPaths;
        }

        /// <summary>
        /// Finds the TSM AppData.lua file, handling cases with multiple matches
        /// </summary>
        /// <param name="logger">Optional logger for logging operations</param>
        /// <returns>Path to the AppData.lua file or null if not found</returns>
        public static string? FindAppDataFile(ILogger? logger = null)
        {
            try
            {
                var appDataPaths = FindAllAppDataFiles(logger);

                switch (appDataPaths.Count)
                {
                    case 0:
                        logger?.LogInformation("No TSM AppData.lua files found");
                        return null;
                    case 1:
                        logger?.LogInformation($"Using single TSM data file: {appDataPaths[0]}");
                        return appDataPaths[0];
                    default:
                        // For multiple matches, we'll let the user pick in the UI
                        // This is a placeholder - in a real implementation this would show a dialog
                        logger?.LogWarning($"Multiple TSM data files found. Using first: {appDataPaths[0]}");
                        return appDataPaths[0];
                }
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Failed to find AppData file");
                throw;
            }
        }

        /// <summary>
        /// Checks if a file path is a valid TSM AppData.lua file
        /// </summary>
        /// <param name="filePath">Path to check</param>
        /// <param name="logger">Optional logger for logging operations</param>
        /// <returns>True if the file appears to be a TSM AppData.lua file</returns>
        public static bool IsValidAppDataFile(string filePath, ILogger? logger = null)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                return false;

            try
            {
                var fileName = Path.GetFileName(filePath);
                if (!fileName.Equals("AppData.lua", StringComparison.OrdinalIgnoreCase))
                    return false;

                // Check that it contains TSM data structure
                var content = File.ReadAllText(filePath, System.Text.Encoding.UTF8);
                bool hasTsmStructure = content.Contains("LoadData") && 
                                       (content.Contains("AUCTIONDB_") || content.Contains("APP_INFO"));

                if (hasTsmStructure)
                {
                    logger?.LogDebug($"Valid TSM file detected: {filePath}");
                }
                else
                {
                    logger?.LogWarning($"File does not appear to be a valid TSM data file: {filePath}");
                }

                return hasTsmStructure;
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, $"Failed to validate AppData file: {filePath}");
                return false;
            }
        }
    }
}