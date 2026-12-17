using System;
using System.Collections.Generic;

namespace Hussars.Sim
{
    public sealed class Unit
    {
        internal Unit(int id, UnitType type, int player, float x, float z, float uniqRnd)
        {
            Id = id; Type = type; Player = player; X = x; Z = z; Hp = type.MaxHp; UniqRnd = uniqRnd;
        }

        public int Id { get; }
        public UnitType Type { get; internal set; }
        public int Player { get; internal set; }
        public float X { get; internal set; }
        public float Z { get; internal set; }
        public int Hp { get; internal set; }
        public bool Dead => Hp <= 0;
        /// <summary>The unit being attacked or chased (the engine's STO).</summary>
        public Unit? Target
        {
            get => _target;
            internal set
            {
                if (_target != null) _target.Attackers--;
                _target = value;
                if (value != null) value.Attackers++;
            }
        }
        private Unit? _target;
        /// <summary>How many units have this one as their target (the length of its STO list).</summary>
        public int Attackers { get; private set; }
        /// <summary>Facing in radians, 0 along +x, counter-clockwise towards +z.</summary>
        public float Facing { get; internal set; }
        public int Kills { get; internal set; }
        /// <summary>Seconds of reload left (TObj.attackdelay).</summary>
        public float AttackDelay { get; internal set; }
        internal float TurnClock = -0.04f;   // seconds since the last turn step; starts negative: the original waits about 40 ms before the first step
        /// <summary>Moved this tick (the walk state tag; fast horses take less bullet damage while walking).</summary>
        public bool Walking { get; internal set; }
        /// <summary>Hits landed, for tests and stats.</summary>
        public int Hits { get; internal set; }
        /// <summary>Whether this unit holds its position during combat.</summary>
        public bool StandGround { get; internal set; }

        /// <summary>TObj.uniqrnd: a per-unit random number fixed at birth.</summary>
        internal readonly float UniqRnd;
        internal float NextSearch;
        /// <summary>Shortcut: countdown to the next famine roll, reset while the player is not in famine.</summary>
        internal float HungerClock;
        internal float CorpseUntil;   // a gun keeps shooting at its dead target's spot until then
        internal float NextCapture;               // when a gun next looks for enemies that could capture it
        internal float StandTime;                 // seconds since it last walked (TObj.standtime)
        internal int Stance = -1;                 // weapon slot the unit is readied with, -1 idle
        internal Phase Phase;
        internal float PhaseLeft;
        internal WeaponType? Weapon;
        internal float GoalX, GoalZ;
        internal bool HasGoal, AttackMove;
        /// <summary>A run-away move order is in front of the unit's others (gc_obj_order_move_mode_runaway); it ends at (RunX, RunZ).</summary>
        internal bool Running;
        internal float RunX, RunZ;
        // ---- Orders.cs: per-unit queue and persistent order modes ----
        internal OrderMode Mode;
        internal Unit? GuardTarget;
        internal float OrderX, OrderZ, PatrolX, PatrolZ;
        internal bool PatrolToEnd;
        internal List<PendingOrder>? Pending;
        internal int OrderPlayer;
        /// <summary>True while guarding a living friendly unit (G).</summary>
        public bool IsGuarding => Mode == OrderMode.Guard && GuardTarget is { Dead: false };
        /// <summary>The unit this one guards, or null when it is not guarding.</summary>
        public Unit? GuardedUnit => Mode == OrderMode.Guard ? GuardTarget : null;
        public bool IsPatrolling => Mode == OrderMode.Patrol;
        public bool IsAttackGroundOrder => Mode == OrderMode.AttackGround;
        /// <summary>Shift-queued orders waiting behind the current one.</summary>
        public int PendingOrders => Pending?.Count ?? 0;

        /// <summary>A building's rally point (brally, rallyx/y): where what it trains walks to; false until the player sets one.</summary>
        public bool HasRally { get; internal set; }
        public float RallyX { get; internal set; }
        public float RallyZ { get; internal set; }

        /// <summary>False for a foundation until its build progress reaches 1.</summary>
        public bool Built { get; internal set; } = true;
        /// <summary>Gathered load: resource type and hits so far (TObj.restype, resamount).</summary>
        public int ResType { get; internal set; }
        public int ResAmount { get; internal set; }
        /// <summary>The mine or ferry this unit is hidden inside, off the map.</summary>
        public Unit? Inside { get; internal set; }
        public int InsideCount { get; internal set; }
        // ---- Naval.cs: automatic fishing order (gc_obj_order_type_fishing) ----
        internal bool FishingActive, FishReturning, FishHasDock;
        internal float FishRemainder, FishDockX, FishDockZ;
        internal Unit? FishPort;
        /// <summary>True while a fisher ship runs its automatic fishing order.</summary>
        public bool IsFishing => FishingActive;
        /// <summary>True while a full fisher is sailing back to its port to drop food.</summary>
        public bool ReturningFromFishing => FishingActive && FishReturning;
        /// <summary>Ferry cargo room: the script transport value plus ferry.1's single_inside upgrade.</summary>
        public int TransportCapacity => Naval.TransportCapacity(this);
        internal float Progress, WorkLeft, JobX, JobZ;
        /// <summary>Which of the site's builder points this peasant stands at, -1 for none yet.</summary>
        internal int BuildSlot = -1;
        internal bool Stamped;   // its footprint is currently blocked in the path grid
        internal int StampSide;  // for a gate: the side its stamped footprint is open to (0 = closed to everyone)
        internal float DeathAt;  // building death timer: game time when the footprint is un-stamped (OnDestroy equivalent)
        internal Job Job;
        internal ResourceNode? Node;
        internal Unit? Site;
        internal Unit? SwungAt;   // the site this builder has already swung at (its first swing there starts late)
        /// <summary>Production orders (gc_obj_order_type_produce), head first: each carries remaining amount or -1 infinite and progress.</summary>
        internal List<ProductionOrder>? Produce;
        /// <summary>Upgrades this building is researching, in order; the head has taken <see cref="ResearchProgress"/> of its time.</summary>
        internal Queue<UpgradeType>? Research;
        internal float ResearchProgress, ResearchWait;
        /// <summary>Individual upgrades done here (TObj.individual.upglevel) and what they added (peasants a mine takes).</summary>
        public int UpgLevel { get; internal set; }
        public int AddAbsorber { get; internal set; }
        public Squad? Squad { get; internal set; }
        /// <summary>No job, no order, no target, not inside a building: free for new work.</summary>
        public bool Idle => Job == Job.None && !HasGoal && Target == null && Inside == null && !Type.IsBuilding;
        public bool Training => Produce != null && Produce.Count > 0;
        /// <summary>The sid of the order at the head of the production queue, or null.</summary>
        public string? TrainingHead => Training ? Produce![0].Sid : null;
        /// <summary>How far the unit at the head of the queue is made, 0 to 1.</summary>
        public float TrainFraction => Training ? Math.Min(1, Produce![0].Progress) : 0;
        /// <summary>Head progress for a panel icon: the head order's progress when it produces <paramref name="sid"/>, else 0.</summary>
        public float TrainFractionOf(string sid) => TrainingHead == sid ? TrainFraction : 0;
        /// <summary>The upgrade being researched at the head of the queue, or null.</summary>
        public string? ResearchHead => Research != null && Research.Count > 0 ? Research.Peek().Id : null;
        /// <summary>How far the head upgrade of the research queue is done, 0 to 1.</summary>
        public float ResearchFraction => Research != null && Research.Count > 0 ? Math.Min(1, ResearchProgress) : 0;
        /// <summary>True while an upgrade is queued or being researched here.</summary>
        public bool IsResearching => Research != null && Research.Count > 0;
        /// <summary>The production orders (head first): sid, remaining amount or -1 infinite, progress and the owned count paid at ordering.</summary>
        public IReadOnlyList<ProductionOrder> ProductionOrders => Produce ?? (IReadOnlyList<ProductionOrder>)Array.Empty<ProductionOrder>();
        /// <summary>The unit types waiting in the queue, head first (an infinite order appears once; use <see cref="Queued(string)"/> and <see cref="InfiniteQueued(string)"/> for panel totals).</summary>
        public IEnumerable<UnitType> Queued()
        {
            if (Produce == null) yield break;
            foreach (var o in Produce)
            {
                if (o.Amount < 0) { yield return o.Type; continue; }
                for (var i = 0; i < o.Amount; i++) yield return o.Type;
            }
        }
        /// <summary>How many finite units of this sid wait in the training queue (infinite orders are counted by <see cref="InfiniteQueued"/>).</summary>
        public int Queued(string sid)
        {
            var n = 0;
            if (Produce != null) foreach (var o in Produce) if (o.Sid == sid && o.Amount > 0) n += o.Amount;
            return n;
        }
        /// <summary>How many infinite orders of this sid wait in the training queue (gc_obj_order_produce_infinite = -1).</summary>
        public int InfiniteQueued(string sid)
        {
            var n = 0;
            if (Produce != null) foreach (var o in Produce) if (o.Sid == sid && o.Amount < 0) n++;
            return n;
        }
        /// <summary>True when this building has an endless order for <paramref name="sid"/>.</summary>
        public bool IsInfinite(string sid) => InfiniteQueued(sid) > 0;
        /// <summary>The upgrades waiting in the research queue, head first.</summary>
        public IEnumerable<UpgradeType> QueuedResearch() => Research ?? (IEnumerable<UpgradeType>)Array.Empty<UpgradeType>();
        /// <summary>How many queued research orders have this upgrade id (usually 0 or 1).</summary>
        public int ResearchQueued(string upgradeId)
        {
            var n = 0;
            if (Research != null) foreach (var up in Research) if (up.Id == upgradeId) n++;
            return n;
        }
        /// <summary>0-based position of an upgrade in the research queue (0 is being researched), or -1 when not queued.</summary>
        public int ResearchPosition(string upgradeId)
        {
            if (Research == null) return -1;
            var i = 0;
            foreach (var up in Research) { if (up.Id == upgradeId) return i; i++; }
            return -1;
        }
        /// <summary>The resource type (PlayerState.Food, Wood, ...) this unit is gathering, 0 when it is not gathering.</summary>
        public int GatheringType => Job == Job.Gather && Node != null ? Node.Type : 0;
        /// <summary>The foundation this unit is building, null when it is not.</summary>
        public Unit? BuildSite => Job == Job.Build ? Site : null;
        /// <summary>The finished building this unit is repairing, null when it is not.</summary>
        public Unit? RepairSite => Job == Job.Repair ? Site : null;
        /// <summary>How far a foundation is built, 0 to 1 (1 once it stands).</summary>
        public float BuildProgress => Built ? 1 : Progress;
        /// <summary>The mine this unit is walking into or working in, null when it is not.</summary>
        public Unit? MineSite => Job == Job.Mine ? Site : null;
        /// <summary>What a drawn unit should be doing: the clip family to play.</summary>
        public UnitActivity Activity => Dead ? UnitActivity.Dead : Phase != Phase.None ? UnitActivity.Attack : Walking ? UnitActivity.Walk : Job == Job.Gather || Job == Job.Build || Job == Job.Repair ? UnitActivity.Work : UnitActivity.Idle;
    }

