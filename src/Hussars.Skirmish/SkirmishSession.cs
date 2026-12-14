using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.AI;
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

    /// <summary>Result of a building placement check: snapped position, validity and the reason when invalid (docs/behavior/buildings.md).</summary>
    public readonly struct PlacementCheck
    {
        public PlacementCheck(bool valid, float x, float z, string reason) { Valid = valid; X = x; Z = z; Reason = reason; }
        public bool Valid { get; }
        public float X { get; }
        public float Z { get; }
        public string Reason { get; }
    }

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
        private List<OreSpot> _ores = new List<OreSpot>();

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
            session._ores = ores;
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

        // ---- building placement (docs/behavior/buildings.md "Placement constraints")

        /// <summary>The ore resource a mine building collects, from its sid tail (gol/iro/coa), or 0.</summary>
        private static int MineResource(UnitType type) =>
            type.Sid.EndsWith("gol", StringComparison.Ordinal) ? PlayerState.Gold
            : type.Sid.EndsWith("iro", StringComparison.Ordinal) ? PlayerState.Iron
            : type.Sid.EndsWith("coa", StringComparison.Ordinal) ? PlayerState.Coal : 0;

        /// <summary>Half-tile grid snap (+0.25), or the nearest matching ore deposit within 1.5 tiles for a mine.</summary>
        public (float X, float Z) SnapPlacement(UnitType type, float x, float z)
        {
            var ore = MineResource(type);
            if (ore != 0)
            {
                OreSpot? best = null;
                var bestD = 1.5f * 1.5f;
                foreach (var o in _ores)
                {
                    if (o.Type != ore) continue;
                    float dx = o.X - x, dz = o.Z - z, d = dx * dx + dz * dz;
                    if (d <= bestD) { bestD = d; best = o; }
                }
                if (best != null) return (best.X, best.Z);
            }
            return ((float)Math.Floor(x * 2) * 0.5f + 0.25f, (float)Math.Floor(z * 2) * 0.5f + 0.25f);
        }

        /// <summary>
        /// Checks a building placement against the original rules we can evaluate in the sim: snapped footprint mask cells, map
        /// bounds, water/slope (PathGrid), slope delta 0.275 over the occupied cells, stone/food resource distances, body objects
        /// within 0.26 of a cell centre, and an ore deposit within 1.5 tiles for mines. Wood inside the footprint is allowed and
        /// cleared on Build. Engine-only details (radius collision tags, exact cell offset for even widths) stay shortcuts.
        /// </summary>
        public PlacementCheck CheckPlacement(UnitType type, float x, float z)
        {
            if (!type.IsBuilding) return new PlacementCheck(false, x, z, "not a building");
            var (sx, sz) = SnapPlacement(type, x, z);
            var here = CheckAt(type, sx, sz);
            if (here.Valid || MineResource(type) != 0) return here;
            // _misc_GetAdjustedBuildingPos: when the snapped spot is no good, the 24 spots within a tile are tried in the script's order
            // (a mine is not adjusted: it sits on its deposit or nowhere); when none fits, the ghost stays under the cursor, unsnapped.
            foreach (var (dx, dz) in AdjustOffsets)
            {
                var moved = CheckAt(type, sx + dx, sz + dz);
                if (moved.Valid) return moved;
            }
            return new PlacementCheck(false, x, z, here.Reason);
        }

        private static readonly (float X, float Z)[] AdjustOffsets =
        {
            (-0.5f, 0), (0.5f, 0), (0, -0.5f), (0, 0.5f), (-0.5f, -0.5f), (-0.5f, 0.5f), (0.5f, -0.5f), (0.5f, 0.5f),
            (-1, 0), (1, 0), (0, -1), (0, 1),
            (-1, -0.5f), (-1, 0.5f), (-0.5f, -1), (0.5f, -1), (1, -0.5f), (1, 0.5f), (-0.5f, 1), (0.5f, 1),
            (-1, -1), (-1, 1), (1, -1), (1, 1),
        };

        /// <summary><c>_misc_CanPlaceBuilding</c> for a building whose centre is already snapped.</summary>
        private PlacementCheck CheckAt(UnitType type, float sx, float sz)
        {
            var cells = type.MaskCells(sx, sz);
            if (cells.Length == 0) cells = new[] { (sx, sz) };
            var terrain = Map.Terrain;
            var grid = World.Grid;
            float halfW = terrain.Width * 0.5f, halfH = terrain.Height * 0.5f;
            float minH = float.MaxValue, maxH = float.MinValue;
            // runs every frame under the cursor: look at the few things near the footprint, not at every tree and unit of the map
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            foreach (var (cx, cz) in cells) { x0 = Math.Min(x0, cx); x1 = Math.Max(x1, cx); z0 = Math.Min(z0, cz); z1 = Math.Max(z1, cz); }
            var nearResources = new List<ResourceNode>();
            foreach (var r in World.Resources)
                if (!r.Gone && r.Type != PlayerState.Wood && r.X > x0 - 1f && r.X < x1 + 1f && r.Z > z0 - 1f && r.Z < z1 + 1f) nearResources.Add(r);
            var nearUnits = new List<Unit>();
            foreach (var u in World.Units)
                if (!u.Dead && u.X > x0 - 0.26f && u.X < x1 + 0.26f && u.Z > z0 - 0.26f && u.Z < z1 + 0.26f) nearUnits.Add(u);
            // another building's footprint cells block the same cells of this one (the largest mask is about 3.5 tiles from its centre)
            // shortcut: no clearance round buildings (the original rejects any collision tag within 1 tile, engine meaning still open in buildings.md)
            var taken = new HashSet<(int, int)>();
            foreach (var (cx, cz) in cells) taken.Add(((int)Math.Floor(cx * 2), (int)Math.Floor(cz * 2)));
            foreach (var b in World.Units)
            {
                if (b.Dead || !b.Type.IsBuilding || b.X < x0 - 4.5f || b.X > x1 + 4.5f || b.Z < z0 - 4.5f || b.Z > z1 + 4.5f) continue;
                foreach (var (bx, bz) in b.Type.MaskCells(b.X, b.Z))
                    if (taken.Contains(((int)Math.Floor(bx * 2), (int)Math.Floor(bz * 2)))) return new PlacementCheck(false, sx, sz, "occupied by a unit or building");
            }
            foreach (var (cx, cz) in cells)
            {
                if (Math.Abs(cx) > halfW || Math.Abs(cz) > halfH) return new PlacementCheck(false, sx, sz, "outside the map");
                if (grid != null && grid.Blocked(cx, cz)) return new PlacementCheck(false, sx, sz, "water or steep ground");
                var h = terrain.HeightAt(cx, cz);
                if (h < minH) minH = h;
                if (h > maxH) maxH = h;
                foreach (var r in nearResources)
                {
                    var dist = r.IsField ? 1.0f : r.Type == PlayerState.Stone ? 0.95f : 0f;
                    if (dist > 0 && Math.Abs(r.X - cx) < dist && Math.Abs(r.Z - cz) < dist)
                        return new PlacementCheck(false, sx, sz, r.IsField ? "too close to a field" : "too close to stone");
                }
                foreach (var u in nearUnits)
                    if (Math.Abs(u.X - cx) < 0.26f && Math.Abs(u.Z - cz) < 0.26f)
                        return new PlacementCheck(false, sx, sz, "occupied by a unit or building");
            }
            if (maxH - minH > 0.275f) return new PlacementCheck(false, sx, sz, "ground is too steep");
            var ore = MineResource(type);
            if (ore != 0)
            {
                var onOre = false;
                foreach (var o in _ores)
                    if (o.Type == ore && (o.X - sx) * (o.X - sx) + (o.Z - sz) * (o.Z - sz) <= 1.5f * 1.5f) { onOre = true; break; }
                if (!onOre) return new PlacementCheck(false, sx, sz, "needs a mine deposit");
            }
            return new PlacementCheck(true, sx, sz, "");
        }

        /// <summary>Marks a foundation where the click is (snapped and validated) and sends the selected peasants to build it; null when invalid or unaffordable.</summary>
        public Unit? Build(string sid, float x, float z, IEnumerable<Unit> builders)
        {
            var type = Types.Get(sid);
            if (!type.IsBuilding) return null;
            var check = CheckPlacement(type, x, z);
            if (!check.Valid) return null;
            var site = World.Found(type, Human, check.X, check.Z);
            if (site == null) return null;
            World.ClearWood(type, check.X, check.Z);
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
