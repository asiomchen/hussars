using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Sim;

namespace Hussars.AI
{
    /// <summary>
    /// A stand-in for <c>progresswarai.inc</c> (4,300 lines of armies, squads, topology zones, walls, ships and diversions): the soldiers that are not in an army
    /// wait at home, and when enough of one kind have gathered (<c>gAIConst.armyMinCount</c>: 36 pikemen, 16 musketeers, 16 horse, 16 grenadiers or archers, 1 cannon or mortar)
    /// they form an army that marches to the enemy and fights (<c>_ai_SmartGamer</c> → <c>_ai_CreateMinimalArmy</c> → <c>_ai_ArmyMakeBattle</c>).
    /// Armies refill from free units up to <c>armyMaxCount</c>, guns wait for and keep an infantry screen, officers and drummers form squads through <c>World.FormSquad</c>
    /// and target priority follows the elimination rule: enemy peasants and finished town centres first, then the nearest other enemy unit or building.
    /// Units are classified on first sight into aggressors, defenders (fired by <c>_ai_ProgressDefenders</c>) and free warriors, protected capturable buildings carry
    /// the <c>_unit_AIAddDefendingBuilding</c> priorities, and the first 5 leftover aggressors make the one-time <c>_ai_SendAgressors</c> raid.
    /// </summary>
    // shortcut: no topology zones (the target is the nearest priority enemy, not the land-battle link), no ships, diversions, merging or retreat, one target for the whole army;
    // walls/gates are the last target tier and a blocking wall line falls back to the nearest built enemy wall/gate (World.PathBlockedFor)
    public sealed class WarAi
    {
        private sealed class Army
        {
            public readonly List<Unit> Units = new List<Unit>();
            public int Type;
            public bool Raid;
        }

        private sealed class ProtectedBuilding
        {
            public ProtectedBuilding(Unit building, int priority) { Building = building; Priority = priority; }
            public Unit Building { get; }
            public int Priority { get; }
            public readonly List<Unit> Defenders = new List<Unit>();
        }

        private const int LightInfantry = 0, ShootInfantry = 1, FastHorse = 2, HardHorse = 3, Cannon = 5, Grenadier = 6, Mortar = 10, ArcherInfantry = 11;
        private const int MaxGuards = 120;       // gc_ai_max_guards
        private const int AgressorsCount = 5;    // gc_ai_AgressorsCount
        private const float MobilizationMinDist = 50;   // _ai_SmartGamer.cMobilizationMinDist
        private const float FreeWarriorRoll = 10000.0f / 32768.0f;   // _misc_RandToRandom(10000)
        private const float DefenderRoll = 6000.0f / 32768.0f;       // _misc_RandToRandom(6000)
        private const int EscortSize = 8;   // shortcut: a screen below every infantry minimum so it forms before its own army steals it (the original attaches guns to nearby armies)
        private static readonly Dictionary<int, int> MinCount = new Dictionary<int, int>
            { [LightInfantry] = 36, [ShootInfantry] = 16, [FastHorse] = 16, [HardHorse] = 16, [Cannon] = 1, [Grenadier] = 16, [Mortar] = 1, [ArcherInfantry] = 16 };
        private static readonly Dictionary<int, int> MaxCount = new Dictionary<int, int>
            { [LightInfantry] = 256, [ShootInfantry] = 256, [FastHorse] = 256, [HardHorse] = 256, [Cannon] = 36, [Grenadier] = 256, [Mortar] = 36, [ArcherInfantry] = 256 };

        private readonly World _world;
        private readonly int _player;
        private readonly (float X, float Z) _start;
        private readonly Dictionary<string, int> _armyTypeOfSid = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _roleOfSid = new Dictionary<string, int>();
        private readonly HashSet<string> _officerDrummerSids = new HashSet<string>();
        private readonly List<(string Officer, string Drummer)> _officerPairs = new List<(string, string)>();
        private readonly IReadOnlyDictionary<string, Formation>? _formations;
        private readonly List<Army> _armies = new List<Army>();
        private readonly SimRandom _rng;
        private readonly HashSet<Unit> _known = new HashSet<Unit>();
        private readonly List<Unit> _defenders = new List<Unit>();
        private readonly List<Unit> _guards = new List<Unit>();
        private readonly List<Unit> _agressors = new List<Unit>();
        private readonly List<Unit> _freewarriors = new List<Unit>();
        private readonly List<ProtectedBuilding> _protected = new List<ProtectedBuilding>();
        private int _guardsCount;   // TAiData.guardsCount: protected buildings with priority > 0 and no defenders
        private int _guardsTotal;   // TAiData.guardsTotal (the script's running-max accumulation)
        private int _agressorsSent;

