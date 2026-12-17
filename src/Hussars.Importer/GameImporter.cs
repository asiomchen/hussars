using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Hussars.Formats;
using Hussars.Formats.Script;

namespace Hussars.Importer
{
    /// <summary>
    /// Builds <see cref="GameData"/> from an install: runs the original setup scripts
    /// (_country_InitAll, then _unit_InitBase for every nation member), reads locale tables and
    /// animation tracks. Read-only on the install.
    /// </summary>
    public static class GameImporter
    {
        public static GameData Import(GameInstall install)
        {
            var data = new GameData();

            // 1. scripts
            var project = ScriptProject.Load(install.ScriptsDir);
            data.Problems.AddRange(project.Problems);
            var vm = project.Interpreter;

            foreach (var kv in vm.Constants())
                if (kv.Key.StartsWith("gc_", StringComparison.Ordinal) && !(kv.Value is RecordValue) && !(kv.Value is ArrayValue))
                    data.Constants[kv.Key] = kv.Value;

            vm.Call("_country_InitAll");
            var countries = (ArrayValue)vm.Global("gCountry")!;

            // projectile/weapon registry (gWeapons): units refer to it by weaponsid
            vm.Call("_weapon_Init");
            foreach (var w in ((ArrayValue)vm.Global("gWeapons")!).Items())
                if (w is RecordValue weapon && ((string)weapon["sid"]!).Length > 0)
                    data.Weapons.Add(ScriptExport.ToPlain(weapon));

            // 2. locale (names are attached below); languages parse in parallel, problems merged in directory order
            var localeDir = Path.Combine(install.DataDir, "locale");
            if (Directory.Exists(localeDir))
            {
                var dirs = Directory.GetDirectories(localeDir).OrderBy(d => d, StringComparer.Ordinal).ToArray();
                var tablesByDir = new Dictionary<string, Dictionary<string, string>>[dirs.Length];
                var problemsByDir = new List<string>[dirs.Length];
                Parallel.For(0, dirs.Length, i =>
                {
                    problemsByDir[i] = new List<string>();
                    tablesByDir[i] = LocaleReader.ReadLanguage(dirs[i], problemsByDir[i]);
                });
                for (var i = 0; i < dirs.Length; i++)
                {
                    data.Problems.AddRange(problemsByDir[i]);
                    if (tablesByDir[i].Count == 0) continue;
                    data.Locale[Path.GetFileName(dirs[i])] = tablesByDir[i];
                }
            }
            string? EnglishUnitName(string sid) =>
                data.Locale.TryGetValue("en", out var en) && en.TryGetValue("units", out var units) && units.TryGetValue(sid, out var name)
                    ? name : null;

            // 3. nations and their units/buildings
            for (var cid = 0; cid < countries.Length; cid++)
            {
                var country = (RecordValue)countries[cid]!;
                var sid = (string)country["sid"]!;
                if (sid.Length == 0) continue;
                var nation = new NationData
                {
                    Id = cid,
                    Sid = sid,
                    Name = EnglishUnitName(sid),
                    Country = ScriptExport.ToPlain(country),
                };
                var members = (ArrayValue)country["members"]!;
                for (var id = 0; id < members.Length; id++)
                {
                    var member = (string)members[id]!;
                    if (member.Length == 0 || member == "null") continue;
                    var objBase = vm.New("TObjBase");
                    var objProp = vm.New("TObjProp");
                    try
                    {
                        vm.Call("_unit_InitBase", Interpreter.Ref(objBase), Interpreter.Ref(objProp), (long)cid, (long)id);
                    }
                    catch (ScriptException e)
                    {
                        data.Problems.Add($"{sid}/{member}: {e.Message}");
                        continue;
                    }
                    nation.Objects.Add(new ObjectData
                    {
                        Id = id,
                        Sid = member,
                        Name = EnglishUnitName(member),
                        IsBuilding = (bool)objProp["bbuilding"]!,
                        Base = ScriptExport.ToPlain(objBase),
                        Prop = ScriptExport.ToPlain(objProp),
                    });
                }
                data.Nations.Add(nation);
            }
            data.Problems.AddRange(vm.Log.Where(l => l.StartsWith("error:", StringComparison.Ordinal)).Distinct());

            // 4. animation tracks (parsed in parallel, stored and merged in file order)
            var aafDir = Path.Combine(install.DataDir, "animations", "aaf");
            if (Directory.Exists(aafDir))
            {
                var files = Directory.GetFiles(aafDir, "*.aaf").OrderBy(f => f, StringComparer.Ordinal).ToArray();
                var clips = new List<AnimationClip>[files.Length];
                var problems = new List<string>[files.Length];
                Parallel.For(0, files.Length, i =>
                {
                    problems[i] = new List<string>();
                    clips[i] = AafReader.Parse(GameEncoding.ReadText(files[i]), Path.GetFileName(files[i]), problems[i]);
                });
                for (var i = 0; i < files.Length; i++)
                {
                    data.Animations[Path.GetFileNameWithoutExtension(files[i])] = clips[i];
                    data.Problems.AddRange(problems[i]);
                }
            }

            // 5. animation cycles and unit speed
            ImportMotion(install, data);

            data.Fingerprint = Fingerprint(install);
            return data;
        }