    internal enum Phase { None, Prepare, Cycle }

    public enum UnitActivity { Idle, Walk, Attack, Work, Dead }

    /// <summary>
    /// The simulation: 32 ticks per second, one seeded random stream, units in id order. The same seed and the same
    /// calls give the same game on the same machine (ground rule 5). Rules follow the game's unit scripts
    /// (<c>units/unit.inc</c>, <c>_misc_DoDamage</c>); what is simplified is listed in docs/sim.md.
    /// </summary>
    public sealed partial class World
    {
        public const int TicksPerSecond = 32;              // gc_frames_to_time = 1/32
        public const float Dt = 1f / TicksPerSecond;
        private const float BucketSize = 2;
        private const int ScanCell = 4;                    // gc_scangrid_size, two buckets wide
        private const float MeleeRadius = 3.5f;            // gc_unit_meleeattackradius
        private const float RunAwayDistance = 3.5f;        // gc_unit_runawaydist
        private const float TurnStepInterval = 0.05f;   // acl TrackPointTurnStep period
        private const float TurnStartDelay = 0.04f;   // shortcut: measured offset of the first step (turn_musketeer rows), not read from the script
        // shortcut: ships wait longer before their first turn step (inertia, SetCustomCollisionInertia); fitted to the frigate with and without engaca.28 (turn 4.10 s and 2.98 s measured, ours 3.91 and 2.75 without it)
        private const float ShipTurnStartDelay = 0.24f;
        private const float CorpseAim = 20f;
        /// <summary>Famine (units/unit.inc/nothing.inc): a hungry unit dies when _misc_RandomInt (0..32767) is under 5 on easy difficulty, the editor's default. fitted to 0.14 s (deaths of 300 musketeers in 60 s: 21, 16, 19), the unit state interval itself is not public.</summary>
        private const float FamineCheckInterval = 0.14f;
        private const int FamineChance = 5;
        private const float RunAwayDelay = 1.3f;           // gc_unit_runawaydelay
        // shortcut: the original's archers stand and shoot while pikemen close in (a third of them still between 18 and 24 s, ours almost none),
        // so they back off only after standing through a whole shot cycle. The script offers no such rule; measured on c_archer_pike.
        private const float ArcherRunAwayDelay = 3.0f;
        private const float CaptureCheckInterval = 1.875f, CaptureArtInterval = 0.475f;   // gc_unit_TimeCheckCapture, gc_unit_TimeCheckCaptureArt
        private const float CaptureRadius = 214 / 53.3333333f, CaptureBlockShotRadius = 160 / 53.3333333f, ProtectionRadius = 426 / 53.3333333f;   // gc_gameplay_*radius, pixels to tiles
        private const int SlowDeathHp = 1999, SlowDeathRandom = 300;   // gc_BuildingSlowDeathHP, gc_BuildingSlowDeathRandom
        private const float EpsilonDistance = 0.25f;       // gc_objectEpsilonDist (the engine's stopping radius)
        // shortcut: the engine's epsilon angle (GetGameObjectEpsilonAngleByHandle) is not public; 5 degrees until measured
        private const float FacingEpsilon = (float)(5 * Math.PI / 180);

        private readonly SimRandom _rng;
        private readonly DelphiRandom _random;
        private readonly List<Unit> _units = new List<Unit>();
        private readonly Dictionary<long, List<Unit>> _buckets = new Dictionary<long, List<Unit>>();
        private readonly List<List<Unit>> _bucketPool = new List<List<Unit>>();
        private readonly Dictionary<long, ScanCellData> _scanCells = new Dictionary<long, ScanCellData>();
        private readonly List<ScanCellData> _scanCellPool = new List<ScanCellData>();

        private sealed class ScanCellData
        {
            public readonly List<Unit> ById = new List<Unit>();
            public readonly List<Unit> ByPlayerId = new List<Unit>();
            public ulong PlayerMask;
            public bool Overflow;

            public void Reset()
            {
                ById.Clear(); ByPlayerId.Clear(); PlayerMask = 0; Overflow = false;
            }
        }

        public World(int seed, PathGrid? grid = null)
        {
            _rng = new SimRandom(seed);
            _random = new DelphiRandom(unchecked((uint)seed));
            Grid = grid;
        }

        private int[] _team = Array.Empty<int>();
        /// <summary>Lobby rule gates (0 = original default).</summary>
        public int CaptureMode { get; set; }
        public int CannonMode { get; set; }
        public int MarketMode { get; set; }
        /// <summary>Peace time ends at this game time (seconds); attacks and capture are blocked before it.</summary>
        public float PeaceUntil { get; set; }
        public bool IsPeace => Time < PeaceUntil;

        /// <summary>friendly team id per player; 0 or missing means FFA (only the player themself is friendly).</summary>
        public void SetTeams(IReadOnlyList<int> teams)
        {
            _team = new int[teams.Count];
            for (var i = 0; i < teams.Count; i++) _team[i] = teams[i];
        }

        public int TeamOf(int player) => player >= 0 && player < _team.Length ? _team[player] : 0;
        public bool AreAllies(int a, int b) => a == b || (a >= 0 && b >= 0 && TeamOf(a) != 0 && TeamOf(a) == TeamOf(b));

        /// <summary>The land grid; ships use its <see cref="PathGrid.ForWater"/> grid for their hull.</summary>
        public PathGrid? Grid { get; }

        private PathGrid? GridFor(Unit u)
        {
            if (Grid == null || !u.Type.Water) return Grid;
            // shortcut: the hull is a disc of the type's radius rounded down to half tiles; the engine's ship collision isn't public, check channels in P6
            return Grid.ForWater(Naval.HullClearance(u.Type));
        }
        public IReadOnlyList<Unit> Units => _units;
        public int Tick { get; private set; }
        public float Time => Tick * Dt;

        public Unit Spawn(UnitType type, int player, float x, float z, float facing = 0)
        {
            var u = new Unit(_units.Count, TypeFor(type, player), player, x, z, (float)_rng.Next()) { Facing = facing };
            u.NextSearch = u.UniqRnd * 0.15f;   // spreads the first searches like the script's per-unit step
            if (u.Type.Water) u.TurnClock = -ShipTurnStartDelay;
            u.NextCapture = u.UniqRnd * (u.Type.BArtillery ? CaptureArtInterval : CaptureCheckInterval);
            _units.Add(u);
            Register(u, +1);
            StampBuilding(u);
            return u;
        }