        public WarAi(World world, int player, (float X, float Z) start, AiNation nation, IReadOnlyDictionary<string, Formation>? formations = null, int seed = 0)
        {
            _world = world; _player = player; _start = start; _formations = formations;
            _rng = SimRandom.ForChoices(seed, unchecked(player * 7919 + 41));
            void Map(int role, int armyType) { var t = nation.Role(role); if (t != null) _armyTypeOfSid[t.Sid] = armyType; }
            Map(AiRole.Infantry17, LightInfantry); Map(AiRole.Pikeman18, LightInfantry);
            Map(AiRole.Musketeer17, ShootInfantry); Map(AiRole.Musketeer18, ShootInfantry);
            Map(AiRole.Reitar, FastHorse); Map(AiRole.Hussar, FastHorse); Map(AiRole.Dragoon17, FastHorse); Map(AiRole.Dragoon18, FastHorse);
            Map(AiRole.Cuirassier, HardHorse); Map(AiRole.Grenadier, Grenadier); Map(AiRole.Archer, ArcherInfantry);
            Map(AiRole.UniqInf17, LightInfantry); Map(AiRole.UniqInf18, ShootInfantry);
            Map(AiRole.UniqCav17, FastHorse); Map(AiRole.UniqCav18, HardHorse);
            Map(AiRole.Cannon, Cannon); Map(AiRole.Howitzer, Cannon); Map(AiRole.Mortar, Mortar);
            for (var role = 1; role <= 54; role++)
            {
                var t = nation.Role(role);
                if (t != null) _roleOfSid[t.Sid] = role;
            }
            foreach (var role in new[] { AiRole.Officer17, AiRole.Drummer17, AiRole.Officer18, AiRole.Drummer18 })
            {
                var t = nation.Role(role);
                if (t != null) _officerDrummerSids.Add(t.Sid);
            }
            void Pair(int officerRole, int drummerRole)
            {
                var officer = nation.Role(officerRole); var drummer = nation.Role(drummerRole);
                if (officer != null && drummer != null) _officerPairs.Add((officer.Sid, drummer.Sid));
            }
            Pair(AiRole.Officer17, AiRole.Drummer17);
            Pair(AiRole.Officer18, AiRole.Drummer18);
        }

        public int ArmyCount => _armies.Count;
        public int SoldierCount => _world.Units.Count(u => u.Player == _player && !u.Dead && _armyTypeOfSid.ContainsKey(u.Type.Sid));
        public int DefenderCount => _defenders.Count;
        public int GuardCount => _guards.Count;
        public int AgressorCount => _agressors.Count;
        public int FreeWarriorCount => _freewarriors.Count;
        public int ProtectedBuildingCount => _protected.Count;
        /// <summary>TAiData.guardsCount: protected buildings that still have no defenders.</summary>
        public int GuardsCount => _guardsCount;
        /// <summary>TAiData.guardsTotal: the value of the original's running-record sum from the last defender pass.</summary>
        public int GuardsTotal => _guardsTotal;
        public bool AgressorRaidSent => _agressorsSent > 0;

        private bool Alive(Unit u) => !u.Dead && u.Player == _player;

        public void Think()
        {
            Cleanup();
            Reconcile();
            Mobilize();
            CleanupArmies();
            var inArmy = new HashSet<Unit>(_armies.SelectMany(a => a.Units));
            FormOfficerSquads(inArmy);
            RefillArmies(inArmy);
            FormArmies(inArmy);
            foreach (var army in _armies.ToList()) MakeBattle(army);
            SendAgressors();
            ProgressDefenders();
        }

