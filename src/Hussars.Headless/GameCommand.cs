using System;
using System.Collections.Generic;
using System.Diagnostics;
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
            "  hussars-headless game [--seed 42] [--map islands] [--size 0-3] [--ai 2] [--nation eng] [--minutes 30] [--desert] [game-folder]\n";

        public static int Run(string[] args, Func<string?, GameInstall> findInstall)
        {
            int seed = 42, players = 2, size = 0;
            string terrain = "Land", nation = "eng";
            float minutes = 30;
            var desert = false;
            string? folder = null;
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
                    case "--minutes": minutes = float.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                    case "--desert": desert = true; break;
                    default: folder = args[i]; break;
                }
            }

            var sw = Stopwatch.StartNew();
            var install = findInstall(folder);
            var data = GameImporter.Import(install);
            var n = data.Nations.FirstOrDefault(x => x.Sid == nation) ?? throw new ArgumentException($"no nation '{nation}'");
            UnitType T(string sid) => BattleCommand.Type(data, nation, sid);
            string SidOf(Func<ObjectData, bool> f) => n.Objects.First(f).Sid;
            int UsageOf(ObjectData o) => Convert.ToInt32(o.Prop["usage"]);
            var peasant = T(SidOf(o => !o.IsBuilding && UsageOf(o) == 23));
            var centre = T(SidOf(o => o.IsBuilding && UsageOf(o) == 3));
            var house = T(SidOf(o => o.IsBuilding && UsageOf(o) == 2));
            var mill = T(SidOf(o => o.IsBuilding && UsageOf(o) == 1));

            var named = Array.FindIndex(GeneratorData.TerrainTypeNames, x => x.Equals(terrain, StringComparison.OrdinalIgnoreCase));
            var settings = new MapGenSettings
            {
                Seed = seed, Players = players, MapSize = size, Desert = desert, TerrainType = named >= 0 ? named : int.Parse(terrain),
                PeasantTypes = Enumerable.Repeat<string?>(peasant.Sid, players).ToList(),
            };
            var map = MapGenerator.Generate(GeneratorData.Load(install.Root), settings);
            var world = new World(seed, PathGrid.FromCollision(map.Terrain.Width, map.Terrain.Height, map.Collision))
            {
                Projectiles = ProjectileType.FromScript(data.Weapons),
            };
            var resources = world.AddMapResources(map.Objects);
            foreach (var o in map.Objects.Where(o => o.Category == "units" && o.Owner.StartsWith("player", StringComparison.Ordinal)))
                world.Spawn(peasant, int.Parse(o.Owner.Substring(6)), o.X, o.Z);
            var ores = Hussars.AI.OreSpots.From(map.Objects.Select(o => (o.Type, o.X, o.Z)));
            var aiNation = Hussars.AI.AiNation.FromScript(n.Country, sid => n.Objects.Any(o => o.Sid == sid) ? T(sid) : null);
            var upgrades = UpgradeTable.FromScript(n.Country);
            for (var p = 0; p < players; p++) world.SetUpgrades(p, upgrades, sid => n.Objects.Any(o => o.Sid == sid) ? T(sid) : null);
            var bots = Enumerable.Range(0, players).Select(p => new Hussars.AI.ProgressAi(world, p, map.Starts[p], aiNation, ores)).ToList();
            for (var p = 0; p < players; p++) Array.Fill(world.Player(p).Res, 1000);   // gMap.settings.gen.resourcestart 0
            var setup = sw.Elapsed.TotalSeconds;

            Console.WriteLine($"Game seed {seed}, {GeneratorData.TerrainTypeNames[map.TerrainType]} {map.Terrain.Width}x{map.Terrain.Height}, {players} players ({nation}), {resources} trees and stones; set up in {setup:0.0}s");
            var limit = (int)(minutes * 60 * World.TicksPerSecond);
            while (world.Tick < limit)
            {
                world.Step();
                if (world.Tick % World.TicksPerSecond == 0) foreach (var b in bots) b.Think();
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