        /// <summary>Blocks the building's collision mask cells (docs/behavior/buildings.md); no mask, no block. Walls and gates write the wall tag 95; a finished gate's cells pass its owner's side (team or player) only, an unfinished gate blocks everyone.</summary>
        private void StampBuilding(Unit b)
        {
            if (!b.Type.IsBuilding || b.Stamped || Grid == null) return;
            var cells = b.Type.MaskCells(b.X, b.Z);
            if (cells.Length == 0) return;
            var tag = b.Type.BWall ? PathGrid.CollisionTagWall : PathGrid.CollisionTagBuilding;
            if (b.Type.BGate)
            {
                b.StampSide = b.Built ? SideOf(b.Player) : 0;
                foreach (var (cx, cz) in cells) Grid.AddGate(Grid.CellOf(cx, cz), b.StampSide, tag);
            }
            else
            {
                foreach (var (cx, cz) in cells) Grid.AddBlock(Grid.CellOf(cx, cz), tag);
            }
            b.Stamped = true;
        }

        /// <summary>Team/player key for gate passability: a shared team id, or a unique negative key per player in FFA. Never 0.</summary>
        private int SideOf(int player)
        {
            var team = TeamOf(player);
            return team != 0 ? team : -(player + 1);
        }

        /// <summary>
        /// Re-stamps a gate's footprint when it finishes building or changes owner (opens for the new owner's side).
        /// shortcut: the original keeps a built gate closed (collision tag 95) until its owner toggles it with the panel's open/close
        /// gate buttons (visual_stage_0 open, visual_none closed; _misc_OpenCloseGates draws wall tag 95 or 0 for everyone). The sim has
        /// no gate open/close command/UI yet, so a finished gate passes its owner's team/player and blocks everyone else, and an
        /// unfinished gate blocks everyone.
        /// </summary>
        private void RestampGate(Unit b)
        {
            if (!b.Stamped || Grid == null || !b.Type.BGate) return;
            var cells = b.Type.MaskCells(b.X, b.Z);
            var tag = PathGrid.CollisionTagWall;
            foreach (var (cx, cz) in cells) Grid.RemoveGate(Grid.CellOf(cx, cz), b.StampSide, tag);
            b.StampSide = SideOf(b.Player);
            foreach (var (cx, cz) in cells) Grid.AddGate(Grid.CellOf(cx, cz), b.StampSide, tag);
        }

        /// <summary>
        /// Called from Died: ordinary buildings keep their mask stamped through both death visual stages and clear it only in
        /// OnDestroy (death timer in <see cref="StepDeadBuildings"/>). Walls and gates hide at once and clear their footprint in
        /// OnTagStates death (_misc_PrepareDestroyGameObject); only their object removal waits gc_unit_deathtime_3 = 4 s.
        /// </summary>
        private void UnstampBuilding(Unit b)
        {
            if (!b.Stamped) return;
            if (b.Type.IsBuilding && !b.Type.BWall)
            {
                if (b.DeathAt <= 0) b.DeathAt = Time + BuildingDeathSeconds(b);
                return;
            }
            ReleaseStamp(b);
        }

        private void ReleaseStamp(Unit b)
        {
            if (!b.Stamped) return;
            b.Stamped = false;
            if (Grid == null) return;
            var tag = b.Type.BWall ? PathGrid.CollisionTagWall : PathGrid.CollisionTagBuilding;
            var cells = b.Type.MaskCells(b.X, b.Z);
            if (b.Type.BGate)
            {
                foreach (var (cx, cz) in cells) Grid.RemoveGate(Grid.CellOf(cx, cz), b.StampSide, tag);
                b.StampSide = 0;
            }
            else
            {
                foreach (var (cx, cz) in cells) Grid.RemoveBlock(Grid.CellOf(cx, cz), tag);
            }
        }

        // gc_building_deathtime_0/1 = 30 game seconds each: finished buildings hold the footprint 60 s (_death1 + _death2),
        // mines double it (60 + 60 s); destroyed while under construction skips _death1 and holds 30 s (no mine doubling).
        // gc_building_deathtime_* are game seconds because GameObjectDelayExecuteState passes ftime straight to the scheduler.
        private static float BuildingDeathSeconds(Unit b) =>
            !b.Built ? 30f : b.Type.Usage == 7 ? 120f : 60f;   // 7 = gc_obj_usage_mine

        private void StepDeadBuildings()
        {
            // shortcut: only the footprint lifetime is modelled, not death-stage meshes; walls/gates clear at once (no 4 s DelayDestroy object wait)
            foreach (var u in _units)
            {
                if (!u.Dead || !u.Type.IsBuilding || u.DeathAt <= 0 || Time < u.DeathAt) continue;
                u.DeathAt = 0;
                ReleaseStamp(u);
            }
        }

        /// <summary>Walk to (x, z). With <paramref name="attack"/> the unit fights what it meets on the way (move mode attack).</summary>
        public void Order(Unit u, float x, float z, bool attack = false) => OrderMove(u, x, z, attack, false);

        /// <summary>Attack this unit and nothing else: it turns, walks into range and fires (the engine's attack order, without the enemy search).</summary>
        public void Attack(Unit u, Unit target) => OrderAttack(u, target, false);

        public void SetStandGround(Unit u, bool stand) => u.StandGround = stand;

        private static bool HoldsGround(Unit u) => u.StandGround || (u.Squad != null && u.Squad.StandGround);

        public void Step()
        {
            if (Tick % (5 * TicksPerSecond) == 0) SampleStats();
            Tick++;
            FillBuckets(scanCells: true);
            for (int i = 0, n = _units.Count; i < n; i++)   // units trained this tick start next tick
                if (!_units[i].Dead) Update(_units[i]);
            StepDeadBuildings();
            Separate();
            StepProjectiles();
            StepEconomy();
            ProcessEconomy(Dt);
            StepFields();
            StepSquads();
        }

        public void Run(int ticks) { for (var i = 0; i < ticks; i++) Step(); }

        /// <summary>nothing.inc 716-743: appends population (FarmUsed) and score to every player's history every 5 game seconds, from time 0.</summary>
        private void SampleStats()
        {
            foreach (var pl in _players)
            {
                pl.PopulationSamples.Add(pl.FarmUsed);
                pl.ScoreSamples.Add(pl.Score);
            }
        }

        /// <summary>_misc_DoDamage kill score: the attacker gains twice the victim's score, plus 3x for every unit inside it.</summary>
        private void AddKillScore(Unit attacker, Unit victim)
        {
            var inside = 0;
            foreach (var v in _units) if (v != victim && !v.Dead && v.Inside == victim) inside += v.Type.Score;
            Player(attacker.Player).Score += 2 * victim.Type.Score + 3 * inside;
        }

        /// <summary>Hash of every unit's position and hit points, to check that two runs are identical.</summary>
        public ulong Checksum()
        {
            var h = 14695981039346656037UL;
            void Mix(int v) { h = (h ^ (uint)v) * 1099511628211UL; }
            foreach (var pl in _players) foreach (var r in pl.Res) Mix(r);
            foreach (var u in _units)
            {
                Mix(u.Id); Mix(u.Hp); Mix(BitConverter.SingleToInt32Bits(u.X)); Mix(BitConverter.SingleToInt32Bits(u.Z));
            }
            return h;
        }