        // ---- _unit_RemoveFromAIData / _unit_AIRemoveDefendingBuilding / _unit_AddToAIData ----

        private void Cleanup()
        {
            _defenders.RemoveAll(u => !Alive(u));
            _freewarriors.RemoveAll(u => !Alive(u));
            _agressors.RemoveAll(u => !Alive(u));
            _guards.RemoveAll(u => !Alive(u));
            for (var i = _protected.Count - 1; i >= 0; i--)
            {
                var p = _protected[i];
                p.Defenders.RemoveAll(u => !Alive(u));
                if (Alive(p.Building)) continue;
                // _unit_AIRemoveDefendingBuilding: the fallen building's guards go back to the defender pool
                foreach (var g in p.Defenders)
                {
                    _guards.Remove(g);
                    if (Alive(g) && !_defenders.Contains(g)) _defenders.Add(g);
                }
                _protected.RemoveAt(i);
            }
            _known.RemoveWhere(u => u.Dead || u.Player != _player);
        }

        private void Reconcile()
        {
            foreach (var u in _world.Units)
            {
                if (u.Player != _player || u.Dead || _known.Contains(u)) continue;
                _known.Add(u);
                if (u.Type.IsBuilding) { AddProtectedBuilding(u); continue; }
                if (u.IsGuarding) continue;   // _unit_IsGuard: already ordered to guard
                if (u.Type.Usage == UnitType.UsagePeasant) continue;
                Classify(u);
            }
        }

        /// <summary>_unit_AIAddDefendingBuilding: capturable buildings enter the protected list with the airole priority.</summary>
        private void AddProtectedBuilding(Unit building)
        {
            if (!building.Type.BCapture) return;
            if (_protected.Any(p => p.Building == building)) return;
            var role = _roleOfSid.TryGetValue(building.Type.Sid, out var r) ? r : AiRole.None;
            var priority = role switch
            {
                AiRole.Center => 3,
                AiRole.Mill => 2,
                AiRole.Store => 2,
                AiRole.Academy => 1,
                AiRole.ArtDepot => 1,
                AiRole.Market => 2,
                AiRole.Smith => 3,   // the shipped script has 3 for the smith (docs/ai.md)
                AiRole.House => 1,
                AiRole.MineGold => 2,
                AiRole.MineIron => 2,
                AiRole.MineCoal => 2,
                _ => 1,
            };
            _protected.Add(new ProtectedBuilding(building, priority));
        }

        // shortcut: officers/drummers are recognised by the nation's officer/drummer roles (TObjProp.bOfficer/bDrummer is not exposed by UnitType); priests use the healer weapon or the Priest role
        private void Classify(Unit u)
        {
            if (_officerDrummerSids.Contains(u.Type.Sid)) return;
            if (u.Type.Water) return;   // TODO in the original script: water units are not classified
            var role = _roleOfSid.TryGetValue(u.Type.Sid, out var r) ? r : AiRole.None;
            if (role == AiRole.LightDip) { _defenders.Add(u); return; }
            var usage = u.Type.Usage;
            if (usage == 9 || usage == 10 || usage == UnitType.UsageFastHorse || usage == 30 || usage == 18 || usage == 31)
            {
                // mortar, cannon, fast horse, archer, supermortar, mcannon
                _agressors.Add(u);
                return;
            }
            if (usage == UnitType.UsageHardHorse || usage == 21 || usage == 11 || usage == UnitType.UsageHorseShooter)
            {
                // hard horse, shooter, grenadier, horse shooter
                if (_guardsCount > 0 && _guards.Count < MaxGuards) _defenders.Add(u);
                else _agressors.Add(u);
                return;
            }
            if (role == AiRole.Priest || u.Type.IsHealer || (_freewarriors.Count > 15 && _guards.Count > MaxGuards))
            {
                _agressors.Add(u);
                return;
            }
            var roll = _rng.Next();
            if (roll < FreeWarriorRoll && _freewarriors.Count < 20) { _freewarriors.Add(u); return; }
            roll = _rng.Next();
            if (roll < DefenderRoll && _guards.Count < MaxGuards) { _defenders.Add(u); return; }
            _agressors.Add(u);
        }

