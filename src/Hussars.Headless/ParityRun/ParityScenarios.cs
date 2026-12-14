using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Sim.MapGen;

namespace Hussars.Headless.ParityRun
{
    /// <summary>What our side of a scenario needs: the imported game and, when a map scenario asks, the generator's data.</summary>
    public sealed class ParityContext
    {
        private GeneratorData? _generator;
        private Dictionary<string, Formation>? _formations;

        public ParityContext(GameInstall install, GameData data) { Install = install; Data = data; }

        public GameInstall Install { get; }
        public GameData Data { get; }
        public string? ReplayDirectory { get; set; }
        public GeneratorData Generator => _generator ??= GeneratorData.Load(Install.Root, new List<string>());
        public Dictionary<string, Formation> Formations => _formations ??= Formation.Load(Install.Root);
    }

    /// <summary>
    /// Our side of every scenario kind. Each returns, for one seed, the same measures the original's CSV columns hold.
    /// Kinds: battle, walk, hits, turn, volley, shipturn, shipchannel (timing, combat, naval); gather, mine, build, train, price, upkeep,
    /// famine (economy); map (maps). <c>manual</c> scenarios are measured by hand and never simulated.
    /// </summary>
    public static class ParityScenarios
    {
        public static readonly string[] Kinds =
            { "battle", "walk", "hits", "turn", "volley", "shipturn", "shipchannel", "gather", "mine", "build", "train", "price", "upkeep", "famine", "upgrade", "map", "manual" };

        /// <summary>Our side over seeds 1..<paramref name="seeds"/>: measure name to one value per seed.</summary>
        public static Dictionary<string, List<double>> RunOurs(ParityContext ctx, ParityScenario s, int seeds)
        {
            var all = new Dictionary<string, List<double>>();
            for (var seed = 1; seed <= seeds; seed++)
                foreach (var (name, value) in RunOne(ctx, s, seed))
                {
                    if (!all.TryGetValue(name, out var list)) all[name] = list = new List<double>();
                    list.Add(value);
                }
            return all;
        }

        public static Dictionary<string, double> RunOne(ParityContext ctx, ParityScenario s, int seed)
        {
            switch (s.Kind)
            {
                case "battle": return Battle(ctx, s, seed);
                case "walk": return Walk(ctx, s, seed);
                case "hits": return Hits(ctx, s, seed);
                case "turn": return Turn(ctx, s, seed);
                case "volley": return Volley(ctx, s, seed);
                case "shipturn": return ShipTurn(ctx, s, seed);
                case "shipchannel": return ShipChannel(ctx, s, seed);
                case "gather":
                {
                    var minutes = (float)s.Num("minutes", 5);
                    var got = EconomyScenarios.Gathered(ctx.Data, Nation(s), EconomyScenarios.ResourceByName(s.Text("res", "wood")), s.Int("peasants", 10), (float)s.Num("dist", 6), minutes, seed);
                    return new Dictionary<string, double> { ["per_min"] = got / minutes };
                }
                case "mine":
                {
                    var minutes = (float)s.Num("minutes", 5);
                    var got = EconomyScenarios.MineIncome(ctx.Data, Nation(s), s.Int("peasants", 5), minutes, seed, s.Text("mine"));
                    return new Dictionary<string, double> { ["per_min"] = got / minutes };
                }
                case "build":
                    return new Dictionary<string, double> { ["seconds"] = EconomyScenarios.BuildSeconds(ctx.Data, Nation(s), Type(ctx, s, s.Text("building")), s.Int("peasants", 1), seed) };
                case "train":
                    return new Dictionary<string, double> { ["seconds"] = EconomyScenarios.TrainSeconds(ctx.Data, Nation(s), Type(ctx, s, s.Text("unit")), s.Text("producer"), seed) };
                case "price":
                {
                    var cost = EconomyScenarios.Price(ctx.Data, Nation(s), Type(ctx, s, s.Text("unit")), s.Int("have"), seed);
                    var names = new[] { "", "food", "wood", "stone", "gold", "iron", "coal" };
                    return Enumerable.Range(1, 6).ToDictionary(i => names[i], i => (double)cost[i]);
                }
                case "upkeep":
                    return new Dictionary<string, double> { ["food_used"] = EconomyScenarios.FoodUsed(ctx.Data, Nation(s), Type(ctx, s, s.Text("unit")), s.Int("count", 100), (float)s.Num("minutes", 5), seed) };
                case "famine":
                    return new Dictionary<string, double> { ["deaths"] = EconomyScenarios.FamineDeaths(ctx.Data, Nation(s), Type(ctx, s, s.Text("unit")), s.Int("count", 100), (float)s.Num("minutes", 5), seed) };
                case "upgrade":
                {
                    var (value, seconds) = EconomyScenarios.Upgraded(ctx.Data, Nation(s), s.Text("upgrade"), s.Text("probe"), seed);
                    return new Dictionary<string, double> { ["per_min"] = value, ["seconds"] = seconds };
                }
                case "map": return Map(ctx, s, seed);
                default: throw new ArgumentException($"{s}: unknown kind '{s.Kind}' (known: {string.Join(", ", Kinds)})");
            }
        }