        private void Update(Unit u)
        {
            u.Walking = false;
            if (u.Inside != null) return;
            if (!u.Type.IsBuilding && !u.Type.NoHungry && Player(u.Player).Famine)
            {
                u.HungerClock -= Dt;
                if (u.HungerClock <= 0)
                {
                    u.HungerClock += FamineCheckInterval;
                    if (_random.NextFloat() * 32768 < FamineChance) { u.Hp = 0; u.Target = null; Died(u); return; }
                }
            }
            else u.HungerClock = 0;
            if (u.Type.IsBuilding) { StepBuilding(u); return; }
            if (Naval.IsTransport(u.Type)) StepResearch(u);   // individual ferry.1 inside upgrade lives on the ferry itself
            if (u.Type.BCapture && CheckCapture(u)) return;
            if (u.Job != Job.None) { Work(u); u.StandTime = 0; return; }
            if (u.AttackDelay > 0) u.AttackDelay = Math.Max(0, u.AttackDelay - Dt);
            if (IsPeace && u.Target != null) { u.Target = null; u.Phase = Phase.None; }
            if (u.Target != null && u.Target.Dead && u.Type.IsGun && !AreAllies(u.Player, u.Target.Player))
            {
                // shortcut: a gun's locked target stays a target while its body lies there (about 20 s in the original's volleys), shots land on the spot
                if (u.CorpseUntil == 0) u.CorpseUntil = Time + CorpseAim;
                if (Time >= u.CorpseUntil) { u.CorpseUntil = 0; u.Target = null; u.Phase = Phase.None; }
            }
            else if (u.Target != null && (u.Target.Dead || (u.Type.IsHealer ? !AreAllies(u.Player, u.Target.Player) || u.Target.Hp >= u.Target.Type.MaxHp : AreAllies(u.Player, u.Target.Player))))
            { u.Target = null; u.Phase = Phase.None; }

            StepOrders(u);
            if (Naval.IsFisher(u.Type)) StepFishing(u);
            if (u.HasGoal && !u.AttackMove) { WalkToGoal(u); u.StandTime = 0; return; }
            if (u.Running) { RunAway(u); u.StandTime = u.Walking ? 0 : u.StandTime + Dt; return; }   // the run-away order is first in line: no search, no shot; standing starts counting on arrival

            // unit.inc Nothing: idle units look for an enemy every 0.3 to 0.45 s (priests look for a wounded friend, _unit_SearchEnemyInCell scanmode 1)
            if (u.Target == null && Time >= u.NextSearch)
            {
                u.NextSearch = Time + 0.3f + u.UniqRnd * 0.15f;
                u.Target = u.Type.IsHealer ? FindWoundedAlly(u) : FindEnemy(u);
                // _unit_DoSearchVictim: nothing to shoot at past the minimum range, but someone inside it
                if (u.Target == null && !u.Type.IsHealer && u.Type.MinAttackRadius > 0 && CanRunAway(u))
                {
                    var close = NearestEnemyWithin(u, u.Type.MinAttackRadius);
                    if (close != null) StartRunAway(u, close);
                }
                if (u.Running) { RunAway(u); u.StandTime = u.Walking ? 0 : u.StandTime + Dt; return; }
            }
            if (u.Target == null) { if (u.HasGoal) WalkToGoal(u); }
            else Fight(u, u.Target);
            u.StandTime = u.Walking ? 0 : u.StandTime + Dt;
        }

        /// <summary>
        /// <c>_misc_CheckCapture</c>: every capturable unit and building (peasants, guns, capturable buildings) checks every 1.875 s
        /// (artillery 0.475 s). An enemy soldier with <c>bcancapture</c> within 4.0125 tiles takes it unless a friendly <c>bprotector</c>
        /// unit is within 7.9875 tiles; enemy soldiers within 3 tiles block its shots for 100 frames. Hits from the AI use the script's
        /// die rolls (AI-owned targets may die or stay as a 1999-hp slow-death building; captured peasants die for a VeryHard+ AI).
        /// shortcut: one random fitting unit per scan cell as in the script, no teams/ally masks, no scanmode-2 idle auto-capture,
        /// capture refunds queued production/research? not modelled (orders are cleared), no essential_birth rule for units leaving a building.
        /// </summary>
        private bool CheckCapture(Unit u)
        {
            if (!u.Type.BCapture || Time < u.NextCapture || IsPeace) return false;
            if (CaptureMode != 0 && !u.Type.BArtillery) return false;   // non-default lobby Capture values leave only artillery capturable (unit.inc/nothing.inc)
            var interval = u.Type.BArtillery ? CaptureArtInterval : CaptureCheckInterval;
            u.NextCapture = Time + u.UniqRnd + interval;
            int cx = (int)Math.Floor(u.X / ScanCell), cz = (int)Math.Floor(u.Z / ScanCell);
            Unit? capturer = null;
            var block = false;
            var capturerCount = 0;
            int rx = (int)Math.Floor(CaptureRadius / ScanCell) + 1;
            for (var i = cx - rx; i <= cx + rx; i++)
                for (var j = cz - rx; j <= cz + rx; j++)
                {
                    var t = PickInCell(i, j, c => !AreAllies(c.Player, u.Player) && !c.Type.IsBuilding && c.Type.BCanCapture);
                    if (t == null) continue;
                    float dx = t.X - u.X, dz = t.Z - u.Z, d2 = dx * dx + dz * dz;
                    if (d2 >= CaptureRadius * CaptureRadius) continue;
                    capturer = t;
                    capturerCount++;
                    if (d2 < CaptureBlockShotRadius * CaptureBlockShotRadius) block = true;
                }
            if (capturer == null) return false;
            if (u.Type.Usage != UnitType.UsagePeasant && block) u.AttackDelay = Math.Max(u.AttackDelay, 100 * Dt);
            var captured = true;
            var protectorsCount = 0;
            int rp = (int)Math.Floor(ProtectionRadius / ScanCell) + 1;
            for (var i = cx - rp; i <= cx + rp; i++)
                for (var j = cz - rp; j <= cz + rp; j++)
                {
                    var p = PickInCell(i, j, c => AreAllies(c.Player, u.Player) && !c.Type.IsBuilding && c.Type.BProtector);
                    if (p == null) continue;
                    float dx = p.X - u.X, dz = p.Z - u.Z;
                    if (dx * dx + dz * dz >= ProtectionRadius * ProtectionRadius) continue;
                    captured = false;
                    protectorsCount++;
                }
            var oldPl = Player(u.Player);
            var oldEasy = oldPl.Difficulty < 3;   // bEasy: below gc_player_difficulty_veryhard
            if (oldPl.IsAi && u.Type.BArtillery && protectorsCount > 0 &&
                ((capturerCount >= protectorsCount && protectorsCount == 1) || (capturerCount > 3 && protectorsCount == 2) ||
                 (capturerCount > 7 && protectorsCount == 3) || (capturerCount > 10 && protectorsCount == 4)))
            {
                if (!oldEasy || _random.NextFloat() > 0.5) { Kill(u); return true; }
            }
            if (!captured) return false;
            var die = false;
            if (oldPl.IsAi)
            {
                if (u.Type.IsBuilding)
                {
                    if (_random.NextFloat() > 0.25)
                    {
                        if (u.Built && u.Type.BSlowDeath)
                        {
                            if (u.Hp > SlowDeathHp) u.Hp = SlowDeathHp - (int)Math.Floor(_rng.Next() * SlowDeathRandom);
                            return false;
                        }
                        die = true;
                    }
                }
                else if (u.Type.Usage == UnitType.UsagePeasant && !oldEasy) die = true;
                else if (u.Type.Usage == 18) { if (_random.NextFloat() > 0.46875 * 1.25) die = true; }   // gc_obj_usage_supermortar
                else if (u.Type.Usage == 10) { if (_random.NextFloat() > 0.3125 * 1.25) die = true; }    // gc_obj_usage_cannon
                else if (u.Type.Usage == 9) { if (_random.NextFloat() > 0.125 * 1.125) die = true; }     // gc_obj_usage_mortar
                else if (u.Type.Usage == UnitType.UsagePeasant) { if (_random.NextFloat() > 0.546875) die = true; }
            }
            else if (Player(capturer.Player).IsAi && u.Type.Usage == UnitType.UsagePeasant && !oldEasy) die = true;
            if (die) { Kill(u); return true; }
            ChangePlayer(u, capturer.Player);
            return true;
        }

        /// <summary>
        /// <c>_misc_ChangePlayer</c>: move counters, farm, upkeep and mine income to the new owner, clear orders, queues and research;
        /// a captured mine brings its peasants along; a captured unit leaves its squad and stops.
        /// </summary>
        private void ChangePlayer(Unit u, int newPlayer)
        {
            var oldPlayer = u.Player;
            if (u.Type.IsBuilding) ReleaseResearch(u);   // old owner's busy flag is cleared before the building changes hands
            var counted = !u.Type.IsBuilding || u.Built;
            if (counted) Register(u, -1, captured: true);
            u.Player = newPlayer;
            u.Type = TypeFor(u.Type, newPlayer);
            if (counted) Register(u, +1, captured: true);
            if (u.Type.Usage == 7)   // captured mine: insiders change too and their mine income moves with them
            {
                var inside = new List<Unit>();
                foreach (var v in _units) if (!v.Dead && v.Inside == u) inside.Add(v);
                foreach (var v in inside)
                {
                    Register(v, -1, captured: true);
                    v.Player = newPlayer;
                    v.Type = TypeFor(v.Type, newPlayer);
                    Register(v, +1, captured: true);
                }
                for (var i = 0; i < PlayerState.Count; i++)
                {
                    var amount = (i < u.Type.Produce.Length ? u.Type.Produce[i] : 0) * inside.Count;
                    Player(oldPlayer).Income[i] -= amount;
                    Player(newPlayer).Income[i] += amount;
                }
            }
            if (u.Type.IsBuilding)
            {
                if (u.Type.BGate && u.Built) RestampGate(u);
                u.Produce = null;   // shortcut: queued units/research are cleared without refund
                u.Research = null; u.ResearchProgress = 0; u.ResearchWait = 0;   // ReleaseResearch already cleared the old owner's busy entry
                u.Target = null; u.AttackDelay = 0;
            }
            else
            {
                ClearJob(u);
                LeaveSquad(u);
                u.Running = false; u.AttackMove = false; u.Stance = -1;
            }
        }