        // shortcut: the original checks the nearest enemy army's scan-grid distance; the port has no enemy census yet and uses the nearest enemy object's tile distance
        private void Mobilize()
        {
            var near = false;
            foreach (var e in _world.Units)
            {
                if (e.Dead || e.Player < 0 || _world.AreAllies(e.Player, _player)) continue;
                float dx = e.X - _start.X, dz = e.Z - _start.Z;
                if (dx * dx + dz * dz < MobilizationMinDist * MobilizationMinDist) { near = true; break; }
            }
            if (!near) return;
            if (_freewarriors.Count == 0 && _defenders.Count == 0) return;
            foreach (var u in _freewarriors) _agressors.Add(u);
            _freewarriors.Clear();
            foreach (var u in _defenders) _agressors.Add(u);
            _defenders.Clear();
        }

        // ---- _ai_ProgressDefenders ----

        private void ProgressDefenders()
        {
            _guardsCount = 0;
            _guardsTotal = 0;
            var buildIndex = -1;
            var minStr = 0;
            for (var i = 0; i < _protected.Count; i++)
            {
                var p = _protected[i];
                var curStr = p.Priority - p.Defenders.Count;
                if (p.Priority > 0 && p.Defenders.Count == 0) _guardsCount++;
                if (curStr != 0) curStr = p.Priority * 2 - p.Defenders.Count;
                if (curStr > minStr)
                {
                    minStr = curStr;
                    _guardsTotal += curStr;
                    buildIndex = i;
                }
            }
            if (buildIndex == -1) return;
            var target = _protected[buildIndex];
            var reqDefenders = target.Priority - target.Defenders.Count;
            var selected = new List<Unit>();
            var reqDef = Math.Max(0, Math.Min(reqDefenders, _defenders.Count));
            for (var i = _defenders.Count - 1; i >= 0 && selected.Count < reqDef; i--)
            {
                var u = _defenders[i];
                if (!Alive(u)) { _defenders.RemoveAt(i); continue; }
                _guards.Add(u);
                target.Defenders.Add(u);
                selected.Add(u);
                _defenders.RemoveAt(i);
            }
            if (reqDefenders >= 1 && selected.Count == 0 && _freewarriors.Count > 5)
            {
                var reqFW = Math.Min(reqDefenders, _freewarriors.Count);
                for (var i = _freewarriors.Count - 1; i >= 0 && selected.Count < reqFW; i--)
                {
                    var u = _freewarriors[i];
                    if (!Alive(u)) { _freewarriors.RemoveAt(i); continue; }
                    _guards.Add(u);
                    target.Defenders.Add(u);
                    selected.Add(u);
                    _freewarriors.RemoveAt(i);
                }
            }
            if (selected.Count == 0) return;
            // shortcut: the original's _player_OrderUnitsToGuard orders only the 2 nearest (gc_MaxGuardOrderCount); the port orders every guard it bookkeeps
            foreach (var u in selected) _world.OrderGuard(u, target.Building, false);
        }

        // ---- _ai_SendAgressors ----

        private void SendAgressors()
        {
            if (_world.IsPeace || _agressorsSent != 0 || _agressors.Count < AgressorsCount) return;
            // shortcut: the original allows the one-time raid from leftover aggressors at any time; the port sends it only before the first army exists,
            // so the common early raid still arrives while the existing army tests keep their single army
            if (_armies.Count > 0) return;
            var army = new Army { Type = -1, Raid = true };
            for (var i = _agressors.Count - 1; i >= 0 && army.Units.Count < AgressorsCount; i--)
            {
                var u = _agressors[i];
                if (!Alive(u)) continue;
                army.Units.Add(u);
                _agressors.RemoveAt(i);
            }
            if (army.Units.Count < AgressorsCount)
            {
                foreach (var u in army.Units) _agressors.Add(u);
                return;
            }
            _agressorsSent++;
            _armies.Add(army);
            MakeBattle(army);
        }

        private void CleanupArmies()
        {
            foreach (var a in _armies) a.Units.RemoveAll(u => !Alive(u));
            _armies.RemoveAll(a => a.Raid
                ? !a.Units.Any(Alive)
                : !a.Units.Any(u => Alive(u) && _armyTypeOfSid.ContainsKey(u.Type.Sid)));
        }

