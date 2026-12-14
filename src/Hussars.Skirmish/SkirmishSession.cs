using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim;
using Hussars.Sim.MapGen;

namespace Hussars.Skirmish
{
    public sealed class SkirmishOptions
    {
        public int Seed { get; set; } = 1;
        /// <summary>A terrain type name from the generator ("Land", "Islands"...) or its number.</summary>
        public string Terrain { get; set; } = "Land";
        public int Players { get; set; } = 2;
        public int MapSize { get; set; }
        public string Nation { get; set; } = "eng";
        public bool Desert { get; set; }
        public bool Winter { get; set; }
    }

    public enum SkirmishState { Playing, Won, Lost }

    /// <summary>
    /// One game: a generated map, a <see cref="World"/>, bots for every player but the human (player 0), and the human's commands as
    /// plain calls. The Unity app steps it with real time and draws <see cref="World.Units"/>; tests and the headless runner step it directly.
    /// </summary>
    public sealed class SkirmishSession
    {
        /// <summary>Every player starts with this much of every resource (gMap.settings.gen.resourcestart 0).</summary>
        public const int StartResources = 1000;

        private readonly List<Hussars.AI.ProgressAi> _bots = new List<Hussars.AI.ProgressAi>();
        private float _carry;
        private readonly bool[] _out;

        private SkirmishSession(World world, GeneratedMap map, TypeCatalog types, SkirmishOptions options)
        {
            World = world; Map = map; Types = types; Options = options; _out = new bool[options.Players];
        }

        public World World { get; }
        public GeneratedMap Map { get; }
        public TypeCatalog Types { get; }
        public SkirmishOptions Options { get; }
        public int Human => 0;
        public UnitType Peasant { get; private set; } = null!;
        public UnitType Centre { get; private set; } = null!;
        public UnitType House { get; private set; } = null!;
        public UnitType Mill { get; private set; } = null!;
        public bool Paused { get; set; }
        /// <summary>Game seconds per real second.</summary>
        public float Speed { get; set; } = 1;
        public SkirmishState State { get; private set; } = SkirmishState.Playing;
        public int Players => Options.Players;

        /// <summary>Sets up a game: map, resources, each player's starting peasants, a bot per computer player.</summary>
        public static SkirmishSession Create(GameInstall install, GameData data, SkirmishOptions options, GeneratedMap? map = null)
        {
            var types = new TypeCatalog(data, options.Nation, System.IO.Path.Combine(install.DataDir, "objects"));
            var peasant = types.First(o => !o.IsBuilding && TypeCatalog.UsageOf(o) == UnitType.UsagePeasant);
            var named = Array.FindIndex(GeneratorData.TerrainTypeNames, x => x.Equals(options.Terrain, StringComparison.OrdinalIgnoreCase));
            var settings = new MapGenSettings
            {
                Seed = options.Seed, Players = options.Players, MapSize = options.MapSize, Desert = options.Desert, Winter = options.Winter,
                TerrainType = named >= 0 ? named : int.Parse(options.Terrain),
                PeasantTypes = Enumerable.Repeat<string?>(peasant.Sid, options.Players).ToList(),
            };
            map ??= MapGenerator.Generate(GeneratorData.Load(install.Root), settings);   // a map generated before (same options) can be passed to skip the 10 s of generating
            var world = new World(options.Seed, PathGrid.FromCollision(map.Terrain.Width, map.Terrain.Height, map.Collision))
            {
                Projectiles = ProjectileType.FromScript(data.Weapons),
            };
            var session = new SkirmishSession(world, map, types, options)
            {
                Peasant = peasant,
                Centre = types.First(o => o.IsBuilding && TypeCatalog.UsageOf(o) == 3),
                House = types.First(o => o.IsBuilding && TypeCatalog.UsageOf(o) == 2),
                Mill = types.First(o => o.IsBuilding && TypeCatalog.UsageOf(o) == 1),
            };
            var ores = Hussars.AI.OreSpots.From(map.Objects.Select(o => (o.Type, o.X, o.Z)));
            var aiNation = Hussars.AI.AiNation.FromScript(types.NationData.Country, sid => types.Has(sid) ? types.Get(sid) : null);
            var upgrades = UpgradeTable.FromScript(types.NationData.Country);
            for (var p = 0; p < options.Players; p++) world.SetUpgrades(p, upgrades, sid => types.Has(sid) ? types.Get(sid) : null);
            world.AddMapResources(map.Objects);
            foreach (var o in map.Objects.Where(o => o.Category == "units" && o.Owner.StartsWith("player", StringComparison.Ordinal)))
                world.Spawn(peasant, int.Parse(o.Owner.Substring(6)), o.X, o.Z);
            for (var p = 0; p < options.Players; p++)
            {
                Array.Fill(world.Player(p).Res, StartResources);
                if (p != session.Human) session._bots.Add(new Hussars.AI.ProgressAi(world, p, map.Starts[p], aiNation, ores));
            }
            return session;
        }

