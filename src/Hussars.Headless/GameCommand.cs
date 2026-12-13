using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Sim.MapGen;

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
            var bots = Enumerable.Range(0, players).Select(p => new StarterBot(world, p, map.Starts[p], peasant, centre, house, mill)).ToList();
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
                var units = mine.Count(u => !u.Type.IsBuilding);
                var built = mine.Count(u => u.Type.IsBuilding && u.Built);
                Console.WriteLine($"    player {p}: {units} units, {built} buildings, farm {pl.FarmUsed}/{pl.Farm}, res {string.Join(" ", pl.Res.Skip(1))}, gathered {string.Join(" ", pl.Gathered.Skip(1))}{(pl.Famine ? ", famine" : "")}");
            }
        }
    }

    /// <summary>
    /// A stand-in player until the AI (PLAN P8): it builds a town centre at its start point, then a mill, then houses when
    /// living places run low, keeps every idle peasant on food, wood or stone (a third each) and trains peasants while it can pay.
    /// </summary>
    // shortcut: no military, no mines, no upgrades; just enough to run the economy end to end
    internal sealed class StarterBot
    {
        private readonly World _world;
        private readonly int _player;
        private readonly (float X, float Z) _start;
        private readonly UnitType _peasant, _centre, _house, _mill;
        private Unit? _hall, _millSite;
        private readonly List<Unit> _sites = new List<Unit>();
        private int _next;

        public StarterBot(World world, int player, (float X, float Z) start, UnitType peasant, UnitType centre, UnitType house, UnitType mill)
        {
            _world = world; _player = player; _start = start; _peasant = peasant; _centre = centre; _house = house; _mill = mill;
        }

        public void Think()
        {
            var pl = _world.Player(_player);
            _sites.RemoveAll(s => s.Dead || s.Built);
            if (_hall == null || _hall.Dead) _hall = Place(_centre, 0);
            else if (_hall.Built && (_millSite == null || _millSite.Dead)) _millSite = Place(_mill, 1 + _next++ % 24);
            else if (_hall.Built && pl.Farm - pl.FarmUsed < 4 && _sites.Count == 0) Place(_house, 1 + _next++ % 24);
            if (_hall != null && _hall.Built && !_hall.Training && pl.FarmUsed < Math.Min(pl.Farm, 80)) _world.Train(_hall, _peasant);

            var i = 0;
            foreach (var u in _world.Units)
            {
                if (u.Player != _player || u.Dead || !u.Idle || u.Type != _peasant) continue;
                var site = _sites.FirstOrDefault();
                if (site != null && i++ < 6) { _world.Build(u, site); continue; }
                var want = u.Id % 3 == 0 ? PlayerState.Food : u.Id % 3 == 1 ? PlayerState.Wood : PlayerState.Stone;
                var node = Nearest(u, want) ?? Nearest(u, PlayerState.Wood);
                if (node != null) _world.Gather(u, node);
            }
        }

        /// <summary>A free spot on a ring of 8-tile steps around the start point (slot 0 is the start itself).</summary>
        private Unit? Place(UnitType type, int slot)
        {
            for (var k = slot; k < slot + 24; k++)
            {
                var angle = k * 2.4;   // golden-angle spread
                var r = k == 0 ? 0 : 6 + 2 * Math.Sqrt(k);
                float x = _start.X + (float)(r * Math.Cos(angle)), z = _start.Z + (float)(r * Math.Sin(angle));
                if (_world.Grid != null && _world.Grid.Blocked(x, z)) continue;
                if (_world.Units.Any(b => b.Type.IsBuilding && !b.Dead && Math.Abs(b.X - x) < 4 && Math.Abs(b.Z - z) < 4)) continue;
                var b = _world.Found(type, _player, x, z);
                if (b != null) _sites.Add(b);
                return b;
            }
            return null;
        }

        private ResourceNode? Nearest(Unit u, int type)
        {
            ResourceNode? best = null;
            var bestD = float.MaxValue;
            foreach (var r in _world.Resources)
            {
                if (r.Gone || r.Type != type) continue;
                float dx = r.X - _start.X, dz = r.Z - _start.Z, d = dx * dx + dz * dz;   // near home, so trips stay short
                if (d < bestD && (_world.Grid == null || !_world.Grid.Blocked(r.X, r.Z))) { bestD = d; best = r; }
            }
            return best;
        }
    }
}