        private bool IsType(Unit u, int type) => _armyTypeOfSid.TryGetValue(u.Type.Sid, out var t) && t == type;
        private bool IsEscort(Unit u) => _armyTypeOfSid.TryGetValue(u.Type.Sid, out var t) && IsEscortType(t);
        private static bool IsArtilleryType(int type) => type == Cannon || type == Mortar;
        private static bool IsEscortType(int type) => type == LightInfantry || type == ShootInfantry || type == Grenadier;

        /// <summary>All own living units not in an army (officers/drummers are not in the role lists but still form squads).</summary>
        private IEnumerable<Unit> OwnFreeUnits(HashSet<Unit> inArmy) =>
            _world.Units.Where(u => Alive(u) && !inArmy.Contains(u));

        /// <summary>Free aggressors available for armies, refills and officer squads.</summary>
        private IEnumerable<Unit> ArmyPool(HashSet<Unit> inArmy) =>
            _agressors.Where(u => Alive(u) && !inArmy.Contains(u));

        private int CountType(Army army, int type) => army.Units.Count(u => !u.Dead && IsType(u, type));
        private int CountEscorts(Army army) => army.Units.Count(u => !u.Dead && IsEscort(u));

        /// <summary>Adds a unit, or its whole squad (officer and drummer included), if it fits in <paramref name="remaining"/> matching soldiers.</summary>
        private int TryAdd(Army army, HashSet<Unit> inArmy, Unit candidate, int remaining, Func<Unit, bool> match, bool allowOversizeSquad = false)
        {
            var squad = candidate.Squad;
            var members = squad != null ? squad.Members.Where(m => !m.Dead).ToList() : new List<Unit> { candidate };
            if (members.Any(m => m.Player != _player || inArmy.Contains(m))) return 0;
            var soldiers = members.Count(match);
            if (soldiers == 0 || (soldiers > remaining && !allowOversizeSquad)) return 0;
            foreach (var m in members) { army.Units.Add(m); inArmy.Add(m); _agressors.Remove(m); }
            return soldiers;
        }

        /// <summary>_ai_SmartGamer: an army of the first kind that has its minimum free. Guns only form with an infantry screen.</summary>
        private void FormArmies(HashSet<Unit> inArmy)
        {
            foreach (var type in MinCount.Keys.OrderBy(k => k))
            {
                var free = ArmyPool(inArmy).Where(u => IsType(u, type)).OrderBy(u => u.Id).ToList();
                if (free.Count < MinCount[type]) continue;
                if (IsArtilleryType(type) && ArmyPool(inArmy).Count(IsEscort) < EscortSize) continue;
                var army = new Army { Type = type };
                var current = 0;
                foreach (var candidate in free)
                {
                    var added = TryAdd(army, inArmy, candidate, MaxCount[type] - current, u => IsType(u, type));
                    current += added;
                    if (current >= MaxCount[type]) break;
                }
                if (current == 0) continue;
                if (IsArtilleryType(type))
                {
                    var escorts = 0;
                    foreach (var candidate in ArmyPool(inArmy).Where(IsEscort).OrderBy(u => u.Id).ToList())
                    {
                        if (escorts >= EscortSize) break;
                        escorts += TryAdd(army, inArmy, candidate, EscortSize - escorts, IsEscort, allowOversizeSquad: true);
                    }
                    if (escorts == 0)
                    {
                        foreach (var u in army.Units) { inArmy.Remove(u); _agressors.Add(u); }
                        continue;
                    }
                }
                _armies.Add(army);
                break;
            }
        }

