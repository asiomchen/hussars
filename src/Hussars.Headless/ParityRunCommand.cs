using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Hussars.Headless.ParityRun;
using Hussars.Importer;

namespace Hussars.Headless
{
    /// <summary>
    /// <c>hussars-headless parity-run</c>: plays our side of every scenario in <c>tests/parity/*.csv</c> and prints it against
    /// the original's numbers. (<c>parity</c> is the older almanac check of the imported units.)
    /// </summary>
    internal static class ParityRunCommand
    {
        public const string Usage =
            "  hussars-headless parity-run [--area timing|combat|naval|economy|maps] [--scenario id] [--seeds 10] [--ours] [--dir tests/parity] [--replay-dir folder] [game-folder]\n" +
            "      our side against the original's measured numbers (tests/parity/README.md); --ours also plays scenarios that have no original run yet\n" +
            "  hussars-headless map-stats file.map [--players]   the maps.csv numbers of a map saved by the original game\n";

        public static int Run(string[] args, Func<string?, GameInstall> findInstall)
        {
            string? area = null, scenario = null, dir = null, folder = null, replayDir = null;
            var seeds = 10;
            var oursOnly = false;
            for (var i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
                switch (args[i])
                {
                    case "--area": area = Next(); break;
                    case "--scenario": scenario = Next(); break;
                    case "--seeds": seeds = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--ours": oursOnly = true; break;
                    case "--dir": dir = Next(); break;
                    case "--replay-dir": replayDir = Next(); break;
                    default: folder = args[i]; break;
                }
            }
            dir ??= ParityFiles.FindDirectory() ?? throw new ArgumentException("tests/parity not found: run from the repo or pass --dir");
            var areas = area != null ? new[] { area } : ParityFiles.Areas;
            var scenarios = areas.SelectMany(a => ParityFiles.Load(dir, a)).Where(s => scenario == null || s.Id == scenario).ToList();
            if (scenarios.Count == 0) { Console.Error.WriteLine("No scenarios found."); return 2; }

            var install = findInstall(folder);
            var sw = Stopwatch.StartNew();
            var data = GameImporter.Import(install);
            if (replayDir != null) Directory.CreateDirectory(replayDir);
            var context = new ParityContext(install, data) { ReplayDirectory = replayDir };
            Console.WriteLine($"Parity: Steam build {data.Fingerprint.SteamBuildId}, fingerprint {data.Fingerprint.Sha256.Substring(0, 16)}…, {seeds} seeds per scenario, loaded in {sw.Elapsed.TotalSeconds:0.0} s");

            var failed = 0;
            foreach (var group in scenarios.GroupBy(s => s.Area))
            {
                Console.WriteLine($"\n{group.Key} ({group.Count()} scenarios, {group.Count(s => s.Runs.Count > 0)} with runs of the original)");
                var results = ParityCompare.Compare(group, context, seeds);
                Console.Write(ParityCompare.Format(results));
                failed += results.Count(r => r.Skipped == null && !r.Passed);
                if (!oursOnly) continue;
                foreach (var s in group.Where(s => s.Runs.Count == 0 && s.Kind != "manual"))
                {
                    var ours = ParityScenarios.RunOurs(context, s, seeds);
                    Console.WriteLine($"  ours  {s,-40} " + string.Join("  ", ours.Select(kv => { var sp = new Spread(kv.Value); return $"{kv.Key} {sp.Mean:0.###} (sd {sp.Sd:0.###})"; })));
                }
            }
            Console.WriteLine($"\n{failed} scenario(s) outside tolerance, {sw.Elapsed.TotalSeconds:0} s");
            return failed == 0 ? 0 : 1;
        }

        /// <summary>The numbers for a row of maps.csv from a <c>.map</c> the original saved.</summary>
        public static int MapStatsCommand(string[] args)
        {
            var file = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? throw new ArgumentException("map-stats needs a .map file");
            var bytes = File.ReadAllBytes(file);
            var terrain = Hussars.Formats.MapTerrainReader.Read(bytes, Path.GetFileName(file));
            var objects = Hussars.Formats.MapTerrainReader.ReadObjects(bytes, Path.GetFileName(file));
            var starts = MapStats.StartsFromUnits(objects);
            var stats = MapStats.Compute(terrain, objects, starts);
            Console.WriteLine($"{Path.GetFileName(file)}: {terrain.Width}x{terrain.Height} tiles, {objects.Count} objects, {starts.Count} start points (centres of each owner's units)");
            foreach (var g in objects.GroupBy(o => o.Category).OrderByDescending(g => g.Count()).Take(8))
                Console.WriteLine($"  category {g.Key,-14} {g.Count(),6}  owners {string.Join(",", g.Select(o => o.Owner).Distinct().Take(6))}");
            Console.WriteLine(string.Join(",", MapStats.Measures));
            Console.WriteLine(string.Join(",", MapStats.Measures.Select(m => stats[m].ToString("0.####", CultureInfo.InvariantCulture))));
            return 0;
        }
    }
}
