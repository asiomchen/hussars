using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Hussars.Formats;

namespace Hussars.Importer
{
    /// <summary>A material and the texture files it names (full paths).</summary>
    public sealed class MaterialRef
    {
        public string Name { get; internal set; } = "";

        /// <summary>Struct-text key -> .dds path for every texture the material section names (in the shipped data only <c>Material.Texture.image</c>).</summary>
        public IReadOnlyDictionary<string, string> Textures { get; internal set; } = new Dictionary<string, string>();

        /// <summary>The colour texture (<c>Material.Texture.image</c>), or null.</summary>
        public string? Texture => Textures.TryGetValue("Material.Texture.image", out var t) ? t : null;

        /// <summary>Texture alpha is the player-colour mask (<c>textureformat = tfRGBA</c> on an opaque material; materials.md).</summary>
        public bool PlayerColorMask { get; internal set; }
        /// <summary>Texture alpha is opacity, cut at 0.5 (<c>bmAlphaTest50</c>: foliage).</summary>
        public bool AlphaTest { get; internal set; }
        /// <summary>Draw both faces (<c>FaceCulling = fcNoCull</c>).</summary>
        public bool DoubleSided { get; internal set; }
        /// <summary>Front emission (red, green, blue); with <see cref="EmissionOnly"/> it is the colour the texture is multiplied by.</summary>
        public float[] Emission { get; internal set; } = new float[3];
        /// <summary>Diffuse 0 and an emission (the field materials in env.mat): the sun does not light it, the texture is just multiplied by the emission.</summary>
        public bool EmissionOnly { get; internal set; }
        /// <summary>Front <c>Ambient</c> and <c>Diffuse</c> (red channel; the data keeps them grey): the original lights a surface as ambient x Ambient + sun x Diffuse x N.L. Buildings 0.157 / 0.643, units and trees 0.25 / 0.78; 1 when a material has none.</summary>
        public float Ambient { get; internal set; } = 1;
        public float Diffuse { get; internal set; } = 1;
    }

    /// <summary>One LOD of a mesh entry: LOD index and the .osm/.oss file.</summary>
    public sealed class MeshLod
    {
        public int Level { get; internal set; }
        public string File { get; internal set; } = "";
    }

    /// <summary>When the game shows a mesh of a building or ship (docs/formats/buildings.md).</summary>
    public enum MeshRole
    {
        /// <summary>Not part of the stage scheme (units, env variants, effects, anything not named by the rule).</summary>
        Other,
        /// <summary>The completed object: <c>&lt;actor&gt;.mesh</c>.</summary>
        Finished,
        /// <summary>Under construction: <c>&lt;actor&gt;1..4.mesh</c>, <see cref="MeshVisual.Stage"/> 1..4 (progress quarters).</summary>
        Construction,
        /// <summary>Destroyed: <c>&lt;actor&gt;_death1/2.mesh</c>, <see cref="MeshVisual.Stage"/> 1 (first 30 time units) then 2.</summary>
        Death,
    }

    /// <summary>One <c>ActorList.Items[i]</c> of an actor with the object's material for that slot.</summary>
    public sealed class MeshVisual
    {
        public int Index { get; internal set; }
        public string Name { get; internal set; } = "";
        public MeshRole Role { get; internal set; }

        /// <summary>1-based construction/death stage for <see cref="MeshRole.Construction"/> / <see cref="MeshRole.Death"/>, else 0.</summary>
        public int Stage { get; internal set; }
        public IReadOnlyList<MeshLod> Lods { get; internal set; } = Array.Empty<MeshLod>();

        /// <summary><c>Mesh[i].DefaultMaterialName</c> of the object, or null if unnamed or not in the library.</summary>
        public MaterialRef? Material { get; internal set; }

        /// <summary><c>Mesh[i].UseableSummerMaterials</c> / <c>UseableWinterMaterials</c> (buildings: <c>name</c> / <c>namew</c>).</summary>
        public IReadOnlyList<MaterialRef> SummerMaterials { get; internal set; } = Array.Empty<MaterialRef>();
        public IReadOnlyList<MaterialRef> WinterMaterials { get; internal set; } = Array.Empty<MaterialRef>();
    }

