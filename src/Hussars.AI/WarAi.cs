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
    /// </summary>
    // shortcut: no topology zones (the target is the nearest priority enemy, not the land-battle link), no defenders, ships, diversions, merging or retreat, one target for the whole army;
    // walls/gates are the last target tier and a blocking wall line falls back to the nearest built enemy wall/gate (World.PathBlockedFor)
    public sealed class WarAi
    {
        private sealed class Army
        {
            public readonly List<Unit> Units = new List<Unit>();
            public int Type;
        }

        private const int LightInfantry = 0, ShootInfantry = 1, FastHorse = 2, HardHorse = 3, Cannon = 5, Grenadier = 6, Mortar = 10, ArcherInfantry = 11;
        private const int EscortSize = 8;   // shortcut: a screen below every infantry minimum so it forms before its own army steals it (the original attaches guns to nearby armies)
        private static readonly Dictionary<int, int> MinCount = new Dictionary<int, int>
            { [LightInfantry] = 36, [ShootInfantry] = 16, [FastHorse] = 16, [HardHorse] = 16, [Cannon] = 1, [Grenadier] = 16, [Mortar] = 1, [ArcherInfantry] = 16 };
        private static readonly Dictionary<int, int> MaxCount = new Dictionary<int, int>
            { [LightInfantry] = 256, [ShootInfantry] = 256, [FastHorse] = 256, [HardHorse] = 256, [Cannon] = 36, [Grenadier] = 256, [Mortar] = 36, [ArcherInfantry] = 256 };

        private readonly World _world;
        private readonly int _player;
        private readonly (float X, float Z) _start;
        private readonly Dictionary<string, int> _armyTypeOfSid = new Dictionary<string, int>();
        private readonly List<(string Officer, string Drummer)> _officerPairs = new List<(string, string)>();
        private readonly IReadOnlyDictionary<string, Formation>? _formations;
        private readonly List<Army> _armies = new List<Army>();

        public WarAi(World world, int player, (float X, float Z) start, AiNation nation, IReadOnlyDictionary<string, Formation>? formations = null)
        {
            _world = world; _player = player; _start = start; _formations = formations;
            void Map(int role, int armyType) { var t = nation.Role(role); if (t != null) _armyTypeOfSid[t.Sid] = armyType; }
            Map(AiRole.Infantry17, LightInfantry); Map(AiRole.Pikeman18, LightInfantry);
            Map(AiRole.Musketeer17, ShootInfantry); Map(AiRole.Musketeer18, ShootInfantry);
            Map(AiRole.Reitar, FastHorse); Map(AiRole.Hussar, FastHorse); Map(AiRole.Dragoon17, FastHorse); Map(AiRole.Dragoon18, FastHorse);
            Map(AiRole.Cuirassier, HardHorse); Map(AiRole.Grenadier, Grenadier); Map(AiRole.Archer, ArcherInfantry);
            Map(AiRole.UniqInf17, LightInfantry); Map(AiRole.UniqInf18, ShootInfantry);
            Map(AiRole.UniqCav17, FastHorse); Map(AiRole.UniqCav18, HardHorse);
            Map(AiRole.Cannon, Cannon); Map(AiRole.Howitzer, Cannon); Map(AiRole.Mortar, Mortar);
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

        public void Think()
        {
            foreach (var a in _armies) a.Units.RemoveAll(u => u.Dead);
            _armies.RemoveAll(a => !a.Units.Any(u => !u.Dead && _armyTypeOfSid.ContainsKey(u.Type.Sid)));
            var inArmy = new HashSet<Unit>(_armies.SelectMany(a => a.Units));
            FormOfficerSquads(inArmy);
            RefillArmies(inArmy);
            FormArmies(inArmy);
            foreach (var army in _armies) MakeBattle(army);
        }

        private bool IsType(Unit u, int type) => _armyTypeOfSid.TryGetValue(u.Type.Sid, out var t) && t == type;
        private bool IsEscort(Unit u) => _armyTypeOfSid.TryGetValue(u.Type.Sid, out var t) && IsEscortType(t);
        private static bool IsArtilleryType(int type) => type == Cannon || type == Mortar;
        private static bool IsEscortType(int type) => type == LightInfantry || type == ShootInfantry || type == Grenadier;

        private IEnumerable<Unit> FreeUnits(HashSet<Unit> inArmy) =>
            _world.Units.Where(u => !u.Dead && u.Player == _player && !inArmy.Contains(u));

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
            foreach (var m in members) { army.Units.Add(m); inArmy.Add(m); }
            return soldiers;
        }

        /// <summary>_ai_SmartGamer: an army of the first kind that has its minimum free. Guns only form with an infantry screen.</summary>
        private void FormArmies(HashSet<Unit> inArmy)
        {
            foreach (var type in MinCount.Keys.OrderBy(k => k))
            {
                var free = FreeUnits(inArmy).Where(u => IsType(u, type)).OrderBy(u => u.Id).ToList();
                if (free.Count < MinCount[type]) continue;
                if (IsArtilleryType(type) && FreeUnits(inArmy).Count(IsEscort) < EscortSize) continue;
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
                    foreach (var candidate in FreeUnits(inArmy).Where(IsEscort).OrderBy(u => u.Id).ToList())
                    {
                        if (escorts >= EscortSize) break;
                        escorts += TryAdd(army, inArmy, candidate, EscortSize - escorts, IsEscort, allowOversizeSquad: true);
                    }
                    if (escorts == 0)
                    {
                        foreach (var u in army.Units) inArmy.Remove(u);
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
                var type = army.Type;
                var current = CountType(army, type);
                if (current < MaxCount[type])
                {
                    foreach (var candidate in FreeUnits(inArmy).Where(u => IsType(u, type)).OrderBy(u => u.Id).ToList())
                    {
                        current += TryAdd(army, inArmy, candidate, MaxCount[type] - current, u => IsType(u, type));
                        if (current >= MaxCount[type]) break;
                    }
                }
                if (!IsArtilleryType(type)) continue;
                var escorts = CountEscorts(army);
                if (escorts >= EscortSize) continue;
                foreach (var candidate in FreeUnits(inArmy).Where(IsEscort).OrderBy(u => u.Id).ToList())
                {
                    escorts += TryAdd(army, inArmy, candidate, EscortSize - escorts, IsEscort, allowOversizeSquad: true);
                    if (escorts >= EscortSize) break;
                }
            }
        }

        // shortcut: any free escort-type infantry can join an officer squad (the country's officer-to-unit table is session-private); share that table to restrict it
        /// <summary>
        /// _ai_TryCreateOfficerSquad, reduced: the first free officer and its drummer take the largest officer formation that fits the
        /// free infantry of the most common type (the compactness rule picks among equal sizes). Needs the formation table; without it armies stay plain.
        /// </summary>
        private void FormOfficerSquads(HashSet<Unit> inArmy)
        {
            if (_formations == null) return;
            foreach (var (officerSid, drummerSid) in _officerPairs)
            {
                var officer = FreeUnits(inArmy).Where(u => u.Squad == null && u.Type.Sid == officerSid).OrderBy(u => u.Id).FirstOrDefault();
                if (officer == null) continue;
                var drummer = FreeUnits(inArmy).Where(u => u.Squad == null && u.Type.Sid == drummerSid).OrderBy(u => u.Id).FirstOrDefault();
                if (drummer == null) continue;
                var infantry = FreeUnits(inArmy).Where(u => u.Squad == null && IsEscort(u)).ToList();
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
                int tier;
                if (e.Type.IsBuilding)
                {
                    if (!e.Built) continue;
                    tier = e.Type.Usage == 3 ? 0 : e.Type.BWall ? 2 : 1;
                }
                else tier = e.Type.Usage == UnitType.UsagePeasant ? 0 : 1;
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
            if (IsArtilleryType(army.Type) && !alive.Any(IsEscort))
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
