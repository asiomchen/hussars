using System.IO;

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

        public override string ToString() => $"{Root} ({Source})";
    }
}