    /// <summary>Everything the renderer needs to find for an object: actor, animation files, meshes, materials, textures.</summary>
    public sealed class ObjectVisual
    {
        public string Sid { get; internal set; } = "";

        /// <summary>objects.lib collection name: units, buildings, misc, env.</summary>
        public string Category { get; internal set; } = "";
        public string PropFile { get; internal set; } = "";
        public string? ActorName { get; internal set; }
        /// <summary>The mesh selected by this object's actor property (used by fixed scenery variants).</summary>
        public string? DefaultMeshName { get; internal set; }
        public string? ActorFile { get; internal set; }
        public string? MaterialLibrary { get; internal set; }
        public string? AnimationsFile { get; internal set; }
        public string? TransformFramesFile { get; internal set; }
        public IReadOnlyList<MeshVisual> Meshes { get; internal set; } = Array.Empty<MeshVisual>();
        /// <summary>Objects attached by autochildrenproperty (e.g. a rider's horse), with the material the parent picks.</summary>
        public IReadOnlyList<AttachedChild> Children { get; internal set; } = Array.Empty<AttachedChild>();
    }

    public sealed class AttachedChild
    {
        /// <summary>Index of the parent's mesh the child belongs to.</summary>
        public int ParentMesh { get; internal set; }
        /// <summary>The child's object sid (its own entry in the catalog).</summary>
        public string Sid { get; internal set; } = "";
        public MaterialRef? Material { get; internal set; }
    }

    /// <summary>
    /// objects.lib -> .objects -> .prop -> actors.lib -> .actor, and materials.lib -> .mat -> .dds, per object sid
    /// (docs/formats/actor.md). Meshes are not parsed; only their files are named. All paths are real full paths.
    /// </summary>
    public static class ActorCatalog
    {
        private static readonly Regex ItemName = new Regex(@"^ActorList\.Items\[(\d+)\]\.Name$", RegexOptions.Compiled);
        private static readonly Regex ChildName = new Regex(@"^Mesh\[(\d+)\]\.Children\[(\d+)\]\.BaseName$", RegexOptions.Compiled);
        private static readonly Regex LodFile = new Regex(@"^ActorList\.Items\[(\d+)\]\.LODList\.Items\[(\d+)\]\.MeshObjects\.LoadFromFile$", RegexOptions.Compiled);

        private sealed class Actor
        {
            public string? File, Aaf, Tlf;
            public SortedDictionary<int, string> Names = new SortedDictionary<int, string>();
            public Dictionary<int, SortedDictionary<int, string>> Lods = new Dictionary<int, SortedDictionary<int, string>>();
        }

        /// <summary>
        /// Role of mesh <paramref name="meshName"/> of an object. The scripts build the mesh name from the actor name plus a stage
        /// digit or "_death" digit, so this is the same rule read backwards. Only buildings and units (ships) use it; env objects
        /// have numbered random variants (RandomMeshName) that must not be read as stages. A scaffold child (actor ending in 'a')
        /// names its meshes after the parent: <c>&lt;parent&gt;1a.mesh</c>.
        /// </summary>
        public static MeshRole ClassifyMesh(string category, string actorName, string meshName, out int stage)
        {
            stage = 0;
            var n = meshName.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase) ? meshName.Substring(0, meshName.Length - 5) : meshName;
            if (string.Equals(n, actorName, StringComparison.OrdinalIgnoreCase)) return MeshRole.Finished;
            if (category != "buildings" && category != "units") return MeshRole.Other;
            var role = Suffix(actorName, n, out stage);
            if (role == MeshRole.Other && actorName.Length > 1 && actorName.EndsWith("a", StringComparison.OrdinalIgnoreCase) && n.EndsWith("a", StringComparison.OrdinalIgnoreCase))
                role = Suffix(actorName.Substring(0, actorName.Length - 1), n.Substring(0, n.Length - 1), out stage);
            return role;

