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
        /// <summary>Terrain relief 0..4, or 5 for random (lobby "Terrain Type").</summary>
        public int Relief { get; set; } = 5;
        /// <summary>Mine richness 0..2, or 3 for random (lobby "Minerals").</summary>
        public int Mines { get; set; } = 3;
        /// <summary>Lobby "Starting Resources" 0..3: 1000, 4000, 5000, 1,000,000 of every resource.</summary>
        public int Resources { get; set; }
        /// <summary>Internal AI difficulty (0..4, <see cref="Hussars.AI.AiDifficulty"/>) by player; the human's entry is unused, missing players play
        /// Easy, the lobby's "Normal" and the original's fresh default.</summary>
        public int[] Difficulty { get; set; } = Array.Empty<int>();

        public Hussars.AI.AiDifficulty DifficultyOf(int player) => (Hussars.AI.AiDifficulty)(player < Difficulty.Length ? Math.Clamp(Difficulty[player], 0, 4) : 0);

        public string Encode() => string.Join(";", new object[] { Seed, Terrain, Players, MapSize, Nation, Desert ? 1 : 0, Winter ? 1 : 0, Relief, Mines, Resources, string.Concat(Difficulty) });

        /// <summary>Reads <see cref="Encode"/>; null when the text is not from a version that wrote these fields. Text from before difficulty
        /// (ten fields) gets VeryHard for every bot, which is how those games played.</summary>
        public static SkirmishOptions? Decode(string? text)
        {
            var f = (text ?? "").Split(';');
            if (f.Length != 10 && f.Length != 11) return null;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            try
            {
                var players = int.Parse(f[2], inv);
                return new SkirmishOptions
                {
                    Seed = int.Parse(f[0], inv), Terrain = f[1], Players = players, MapSize = int.Parse(f[3], inv), Nation = f[4],
                    Desert = f[5] == "1", Winter = f[6] == "1", Relief = int.Parse(f[7], inv), Mines = int.Parse(f[8], inv), Resources = int.Parse(f[9], inv),
                    Difficulty = f.Length == 11 ? f[10].Select(c => c - '0').ToArray() : Enumerable.Repeat((int)Hussars.AI.AiDifficulty.VeryHard, players).ToArray(),
                };
            }
            catch (FormatException) { return null; }
        }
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
        /// <summary>initmapgen.inc: the four "Starting Resources" choices.</summary>
        public static readonly int[] StartAmounts = { 1000, 4000, 5000, 1000000 };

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
        /// <summary>formations.cfg by id (LINE15, KARE120, ...).</summary>
        public IReadOnlyDictionary<string, Formation> Formations { get; private set; } = new Dictionary<string, Formation>();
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
                TerrainType = named >= 0 ? named : int.Parse(options.Terrain), Relief = options.Relief, Mines = options.Mines,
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
                Formations = Formation.Load(install.Root),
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
                Array.Fill(world.Player(p).Res, StartAmounts[Math.Max(0, Math.Min(3, options.Resources))]);
                if (p != session.Human) session._bots.Add(new Hussars.AI.ProgressAi(world, p, map.Starts[p], aiNation, ores, options.DifficultyOf(p)));
            }
            // initmapgen.inc: every human inherits the strongest AI difficulty on the map
            var maxDifficulty = 0;
            var anyBot = false;
            for (var p = 0; p < options.Players; p++)
                if (p != session.Human) { maxDifficulty = Math.Max(maxDifficulty, (int)options.DifficultyOf(p)); anyBot = true; }
            world.Player(session.Human).Difficulty = anyBot ? maxDifficulty : 4;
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
            if (player == Human) Record('X', null, "");
            foreach (var u in World.Units.Where(u => u.Player == player && !u.Dead).ToList()) World.Kill(u);
            CheckEnd();
        }

        /// <summary>
        /// progress.inc, player elimination: a player exists while its population (<c>counter.farmused</c>, living non-buildings) is 100 or more; with 1 to 99 it
        /// exists only with a peasant or a finished town centre; with none it is out, whatever buildings it has. The human wins when every other player is out.
        /// shortcut: the script runs this every 8 s and counts only fully formed peasants (visual and essential tags none); here every second and any living peasant.
        /// </summary>
        private bool Exists(int p)
        {
            var farmUsed = World.Player(p).FarmUsed;
            if (farmUsed <= 0) return false;
            if (farmUsed >= 100) return true;
            return World.Units.Any(u => u.Player == p && !u.Dead && (u.Type.Usage == UnitType.UsagePeasant || (u.Type.IsBuilding && u.Built && u.Type.Usage == UsageCenter)));
        }

        private const int UsageCenter = 3;   // gc_obj_usage_center

        private void CheckEnd()
        {
            for (var p = 0; p < Players; p++)
            {
                if (_out[p] || Exists(p)) continue;
                _out[p] = true;
                foreach (var u in World.Units.Where(u => u.Player == p && !u.Dead).ToList()) World.Kill(u);   // _misc_KillPlayerUnits
            }
            if (_out[Human]) State = SkirmishState.Lost;
            else if (Enumerable.Range(0, Players).All(p => p == Human || _out[p])) State = SkirmishState.Won;
        }

        // The human's commands. Each takes the units the player selected; foreign and dead units are ignored.

        private IEnumerable<Unit> Mine(IEnumerable<Unit> units) => units.Where(u => u.Player == Human && !u.Dead && !u.Type.IsBuilding);

        public void Move(IEnumerable<Unit> units, float x, float z, bool attackMove = false)
        {
            var list = Mine(units).ToList();
            Record('M', list, F(x) + "|" + F(z) + "|" + (attackMove ? 1 : 0));
            // a squad keeps its formation and turns to face the way it goes (WriteMove with the squad's slots).
            // shortcut: several squads sent together stack on the same point; the original's stretch brush lines them up side by side
            foreach (var sq in list.Where(u => u.Squad != null).Select(u => u.Squad!).Distinct().ToList())
            {
                float dx = x - sq.X, dz = z - sq.Z;
                World.MoveSquad(sq, x, z, dx * dx + dz * dz > 0.25f ? (float)Math.Atan2(dz, dx) : sq.Facing, attackMove);
            }
            list = list.Where(u => u.Squad == null).ToList();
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
            var list = Mine(units).ToList();
            Record('A', list, target.Id.ToString());
            foreach (var u in list) World.Attack(u, target);
        }

        public void Gather(IEnumerable<Unit> units, ResourceNode node)
        {
            var list = Mine(units).Where(u => u.Type.Usage == UnitType.UsagePeasant).ToList();
            var at = 0;
            while (at < World.Resources.Count && World.Resources[at] != node) at++;
            Record('G', list, at.ToString());
            foreach (var u in list) World.Gather(u, node);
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
                if (grid != null && grid.TerrainBlocked(cx, cz)) return new PlacementCheck(false, sx, sz, "water or steep ground");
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
            var crew = Mine(builders).ToList();
            Record('B', crew, sid + "|" + F(x) + "|" + F(z));
            builders = crew;
            var check = CheckPlacement(type, x, z);
            if (!check.Valid) return null;
            var site = World.Found(type, Human, check.X, check.Z);
            if (site == null) return null;
            World.ClearWood(type, check.X, check.Z);
            foreach (var u in Mine(builders).Where(u => u.Type.Usage == UnitType.UsagePeasant)) World.Build(u, site);
            return site;
        }

        /// <summary>Sends peasants to help finish a foundation or repair a finished, damaged building (right-click with peasants selected).</summary>
        public void Help(IEnumerable<Unit> builders, Unit site)
        {
            if (site.Player != Human || site.Dead || (site.Built && site.Hp >= site.Type.MaxHp)) return;
            var crew = Mine(builders).Where(u => u.Type.Usage == UnitType.UsagePeasant).ToList();
            Record('H', crew, site.Id.ToString());
            foreach (var u in crew)
            {
                if (site.Built) World.Repair(u, site);
                else World.Build(u, site);
            }
        }

        // ---- squads (docs/behavior/combat.md "Creating a named squad", docs/ui/input.md "Formations") ----

        /// <summary>gc_gameplay_officersearchradius: 1280 px / 53.33 = 24 tiles (the client's; the server allows 1.25 times that).</summary>
        public const float OfficerSearchRadius = 24;
        /// <summary>An officer's formation types: J line, K column (SQUARE), L square (KARE), the order of <c>AddOfficersFormationInf</c>.</summary>
        public static readonly string[] FormationTypes = { "LINE", "SQUARE", "KARE" };
        /// <summary>The six mask sizes of each type (LINE15 ... LINE400).</summary>
        public static readonly int[] FormationSizes = { 15, 36, 72, 120, 196, 400 };

        /// <summary><c>_country_InitOfficerFormations</c> (country.script 2523-2528): each infantry officer, its drummer and the soldiers it leads.
        /// Infantry officer and drummer pairs. Cavalry and artillery use the same unit type as their squad leader.</summary>
        private static readonly (string Officer, string Drummer, string[] Units)[] Officers =
        {
            ("officer", "drummer", new[] { "pikeman", "pikemanpol", "roundshier", "musketeer", "musketeeraus", "musketeerpol", "musketeerspa", "grenadierdip", "roundshierdip", "musketeernet", "gauduk", "pikemanpor", "pikemanspa", "pikemanswi" }),
            ("officerrus", "drummerrus", new[] { "pikemanrus", "strelet", "grenadierdip", "roundshierdip" }),
            ("officertur", "drummertur", new[] { "pikemantur", "lightinfantry", "archer", "archertur", "jannisary", "grenadierdip", "roundshierdip" }),
            ("officer18", "drummer18", new[] { "pikeman18", "pikeman18swe", "pandur", "chasseur", "highlander", "musketeer18", "musketeer18pru", "grenadier", "musketeer18den", "grenadierden", "grenadierpru", "musketeer18bav", "grenadierbav", "musketeer18sax", "grenadiersax", "grenadierhun", "pandurhun", "jagerpor", "jagerswi" }),
            ("officer18", "bagpiper", new[] { "pikeman18", "pikeman18swe", "pandur", "chasseur", "highlander", "musketeer18", "musketeer18pru", "grenadier", "musketeer18den", "grenadierden", "grenadierpru", "musketeer18bav", "grenadierbav", "musketeer18sax", "grenadiersax" }),
            ("officersco", "bagpiper", new[] { "pikemansco", "musketeersco", "grenadierdip", "roundshierdip" }),
        };

        public static bool IsOfficer(UnitType type) => Officers.Any(o => o.Officer == type.Sid);

        // country.script AddOfficersFormationCavExt: the second family uses the 0-suffixed masks.
        private static readonly string[] HeavyCavalry = { "reiter", "reiterswe", "guardcavalrysax", "vityaz", "cuirassier", "sipahi" };
        private static readonly string[] LightCavalry = { "spakh", "mameluke", "reiterpol", "hetman", "cossackregister", "cossackdon", "dragoon", "dragoon18", "dragoon18fra", "kingmusketeer", "dragoonpol", "dragoon18net", "dragoon18pie", "lancersco", "lightcavalry", "dragoon18dip", "lightcavalrydip", "wingedhussar" };
        public static bool IsCavalryLeader(UnitType type) => HeavyCavalry.Contains(type.Sid) || LightCavalry.Contains(type.Sid);
        public static bool IsArtilleryLeader(UnitType type) => type.Sid == "cannon" || type.Sid == "framegun" || type.Sid == "mortar" || type.Sid == "howitzer" || type.Sid == "multicannon";
        public static int ArtillerySizeCount(UnitType type) => type.Sid == "cannon" || type.Sid == "framegun" ? 40 : type.Sid == "mortar" ? 19 : IsArtilleryLeader(type) ? 9 : 0;
        public Formation? ArtilleryFormationFor(UnitType type, int size)
        {
            if (size < 0 || size >= ArtillerySizeCount(type)) return null;
            var count = size == 39 ? 100 : size + 2;
            var id = type.Sid == "mortar" ? "LINEMORB" + count : "LINE" + count + (type.Sid == "cannon" || type.Sid == "framegun" ? "PUS" : "");
            return Formations.TryGetValue(id, out var f) ? f : null;
        }
        private static readonly string[] CavalryForms = { "PRUS", "TRI", "SHER" };

        public Formation? CavalryFormationFor(UnitType type, int form, int size)
        {
            if (!IsCavalryLeader(type) || form < 0 || form >= 3 || size < 0 || size >= 3) return null;
            var id = CavalryForms[form] + (LightCavalry.Contains(type.Sid) ? "0" : "") + (size == 0 ? "3" : size == 1 ? "2" : "");
            return Formations.TryGetValue(id, out var f) ? f : null;
        }

        /// <summary>The soldier types this officer forms squads of, in the table's order (only those the nation has).</summary>
        public IEnumerable<string> SquadUnits(Unit officer) =>
            Officers.Where(o => o.Officer == officer.Type.Sid).SelectMany(o => o.Units).Distinct().Where(Types.Has);

        private static bool Near(Unit a, Unit b) => (a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z) <= OfficerSearchRadius * OfficerSearchRadius;
        private static float Dist2(Unit a, Unit b) => (a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z);

        /// <summary>The nearest free drummer of this officer's country within 24 tiles, or null.</summary>
        public Unit? DrummerFor(Unit officer)
        {
            var drummers = Officers.Where(o => o.Officer == officer.Type.Sid).Select(o => o.Drummer).ToHashSet();
            return World.Units.Where(u => u.Player == officer.Player && !u.Dead && u.Squad == null && drummers.Contains(u.Type.Sid) && Near(u, officer))
                .OrderBy(u => Dist2(u, officer)).FirstOrDefault();
        }

        /// <summary>Free units of this type within 24 tiles of the officer, nearest first (<c>_unit_MakeSquadList</c>).</summary>
        public List<Unit> SquadCandidates(Unit officer, string sid) =>
            World.Units.Where(u => u.Player == officer.Player && !u.Dead && u.Squad == null && u.Type.Sid == sid && Near(u, officer))
                .OrderBy(u => Dist2(u, officer)).ToList();

        public Formation? FormationFor(int type, int size) =>
            type >= 0 && type < FormationTypes.Length && size >= 0 && size < FormationSizes.Length
            && Formations.TryGetValue(FormationTypes[type] + FormationSizes[size], out var f) ? f : null;

        /// <summary>Soldier slots of a formation (gFormation.countUnits).</summary>
        public static int SoldierSlots(Formation f) { var n = 0; foreach (var cell in f.Mask) if (cell) n++; return n; }

        /// <summary>The officer formation button (<c>WriteSquadNew</c>): officer, the nearest drummer and the nearest soldiers of this type form a squad
        /// in formation type <paramref name="type"/> and size <paramref name="size"/>; null when the drummer or enough soldiers are missing.</summary>
        public Squad? FormSquad(Unit officer, string unitSid, int type, int size)
        {
            if (officer.Player != Human || officer.Dead || officer.Squad != null || (!IsOfficer(officer.Type) && !IsCavalryLeader(officer.Type) && !IsArtilleryLeader(officer.Type))) return null;
            Record('Q', new[] { officer }, unitSid + "|" + type + "|" + size);
            if (IsCavalryLeader(officer.Type) || IsArtilleryLeader(officer.Type))
            {
                var cavalryFormation = IsArtilleryLeader(officer.Type) ? ArtilleryFormationFor(officer.Type, size) : CavalryFormationFor(officer.Type, type, size);
                if (cavalryFormation == null || unitSid != officer.Type.Sid) return null;
                var candidates = SquadCandidates(officer, unitSid);
                var count = SoldierSlots(cavalryFormation);
                if (candidates.Count < count) return null;
                return World.FormSquad(cavalryFormation, null, null, candidates.Take(count).ToList(), officer.Facing);
            }
            var formation = FormationFor(type, size);
            var drummer = DrummerFor(officer);
            if (formation == null || drummer == null || !SquadUnits(officer).Contains(unitSid)) return null;
            var soldiers = SquadCandidates(officer, unitSid);
            var need = SoldierSlots(formation);
            if (soldiers.Count < need) return null;
            return World.FormSquad(formation, officer, drummer, soldiers.Take(need).ToList(), officer.Facing);
        }

        /// <summary>J / K / L on squads (<c>_player_SetSquadFormation</c>): the same size of the other formation type, from the squad's base count.</summary>
        public void SetFormation(IEnumerable<Unit> units, int type)
        {
            var list = Mine(units).Where(u => u.Squad != null).ToList();
            Record('J', list, type.ToString());
            foreach (var sq in list.Select(u => u.Squad!).Distinct().ToList())
            {
                var lead = sq.Members.FirstOrDefault(u => !u.Dead);
                if (lead != null && IsArtilleryLeader(lead.Type)) continue; // artillery has only one formation family
                var formation = lead != null && IsCavalryLeader(lead.Type)
                    ? Enumerable.Range(0, 3).Select(i => CavalryFormationFor(lead.Type, type, i)).FirstOrDefault(f => f != null && SoldierSlots(f) == sq.BaseCount)
                    : FormationFor(type, Array.IndexOf(FormationSizes, sq.BaseCount));
                if (formation != null) World.SetSquadFormation(sq, formation);
            }
        }

        private List<Squad> SquadsOf(IEnumerable<Unit> units, char op, string args)
        {
            var list = Mine(units).Where(u => u.Squad != null).ToList();
            Record(op, list, args);
            return list.Select(u => u.Squad!).Distinct().ToList();
        }

        /// <summary>Stand ground (S) and cancel it (C): a standing squad drops targets it would have to step back from and, after 37.5 s, takes the hold bonuses.</summary>
        public void StandGround(IEnumerable<Unit> units, bool stand)
        {
            var list = Mine(units).ToList();
            Record('D', list, stand ? "1" : "0");
            foreach (var u in list.Where(u => u.Squad == null)) World.SetStandGround(u, stand);
            foreach (var sq in list.Where(u => u.Squad != null).Select(u => u.Squad!).Distinct())
            {
                sq.StandGround = stand;
                foreach (var member in sq.Members) World.SetStandGround(member, stand);
            }
        }

        /// <summary><c>_misc_DisbandSquad</c>: the members become single units where they stand.</summary>
        public void Disband(IEnumerable<Unit> units)
        {
            foreach (var sq in SquadsOf(units, 'K', "")) World.DisbandSquad(sq);
        }

        /// <summary>F, <c>_player_FillSquad</c>: free soldiers of the squad's type within 24 tiles of its officer refill its empty slots.</summary>
        public void Fill(IEnumerable<Unit> units)
        {
            foreach (var sq in SquadsOf(units, 'F', ""))
            {
                var soldiers = sq.Members.Where(u => u != sq.Officer && u != sq.Drummer).ToList();
                var lead = sq.Officer is { Dead: false } o ? o : sq.Members.FirstOrDefault();
                if (lead == null || soldiers.Count == 0) continue;
                var missing = SoldierSlots(sq.Formation) - soldiers.Count;
                if (missing > 0) World.FillSquad(sq, SquadCandidates(lead, soldiers[0].Type.Sid).Take(missing));
            }
        }

        /// <summary>Sends peasants into a built mine of yours (gotomine; gc_obj_usage_mine = 7).</summary>
        public void Enter(IEnumerable<Unit> peasants, Unit mine)
        {
            if (mine.Player != Human || mine.Dead || !mine.Built || mine.Type.Usage != 7) return;
            var crew = Mine(peasants).Where(u => u.Type.Usage == UnitType.UsagePeasant).ToList();
            Record('E', crew, mine.Id.ToString());
            foreach (var u in crew) World.Enter(u, mine);
        }

        public bool Train(Unit building, string sid)
        {
            if (building.Player != Human) return false;
            Record('T', new[] { building }, sid);
            return World.Train(building, Types.Get(sid));
        }

        public bool Research(Unit building, string upgradeId)
        {
            if (building.Player != Human) return false;
            Record('R', new[] { building }, upgradeId);
            return World.Research(building, upgradeId);
        }

        /// <summary><c>WriteTrade</c>: a human trade through one of their built market buildings; returns the amount bought.</summary>
        public int Trade(Unit market, int sellRes, int buyRes, int amount)
        {
            if (market.Player != Human || market.Dead || !market.Built || !market.Type.IsBuilding || !market.Type.BMarket) return 0;
            Record('W', new[] { market }, sellRes + "|" + buyRes + "|" + amount);
            return World.MarketTrade(Human, sellRes, buyRes, amount);
        }

        /// <summary>Right-click with only buildings selected: each of yours gets this rally point (SelectedUnitsSetRallyPoint).</summary>
        public void SetRally(IEnumerable<Unit> buildings, float x, float z)
        {
            var list = buildings.Where(b => b.Player == Human && !b.Dead && b.Type.IsBuilding).ToList();
            Record('P', list, F(x) + "|" + F(z));
            foreach (var b in list) World.SetRally(b, x, z);
        }

        public void Stop(IEnumerable<Unit> units)
        {
            var list = Mine(units).ToList();
            Record('S', list, "");
            foreach (var u in list) World.Order(u, u.X, u.Z);
        }

        // ---- saving: every order of the human, with the tick it was given at (see SkirmishSave)

        private readonly List<string> _log = new List<string>();

        /// <summary>The human's orders so far, one line each: tick|op|unit ids|arguments.</summary>
        public IReadOnlyList<string> Log => _log;

        private static string F(float v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        private void Record(char op, IEnumerable<Unit>? units, string args)
        {
            _log.Add(World.Tick + "|" + op + "|" + (units == null ? "" : string.Join(",", units.Select(u => u.Id))) + "|" + args);
        }

        /// <summary>Gives one logged order if it was given at <paramref name="tick"/>; false when it belongs to a later tick.</summary>
        internal bool ApplyOrder(string line, int tick)
        {
            var f = line.Split('|');
            if (int.Parse(f[0]) > tick) return false;
            var units = f[2].Length == 0 ? new List<Unit>() : f[2].Split(',').Select(i => World.Units[int.Parse(i)]).ToList();
            float X(int i) => float.Parse(f[i], System.Globalization.CultureInfo.InvariantCulture);
            switch (f[1][0])
            {
                case 'M': Move(units, X(3), X(4), f[5] == "1"); break;
                case 'A': Attack(units, World.Units[int.Parse(f[3])]); break;
                case 'G': Gather(units, World.Resources[int.Parse(f[3])]); break;
                case 'B': Build(f[3], X(4), X(5), units); break;
                case 'H': Help(units, World.Units[int.Parse(f[3])]); break;
                case 'E': Enter(units, World.Units[int.Parse(f[3])]); break;
                case 'Q': FormSquad(units[0], f[3], int.Parse(f[4]), int.Parse(f[5])); break;
                case 'J': SetFormation(units, int.Parse(f[3])); break;
                case 'D': StandGround(units, f[3] == "1"); break;
                case 'K': Disband(units); break;
                case 'F': Fill(units); break;
                case 'T': Train(units[0], f[3]); break;
                case 'R': Research(units[0], f[3]); break;
                case 'W': Trade(units[0], int.Parse(f[3]), int.Parse(f[4]), int.Parse(f[5])); break;
                case 'S': Stop(units); break;
                case 'P': SetRally(units, X(3), X(4)); break;
                case 'X': Resign(Human); break;
            }
            return true;
        }
    }
}
