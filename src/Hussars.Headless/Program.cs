using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Hussars.Importer;
using Hussars.Sim;

namespace Hussars.Headless
{
    public static class Program
    {
        private const string Usage =
            "Usage:\n" +
            "  hussars-headless info [game-folder]\n" +
            "  hussars-headless import [game-folder] [--out file.json]   build the import cache\n" +
            "  hussars-headless parity <almanac data.json> [game-folder]  compare imported units with the Cossacks 3 Almanac\n" +
            MapGenCommand.Usage + "\n" +
            BattleCommand.Usage +
            EconomyCommand.Usage +
            UpgradesCommand.Usage +
            ReferenceCommand.Usage +
            GameCommand.Usage +
            ParityRunCommand.Usage;

        public static int Main(string[] args)
        {
            var command = args.Length > 0 ? args[0] : "info";
            var rest = args.Skip(1).ToArray();
            try
            {
                switch (command)
                {
                    case "info":
                        return Info(rest.FirstOrDefault());
                    case "import":
                        return Import(rest);
                    case "parity":
                        if (rest.Length == 0) break;
                        return Parity.Run(rest[0], FindInstall(rest.Skip(1).FirstOrDefault()));
                    case "mapgen":
                        return MapGenCommand.Run(rest, FindInstall);
                    case "battle":
                        return BattleCommand.Run(rest, FindInstall);
                    case "upgrades":
                        return UpgradesCommand.Run(rest, FindInstall);
                    case "reference":
                        return ReferenceCommand.Run(rest, FindInstall);
                    case "economy":
                        return EconomyCommand.Run(rest, FindInstall);
                    case "game":
                        return GameCommand.Run(rest, FindInstall);
                    case "parity-run":
                        return ParityRunCommand.Run(rest, FindInstall);
                    case "map-stats":
                        return ParityRunCommand.MapStatsCommand(rest);
                }
            }
            catch (InstallNotFoundException)
            {
                return 1;
            }
            Console.Error.WriteLine($"Unknown or incomplete command '{string.Join(" ", args)}'.\n{Usage}");
            return 2;
        }

        private sealed class InstallNotFoundException : Exception { }

        private static GameInstall FindInstall(string? manualPath)
        {
            var install = InstallLocator.Find(manualPath);
            if (install != null) return install;
            Console.Error.WriteLine("Cossacks 3 install: NOT FOUND. Looked in:");
            foreach (var (path, source) in manualPath != null ? new[] { (manualPath, InstallSource.Manual) } : InstallLocator.Candidates())
                Console.Error.WriteLine($"  - {path} ({source})");
            Console.Error.WriteLine($"Pass a folder as an argument or set {InstallLocator.EnvironmentVariable}.");
            throw new InstallNotFoundException();
        }

        private static int Info(string? manualPath)
        {
            Console.WriteLine(EngineInfo.Title);
            Console.WriteLine($"OS:           {RuntimeInformation.OSDescription}");
            Console.WriteLine($"Architecture: {RuntimeInformation.ProcessArchitecture}");
            Console.WriteLine($".NET:         {RuntimeInformation.FrameworkDescription}");
            Console.WriteLine();

            var install = FindInstall(manualPath);
            Console.WriteLine($"Cossacks 3 install: {install}");
            Console.WriteLine($"  data:          {install.DataDir}");
            Console.WriteLine($"  Steam build:   {install.SteamBuildId ?? "unknown (not a Steam install)"}");
            Console.WriteLine($"  Windows exe:   {(install.HasWindowsExecutable ? "present" : "absent (not needed)")}");
            var cache = ImportCache.DefaultPath;
            var cached = ImportCache.ReadFingerprint(cache);
            Console.WriteLine($"  import cache:  {(cached == null ? "none" : cache)}");
            if (cached != null)
                Console.WriteLine($"                 {(cached.Sha256 == GameImporter.Fingerprint(install).Sha256 ? "up to date" : "OUT OF DATE (game files changed): run 'import'")}");
            return 0;
        }

        private static int Import(string[] args)
        {
            var outIndex = Array.IndexOf(args, "--out");
            var output = outIndex >= 0 && outIndex + 1 < args.Length ? args[outIndex + 1] : ImportCache.DefaultPath;
            var manual = args.Where((a, i) => a != "--out" && (outIndex < 0 || i != outIndex + 1)).FirstOrDefault();
            var install = FindInstall(manual);

            var sw = Stopwatch.StartNew();
            var data = GameImporter.Import(install);
            ImportCache.Write(data, output);

            var objects = data.Nations.SelectMany(n => n.Objects).ToList();
            var upgrades = data.Nations.Sum(n => ((System.Collections.IList)n.Country["upgrade"]!).Cast<object?>()
                .Count(u => u is System.Collections.Generic.Dictionary<string, object?> d && (string)d["id"]! != ""));
            Console.WriteLine($"Imported {install.Root}");
            Console.WriteLine($"  fingerprint  {data.Fingerprint.Sha256.Substring(0, 16)}… ({data.Fingerprint.FileCount} files, Steam build {data.Fingerprint.SteamBuildId ?? "?"})");
            Console.WriteLine($"  nations      {data.Nations.Count}");
            Console.WriteLine($"  units        {objects.Count(o => !o.IsBuilding)}  buildings {objects.Count(o => o.IsBuilding)}  (per nation)");
            Console.WriteLine($"  upgrades     {upgrades}");
            Console.WriteLine($"  weapons      {data.Weapons.Count}");
            Console.WriteLine($"  constants    {data.Constants.Count}");
            Console.WriteLine($"  locale       {string.Join(", ", data.Locale.Keys)}");
            Console.WriteLine($"  animations   {data.Animations.Count} tracks");
            var units = objects.Where(o => !o.IsBuilding).ToList();
            Console.WriteLine($"  unit speed   {units.Count(o => o.Motion?.WalkMoveStep > 0)} with a walk step from the .acl, {units.Count(o => o.Motion != null && !(o.Motion.WalkMoveStep > 0))} with an .acl but no moving walk loop, {units.Count(o => o.Motion == null)} without cycles (no link or no prop)");
            Console.WriteLine($"  problems     {data.Problems.Count}");
            foreach (var p in data.Problems.Take(20)) Console.WriteLine($"    {p}");
            Console.WriteLine($"Wrote {output} in {sw.Elapsed.TotalSeconds:0.0}s");
            return 0;
        }
    }
}