        /// <summary>One living unit of the scan cell that fits, starting at a random one in id order.</summary>
        private Unit? PickInCell(int cellX, int cellZ, Func<Unit, bool> fits)
        {
            if (!_scanCells.TryGetValue(Key(cellX, cellZ), out var scan)) return null;
            _cell.Clear();
            var byId = scan.ById;
            for (var i = 0; i < byId.Count; i++)
            {
                var t = byId[i];
                if (!t.Dead) _cell.Add(t);
            }
            if (_cell.Count == 0) return null;
            var first = (int)Math.Floor(_random.NextFloat() * _cell.Count);
            for (var k = 0; k < _cell.Count; k++)
            {
                var t = _cell[(first + k) % _cell.Count];
                if (fits(t)) return t;
            }
            return null;
        }

        private void Fight(Unit u, Unit t)
        {
            float dx = t.X - u.X, dz = t.Z - u.Z, dist = (float)Math.Sqrt(dx * dx + dz * dz);
            if (u.Phase == Phase.Prepare)
            {
                if ((u.PhaseLeft -= Dt) > 0) return;
                Hit(u, t, dist);
                u.Phase = Phase.Cycle;
                u.PhaseLeft += u.Weapon!.CycleTime;
                return;
            }
            if (u.Phase == Phase.Cycle)
            {
                if ((u.PhaseLeft -= Dt) > 0) return;
                u.Phase = Phase.None;   // OnAclAnimationReachedAttackEnd: _unit_TryAttack again, this tick
            }

            var w = u.Type.Kills(t.Type.Material) ? PickWeapon(u.Type, dist, t.Type.Mmask) : null;   // bCanTarget
            if (w == null)
            {
                // an ordered capturer still walks up to a capturable target it cannot hurt (town centres, guns); the target's capture check takes it
                if (t.Type.BCapture && u.Type.BCanCapture && !HoldsGround(u))
                {
                    if (dist > CaptureRadius * 0.9f) Walk(u, t.X, t.Z, dist - CaptureRadius * 0.9f);
                    return;
                }
                u.Target = null; return;
            }
            if (dist < w.RangeMin)
            {
                // _unit_TryAttack, bDistanceTooClose: a unit that may move backs off 3.5 tiles (once it walks or has stood 1.3 s),
                // keeping the target; one that stands its ground drops it (res 2)
                // shortcut: the script runs _unit_TryAttack when the attack pause ends, so a shooter only reacts then (measured: the
                // original's front musketeers stood until pikemen were about 4 tiles away, 3.5 tiles inside the minimum range)
                if (HoldsGround(u)) u.Target = null;
                else if (u.AttackDelay <= 0 && CanRunAway(u)) { StartRunAway(u, t); RunAway(u); }
                return;
            }
            if (dist >= w.RangeMax)
            {
                u.Stance = -1;
                if (HoldsGround(u)) { u.Target = null; return; }
                // shortcut: chasing walks straight at the target, not along the path grid; fine in open field, wrong around lakes
                Walk(u, t.X, t.Z, dist - w.RangeMax * 0.9f);
                return;
            }
            var aim = (float)Math.Atan2(dz, dx);
            if (u.Type.ShotFlanks)   // _unit_TryAttack bshotdirection: keep the target on the side it is on, abeam
                aim -= Math.Sign(Math.IEEERemainder(aim - u.Facing, 2 * Math.PI)) >= 0 ? (float)(Math.PI / 2) : -(float)(Math.PI / 2);
            if (!TurnTowards(u, aim)) return;   // _unit_TryAttack: bTurn first
            if (u.AttackDelay > 0 || !Player(u.Player).CanPay(w.Cost)) return;   // _unit_EnoughResForShot
            u.Weapon = w;
            // OnTagStates fires ships on entering the attack state and clears the action immediately.
            if (u.Type.Water)
            {
                Hit(u, t, dist);
                return;
            }
            if (u.Stance != w.Slot && w.PrepareTime > 0)
            {
                u.Stance = w.Slot;
                u.Phase = Phase.Prepare;
                u.PhaseLeft = w.PrepareTime - Dt;   // the clip starts on the tick the state changes
                return;
            }
            u.Stance = w.Slot;
            Hit(u, t, dist);
            u.Phase = Phase.Cycle;
            u.PhaseLeft = w.CycleTime;
        }

        /// <summary>The script lets a shooter back off when it is not standing its ground and has just walked (standtime 0) or stood more than gc_unit_runawaydelay.</summary>
        private static bool CanRunAway(Unit u) =>
            !u.Type.Water && !HoldsGround(u) && (u.StandTime == 0 || u.StandTime > (u.Type.IsArcher ? ArcherRunAwayDelay : RunAwayDelay));   // shortcut: ships never back off

        /// <summary>
        /// <c>_unit_DoRunAway</c>: a move order to the point <c>deltadst</c> straight away from the enemy: 3.5 tiles (gc_unit_runawaydist),
        /// or less when the minimum range is shorter and the enemy is nearly out of it.
        /// </summary>
        private void StartRunAway(Unit u, Unit from)
        {
            float dx = from.X - u.X, dz = from.Z - u.Z, dist = (float)Math.Sqrt(dx * dx + dz * dz);
            var min = u.Type.MinAttackRadius;
            var delta = min > RunAwayDistance ? RunAwayDistance : Math.Min(Math.Max(min - dist, EpsilonDistance * 3), RunAwayDistance);
            if (dist < 1e-6f) { dx = 1; dz = 0; dist = 1; }   // same spot: back off along +x
            u.RunX = u.X - dx / dist * delta;
            u.RunZ = u.Z - dz / dist * delta;
            u.Running = true;
            u.Phase = Phase.None;
            u.Stance = -1;   // after the walk the unit readies its weapon again
            // shortcut: the run goes straight, the script clamps it to the map edge and the mover finds the path
        }

        private void RunAway(Unit u)
        {
            float dx = u.RunX - u.X, dz = u.RunZ - u.Z;
            if (Math.Sqrt(dx * dx + dz * dz) <= u.Type.Speed * Dt) { Place(u, u.RunX, u.RunZ); u.Running = false; return; }
            Walk(u, u.RunX, u.RunZ, float.MaxValue);
            if (!u.Walking) u.Running = false;   // blocked: give up the run
        }

        /// <summary><c>_unit_SearchVictim(0, minattackradius)</c>: the nearest enemy that the unit could kill inside the radius.</summary>
        private Unit? NearestEnemyWithin(Unit u, float radius)
        {
            Unit? best = null;
            var bestDist = radius * radius;
            ForNear(u.X, u.Z, radius, t =>
            {
                if (AreAllies(t.Player, u.Player) || t.Dead || t.Type.IsBuilding || !u.Type.Kills(t.Type.Material)) return;
                float dx = t.X - u.X, dz = t.Z - u.Z, d2 = dx * dx + dz * dz;
                if (d2 < bestDist) { bestDist = d2; best = t; }
            });
            return best;
        }

        /// <summary>Fires from the attack animation callback on land or from OnTagStates for ships.</summary>
        private void Hit(Unit u, Unit t, float dist)
        {
            var w = u.Weapon!;
            if ((t.Dead && !u.Type.IsGun) || dist < w.RangeMin || dist >= w.RangeMax || u.AttackDelay > 0) return;
            Player(u.Player).Pay(w.Cost);   // _unit_ApplyWeaponCost
            // shortcut: a ship's pause runs 0.05 s longer (the original's median intervals: galley 4.740 s for 4.688 s, frigate 2.397 s for 2.344 s, battleship 0.66 s for 0.625 s, yacht 10.98 s for 10.94 s)
            u.AttackDelay = w.Pause + (u.Type.Water ? 0.05f : 0);   // _unit_ApplyAttackPause
            u.Hits++;
            if (w.Kind == UnitType.KindHeal)   // _misc_DoDamage for a priest: hp += damage, no shield or protection; a full target ends the order
            {
                t.Hp = Math.Min(t.Type.MaxHp, t.Hp + w.Damage);
                if (t.Hp >= t.Type.MaxHp) { u.Target = null; u.Phase = Phase.None; u.Stance = -1; }
                return;
            }
            ProjectileType? p = null;
            if (w.ProjectileId != 0 && Projectiles != null) Projectiles.TryGetValue(w.ProjectileId, out p);
            if (p == null || p.Propagation == ProjectileType.Immediate) Apply(u, t, w.Damage, w.Kind);   // melee and the musket's immediate shot
            else Shoot(u, t, w, p);
        }

