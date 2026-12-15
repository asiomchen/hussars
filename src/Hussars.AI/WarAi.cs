using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Sim;

namespace Hussars.AI
{
    /// <summary>
    /// A stand-in for <c>progresswarai.inc</c> (4,300 lines of armies, squads, topology zones, walls, ships and diversions): the soldiers that are not in an army
    /// wait at home, and when enough of one kind have gathered (<c>gAIConst.armyMinCount</c>: 36 pikemen, 16 musketeers, 16 horse, 16 grenadiers or archers, 1 cannon or mortar)
    /// they form an army that marches to the nearest enemy and fights (<c>_ai_SmartGamer</c> → <c>_ai_CreateMinimalArmy</c> → <c>_ai_ArmyMakeBattle</c>).
    /// </summary>
    // shortcut: no squads and formations (needs officers), no topology zones (the target is the nearest enemy building, else the nearest enemy unit), no defenders, walls, ships or diversions, one order for the whole army
    public sealed class WarAi
    {
        private sealed class Army
        {
            public readonly List<Unit> Units = new List<Unit>();
            public int Type;
        }

        private const int LightInfantry = 0, ShootInfantry = 1, FastHorse = 2, HardHorse = 3, Cannon = 5, Grenadier = 6, Mortar = 10, ArcherInfantry = 11;
        private static readonly Dictionary<int, int> MinCount = new Dictionary<int, int>
            { [LightInfantry] = 36, [ShootInfantry] = 16, [FastHorse] = 16, [HardHorse] = 16, [Cannon] = 1, [Grenadier] = 16, [Mortar] = 1, [ArcherInfantry] = 16 };
        private static readonly Dictionary<int, int> MaxCount = new Dictionary<int, int>
            { [LightInfantry] = 256, [ShootInfantry] = 256, [FastHorse] = 256, [HardHorse] = 256, [Cannon] = 36, [Grenadier] = 256, [Mortar] = 36, [ArcherInfantry] = 256 };

        private readonly World _world;
        private readonly int _player;
        private readonly (float X, float Z) _start;
        private readonly Dictionary<string, int> _armyTypeOfSid = new Dictionary<string, int>();
        private readonly List<Army> _armies = new List<Army>();

        public WarAi(World world, int player, (float X, float Z) start, AiNation nation)
        {
            _world = world; _player = player; _start = start;
            void Map(int role, int armyType) { var t = nation.Role(role); if (t != null) _armyTypeOfSid[t.Sid] = armyType; }
            Map(AiRole.Infantry17, LightInfantry); Map(AiRole.Pikeman18, LightInfantry);
            Map(AiRole.Musketeer17, ShootInfantry); Map(AiRole.Musketeer18, ShootInfantry);
            Map(AiRole.Reitar, FastHorse); Map(AiRole.Hussar, FastHorse); Map(AiRole.Dragoon17, FastHorse); Map(AiRole.Dragoon18, FastHorse);
            Map(AiRole.Cuirassier, HardHorse); Map(AiRole.Grenadier, Grenadier); Map(AiRole.Archer, ArcherInfantry);
            Map(AiRole.Cannon, Cannon); Map(AiRole.Howitzer, Cannon); Map(AiRole.Mortar, Mortar);
        }

        public int ArmyCount => _armies.Count;
        public int SoldierCount => _world.Units.Count(u => u.Player == _player && !u.Dead && _armyTypeOfSid.ContainsKey(u.Type.Sid));

        public void Think()
        {
            foreach (var a in _armies) a.Units.RemoveAll(u => u.Dead);
            _armies.RemoveAll(a => a.Units.Count == 0);
            FormArmies();
            foreach (var army in _armies) MakeBattle(army);
        }

        /// <summary>_ai_SmartGamer: an army of the first kind that has its minimum free.</summary>
        private void FormArmies()
        {
            var inArmy = new HashSet<Unit>(_armies.SelectMany(a => a.Units));
            var free = _world.Units.Where(u => u.Player == _player && !u.Dead && !inArmy.Contains(u) && _armyTypeOfSid.ContainsKey(u.Type.Sid)).ToList();
            foreach (var type in MinCount.Keys.OrderBy(k => k))
            {
                var ofType = free.Where(u => _armyTypeOfSid[u.Type.Sid] == type).ToList();
                if (ofType.Count < MinCount[type]) continue;
                var army = new Army { Type = type };
                army.Units.AddRange(ofType.Take(MaxCount[type]));
                _armies.Add(army);
                break;
            }
        }

        /// <summary>_ai_ArmyMakeBattle, reduced: march to the nearest enemy building and attack what is there.</summary>
        private void MakeBattle(Army army)
        {
            if (_world.IsPeace) return;
            float cx = army.Units.Average(u => u.X), cz = army.Units.Average(u => u.Z);
            Unit? target = null;
            var best = float.MaxValue;
            foreach (var e in _world.Units)
            {
                if (_world.AreAllies(e.Player, _player) || e.Dead || e.Player < 0) continue;
                if (e.Type.IsBuilding && !e.Built) continue;
                float dx = e.X - cx, dz = e.Z - cz, d = dx * dx + dz * dz - (e.Type.IsBuilding ? 0 : -400f);   // buildings first, near units second
                if (!e.Type.IsBuilding) d += 4000f;
                if (d < best) { best = d; target = e; }
            }
            if (target == null) return;
            foreach (var u in army.Units)
            {
                if (!u.Idle) continue;
                float dx = target.X - u.X, dz = target.Z - u.Z;
                var reach = Math.Max(18f, u.Type.Weapons.Count == 0 ? 0 : u.Type.Weapons.Max(w => w.RangeMax));   // guns shell from their own range
                if (dx * dx + dz * dz < reach * reach) _world.Attack(u, target);
                else _world.Order(u, target.X, target.Z, true);
            }
        }
    }
}
