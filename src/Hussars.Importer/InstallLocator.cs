using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Hussars.Importer
{
    /// <summary>Finds a Cossacks 3 install in the usual places.</summary>
    public static class InstallLocator
    {
        /// <summary>Environment variable that overrides the search (same as Hussars AI).</summary>
        public const string EnvironmentVariable = "COSSACKS3_PATH";

        /// <summary>Cossacks 3 on Steam.</summary>
        public const string SteamAppId = "333420";

        private const string SteamFolderName = "Cossacks 3";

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
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (steamRoot, source) in SteamRoots(home))
            {
                // the default library first, then every library listed in libraryfolders.vdf (other drives)
                var libraries = new List<string> { steamRoot };
                var vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                    libraries.AddRange(ParseLibraryFolders(File.ReadAllText(vdf)));
                foreach (var library in libraries)
                {
                    var path = Path.Combine(library, "steamapps", "common", SteamFolderName);
                    if (seen.Add(Path.GetFullPath(path)))
                        yield return (path, source);
                }
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                yield return (Path.Combine(programFilesX86, "GOG Galaxy", "Games", "Cossacks 3"), InstallSource.Gog);
                yield return (@"C:\GOG Games\Cossacks 3", InstallSource.Gog);
            }
        }

        private static IEnumerable<(string Root, InstallSource Source)> SteamRoots(string home)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                yield return (Path.Combine(home, "Library", "Application Support", "Steam"), InstallSource.SteamMac);
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                yield return (Path.Combine(programFilesX86, "Steam"), InstallSource.SteamWindows);
            }
            else
            {
                yield return (Path.Combine(home, ".local", "share", "Steam"), InstallSource.SteamLinux);
                yield return (Path.Combine(home, ".steam", "steam"), InstallSource.SteamLinux);
            }
        }

        /// <summary>Library paths from Steam's libraryfolders.vdf ("path" "D:\\SteamLibrary").</summary>
        public static List<string> ParseLibraryFolders(string vdf)
        {
            var paths = new List<string>();
            foreach (Match m in Regex.Matches(vdf, "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\""))
                paths.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
            return paths;
        }
    }
}