            static MeshRole Suffix(string stem, string name, out int st)
            {
                st = 0;
                if (name.Length != stem.Length + 1 && name.Length != stem.Length + 7) return string.Equals(name, stem, StringComparison.OrdinalIgnoreCase) ? MeshRole.Finished : MeshRole.Other;
                if (!name.StartsWith(stem, StringComparison.OrdinalIgnoreCase) || !char.IsDigit(name[name.Length - 1])) return MeshRole.Other;
                st = name[name.Length - 1] - '0';
                var tail = name.Substring(stem.Length, name.Length - stem.Length - 1);
                if (tail.Length == 0 && st >= 1 && st <= 4) return MeshRole.Construction;
                if (string.Equals(tail, "_death", StringComparison.OrdinalIgnoreCase) && st >= 1 && st <= 2) return MeshRole.Death;
                st = 0;
                return MeshRole.Other;
            }
        }

        public static IReadOnlyDictionary<string, ObjectVisual> Load(GameInstall install, List<string>? problems = null)
        {
            var result = new Dictionary<string, ObjectVisual>();
            var st = new StructText(install.Root, problems);

            string Full(string gamePath)
            {
                var real = st.MapPath(gamePath);
                if (real != null) return real;
                problems?.Add($"catalog: file not found: {gamePath}");
                return Path.Combine(install.Root, gamePath.Replace('\\', '/').TrimStart('.', '/'));
            }

            // actor name -> actors.lib section (first wins); material library name -> .mat file
            var actorLib = new Dictionary<string, StructSection>();
            foreach (var s in st.Sections(@".\data\actors\actors.lib"))
            {
                var n = s.Get("LODActorName");
                if (!string.IsNullOrEmpty(n) && !actorLib.ContainsKey(n!)) actorLib[n!] = s;
            }
            var matFiles = new Dictionary<string, string>();
            foreach (var s in st.Sections(@".\data\materials\materials.lib"))
                if (s.Get("MaterialLibraryInterfaceName") is string n && s.Get("MaterialLibraryInterfaceFileName") is string f) matFiles[n] = f;

            var materials = new Dictionary<string, Dictionary<string, MaterialRef>>();
            var looseTextures = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            string? LooseTexture(string name)
            {
                if (looseTextures.TryGetValue(name, out var cached)) return cached;
                string? found = null;
                var root = Path.Combine(install.Root, "data", "materials");
                if (Directory.Exists(root))
                    foreach (var file in Directory.EnumerateFiles(root, "*.dds", SearchOption.AllDirectories))
                        if (string.Equals(Path.GetFileNameWithoutExtension(file), name, StringComparison.OrdinalIgnoreCase)) { found = file; break; }
                looseTextures[name] = found;
                return found;
            }
            MaterialRef? FindMaterial(string lib, string name)
            {
                if (!materials.TryGetValue(lib, out var table))
                {
                    table = new Dictionary<string, MaterialRef>();
                    materials[lib] = table;
                    if (matFiles.TryGetValue(lib, out var file))
                        foreach (var s in st.Sections(file))
                        {
                            var tex = new Dictionary<string, string>();
                            foreach (var k in s.Keys)
                                if (s.Get(k)!.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) tex[k] = Full(s.Get(k)!);
                            // Contains, not equals: the data has one 'w bmAlphaTest50' typo.
                            var blending = s.Get("Material.BlendingMode") ?? "";
                            var alphaTest = blending.Contains("bmAlphaTest");
                            float Prop(string key, float fallback = 0) => float.TryParse(s.Get("Material.FrontProperties." + key), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
                            var emission = new[] { Prop("Emission.Red"), Prop("Emission.Green"), Prop("Emission.Blue") };
                            table[s.Get("Material.Name") ?? ""] = new MaterialRef // last wins, like structtext.py
                            {
                                Name = s.Get("Material.Name") ?? "",
                                Textures = tex,
                                AlphaTest = alphaTest,
                                PlayerColorMask = !alphaTest && blending.Contains("bmOpaque") && s.Get("Material.Texture.textureformat") == "tfRGBA",
                                DoubleSided = s.Get("Material.FaceCulling") == "fcNoCull",
                                Emission = emission,
                                Ambient = Prop("Ambient.Red", 1),
                                Diffuse = Prop("Diffuse.Red", 1),
                                // only a written Diffuse.Red = 0 counts: a material without one inherits refbase's 0.78
                                EmissionOnly = s.Get("Material.FrontProperties.Diffuse.Red") != null && Prop("Diffuse.Red") <= 0 && emission.Any(e => e > 0),
                            };
                        }
                    else problems?.Add($"catalog: no material library '{lib}'");
                }
                if (table.TryGetValue(name, out var m)) return m;
                // The shipped gate prop names material eursga, which buildings.mat does not define, while eursga.dds exists; use that texture.
                var loose = string.IsNullOrEmpty(name) ? null : LooseTexture(name);
                if (loose == null) return null;
                return table[name] = new MaterialRef
                {
                    Name = name,
                    Textures = new Dictionary<string, string> { ["Material.Texture.image"] = loose },
                };
            }

            var actors = new Dictionary<string, Actor>();
            Actor LoadActor(string name, string gamePath)
            {
                if (actors.TryGetValue(name, out var a)) return a;
                a = new Actor { File = Full(gamePath) };
                actors[name] = a;
                var secs = st.Sections(gamePath);
                if (secs.Count == 0) return a;
                var sec = secs[0];
                if (!string.IsNullOrEmpty(sec.Get("Animations.LoadFromFile"))) a.Aaf = Full(sec.Get("Animations.LoadFromFile")!);
                if (!string.IsNullOrEmpty(sec.Get("TransformationFrameList.LoadFromFile"))) a.Tlf = Full(sec.Get("TransformationFrameList.LoadFromFile")!);
                foreach (var k in sec.Keys)
                {
                    var m = ItemName.Match(k);
                    if (m.Success) { a.Names[int.Parse(m.Groups[1].Value)] = sec.Get(k)!; continue; }
                    m = LodFile.Match(k);
                    if (!m.Success || string.IsNullOrEmpty(sec.Get(k))) continue;
                    var item = int.Parse(m.Groups[1].Value);
                    if (!a.Lods.TryGetValue(item, out var lods)) a.Lods[item] = lods = new SortedDictionary<int, string>();
                    lods[int.Parse(m.Groups[2].Value)] = Full(sec.Get(k)!);
                }
                return a;
            }

            var customNames = new List<(string Name, ObjectVisual Visual)>();
            foreach (var coll in st.Sections(@".\data\objects\objects.lib"))
            {
                var category = coll.Get("Name") ?? "";
                var list = coll.Get("ObjectCollection.LoadFromFile");
                if (string.IsNullOrEmpty(list)) continue; // "progress" has none
                foreach (var objects in st.Sections(list!))
                    foreach (var key in objects.Keys)
                    {
                        if (!key.EndsWith(".PropertiesFileName", StringComparison.Ordinal) || string.IsNullOrEmpty(objects.Get(key))) continue;
                        var propGame = objects.Get(key)!;
                        var sid = Path.GetFileNameWithoutExtension(propGame.Replace('\\', '/'));
                        if (result.ContainsKey(sid)) { problems?.Add($"catalog: duplicate object sid '{sid}' ({propGame})"); continue; }
                        var visual = BuildObject(sid, category, propGame);
                        result[sid] = visual;
                        var customName = st.Sections(propGame).FirstOrDefault(s => s.Name == "mainproperty")?.Get("CustomName");
                        if (!string.IsNullOrEmpty(customName)) customNames.Add((customName!, visual));
                    }
            }
            // Maps use CustomName. Apply these after file stems because an unsuffixed
            // random actor and a numbered fixed variant can otherwise have the same key.
            foreach (var (name, visual) in customNames) result[name] = visual;
            return result;

            ObjectVisual BuildObject(string sid, string category, string propGame)
            {
                var v = new ObjectVisual { Sid = sid, Category = category, PropFile = Full(propGame) };
                StructSection? actorProp = null, materialProp = null, childrenProp = null;
                foreach (var s in st.Sections(propGame)) // same name twice: last wins, like structtext.py
                {
                    if (s.Name == "actorproperty") actorProp = s;
                    else if (s.Name == "materialproperty") materialProp = s;
                    else if (s.Name == "autochildrenproperty") childrenProp = s;
                }
                var actorName = actorProp?.Get("LODActorName");
                v.DefaultMeshName = actorProp?.Get("DefaultMeshName");
                if (string.IsNullOrEmpty(actorName)) return v;
                v.ActorName = actorName;
                if (!actorLib.TryGetValue(actorName!, out var lib))
                {
                    problems?.Add($"catalog: {sid}: actor '{actorName}' not in actors.lib");
                    return v;
                }
                var file = lib.Get("LODActorFileName");
                var matLib = lib.Get("MaterialLibraryInterfaceName") ?? "";
                if (string.IsNullOrEmpty(file))
                {
                    problems?.Add($"catalog: {sid}: actor '{actorName}' has no file");
                    return v;
                }
                var actor = LoadActor(actorName!, file!);
                v.ActorFile = actor.File;
                v.MaterialLibrary = matLib;
                v.AnimationsFile = actor.Aaf;
                v.TransformFramesFile = actor.Tlf;

                MaterialRef? Material(string? name)
                {
                    if (string.IsNullOrEmpty(name)) return null;
                    var m = FindMaterial(matLib, name!);
                    if (m == null) problems?.Add($"catalog: {sid}: material '{name}' not in library '{matLib}'");
                    return m;
                }
                List<MaterialRef> Season(int i, string kind)
                {
                    var found = new List<MaterialRef>();
                    for (var n = 0; materialProp != null && materialProp.Contains($"Mesh[{i}].{kind}[{n}]"); n++)
                        if (Material(materialProp.Get($"Mesh[{i}].{kind}[{n}]")) is MaterialRef m) found.Add(m);
                    return found;
                }

                var meshes = new List<MeshVisual>();
                foreach (var kv in actor.Names)
                {
                    var lods = new List<MeshLod>();
                    if (actor.Lods.TryGetValue(kv.Key, out var files))
                        foreach (var l in files) lods.Add(new MeshLod { Level = l.Key, File = l.Value });
                    var role = ClassifyMesh(category, actorName!, kv.Value, out var stage);
                    meshes.Add(new MeshVisual
                    {
                        Index = kv.Key,
                        Name = kv.Value,
                        Role = role,
                        Stage = stage,
                        Lods = lods,
                        Material = Material(materialProp?.Get($"Mesh[{kv.Key}].DefaultMaterialName")),
                        SummerMaterials = Season(kv.Key, "UseableSummerMaterials"),
                        WinterMaterials = Season(kv.Key, "UseableWinterMaterials"),
                    });
                }
                v.Meshes = meshes;

                var children = new List<AttachedChild>();
                if (childrenProp != null && !string.Equals(childrenProp.Get("Enabled"), "False", StringComparison.OrdinalIgnoreCase))
                    foreach (var k in childrenProp.Keys)
                    {
                        var m = ChildName.Match(k);
                        if (!m.Success || string.IsNullOrEmpty(childrenProp.Get(k))) continue;
                        var prefix = k.Substring(0, k.Length - "BaseName".Length);
                        children.Add(new AttachedChild
                        {
                            ParentMesh = int.Parse(m.Groups[1].Value),
                            Sid = childrenProp.Get(k)!,
                            Material = Material(childrenProp.Get(prefix + "DefaultMaterialName")),
                        });
                    }
                v.Children = children;
                return v;
            }
        }
    }
}
