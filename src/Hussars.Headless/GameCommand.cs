using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Sim.MapGen;
using Hussars.Skirmish;

namespace Hussars.Headless
{
    /// <summary>
    /// <c>hussars-headless game</c>: a whole game without a screen. It generates a random map, gives each player the
    /// script start (18 peasants, 1000 of each resource), lets a placeholder bot play each one, and prints the state
    /// every 5 minutes and a checksum at the end.
    /// </summary>
    internal static class GameCommand
    {
        public const string Usage =
            "  hussars-headless game [--seed 42] [--map islands] [--size 0-3] [--ai 2] [--nation eng] [--nations eng,rus] [--teams 1,1,2,2]\n" +
            "      [--minutes 30] [--season summer|winter|desert] [--peace mins] [--limit 500-8000] [--speed 0-2] [--capture 0-3]\n" +
            "      [--cannons 0-2] [--nearby] [--desert] [game-folder]\n";

        public static int Run(string[] args, Func<string?, GameInstall> findInstall)
        {
            int seed = 42, players = 2, size = 0;
            string terrain = "Land", nation = "eng";
            float minutes = 30;
            bool desert = false, winter = false, nearby = false;
            int peace = 0, unitLimit = 0, speed = 1, capture = 0, cannons = 0;
            string? nationsArg = null, teamsArg = null, folder = null;
            for (var i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
                switch (args[i])
                {
                    case "--seed": seed = int.Parse(Next()); break;
                    case "--map": terrain = Next(); break;
                    case "--size": size = int.Parse(Next()); break;
                    case "--ai": players = int.Parse(Next()); break;
                    case "--nation": nation = Next(); break;
                    case "--nations": nationsArg = Next(); break;
                    case "--teams": teamsArg = Next(); break;
                    case "--minutes": minutes = float.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                    case "--peace": peace = int.Parse(Next()); break;
                    case "--limit": unitLimit = int.Parse(Next()); break;
                    case "--speed": speed = int.Parse(Next()); break;
                    case "--capture": capture = int.Parse(Next()); break;
                    case "--cannons": cannons = int.Parse(Next()); break;
                    case "--nearby": nearby = true; break;
                    case "--desert": desert = true; winter = false; break;
                    case "--season":
                        switch (Next().ToLowerInvariant())
                        {
                            case "summer": desert = false; winter = false; break;
                            case "winter": desert = false; winter = true; break;
                            case "desert": desert = true; winter = false; break;
                            default: throw new ArgumentException("--season must be summer, winter or desert");
                        }
                        break;
                    default: folder = args[i]; break;
                }
            }
            if (unitLimit != 0 && (unitLimit < 500 || unitLimit > 8000)) throw new ArgumentException("--limit must be 500..8000");
            if (speed < 0 || speed > 2) throw new ArgumentException("--speed must be 0, 1 or 2");
            if (capture < 0 || capture > 3) throw new ArgumentException("--capture must be 0..3");
            if (cannons < 0 || cannons > 2) throw new ArgumentException("--cannons must be 0..2");

            var teams = new int[players];
            if (teamsArg != null)
            {
                var tokens = teamsArg.Split(',');
                if (tokens.Length != players) throw new ArgumentException($"--teams has {tokens.Length} entries for {players} players");
                for (var p = 0; p < players; p++)
                {
                    var t = tokens[p].Trim();
                    teams[p] = t == "-" ? 0 : int.Parse(t);
                    if (teams[p] < 0 || teams[p] > 4) throw new ArgumentException("--teams entries must be 0, -, or 1..4");
                }
            }
            var resolvedTeams = new int[players];
            for (var p = 0; p < players; p++) resolvedTeams[p] = teams[p] > 0 ? teams[p] : 1000 + p;   // unique pseudo-team for FFA

            var nationTokens = nationsArg != null ? nationsArg.Split(',').Select(x => x.Trim()).ToArray() : Enumerable.Repeat(nation, players).ToArray();
            if (nationTokens.Length != players) throw new ArgumentException($"--nations has {nationTokens.Length} entries for {players} players");

            var sw = Stopwatch.StartNew();
            var install = findInstall(folder);
            var data = GameImporter.Import(install);
            var playable = SkirmishOptions.PlayableNations(data);
            var nationRng = SimRandom.ForChoices(seed);
            var nations = new string[players];
            for (var p = 0; p < players; p++)
            {
                var sid = nationTokens[p];
                if (string.IsNullOrEmpty(sid) || sid.Equals(SkirmishOptions.RandomNation, StringComparison.OrdinalIgnoreCase))
                {
                    if (playable.Count > 0) sid = playable[Math.Min(playable.Count - 1, (int)Math.Floor(nationRng.Next() * playable.Count))].Sid;
                    else sid = nation;
                }
                if (!playable.Any(x => x.Sid == sid)) throw new ArgumentException($"no playable nation '{sid}' (playable: {string.Join(",", playable.Select(x => x.Sid))})");
                nations[p] = sid;
            }
            var catalogs = nations.Select(x => new TypeCatalog(data, x, Path.Combine(install.DataDir, "objects"))).ToArray();
            var peasants = catalogs.Select(c => c.First(o => !o.IsBuilding && TypeCatalog.UsageOf(o) == UnitType.UsagePeasant)).ToArray();

            var named = Array.FindIndex(GeneratorData.TerrainTypeNames, x => x.Equals(terrain, StringComparison.OrdinalIgnoreCase));
            var settings = new MapGenSettings
            {
                Seed = seed, Players = players, MapSize = size, Desert = desert, Winter = winter, TerrainType = named >= 0 ? named : int.Parse(terrain),
                PeasantTypes = peasants.Select(p => (string?)p.Sid).ToList(), AlliesNearby = nearby, Teams = resolvedTeams,
            };
            var map = MapGenerator.Generate(GeneratorData.Load(install.Root), settings);
            var world = new World(seed, PathGrid.FromCollision(map.Terrain.Width, map.Terrain.Height, map.Collision))
            {
                Projectiles = ProjectileType.FromScript(data.Weapons),
                CaptureMode = capture, CannonMode = cannons, PeaceUntil = Math.Max(0, peace) * 60f,
            };
            world.SetTeams(resolvedTeams);
            var resources = world.AddMapResources(map.Objects);
            foreach (var o in map.Objects.Where(o => o.Category == "units" && o.Owner.StartsWith("player", StringComparison.Ordinal)))
            {
                var p = int.Parse(o.Owner.Substring(6));
                if (p >= 0 && p < players) world.Spawn(peasants[p], p, o.X, o.Z);
            }
            var ores = Hussars.AI.OreSpots.From(map.Objects.Select(o => (o.Type, o.X, o.Z)));
            var aiNations = new Dictionary<string, Hussars.AI.AiNation>();
            var upgradeTables = new Dictionary<string, UpgradeTable>();
            for (var p = 0; p < players; p++)
            {
                var cat = catalogs[p];
                if (!aiNations.TryGetValue(nations[p], out var aiNation))
                    aiNations[nations[p]] = aiNation = Hussars.AI.AiNation.FromScript(cat.NationData.Country, sid => cat.Has(sid) ? cat.Get(sid) : null);
                if (!upgradeTables.TryGetValue(nations[p], out var upgrades))
                    upgradeTables[nations[p]] = upgrades = UpgradeTable.FromScript(cat.NationData.Country);
                world.SetUpgrades(p, upgrades, sid => cat.Has(sid) ? cat.Get(sid) : null);
                world.Player(p).UnitLimit = unitLimit;
            }
            var formations = Formation.Load(install.Root);
            var waterMap = map.WaterTiles.Any(w => w);
            var bots = Enumerable.Range(0, players).Select(p => new Hussars.AI.ProgressAi(world, p, map.Starts[p], aiNations[nations[p]], ores,
                formations: formations, waterMap: waterMap, seed: seed)).ToList();
            for (var p = 0; p < players; p++) Array.Fill(world.Player(p).Res, 1000);   // gMap.settings.gen.resourcestart 0
            var setup = sw.Elapsed.TotalSeconds;

            var teamText = teams.Any(t => t > 0) ? $", teams {string.Join(",", teams)}" : "";
            Console.WriteLine($"Game seed {seed}, {GeneratorData.TerrainTypeNames[map.TerrainType]} {map.Terrain.Width}x{map.Terrain.Height}, {players} players ({string.Join(",", nations)}{teamText}), {resources} trees and stones; set up in {setup:0.0}s");
            var limit = (int)(minutes * 60 * World.TicksPerSecond);
            while (world.Tick < limit)
            {
                world.Step();
                foreach (var b in bots) b.ThinkIfDue(world.Time);
                if (world.Tick % (5 * 60 * World.TicksPerSecond) == 0 || world.Tick == limit) Report(world, players);
            }
            Console.WriteLine($"  {world.Tick} ticks in {sw.Elapsed.TotalSeconds - setup:0.0}s, checksum {world.Checksum():x16}");
            return 0;
        }

        private static void Report(World world, int players)
        {
            Console.WriteLine($"  {world.Time / 60:0} min");
            for (var p = 0; p < players; p++)
            {
                var pl = world.Player(p);
                var mine = world.Units.Where(u => u.Player == p && !u.Dead).ToList();
                var units = mine.Count(u => !u.Type.IsBuilding); var soldiers = mine.Count(u => !u.Type.IsBuilding && u.Type.Usage != UnitType.UsagePeasant);
                var built = mine.Count(u => u.Type.IsBuilding && u.Built);
                Console.WriteLine($"    player {p}: {units} units ({soldiers} soldiers), {built} buildings, farm {pl.FarmUsed}/{pl.Farm}, res {string.Join(" ", pl.Res.Skip(1))}, gathered {string.Join(" ", pl.Gathered.Skip(1))}{(pl.Famine ? ", famine" : "")}");
            }
        }
    }

}
