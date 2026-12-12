using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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

            // 2. locale (names are attached below)
            var localeDir = Path.Combine(install.DataDir, "locale");
            if (Directory.Exists(localeDir))
            {
                foreach (var dir in Directory.GetDirectories(localeDir).OrderBy(d => d, StringComparer.Ordinal))
                {
                    var tables = LocaleReader.ReadLanguage(dir, data.Problems);
                    if (tables.Count == 0) continue;
                    data.Locale[Path.GetFileName(dir)] = tables;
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

            // 4. animation tracks
            var aafDir = Path.Combine(install.DataDir, "animations", "aaf");
            if (Directory.Exists(aafDir))
            {
                foreach (var file in Directory.GetFiles(aafDir, "*.aaf").OrderBy(f => f, StringComparer.Ordinal))
                {
                    data.Animations[Path.GetFileNameWithoutExtension(file)] =
                        AafReader.Parse(GameEncoding.ReadText(file), Path.GetFileName(file), data.Problems);
                }
            }

            data.Fingerprint = Fingerprint(install);
            return data;
        }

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