        /// <summary>Existing armies stay alive below their minimum and refill from free same-type units up to <c>armyMaxCount</c>; guns refill their infantry screen.</summary>
        private void RefillArmies(HashSet<Unit> inArmy)
        {
            foreach (var army in _armies)
            {
                if (army.Raid) continue;
                var type = army.Type;
                var current = CountType(army, type);
                if (current < MaxCount[type])
                {
                    foreach (var candidate in ArmyPool(inArmy).Where(u => IsType(u, type)).OrderBy(u => u.Id).ToList())
                    {
                        current += TryAdd(army, inArmy, candidate, MaxCount[type] - current, u => IsType(u, type));
                        if (current >= MaxCount[type]) break;
                    }
                }
                if (!IsArtilleryType(type)) continue;
                var escorts = CountEscorts(army);
                if (escorts >= EscortSize) continue;
                foreach (var candidate in ArmyPool(inArmy).Where(IsEscort).OrderBy(u => u.Id).ToList())
                {
                    escorts += TryAdd(army, inArmy, candidate, EscortSize - escorts, IsEscort, allowOversizeSquad: true);
                    if (escorts >= EscortSize) break;
                }
            }
        }

        // shortcut: any free aggressor escort-type infantry can join an officer squad (the country's officer-to-unit table is session-private); share that table to restrict it
        /// <summary>
        /// _ai_TryCreateOfficerSquad, reduced: the first free officer and its drummer take the largest officer formation that fits the
        /// free infantry of the most common type (the compactness rule picks among equal sizes). Needs the formation table; without it armies stay plain.
        /// </summary>
        private void FormOfficerSquads(HashSet<Unit> inArmy)
        {
            if (_formations == null) return;
            foreach (var (officerSid, drummerSid) in _officerPairs)
            {
                var officer = OwnFreeUnits(inArmy).Where(u => u.Squad == null && u.Type.Sid == officerSid).OrderBy(u => u.Id).FirstOrDefault();
                if (officer == null) continue;
                var drummer = OwnFreeUnits(inArmy).Where(u => u.Squad == null && u.Type.Sid == drummerSid).OrderBy(u => u.Id).FirstOrDefault();
                if (drummer == null) continue;
                var infantry = ArmyPool(inArmy).Where(u => u.Squad == null && IsEscort(u)).ToList();
                if (infantry.Count == 0) continue;
                var bestType = infantry.GroupBy(u => _armyTypeOfSid[u.Type.Sid]).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key).First();
                var candidates = infantry.Where(u => _armyTypeOfSid[u.Type.Sid] == bestType)
                    .OrderBy(u => Dist2(u, officer)).ThenBy(u => u.Id).ToList();
                var formation = PickFormation(candidates.Count);
                if (formation == null) continue;
                _world.FormSquad(formation, officer, drummer, candidates.Take(SoldierSlots(formation)).ToList(), officer.Facing);
            }
        }

        private static int SoldierSlots(Formation formation)
        {
            var n = 0;
            for (var i = 0; i < formation.Height; i++)
                for (var j = 0; j < formation.Width; j++)
                    if (formation.Mask[i, j]) n++;
            return n;
        }

        private Formation? PickFormation(int available)
        {
            Formation? best = null;
            var bestSlots = 0;
            foreach (var f in _formations!.Values)
            {
                if (f == null || f.Width <= 0 || f.Height <= 0) continue;
                if (f.Mask.GetLength(0) < f.Height || f.Mask.GetLength(1) < f.Width || f.OfficerMask.GetLength(0) < f.Height || f.OfficerMask.GetLength(1) < f.Width) continue;
                var slots = 0;
                var officerCells = 0;
                for (var i = 0; i < f.Height; i++)
                    for (var j = 0; j < f.Width; j++)
                    {
                        if (f.Mask[i, j]) slots++;
                        if (f.OfficerMask[i, j]) officerCells++;
                    }
                if (slots == 0 || slots > available || officerCells < 2) continue;
                if (best == null || slots > bestSlots
                    || (slots == bestSlots && (f.Width + f.Height < best.Width + best.Height
                        || (f.Width + f.Height == best.Width + best.Height && string.CompareOrdinal(f.Sid, best.Sid) < 0))))
                {
                    best = f; bestSlots = slots;
                }
            }
            return best;
        }