        private void Apply(Unit attacker, Unit target, int damage, int kind)
        {
            if (target.Dead) return;
            target.Hp -= Damage(attacker, target, damage, kind, _random);
            if (target.Dead)
            {
                attacker.Kills++;
                if (!AreAllies(attacker.Player, target.Player)) AddKillScore(attacker, target);
                target.Target = null;
                Died(target);
            }
        }

        /// <summary>
        /// <c>_misc_DoDamage</c> for a unit hitting a unit, without peace mode: minus 5 for a bullet or arrow on a walking
        /// fast horse, minus the shield and the target squad's shield bonus, plus the attacker squad's damage bonus (not for
        /// fire arrows), minus the armour for the weapon kind, a 5% head shot for bullets and arrows (plus floor(uniqrnd * 500)),
        /// at least 1. Squad bonuses are the formation's, or its hold-mode ones.
        /// </summary>
        public static int Damage(Unit attacker, Unit target, int damage, int kind, DelphiRandom rng)
        {
            var canHeadShot = kind == UnitType.KindArrow || kind == UnitType.KindBullet;
            var fastHorseBullet = canHeadShot && target.Type.Usage == UnitType.UsageFastHorse && target.Walking;
            if (fastHorseBullet) damage -= 5;
            damage -= target.Type.Shield;
            if (target.Squad != null) damage -= target.Squad.AddShield;
            var headShot = canHeadShot && rng.NextFloat() < 0.05 && !fastHorseBullet;
            if (attacker.Squad != null && kind != UnitType.KindFireArrow) damage += attacker.Squad.AddDamage;
            damage -= target.Type.Protection[kind];
            if (headShot) damage += (int)Math.Floor(attacker.UniqRnd * 500);
            return Math.Max(1, damage);
        }

        /// <summary>Turns at the unit's turn rate; true once it faces <paramref name="angle"/> within the epsilon.</summary>
        private static bool TurnTowards(Unit u, float angle)
        {
            var diff = (float)Math.IEEERemainder(angle - u.Facing, 2 * Math.PI);
            if (Math.Abs(diff) <= FacingEpsilon) { u.TurnClock = -(u.Type.Water ? ShipTurnStartDelay : TurnStartDelay); return true; }
            // acl TrackPointTurnStep: the actor turns one step every 50 ms, not smoothly (turning 30 degrees took 1.30 s against 1.09 s straight ahead)
            if (u.Type.TurnRate > 0 && (u.TurnClock += Dt) < TurnStepInterval) return false;
            if (u.Type.TurnRate > 0) u.TurnClock -= TurnStepInterval;
            var step = u.Type.TurnRate > 0 ? u.Type.TurnRate * (float)(Math.PI / 180) * TurnStepInterval : float.MaxValue;
            if (Math.Abs(diff) <= step) { u.Facing = angle; return true; }
            u.Facing += Math.Sign(diff) * step;
            return false;
        }

        /// <summary><c>_unit_GetWeaponToAttackIndex</c>: the first weapon whose range holds the distance, else the one whose range is nearest.</summary>
        private static WeaponType? PickWeapon(UnitType type, float dist, int targetMmask)
        {
            WeaponType? nearest = null;
            var nearestGap = float.MaxValue;
            foreach (var w in type.Weapons)
            {
                // shortcut: the script's second pass would still offer a weapon with an attack mask to other targets; the original's archers
                // never hit men with the fire arrow (every hit on pikemen is an arrow's 19), so it is kept for what its mask names
                if (w.AttMask != 0 && (w.AttMask & targetMmask) == 0) continue;
                if (dist < w.DetectMin || dist > w.DetectMax) continue;
                if (dist >= w.RangeMin && dist < w.RangeMax) return w;
                var gap = Math.Min(Math.Abs(w.RangeMin - dist), Math.Abs(w.RangeMax - dist));
                if (gap < nearestGap) { nearest = w; nearestGap = gap; }
            }
            return nearest;
        }

        /// <summary>
        /// <c>_unit_SearchVictimOnProgress</c> → <c>_unit_SearchEnemyScanCells</c>: one random enemy per 4-tile scan cell
        /// (soldiers and guns its kill mask allows), then the nearest by distance; melee units weigh each candidate by
        /// 1 + 0.125 per unit already attacking it, so attackers spread out. Ranged units that have not stood still for
        /// 0.25 s reach 3 * uniqrnd tiles less.
        /// </summary>
        private Unit? FindEnemy(Unit u)
        {
            if (IsPeace) return null;
            // shortcut: guns and anything searching past 5 cells use the script's long-range random-cell search; we scan every cell for them too
            float search = u.Type.SearchRadius, min = u.Type.MinAttackRadius;
            if (HoldsGround(u))
            {
                var range = 0f;
                foreach (var weapon in u.Type.Weapons) range = Math.Max(range, weapon.RangeMax);
                search = Math.Min(search, range);
            }
            var melee = min < MeleeRadius;
            var ship = u.Type.Water;   // _unit_SearchEnemyScanCellsShips: no max window, 0.1 per attacker, no early stop
            var max = Math.Max(0, melee || ship || u.StandTime > 0.25f || u.Type.IsBuilding ? search : search - 3 * u.UniqRnd);
            float min2 = min * min, max2 = max * max, bestDist = float.MaxValue, bestRel = float.MaxValue;
            Unit? best = null;
            int rx = (int)Math.Floor(search / ScanCell) + 1, cx = (int)Math.Floor(u.X / ScanCell), cz = (int)Math.Floor(u.Z / ScanCell);
            var allyMask = AllyMask(u.Player);
            for (var i = cx - rx; i <= cx + rx; i++)
                for (var j = cz - rx; j <= cz + rx; j++)
                {
                    var t = ship ? ShipCellCandidate(u, i, j) : CellCandidate(u, i, j, allyMask);
                    if (t == null) continue;
                    float dx = t.X - u.X, dz = t.Z - u.Z, d2 = dx * dx + dz * dz;
                    if (d2 <= min2 || (!ship && d2 >= max2)) continue;
                    if (d2 < bestDist) bestDist = d2;
                    var rel = ship ? d2 * (1 + t.Attackers * 0.1f) : melee ? d2 * (1 + t.Attackers * 0.125f) : d2;
                    if (rel >= bestRel) continue;
                    bestRel = rel; best = t;
                    if (melee && bestDist < ScanCell / 2f * (ScanCell / 2f)) goto done;
                }
            done:
            if (best == null) return null;
            float bx = best.X - u.X, bz = best.Z - u.Z;
            return bx * bx + bz * bz < search * search ? best : null;
        }

        /// <summary>_unit_SearchEnemyInCell scanmode 1: the nearest own body-material unit below full hit points within the search radius.</summary>
        private Unit? FindWoundedAlly(Unit u)
        {
            Unit? best = null;
            var bestD = u.Type.SearchRadius * u.Type.SearchRadius;
            ForNear(u.X, u.Z, u.Type.SearchRadius, t =>
            {
                if (t == u || t.Dead || !AreAllies(t.Player, u.Player) || t.Type.IsBuilding || t.Type.Material != 1 || t.Hp >= t.Type.MaxHp) return;
                float dx = t.X - u.X, dz = t.Z - u.Z, d2 = dx * dx + dz * dz;
                if (d2 < bestD) { bestD = d2; best = t; }
            });
            return best;
        }

        private readonly List<Unit> _cell = new List<Unit>();

        private ulong AllyMask(int player)
        {
            var mask = player >= 0 && player < 64 ? 1UL << player : 0UL;
            var team = TeamOf(player);
            if (team == 0) return mask;
            var count = Math.Min(_team.Length, 64);
            for (var p = 0; p < count; p++)
                if (_team[p] == team) mask |= 1UL << p;
            return mask;
        }