        private static string Nation(ParityScenario s) => s.Text("nation", "eng");
        private static UnitType Type(ParityContext ctx, ParityScenario s, string sid) => BattleRunner.Type(ctx.Data, Nation(s), sid);

        /// <summary>"100 pikeman" → (100, "pikeman").</summary>
        private static (int Count, string Sid) Side(string text)
        {
            var parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || !int.TryParse(parts[0], out var n)) throw new ArgumentException($"expected '100 pikeman', got '{text}'");
            return (n, parts[1]);
        }

        private static Dictionary<string, double> Battle(ParityContext ctx, ParityScenario s, int seed)
        {
            var setup = new BattleSetup
            {
                Nation = Nation(s), Seed = seed, Gap = (float)s.Num("gap", 20), Minutes = (float)s.Num("minutes", 5),
            };
            setup.Sides[0] = Side(s.Text("a")); setup.Sides[1] = Side(s.Text("b"));
            if (s.Text("fa") != "") setup.Formations[0] = s.Text("fa");
            if (s.Text("fb") != "") setup.Formations[1] = s.Text("fb");
            var stand = s.Text("stand");
            if (stand.Contains("a")) setup.Stand[0] = true;
            if (stand.Contains("b")) setup.Stand[1] = true;
            var capture = ctx.ReplayDirectory != null ? new ReplayCapture() : null;
            Action<BattleRun>? sample = capture != null ? capture.Sample : null;
            var run = BattleRunner.Run(ctx.Data, ctx.Install, setup, ctx.Formations, sample);
            if (capture != null)
            {
                var name = Regex.Replace(s.Area + "-" + s.Id, "[^a-zA-Z0-9_-]", "_");
                capture.Write(Path.Combine(ctx.ReplayDirectory!, $"{name}-{seed}.json"), s.Id, setup, run);
            }
            return new Dictionary<string, double>
            {
                ["duration_s"] = run.Duration, ["alive_a"] = run.Alive(0), ["alive_b"] = run.Alive(1),
                ["hp_a"] = run.HpLeft(0), ["hp_b"] = run.HpLeft(1),
            };
        }

        private static UnitType Dummy() => new UnitType { Sid = "dummy", MaxHp = 10_000_000, Material = 1, Mmask = 2, Kmask = 0 };

        /// <summary>The row's <c>upgrade</c> setting: the player already has it done (the original applies it to the units on the map).</summary>
        private static void Upgrade(ParityContext ctx, ParityScenario s, World world)
        {
            var id = s.Text("upgrade", "");
            if (id.Length == 0) return;
            EconomyScenarios.GiveUpgrades(world, ctx.Data, Nation(s), 0);
            world.GrantUpgrade(0, id);
        }

        private static World NewWorld(ParityContext ctx, int seed)
        {
            var world = new World(seed) { Projectiles = ProjectileType.FromScript(ctx.Data.Weapons) };
            Array.Fill(world.Player(0).Res, 1_000_000);
            Array.Fill(world.Player(1).Res, 1_000_000);
            return world;
        }

        /// <summary>One unit walks <c>tiles</c> tiles in a straight line on open ground: seconds until it stops.</summary>
        private static Dictionary<string, double> Walk(ParityContext ctx, ParityScenario s, int seed)
        {
            var world = NewWorld(ctx, seed);
            var u = world.Spawn(Type(ctx, s, s.Text("unit")), 0, 0, 0);
            Upgrade(ctx, s, world);
            world.Order(u, (float)s.Num("tiles", 20), 0);
            var limit = 600 * World.TicksPerSecond;
            do world.Step(); while (!u.Idle && world.Tick < limit);
            return new Dictionary<string, double> { ["seconds"] = world.Time };
        }

        /// <summary>One unit attacks a target that never dies or fights back: when the first shot lands, and the mean gap between shots after it.</summary>
        private static Dictionary<string, double> Hits(ParityContext ctx, ParityScenario s, int seed)
        {
            var world = NewWorld(ctx, seed);
            var a = world.Spawn(Type(ctx, s, s.Text("unit")), 0, 0, 0);
            var target = world.Spawn(Dummy(), 1, (float)s.Num("dist", 1), 0);
            world.Attack(a, target);
            var wanted = s.Int("hits", 11);
            var times = new List<double>();
            var lastHp = target.Hp;   // a hit is hit points lost, as the original's damage event: arrows can miss
            while (times.Count < wanted && world.Time < 300)
            {
                world.Step();
                if (target.Hp < lastHp) { times.Add(world.Time); lastHp = target.Hp; }
            }
            var result = new Dictionary<string, double> { ["first_hit_s"] = times.Count > 0 ? times[0] : -1 };
            if (times.Count > 1) result["interval_s"] = (times[times.Count - 1] - times[0]) / (times.Count - 1);
            return result;
        }