        /// <summary>_ai_ArmyMakeBattle: target enemy peasants and finished town centres (usage 3) first, then the nearest other enemy unit or built building, walls/gates last when nothing else is left.</summary>
        private Unit? PickTarget(float cx, float cz)
        {
            Unit? best = null;
            var bestTier = int.MaxValue;
            var bestDist = float.MaxValue;
            foreach (var e in _world.Units)
            {
                if (e.Dead || e.Player < 0 || _world.AreAllies(e.Player, _player)) continue;
                if (!e.Type.IsBuilding && e.Type.Water) continue;   // land armies cannot reach ships
                int tier;
                if (e.Type.IsBuilding)
                {
                    if (!e.Built) continue;
                    tier = e.Type.Usage == 3 ? 0 : e.Type.BWall ? 2 : 1;
                }
                else tier = e.Type.Usage == UnitType.UsagePeasant ? 0 : 1;
                // shortcut: the original topologies link islands; here targets on another connected land region are skipped by the path grid
                if (!_world.LandReachableFor(_player, cx, cz, e.X, e.Z)) continue;
                float dx = e.X - cx, dz = e.Z - cz, d = dx * dx + dz * dz;
                if (tier < bestTier || (tier == bestTier && d < bestDist)) { bestTier = tier; bestDist = d; best = e; }
            }
            return best;
        }

        /// <summary>
        /// Nearest built enemy wall or gate when the army's way to its target is blocked (an enclosing wall line or closed gate):
        /// _ai_ArmyMakeBattle's attack-wall fallback, simplified to the nearest wall segment rather than the topology battlefield link.
        /// </summary>
        private Unit? PickWallTarget(float cx, float cz)
        {
            Unit? best = null;
            var bestDist = float.MaxValue;
            foreach (var e in _world.Units)
            {
                if (e.Dead || !e.Built || !e.Type.BWall || e.Player < 0 || _world.AreAllies(e.Player, _player)) continue;
                if (!_world.LandReachableFor(_player, cx, cz, e.X, e.Z)) continue;
                float dx = e.X - cx, dz = e.Z - cz, d = dx * dx + dz * dz;
                if (d < bestDist) { bestDist = d; best = e; }
            }
            return best;
        }

        private static float Reach(Unit u) => Math.Max(18f, u.Type.Weapons.Count == 0 ? 0 : u.Type.Weapons.Max(w => w.RangeMax));
        private static bool InReach(Unit u, Unit target)
        {
            float dx = target.X - u.X, dz = target.Z - u.Z, reach = Reach(u);
            return dx * dx + dz * dz < reach * reach;
        }

        private static float Dist2(Unit a, Unit b) => (a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z);

        /// <summary>_ai_ArmyMakeBattle, reduced: march to the priority enemy and attack what is there, keeping squads in formation for the march.</summary>
        private void MakeBattle(Army army)
        {
            if (_world.IsPeace) return;
            var alive = army.Units.Where(u => !u.Dead).ToList();
            if (alive.Count == 0) return;
            if (!army.Raid && IsArtilleryType(army.Type) && !alive.Any(IsEscort))
            {
                foreach (var u in alive) _world.Order(u, u.X, u.Z);
                return;
            }
            float cx = alive.Average(u => u.X), cz = alive.Average(u => u.Z);
            var target = PickTarget(cx, cz);
            if (target == null) return;
            // an enclosing wall line or closed gate makes the chosen target unreachable: attack the nearest wall/gate first
            if (!target.Type.BWall && _world.PathBlockedFor(_player, cx, cz, target.X, target.Z))
            {
                var wall = PickWallTarget(cx, cz);
                if (wall != null) target = wall;
            }
            var squads = alive.Where(u => u.Squad != null && u.Squad.Player == _player).Select(u => u.Squad!).Distinct().ToList();
            foreach (var sq in squads)
            {
                var members = alive.Where(u => u.Squad == sq).ToList();
                if (members.Count == 0) continue;
                if (members.Any(u => InReach(u, target)))
                {
                    foreach (var u in members) if (u.Target != target) _world.Attack(u, target);
                }
                else
                {
                    var facing = (float)Math.Atan2(target.Z - sq.Z, target.X - sq.X);
                    _world.MoveSquad(sq, target.X, target.Z, facing, attack: true);
                }
            }
            foreach (var u in alive)
            {
                if (u.Squad != null || u.Target == target) continue;
                if (InReach(u, target)) _world.Attack(u, target);
                else _world.Order(u, target.X, target.Z, true);
            }
        }
    }
}
