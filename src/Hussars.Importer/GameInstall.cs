using System.IO;
using System.Text.RegularExpressions;

namespace Hussars.Importer
{
    /// <summary>Where an install was found.</summary>
    public enum InstallSource
    {
        Manual,
        EnvironmentVariable,
        SteamMac,
        SteamWindows,
        SteamLinux,
        Gog,
    }

    /// <summary>A Cossacks 3 install on this machine (read-only to us).</summary>
    public sealed class GameInstall
    {
        public GameInstall(string root, InstallSource source)
        {
            Root = root;
            Source = source;
        }

        public string Root { get; }
        public InstallSource Source { get; }

        public string DataDir => Path.Combine(Root, "data");
        public string ScriptsDir => Path.Combine(Root, "data", "scripts");
        public string DlcDir => Path.Combine(Root, "dlcs");

        /// <summary>
        /// False for the macOS Steam download (data only). Hussars never needs it;
        /// this is informational.
        /// </summary>
        public bool HasWindowsExecutable => File.Exists(Path.Combine(Root, "cossacks.exe"));

        /// <summary>Steam's build id for the install (from steamapps/appmanifest_333420.acf), or null.</summary>
        public string? SteamBuildId
        {
            get
            {
                // <library>/steamapps/common/Cossacks 3 -> <library>/steamapps/appmanifest_333420.acf
                var steamapps = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(Root).TrimEnd(Path.DirectorySeparatorChar)));
                if (steamapps == null) return null;
                var manifest = Path.Combine(steamapps, $"appmanifest_{InstallLocator.SteamAppId}.acf");
                if (!File.Exists(manifest)) return null;
                var m = Regex.Match(File.ReadAllText(manifest), "\"buildid\"\\s+\"(\\d+)\"");
                return m.Success ? m.Groups[1].Value : null;
            }
        }

        public override string ToString() => $"{Root} ({Source})";
    }
}
