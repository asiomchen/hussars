using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace Hussars.Importer
{
    /// <summary>Finds a Cossacks 3 install in the usual places.</summary>
    public static class InstallLocator
    {
        /// <summary>Environment variable that overrides the search (same as Hussars AI).</summary>
        public const string EnvironmentVariable = "COSSACKS3_PATH";

        /// <summary>Files that must exist for a folder to count as an install.</summary>
        private static readonly string[] MarkerFiles =
        {
            Path.Combine("data", "scripts", "dmscript.global"),
        };

        /// <summary>True if <paramref name="root"/> looks like a Cossacks 3 install.</summary>
        public static bool IsValidInstall(string? root)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                return false;

            foreach (var marker in MarkerFiles)
            {
                if (!File.Exists(Path.Combine(root, marker)))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Returns the first valid install: the manual path if given, then the
        /// environment variable, then the default Steam and GOG locations for this OS.
        /// Returns null if none is found.
        /// </summary>
        public static GameInstall? Find(string? manualPath = null)
        {
            if (!string.IsNullOrWhiteSpace(manualPath))
                return IsValidInstall(manualPath) ? new GameInstall(manualPath!, InstallSource.Manual) : null;

            foreach (var (path, source) in Candidates())
            {
                if (IsValidInstall(path))
                    return new GameInstall(path, source);
            }
            return null;
        }

        /// <summary>Every place we look, in order (useful for error messages).</summary>
        public static IEnumerable<(string Path, InstallSource Source)> Candidates()
        {
            var fromEnv = Environment.GetEnvironmentVariable(EnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(fromEnv))
                yield return (fromEnv!, InstallSource.EnvironmentVariable);

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                yield return (Path.Combine(home, "Library", "Application Support", "Steam",
                    "steamapps", "common", "Cossacks 3"), InstallSource.SteamMac);
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                yield return (Path.Combine(programFilesX86, "Steam", "steamapps", "common", "Cossacks 3"),
                    InstallSource.SteamWindows);
                yield return (Path.Combine(programFilesX86, "GOG Galaxy", "Games", "Cossacks 3"),
                    InstallSource.Gog);
                yield return (@"C:\GOG Games\Cossacks 3", InstallSource.Gog);
            }
            else
            {
                yield return (Path.Combine(home, ".local", "share", "Steam", "steamapps", "common", "Cossacks 3"),
                    InstallSource.SteamLinux);
                yield return (Path.Combine(home, ".steam", "steam", "steamapps", "common", "Cossacks 3"),
                    InstallSource.SteamLinux);
            }

            // TODO (P1): read Steam's libraryfolders.vdf for installs on other drives.
        }
    }
}