        /// <summary><c>_unit_SearchEnemyInCell</c>: per enemy player in order, a random start in its units of the cell, the first that qualifies.</summary>
        private Unit? CellCandidate(Unit u, int cellX, int cellZ, ulong allyMask)
        {
            if (!_scanCells.TryGetValue(Key(cellX, cellZ), out var scan)) return null;
            if (!scan.Overflow && (scan.PlayerMask & ~allyMask) == 0) return null;
            _cell.Clear();
            var source = scan.ByPlayerId;
            for (var i = 0; i < source.Count; i++)
            {
                var t = source[i];
                if (!t.Dead && !AreAllies(t.Player, u.Player)) _cell.Add(t);
            }
            if (_cell.Count == 0) return null;
            for (var start = 0; start < _cell.Count;)
            {
                var end = start;
                while (end < _cell.Count && _cell[end].Player == _cell[start].Player) end++;
                int count = end - start, first = (int)Math.Floor(_random.NextFloat() * count);
                for (var k = 0; k < count; k++)
                {
                    var t = _cell[start + (first + k) % count];
                    if ((t.Type.Mmask & u.Type.Kmask) != 0 && (t.Type.Material == 1 || t.Type.Material == 5)) return t;   // body or iron
                }
                start = end;
            }
            return null;
        }

        /// <summary><c>_unit_SearchEnemyInCellShips</c>: a random start among everyone in the cell, the first enemy it may kill that is a man, an iron thing or a ship.</summary>
        private Unit? ShipCellCandidate(Unit u, int cellX, int cellZ)
        {
            // shortcut: AI ships also take buildings (bsearchbuilding); buildings aren't targets yet
            if (!_scanCells.TryGetValue(Key(cellX, cellZ), out var scan)) return null;
            _cell.Clear();
            var byId = scan.ById;
            for (var i = 0; i < byId.Count; i++)
            {
                var t = byId[i];
                if (t != u && !t.Dead) _cell.Add(t);
            }
            if (_cell.Count == 0) return null;
            var first = (int)Math.Floor(_random.NextFloat() * _cell.Count);
            for (var k = 0; k < _cell.Count; k++)
            {
                var t = _cell[(first + k) % _cell.Count];
                if (!AreAllies(t.Player, u.Player) && (t.Type.Mmask & u.Type.Kmask) != 0 && (t.Type.Material == 1 || t.Type.Material == 5 || t.Type.Water)) return t;
            }
            return null;
        }

        private void WalkToGoal(Unit u)
        {
            float tx = u.GoalX, tz = u.GoalZ, destX = tx, destZ = tz;
            var grid = GridFor(u);
            var side = u.Type.Water ? 0 : SideOf(u.Player);
            if (grid != null)
            {
                if (grid.Blocked(u.X, u.Z, side))
                {
                    // a start point can share a half-tile cell with a tree or stone: step out to the nearest free cell first
                    var (fx, fz) = FreeSpot(grid, u.X, u.Z, side);
                    if (grid.Blocked(fx, fz, side)) { u.HasGoal = false; return; }
                    Place(u, fx, fz);
                }
                int cell = grid.CellOf(u.X, u.Z), goal = grid.CellOf(tx, tz);
                if (goal < 0 || cell < 0) { u.HasGoal = false; return; }
                int[]? field = null;
                if (grid.BlockedFor(goal, side))
                {
                    // the goal cell is blocked (building, tree, stone): go to the nearest free cell next to it
                    goal = NearestOpenCell(grid, goal, cell, out field, side);
                    if (goal < 0) { u.HasGoal = false; return; }
                    (destX, destZ) = grid.CentreOf(goal);
                    tx = destX; tz = destZ;
                }
                if (cell != goal)
                {
                    field ??= grid.Field(goal, cell, side);
                    var next = grid.NextCell(field, cell, side);
                    if (next < 0) { u.HasGoal = false; return; }   // no way there
                    (tx, tz) = grid.CentreOf(next);
                }
            }
            float dx = destX - u.X, dz = destZ - u.Z;
            var left = (float)Math.Sqrt(dx * dx + dz * dz);
            if (left <= u.Type.Speed * Dt)
            {
                Place(u, destX, destZ);
                u.HasGoal = false;
                if (u.Squad != null) u.Facing = u.Squad.Facing;   // in its slot: face the squad's way
                return;
            }
            Walk(u, tx, tz, float.MaxValue);
        }

        /// <summary>
        /// First free cell in rings round <paramref name="goal"/> that is in the same connected land region as
        /// <paramref name="from"/>; -1 when none is (e.g. the target is on another island). Cheap: no field per candidate.
        /// </summary>
        private static int NearestOpenCell(PathGrid grid, int goal, int from, out int[]? field, int side = 0)
        {
            field = null;
            if (from < 0 || goal < 0 || from >= grid.Width * grid.Height || goal >= grid.Width * grid.Height) return -1;
            int gx = goal % grid.Width, gz = goal / grid.Width;
            int fx = from % grid.Width, fz = from / grid.Width;
            if (!grid.BlockedFor(from, side) && Math.Abs(fx - gx) <= 1 && Math.Abs(fz - gz) <= 1) return from;   // already beside it
            if (grid.BlockedFor(from, side)) return -1;
            var labels = grid.ComponentsFor(side);
            var fromLabel = labels[from];
            if (fromLabel == 0) return -1;
            var limit = Math.Max(Math.Max(gx, grid.Width - 1 - gx), Math.Max(gz, grid.Height - 1 - gz));
            int found = -1;
            bool Try(int x, int z)
            {
                if (x < 0 || z < 0 || x >= grid.Width || z >= grid.Height) return false;
                var c = z * grid.Width + x;
                if (labels[c] != fromLabel) return false;
                found = c;
                return true;
            }
            for (var r = 1; r <= limit; r++)
            {
                if (Try(gx, gz - r) || Try(gx, gz + r) || Try(gx - r, gz) || Try(gx + r, gz)) return found;
                for (var dx = -r; dx <= r; dx++)
                {
                    if (dx == 0) continue;
                    if (Try(gx + dx, gz - r) || Try(gx + dx, gz + r)) return found;
                }
                for (var dz = -r + 1; dz <= r - 1; dz++)
                {
                    if (dz == 0) continue;
                    if (Try(gx - r, gz + dz) || Try(gx + r, gz + dz)) return found;
                }
            }
            return -1;
        }