        /// <summary>
        /// objects.lib -> .objects -> .prop (frameanimationproperty.FrameAnimationCyclesLibName) -> acl*.lib -> .acl,
        /// and the walk loop's move step per unit object (docs/formats/acl.md).
        /// </summary>
        private static void ImportMotion(GameInstall install, GameData data)
        {
            var st = new StructText(install.Root); // dangling refs in shipped props are known; not import problems
            if (st.MapPath(ObjectsLib) == null) return;

            var propOf = new Dictionary<string, string>(); // sid -> prop game path
            foreach (var coll in st.Sections(ObjectsLib))
            {
                var list = coll.Get("ObjectCollection.LoadFromFile");
                if (string.IsNullOrEmpty(list) || st.MapPath(list!) == null) continue;
                foreach (var objects in st.Sections(list!))
                    foreach (var key in objects.Keys)
                        if (key.EndsWith(".PropertiesFileName", StringComparison.Ordinal) && !string.IsNullOrEmpty(objects.Get(key)))
                            propOf.TryAdd(Path.GetFileNameWithoutExtension(objects.Get(key)!.Replace('\\', '/')), objects.Get(key)!);
            }

            var aclDir = Path.Combine(install.DataDir, "animations", "acl");
            var libFiles = new Dictionary<string, string>(); // lib name -> .acl game path; acl.lib first, DLC libs re-list the same names
            if (Directory.Exists(aclDir))
                foreach (var lib in Directory.GetFiles(aclDir, "*.lib").OrderBy(f => f, StringComparer.Ordinal))
                    foreach (var s in st.Sections(@".\data\animations\acl\" + Path.GetFileName(lib)))
                        if (s.Get("Name") is string n && s.Get("FileName") is string f) libFiles.TryAdd(n, f);

            foreach (var obj in data.Nations.SelectMany(n => n.Objects).Where(o => !o.IsBuilding))
            {
                if (!propOf.TryGetValue(obj.Sid, out var propGame)) continue;
                StructSection? anim = null, move = null;
                foreach (var s in st.Sections(propGame))
                {
                    if (s.Name == "frameanimationproperty") anim = s;
                    else if (s.Name == "moveproperty") move = s;
                }
                var lib = anim?.Get("FrameAnimationCyclesLibName");
                if (string.IsNullOrEmpty(lib) || !libFiles.TryGetValue(lib!, out var aclGame)) continue;
                var file = Path.GetFileNameWithoutExtension(aclGame.Replace('\\', '/'));
                if (!data.Cycles.TryGetValue(file, out var cycles))
                {
                    if (st.MapPath(aclGame) == null) { data.Problems.Add($"acl: {obj.Sid}: file not found: {aclGame}"); continue; }
                    data.Cycles[file] = cycles = AclReader.Read(st, aclGame);
                }
                var walk = AclReader.WalkLoop(cycles);
                var interval = double.TryParse(move?.Get("MoveStepInterval"), NumberStyles.Float, CultureInfo.InvariantCulture, out var iv) && iv > 0 ? iv : DefaultMoveStepIntervalMs;
                var step = walk?.MoveStep ?? 0;
                obj.Motion = new MotionData
                {
                    AclLib = lib!,
                    AclFile = file,
                    WalkClip = walk?.Items.FirstOrDefault(i => i.Action == "actAnimation")?.AnimationName,
                    WalkMoveStep = step,
                    MoveStepIntervalMs = interval,
                    WalkUnitsPerSecond = step * 1000 / interval,
                };
            }
        }

        private const string ObjectsLib = @".\data\objects\objects.lib";
        private const double DefaultMoveStepIntervalMs = 25; // refunit.prop

        /// <summary>
        /// Hash of every file the importer reads, without running anything: a cheap check for
        /// "has the game changed since the cache was built".
        /// </summary>
        public static GameFingerprint Fingerprint(GameInstall install)
        {
            var files = new List<string>
            {
                Path.Combine(install.ScriptsDir, "dmscript.global"),
                Path.Combine(install.ScriptsDir, "dmscript.source"),
            };
            files.AddRange(ScriptProject.SourceFiles(install.ScriptsDir));
            var localeDir = Path.Combine(install.DataDir, "locale");
            if (Directory.Exists(localeDir))
                foreach (var dir in Directory.GetDirectories(localeDir))
                    if (File.Exists(Path.Combine(dir, "table.lib")))
                    {
                        files.Add(Path.Combine(dir, "table.lib"));
                        files.AddRange(Directory.GetFiles(dir, "*.txt"));
                    }
            var aafDir = Path.Combine(install.DataDir, "animations", "aaf");
            if (Directory.Exists(aafDir)) files.AddRange(Directory.GetFiles(aafDir, "*.aaf"));
            var aclDir = Path.Combine(install.DataDir, "animations", "acl");
            if (Directory.Exists(aclDir)) files.AddRange(Directory.GetFiles(aclDir).Where(f => f.EndsWith(".acl") || f.EndsWith(".lib")));
            var refDir = Path.Combine(install.DataDir, "animations", "ref");
            if (Directory.Exists(refDir)) files.AddRange(Directory.GetFiles(refDir, "*.acl"));
            var objectsDir = Path.Combine(install.DataDir, "objects");
            if (Directory.Exists(objectsDir))
                files.AddRange(Directory.GetFiles(objectsDir, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".lib") || f.EndsWith(".objects") || f.EndsWith(".prop")));
            return Fingerprint(install, files);
        }

        private static GameFingerprint Fingerprint(GameInstall install, List<string> files)
        {
            var root = Path.GetFullPath(install.Root);
            var ordered = files.Select(Path.GetFullPath).Distinct()
                .Select(f => (full: f, rel: f.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar).Replace('\\', '/')))
                .OrderBy(f => f.rel, StringComparer.Ordinal)
                .ToList();
            using var sha = SHA256.Create();
            foreach (var (full, rel) in ordered)
            {
                var name = Encoding.UTF8.GetBytes(rel + "\n");
                sha.TransformBlock(name, 0, name.Length, null, 0);
                var bytes = File.ReadAllBytes(full);
                sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return new GameFingerprint
            {
                Sha256 = BitConverter.ToString(sha.Hash!).Replace("-", "").ToLowerInvariant(),
                FileCount = ordered.Count,
                SteamBuildId = install.SteamBuildId,
                InstallRoot = install.Root,
            };
        }
    }
}
