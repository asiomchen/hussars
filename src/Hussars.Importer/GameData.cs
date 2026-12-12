using System.Collections.Generic;
using Hussars.Formats;

namespace Hussars.Importer
{
    /// <summary>
    /// Everything P1 imports from the user's install. Stays on the user's machine (the import cache).
    ///
    /// Units and buildings are kept exactly as the game's setup scripts leave them: <see cref="ObjectData.Base"/>
    /// is the script's TObjBase and <see cref="ObjectData.Prop"/> its TObjProp, with the script's field names
    /// and units (times in game-seconds, distances in tiles of 53.33 px). Nations keep the script's TCountry
    /// (members, upgrades, production, prerequisites). Typed views get added as the simulation needs them.
    /// </summary>
    public sealed class GameData
    {
        /// <summary>Bump when the shape of this data changes, so old caches are rebuilt.</summary>
        public const int CurrentFormatVersion = 1;

        public int FormatVersion { get; set; } = CurrentFormatVersion;
        public GameFingerprint Fingerprint { get; set; } = new GameFingerprint();
        /// <summary>The gc_* constants of dmscript.global.</summary>
        public SortedDictionary<string, object?> Constants { get; set; } = new SortedDictionary<string, object?>();
        public List<NationData> Nations { get; set; } = new List<NationData>();
        /// <summary>The script's weapon/projectile registry (gWeapons after _weapon_Init), in id order.</summary>
        public List<Dictionary<string, object?>> Weapons { get; set; } = new List<Dictionary<string, object?>>();
        /// <summary>language folder (en, ru, ...) -> table (units, upgrades, gui, ...) -> key -> text.</summary>
        public SortedDictionary<string, Dictionary<string, Dictionary<string, string>>> Locale { get; set; } =
            new SortedDictionary<string, Dictionary<string, Dictionary<string, string>>>();
        /// <summary>.aaf file name without extension -> clips.</summary>
        public SortedDictionary<string, List<AnimationClip>> Animations { get; set; } = new SortedDictionary<string, List<AnimationClip>>();
        /// <summary>Anything the importer could not read. Empty for the game version this was built against.</summary>
        public List<string> Problems { get; set; } = new List<string>();
    }

    public sealed class GameFingerprint
    {
        /// <summary>SHA-256 over the relative path and bytes of every file the importer read.</summary>
        public string Sha256 { get; set; } = "";
        public int FileCount { get; set; }
        /// <summary>Steam build id from appmanifest_333420.acf, when installed through Steam.</summary>
        public string? SteamBuildId { get; set; }
        public string InstallRoot { get; set; } = "";
    }

    public sealed class NationData
    {
        /// <summary>Index into gCountry (0 = aus ... 23 = lit).</summary>
        public int Id { get; set; }
        public string Sid { get; set; } = "";
        /// <summary>English name from the units locale table.</summary>
        public string? Name { get; set; }
        /// <summary>The script's TCountry record after _country_Init.</summary>
        public Dictionary<string, object?> Country { get; set; } = new Dictionary<string, object?>();
        /// <summary>One entry per non-empty member, in member order.</summary>
        public List<ObjectData> Objects { get; set; } = new List<ObjectData>();
    }

    public sealed class ObjectData
    {
        /// <summary>Member index within the nation (the script's id).</summary>
        public int Id { get; set; }
        public string Sid { get; set; } = "";
        public string? Name { get; set; }
        public bool IsBuilding { get; set; }
        public Dictionary<string, object?> Base { get; set; } = new Dictionary<string, object?>();
        public Dictionary<string, object?> Prop { get; set; } = new Dictionary<string, object?>();
    }
}