        /// <summary>Plays <paramref name="seconds"/> of real time: whole ticks at the game speed, the bots thinking once a second. Returns the ticks run.</summary>
        public int Advance(float seconds)
        {
            if (Paused || State != SkirmishState.Playing) return 0;
            _carry += seconds * Speed * World.TicksPerSecond;
            var ticks = (int)_carry;
            _carry -= ticks;
            for (var i = 0; i < ticks; i++) Tick();
            return ticks;
        }

        /// <summary>One simulation tick.</summary>
        public void Tick()
        {
            World.Step();
            if (World.Tick % World.TicksPerSecond != 0) return;
            foreach (var b in _bots) if (!_out[b.Player]) b.Think();
            CheckEnd();
        }

        public bool IsOut(int player) => _out[player];

        /// <summary>A player gives up: all their units and buildings go.</summary>
        public void Resign(int player)
        {
            foreach (var u in World.Units.Where(u => u.Player == player && !u.Dead).ToList()) World.Kill(u);
            CheckEnd();
        }

        /// <summary>A player is out with no building (built or not) and no peasant left; the human wins when every other player is out.</summary>
        private void CheckEnd()
        {
            for (var p = 0; p < Players; p++)
            {
                if (_out[p]) continue;
                _out[p] = !World.Units.Any(u => u.Player == p && !u.Dead && (u.Type.IsBuilding || u.Type.Usage == UnitType.UsagePeasant));
            }
            if (_out[Human]) State = SkirmishState.Lost;
            else if (Enumerable.Range(0, Players).All(p => p == Human || _out[p])) State = SkirmishState.Won;
        }

        // The human's commands. Each takes the units the player selected; foreign and dead units are ignored.

        private IEnumerable<Unit> Mine(IEnumerable<Unit> units) => units.Where(u => u.Player == Human && !u.Dead && !u.Type.IsBuilding);

        public void Move(IEnumerable<Unit> units, float x, float z, bool attackMove = false)
        {
            var list = Mine(units).ToList();
            for (var i = 0; i < list.Count; i++)
            {
                // a loose block around the click, so the men do not all aim at one point
                var ring = (int)Math.Ceiling(Math.Sqrt(list.Count));
                float ox = (i % ring - (ring - 1) / 2f) * 0.8f, oz = (i / ring - (ring - 1) / 2f) * 0.8f;
                World.Order(list[i], x + ox, z + oz, attackMove);
            }
        }

        public void Attack(IEnumerable<Unit> units, Unit target)
        {
            if (target.Dead || target.Player == Human) return;
            foreach (var u in Mine(units)) World.Attack(u, target);
        }

        public void Gather(IEnumerable<Unit> units, ResourceNode node)
        {
            foreach (var u in Mine(units).Where(u => u.Type.Usage == UnitType.UsagePeasant)) World.Gather(u, node);
        }

        /// <summary>Marks a foundation where the click is and sends the selected peasants to build it; null when the player cannot pay or the place is blocked.</summary>
        public Unit? Build(string sid, float x, float z, IEnumerable<Unit> builders)
        {
            var type = Types.Get(sid);
            if (!type.IsBuilding || World.Grid != null && World.Grid.Blocked(x, z)) return null;
            var site = World.Found(type, Human, x, z);
            if (site == null) return null;
            foreach (var u in Mine(builders).Where(u => u.Type.Usage == UnitType.UsagePeasant)) World.Build(u, site);
            return site;
        }

        /// <summary>Sends peasants to help finish a foundation.</summary>
        public void Help(IEnumerable<Unit> builders, Unit site)
        {
            if (site.Player != Human || site.Built) return;
            foreach (var u in Mine(builders).Where(u => u.Type.Usage == UnitType.UsagePeasant)) World.Build(u, site);
        }

        public bool Train(Unit building, string sid) => building.Player == Human && World.Train(building, Types.Get(sid));

        public bool Research(Unit building, string upgradeId) => building.Player == Human && World.Research(building, upgradeId);

        public void Stop(IEnumerable<Unit> units)
        {
            foreach (var u in Mine(units)) World.Order(u, u.X, u.Z);
        }
    }
}