        /// <summary>Nearest cell that is not blocked by terrain or an obstacle, for a unit appearing inside a footprint.</summary>
        private static (float X, float Z) FreeSpot(PathGrid? grid, float x, float z, int side = 0)
        {
            if (grid == null || !grid.Blocked(x, z, side)) return (x, z);
            int cell = grid.CellOf(x, z);
            if (cell < 0) return (x, z);
            int gx = cell % grid.Width, gz = cell / grid.Width;
            var max = Math.Max(grid.Width, grid.Height);
            for (var r = 1; r <= max; r++)
            {
                for (var dx = -r; dx <= r; dx++)
                    for (var dz = -r; dz <= r; dz++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dz) != r) continue;
                        int nx = gx + dx, nz = gz + dz;
                        if (nx < 0 || nz < 0 || nx >= grid.Width || nz >= grid.Height) continue;
                        if (grid.BlockedFor(nz * grid.Width + nx, side)) continue;
                        return grid.CentreOf(nz * grid.Width + nx);
                    }
            }
            return (x, z);
        }

        /// <summary>
        /// True when a land path exists from (x, z) to <paramref name="tx"/>, <paramref name="tz"/>: a free destination cell in the
        /// same connected region, or for a blocked goal (building/tree/footprint) the nearest free cells beside it, the same rule
        /// <see cref="NearestOpenCell"/> uses. Cheap after the grid's regions are built; true when there is no map or the start is blocked.
        /// </summary>
        public bool LandReachableFor(int player, float x, float z, float tx, float tz)
        {
            var grid = Grid;
            if (grid == null) return true;
            var side = SideOf(player);
            int from = grid.CellOf(x, z), goal = grid.CellOf(tx, tz);
            if (from < 0 || goal < 0) return false;
            var labels = grid.ComponentsFor(side);
            var comp = labels[from];
            if (comp == 0) return true;
            if (labels[goal] != 0) return labels[goal] == comp;
            int gx = goal % grid.Width, gz = goal / grid.Width;
            var limit = Math.Max(Math.Max(gx, grid.Width - 1 - gx), Math.Max(gz, grid.Height - 1 - gz));
            var freeRing = -1;
            bool RingHasFree(int r, out bool inComp)
            {
                inComp = false;
                var free = false;
                bool Check(int x, int z)
                {
                    if (x < 0 || z < 0 || x >= grid.Width || z >= grid.Height) return false;
                    var label = labels[z * grid.Width + x];
                    if (label == 0) return false;
                    free = true;
                    return label == comp;
                }
                if (Check(gx, gz - r) || Check(gx, gz + r) || Check(gx - r, gz) || Check(gx + r, gz)) { inComp = true; }
                else
                {
                    for (var dx = -r; dx <= r && !inComp; dx++)
                    {
                        if (dx == 0) continue;
                        if (Check(gx + dx, gz - r) || Check(gx + dx, gz + r)) inComp = true;
                    }
                    for (var dz = -r + 1; dz <= r - 1 && !inComp; dz++)
                    {
                        if (dz == 0) continue;
                        if (Check(gx - r, gz + dz) || Check(gx + r, gz + dz)) inComp = true;
                    }
                }
                return free;
            }
            // the first free ring settles it; a few extra rings cover a footprint split by a wall or a building corner
            for (var r = 1; r <= limit; r++)
            {
                if (RingHasFree(r, out var inComp))
                {
                    if (inComp) return true;
                    if (freeRing < 0) freeRing = r;
                    if (r >= freeRing + 4) return false;
                }
            }
            return false;
        }

        /// <summary>
        /// True when <paramref name="player"/> has no land path from (x, z) to (tx, tz), e.g. an enemy wall line or closed gate
        /// encloses the target. Used by the AI to fall back to attacking the blocking wall.
        /// </summary>
        public bool PathBlockedFor(int player, float x, float z, float tx, float tz)
        {
            var grid = Grid;
            if (grid == null) return false;
            var hasWall = false;
            foreach (var u in _units)
                if (!u.Dead && u.Built && u.Type.BWall) { hasWall = true; break; }
            if (!hasWall) return false;
            var side = SideOf(player);
            int from = grid.CellOf(x, z), goal = grid.CellOf(tx, tz);
            if (from < 0 || goal < 0) return false;
            var labels = grid.ComponentsFor(side);
            if (labels[from] == 0) return true;
            if (labels[goal] == 0) return false;   // a blocked goal is reachable from any free start cell (its own cell is the nearest open one)
            return labels[goal] != labels[from];
        }

        /// <summary>One tick of walking towards (tx, tz), at most <paramref name="maxStep"/> far; slides along blocked cells.</summary>
        private void Walk(Unit u, float tx, float tz, float maxStep)
        {
            float dx = tx - u.X, dz = tz - u.Z, d = (float)Math.Sqrt(dx * dx + dz * dz);
            var step = Math.Min(u.Type.Speed * Dt, Math.Max(0, maxStep));
            if (d < 1e-6f || step <= 0) return;
            u.Phase = Phase.None;
            var heading = (float)Math.Atan2(dz, dx);
            if (u.Type.Water)
            {
                // a ship sails where its bow points: it turns at its turn rate and only makes way once within 45 degrees
                // shortcut: no acceleration or turning circle; the engine's track-point mover for ships isn't public
                TurnTowards(u, heading);
                if (Math.Abs(Math.IEEERemainder(heading - u.Facing, 2 * Math.PI)) > Math.PI / 4) return;
                dx = (float)Math.Cos(u.Facing) * d; dz = (float)Math.Sin(u.Facing) * d;
            }
            else u.Facing = heading;   // shortcut: walking turns at once; the engine turns at the turn step while it walks
            u.Walking = true;
            Place(u, u.X + dx / d * step, u.Z + dz / d * step);
        }

        private void Place(Unit u, float x, float z)
        {
            var grid = GridFor(u);
            var side = u.Type.Water ? 0 : SideOf(u.Player);
            if (grid == null || !grid.Blocked(x, z, side)) { u.X = x; u.Z = z; }
            else if (!grid.Blocked(x, u.Z, side)) u.X = x;
            else if (!grid.Blocked(u.X, z, side)) u.Z = z;
        }

        /// <summary>Pushes overlapping living units apart, half the overlap each (units are discs of their type's radius).</summary>
        private void Separate()
        {
            FillBuckets();
            foreach (var a in _units)
            {
                if (a.Dead || a.Type.IsBuilding) continue;
                var radius = a.Type.Radius * 2;
                int x0 = (int)Math.Floor((a.X - radius) / BucketSize), x1 = (int)Math.Floor((a.X + radius) / BucketSize);
                int z0 = (int)Math.Floor((a.Z - radius) / BucketSize), z1 = (int)Math.Floor((a.Z + radius) / BucketSize);
                for (var bz = z0; bz <= z1; bz++)
                    for (var bx = x0; bx <= x1; bx++)
                    {
                        if (!_buckets.TryGetValue(Key(bx, bz), out var list)) continue;
                        foreach (var b in list)
                        {
                            if (b.Id <= a.Id || b.Dead || b.Type.IsBuilding || b.Type.Water != a.Type.Water) continue;   // ships and men at a shore don't shove
                            float dx = b.X - a.X, dz = b.Z - a.Z, d2 = dx * dx + dz * dz, min = a.Type.Radius + b.Type.Radius;
                            // shortcut: the engine's soft collision between men on the move or in a fight, measured as a smaller disc per type;
                            // units standing about keep the whole radius (they sit 0.55 apart in the original too); enemies always keep the whole radius:
                            // with the smaller disc the two armies of a mirror fight walked through each other and one side won every run (c_pike_mirror)
                            if ((a.Walking || b.Walking || a.Target != null || b.Target != null) && a.Player == b.Player)
                                min = SeparationRadius(a.Type) + SeparationRadius(b.Type);
                            if (d2 >= min * min) continue;
                            var d = (float)Math.Sqrt(d2);
                            float nx = 1, nz = 0;   // same spot: split along x, lower id to the left
                            if (d > 1e-6f) { nx = dx / d; nz = dz / d; }
                            var push = (min - d) / 2;
                            Place(a, a.X - nx * push, a.Z - nz * push);
                            Place(b, b.X + nx * push, b.Z + nz * push);
                        }
                    }
            }
        }

        /// <summary>
        /// The disc a unit keeps clear of its own side while moving or fighting. shortcut: ships never get smaller than 0.9375 tiles,
        /// fitted to five yachts (radius 0.656) that the original holds 1.9 tiles apart, where frigates sit 2 * 0.85 * 1.6875 apart.
        /// </summary>
        private static float SeparationRadius(UnitType t) => t.Water ? Math.Max(t.Radius * t.SeparationScale, 0.9375f) : t.Radius * t.SeparationScale;

        private static long Key(int bx, int bz) => ((long)bx << 32) ^ (uint)bz;

        private void FillBuckets(bool scanCells = false)
        {
            foreach (var list in _buckets.Values) { list.Clear(); _bucketPool.Add(list); }
            _buckets.Clear();
            if (scanCells)
            {
                foreach (var scan in _scanCells.Values) { scan.Reset(); _scanCellPool.Add(scan); }
                _scanCells.Clear();
            }
            foreach (var u in _units)
            {
                if (u.Dead || u.Inside != null) continue;
                var key = Key((int)Math.Floor(u.X / BucketSize), (int)Math.Floor(u.Z / BucketSize));
                if (!_buckets.TryGetValue(key, out var list))
                {
                    if (_bucketPool.Count > 0) { list = _bucketPool[_bucketPool.Count - 1]; _bucketPool.RemoveAt(_bucketPool.Count - 1); }
                    else list = new List<Unit>();
                    _buckets[key] = list;
                }
                list.Add(u);
                if (!scanCells) continue;
                var scanKey = Key((int)Math.Floor(u.X / ScanCell), (int)Math.Floor(u.Z / ScanCell));
                if (!_scanCells.TryGetValue(scanKey, out var scan))
                {
                    if (_scanCellPool.Count > 0) { scan = _scanCellPool[_scanCellPool.Count - 1]; _scanCellPool.RemoveAt(_scanCellPool.Count - 1); }
                    else scan = new ScanCellData();
                    _scanCells[scanKey] = scan;
                }
                scan.ById.Add(u);
                scan.ByPlayerId.Add(u);
                if (u.Player >= 0 && u.Player < 64) scan.PlayerMask |= 1UL << u.Player;
                else scan.Overflow = true;
            }
            if (!scanCells) return;
            foreach (var scan in _scanCells.Values)
                scan.ByPlayerId.Sort((a, b) => a.Player != b.Player ? a.Player.CompareTo(b.Player) : a.Id.CompareTo(b.Id));
        }

        /// <summary>Calls <paramref name="visit"/> for units in the buckets touching the square of half-size r around (x, z), in bucket then id order.</summary>
        private void ForNear(float x, float z, float r, Action<Unit> visit)
        {
            int x0 = (int)Math.Floor((x - r) / BucketSize), x1 = (int)Math.Floor((x + r) / BucketSize);
            int z0 = (int)Math.Floor((z - r) / BucketSize), z1 = (int)Math.Floor((z + r) / BucketSize);
            for (var bz = z0; bz <= z1; bz++)
                for (var bx = x0; bx <= x1; bx++)
                    if (_buckets.TryGetValue(Key(bx, bz), out var list))
                        foreach (var t in list) visit(t);
        }
    }
}