        /// <summary>The target stands <c>angle</c> degrees off the unit's facing: when the first shot lands.</summary>
        private static Dictionary<string, double> Turn(ParityContext ctx, ParityScenario s, int seed)
        {
            var world = NewWorld(ctx, seed);
            var a = world.Spawn(Type(ctx, s, s.Text("unit")), 0, 0, 0, 0);
            var dist = s.Num("dist", 15);
            var angle = s.Num("angle") * Math.PI / 180;
            var target = world.Spawn(Dummy(), 1, (float)(dist * Math.Cos(angle)), (float)(dist * Math.Sin(angle)));
            world.Attack(a, target);
            while (a.Hits == 0 && world.Time < 120) world.Step();
            return new Dictionary<string, double> { ["first_hit_s"] = a.Hits > 0 ? world.Time : -1 };
        }

        /// <summary>A gun fires <c>shots</c> shots at the middle of a block of unarmed men: kills and hit points taken per shot.</summary>
        private static Dictionary<string, double> Volley(ParityContext ctx, ParityScenario s, int seed)
        {
            var world = NewWorld(ctx, seed);
            var gun = world.Spawn(Type(ctx, s, s.Text("unit")), 0, 0, 0, 0);
            var men = Type(ctx, s, s.Text("target", "pikeman")).Unarmed();
            var count = s.Int("count", 100);
            var dist = (float)s.Num("dist", 20);
            var block = new List<Unit>();
            for (var i = 0; i < count; i++)   // 10 wide, 0.6 tiles apart, centred on the aim point
                block.Add(world.Spawn(men, 1, dist + (i / 10 - count / 20f) * 0.6f, (i % 10 - 4.5f) * 0.6f));
            var shots = Math.Max(1, s.Int("shots", 1));
            world.Attack(gun, block[count / 2]);
            while (gun.Hits < shots && world.Time < 600) world.Step();
            if (gun.Hits == 0) throw new InvalidOperationException($"{s}: {gun.Type.Sid} never fired at {men.Sid} (can it target men?)");
            world.Run(10 * World.TicksPerSecond);   // shells in the air land
            var kills = block.Count(u => u.Dead);
            var lost = block.Sum(u => men.MaxHp - Math.Max(0, u.Hp));
            return new Dictionary<string, double> { ["kills_per_shot"] = (double)kills / gun.Hits, ["hp_per_shot"] = (double)lost / gun.Hits };
        }

        /// <summary>A ship told to go to a point straight behind it: seconds until it points at it.</summary>
        private static Dictionary<string, double> ShipTurn(ParityContext ctx, ParityScenario s, int seed)
        {
            var world = NewWorld(ctx, seed);
            var ship = world.Spawn(Type(ctx, s, s.Text("unit")), 0, 0, 0, 0);
            Upgrade(ctx, s, world);
            world.Order(ship, -(float)s.Num("tiles", 20), 0);
            var tolerance = 10 * Math.PI / 180;
            while (Math.Abs(Math.IEEERemainder(ship.Facing - Math.PI, 2 * Math.PI)) > tolerance && world.Time < 300) world.Step();
            return new Dictionary<string, double> { ["turn_s"] = world.Time };
        }

        private static Dictionary<string, double> ShipChannel(ParityContext ctx, ParityScenario s, int seed)
        {
            const int mapSize = 32;
            const int cells = 2 * mapSize;
            const int middle = cells / 2;
            const float destination = 8;
            var collision = new byte[cells * cells];
            Array.Fill(collision, PathGrid.TagWater);
            // A three-tile land strip spans the map, with a two-cell opening along x.
            for (var z = 0; z < cells; z++)
            {
                if (z == middle - 1 || z == middle) continue;
                Array.Clear(collision, z * cells + middle - 3, 6);
            }

            var world = new World(seed, PathGrid.FromCollision(mapSize, mapSize, collision));
            var ship = world.Spawn(Type(ctx, s, s.Text("unit")), 0, -destination, 0);
            world.Order(ship, destination, 0);
            while (!ship.Idle && world.Time < 120) world.Step();
            return new Dictionary<string, double> { ["passes"] = ship.X >= destination - PathGrid.CellSize ? 1 : 0 };
        }

        private static Dictionary<string, double> Map(ParityContext ctx, ParityScenario s, int seed)
        {
            var settings = new MapGenSettings
            {
                Seed = seed, Players = s.Int("players", 4), MapSize = s.Int("size", 0), Relief = s.Int("relief", 2), Mines = s.Int("mines", 1),
                Winter = s.Text("season") == "winter", Desert = s.Text("season") == "desert",
            };
            var terrain = s.Text("terrain", "Land");
            var named = Array.FindIndex(GeneratorData.TerrainTypeNames, n => n.Equals(terrain, StringComparison.OrdinalIgnoreCase));
            settings.TerrainType = named >= 0 ? named : int.Parse(terrain);
            var map = MapGenerator.Generate(ctx.Generator, settings);
            return MapStats.Compute(map.Terrain, map.Objects, map.Starts);
        }
    }
}
