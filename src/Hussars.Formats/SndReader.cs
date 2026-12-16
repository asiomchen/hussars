using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Hussars.Formats
{
    /// <summary>One clip of a <c>data/sounds/&lt;lib&gt;/&lt;lib&gt;.snd</c> library (docs/formats/sound.md).</summary>
    public sealed class SoundClip
    {
        public string Name { get; internal set; } = "";
        /// <summary>The game path as written in the .snd (<c>.\data\sounds\...\x.ogg</c>).</summary>
        public string Path { get; internal set; } = "";
        /// <summary>The resolved file on disk, or null when the install does not ship it.</summary>
        public string? File { get; internal set; }
        /// <summary><c>DefVolume</c>: 1 is full volume, some interface clips 0.3.</summary>
        public float Volume { get; internal set; } = 1;
        /// <summary><c>DefPriority</c>: units default 100 (weapons 1000), interface 10000, ambient 90000, music 100000.</summary>
        public int Priority { get; internal set; } = 1000;
        /// <summary><c>VolumeGroup</c>: svgSFX, svgInterface, svgMusic or svgAmbient.</summary>
        public string VolumeGroup { get; internal set; } = "";
    }

    /// <summary>One <c>.snd</c> index: its clips by name.</summary>
    public sealed class SoundLibrary
    {
        private readonly List<SoundClip> _clips = new List<SoundClip>();
        private readonly Dictionary<string, SoundClip> _byName = new Dictionary<string, SoundClip>(StringComparer.OrdinalIgnoreCase);

        public string Name { get; internal set; } = "";
        public string GamePath { get; internal set; } = "";
        /// <summary>Resolved .snd file, or "" when missing.</summary>
        public string File { get; internal set; } = "";
        public IReadOnlyList<SoundClip> Clips => _clips;

        public bool TryGet(string name, out SoundClip clip)
        {
            if (_byName.TryGetValue(name, out var found)) { clip = found; return true; }
            clip = null!;
            return false;
        }

        internal void Add(SoundClip clip)
        {
            _clips.Add(clip);
            _byName[clip.Name] = clip;
        }
    }

    /// <summary>
    /// Reads the sound libraries (<c>data/sounds/{units,interface,ambient}/*.snd</c>). They are struct-text files
    /// (docs/formats/structtext.md): a base section with the defaults, then one <c>{refkey=...}</c> section per clip.
    /// See docs/formats/sound.md.
    /// </summary>
    public static class SndReader
    {
        /// <summary>Reads one .snd given by game path (e.g. <c>.\data\sounds\units\units.snd</c>).</summary>
        public static SoundLibrary Read(string root, string gamePath, List<string>? problems = null) =>
            Parse(new StructText(root, problems), gamePath, problems);

        /// <summary>Reads every <c>.snd</c> under <c>data/sounds</c>, sorted by path.</summary>
        public static IReadOnlyList<SoundLibrary> ReadAll(string root, List<string>? problems = null)
        {
            var result = new List<SoundLibrary>();
            var dir = Path.Combine(root, "data", "sounds");
            if (!Directory.Exists(dir)) return result;
            var files = Directory.GetFiles(dir, "*.snd", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var st = new StructText(root, problems);
            foreach (var file in files)
            {
                var full = Path.GetFullPath(file);
                if (!full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                var gamePath = @".\" + full.Substring(rootFull.Length + 1).Replace(Path.DirectorySeparatorChar, '\\');
                result.Add(Parse(st, gamePath, problems));
            }
            return result;
        }

        private static SoundLibrary Parse(StructText st, string gamePath, List<string>? problems)
        {
            var lib = new SoundLibrary
            {
                Name = Path.GetFileNameWithoutExtension(gamePath.Replace('\\', '/')),
                GamePath = gamePath,
                File = st.MapPath(gamePath) ?? "",
            };
            foreach (var sec in st.Sections(gamePath))
            {
                var name = sec.Get("Name")?.Trim() ?? "";
                if (name.Length == 0) continue;   // the base section holds the defaults
                var path = sec.Get("Path")?.Trim() ?? "";
                if (path.Length == 0) { problems?.Add($"sound: {lib.Name}/{name}: empty Path"); continue; }
                if (lib.TryGet(name, out _)) { problems?.Add($"sound: {lib.Name}: duplicate clip '{name}'"); continue; }
                var file = st.MapPath(path);
                if (file == null) problems?.Add($"sound: {lib.Name}/{name}: file not found: {path}");
                lib.Add(new SoundClip
                {
                    Name = name,
                    Path = path,
                    File = file,
                    Volume = Float(sec.Get("DefVolume"), 1f),
                    Priority = Int(sec.Get("DefPriority"), 1000),
                    VolumeGroup = sec.Get("VolumeGroup")?.Trim() ?? "",
                });
            }
            return lib;
        }

        private static float Float(string? text, float fallback) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

        private static int Int(string? text, int fallback) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;
    }
}
