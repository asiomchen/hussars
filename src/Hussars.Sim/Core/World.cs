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
        public UnitType Type { get; }
        public int Player { get; }
        public float X { get; internal set; }
        public float Z { get; internal set; }
        public int Hp { get; internal set; }
        public bool Dead => Hp <= 0;
        /// <summary>The unit being attacked or chased (the engine's STO).</summary>
        public Unit? Target { get; internal set; }
        public int Kills { get; internal set; }
        /// <summary>Seconds of reload left (TObj.attackdelay).</summary>
        public float AttackDelay { get; internal set; }
        /// <summary>Moved this tick (the walk state tag; fast horses take less bullet damage while walking).</summary>
        public bool Walking { get; internal set; }
        /// <summary>Hits landed, for tests and stats.</summary>
        public int Hits { get; internal set; }

        /// <summary>TObj.uniqrnd: a per-unit random number fixed at birth.</summary>
        internal readonly float UniqRnd;
        internal float NextSearch;
        internal int Stance = -1;                 // weapon slot the unit is readied with, -1 idle
        internal Phase Phase;
        internal float PhaseLeft;
        internal WeaponType? Weapon;
        internal float GoalX, GoalZ;
        internal bool HasGoal, AttackMove;
    }

    internal enum Phase { None, Prepare, Cycle }

    /// <summary>
    /// The simulation: 32 ticks per second, one seeded random stream, units in id order. The same seed and the same
    /// calls give the same game on the same machine (ground rule 5). Rules follow the game's unit scripts
    /// (<c>units/unit.inc</c>, <c>_misc_DoDamage</c>); what is simplified is listed in docs/sim.md.
    /// </summary>
    public sealed class World
    {
        public const int TicksPerSecond = 32;              // gc_frames_to_time = 1/32
        public const float Dt = 1f / TicksPerSecond;
        private const float BucketSize = 2;

        private readonly SimRandom _rng;
        private readonly List<Unit> _units = new List<Unit>();
        private readonly Dictionary<long, List<Unit>> _buckets = new Dictionary<long, List<Unit>>();
        private readonly List<List<Unit>> _bucketPool = new List<List<Unit>>();

        public World(int seed, PathGrid? grid = null)
        {
            _rng = new SimRandom(seed);
            Grid = grid;
        }

        public PathGrid? Grid { get; }
        public IReadOnlyList<Unit> Units => _units;
        public int Tick { get; private set; }
        public float Time => Tick * Dt;

        public Unit Spawn(UnitType type, int player, float x, float z)
        {
            var u = new Unit(_units.Count, type, player, x, z, (float)_rng.Next());
            u.NextSearch = u.UniqRnd * 0.15f;   // spreads the first searches like the script's per-unit step
            _units.Add(u);
            return u;
        }

        /// <summary>Walk to (x, z). With <paramref name="attack"/> the unit fights what it meets on the way (move mode attack).</summary>
        public void Order(Unit u, float x, float z, bool attack = false)
        {
            u.GoalX = x; u.GoalZ = z; u.HasGoal = true; u.AttackMove = attack;
            if (!attack) { u.Target = null; u.Phase = Phase.None; }
        }

        public void Step()
        {
            Tick++;
            FillBuckets();
            foreach (var u in _units)
                if (!u.Dead) Update(u);
            Separate();
        }

        public void Run(int ticks) { for (var i = 0; i < ticks; i++) Step(); }

        /// <summary>Hash of every unit's position and hit points, to check that two runs are identical.</summary>
        public ulong Checksum()
        {
            var h = 14695981039346656037UL;
            void Mix(int v) { h = (h ^ (uint)v) * 1099511628211UL; }
            foreach (var u in _units)
            {
                Mix(u.Id); Mix(u.Hp); Mix(BitConverter.SingleToInt32Bits(u.X)); Mix(BitConverter.SingleToInt32Bits(u.Z));
            }
            return h;
        }

        private void Update(Unit u)
        {
            u.Walking = false;
            if (u.AttackDelay > 0) u.AttackDelay = Math.Max(0, u.AttackDelay - Dt);
            if (u.Target != null && u.Target.Dead) { u.Target = null; u.Phase = Phase.None; }

            if (u.HasGoal && !u.AttackMove) { WalkToGoal(u); return; }

            // unit.inc Nothing: idle units look for an enemy every 0.3 to 0.45 s
            if (u.Target == null && Time >= u.NextSearch)
            {
                u.NextSearch = Time + 0.3f + u.UniqRnd * 0.15f;
                u.Target = FindEnemy(u);
            }
            if (u.Target == null) { if (u.HasGoal) WalkToGoal(u); return; }
            Fight(u, u.Target);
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

            var w = PickWeapon(u.Type, dist);
            if (w == null || dist < w.RangeMin) { u.Target = null; return; }   // too close: the order is cleared (_unit_TryAttack res 2)
            if (dist >= w.RangeMax)
            {
                u.Stance = -1;
                // shortcut: chasing walks straight at the target, not along the path grid; fine in open field, wrong around lakes
                Walk(u, t.X, t.Z, dist - w.RangeMax * 0.9f);
                return;
            }
            if (u.AttackDelay > 0) return;
            u.Weapon = w;
            if (u.Stance != w.Slot && w.PrepareTime > 0)
            {
                u.Stance = w.Slot;
                u.Phase = Phase.Prepare;
                u.PhaseLeft = w.PrepareTime;
                return;
            }
            u.Stance = w.Slot;
            Hit(u, t, dist);
            u.Phase = Phase.Cycle;
            u.PhaseLeft = w.CycleTime;
        }

        /// <summary>OnAclAnimationReachedAttack: the hit lands now if the target is still in reach.</summary>
        private void Hit(Unit u, Unit t, float dist)
        {
            var w = u.Weapon!;
            if (t.Dead || dist < w.RangeMin || dist >= w.RangeMax || u.AttackDelay > 0) return;
            // shortcut: every shot hits at once (the musket's gc_weapon_propagation_immediate); flying projectiles (arrows, cannon) and weapon costs come later
            u.AttackDelay = w.Pause;   // _unit_ApplyAttackPause
            u.Hits++;
            t.Hp -= Damage(u, t, w, _rng);
            if (t.Dead) { u.Kills++; t.Target = null; }
        }

        /// <summary>
        /// <c>_misc_DoDamage</c> for a unit hitting a unit, without squads (formation bonuses) and peace mode:
        /// minus 5 for a bullet or arrow on a walking fast horse, minus the shield, minus the armour for the weapon kind,
        /// a 5% head shot for bullets and arrows (plus floor(uniqrnd * 500)), at least 1.
        /// </summary>
        public static int Damage(Unit attacker, Unit target, WeaponType w, SimRandom rng)
        {
            var damage = w.Damage;
            var canHeadShot = w.Kind == UnitType.KindArrow || w.Kind == UnitType.KindBullet;
            var fastHorseBullet = canHeadShot && target.Type.Usage == UnitType.UsageFastHorse && target.Walking;
            if (fastHorseBullet) damage -= 5;
            damage -= target.Type.Shield;
            var headShot = canHeadShot && rng.Next() < 0.05 && !fastHorseBullet;
            damage -= target.Type.Protection[w.Kind];
            if (headShot) damage += (int)Math.Floor(attacker.UniqRnd * 500);
            return Math.Max(1, damage);
        }

        /// <summary><c>_unit_GetWeaponToAttackIndex</c>: the first weapon whose range holds the distance, else the one whose range is nearest.</summary>
        private static WeaponType? PickWeapon(UnitType type, float dist)
        {
            WeaponType? nearest = null;
            var nearestGap = float.MaxValue;
            foreach (var w in type.Weapons)
            {
                if (dist < w.DetectMin || dist > w.DetectMax) continue;
                if (dist >= w.RangeMin && dist < w.RangeMax) return w;
                var gap = Math.Min(Math.Abs(w.RangeMin - dist), Math.Abs(w.RangeMax - dist));
                if (gap < nearestGap) { nearest = w; nearestGap = gap; }
            }
            return nearest;
        }

        /// <summary>The nearest enemy it can kill within its search radius, not nearer than its minimum attack radius.</summary>
        private Unit? FindEnemy(Unit u)
        {
            // shortcut: plain nearest-first; the script's _unit_SearchEnemy ranks targets further (threat, buildings) and is not ported yet
            var r = u.Type.SearchRadius;
            Unit? best = null;
            var bestD2 = float.MaxValue;
            ForNear(u.X, u.Z, r, t =>
            {
                if (t.Player == u.Player || t.Dead || !u.Type.Kills(t.Type.Material)) return;
                float dx = t.X - u.X, dz = t.Z - u.Z, d2 = dx * dx + dz * dz;
                if (d2 > r * r || d2 < u.Type.MinAttackRadius * u.Type.MinAttackRadius) return;
                if (d2 < bestD2 || (d2 == bestD2 && t.Id < best!.Id)) { best = t; bestD2 = d2; }
            });
            return best;
        }

        private void WalkToGoal(Unit u)
        {
            float tx = u.GoalX, tz = u.GoalZ;
            if (Grid != null)
            {
                int cell = Grid.CellOf(u.X, u.Z), goal = Grid.CellOf(tx, tz);
                if (goal < 0 || cell < 0) { u.HasGoal = false; return; }
                if (cell != goal)
                {
                    var field = Grid.Field(goal);
                    var next = Grid.NextCell(field, cell);
                    if (next < 0) { u.HasGoal = false; return; }   // no way there
                    (tx, tz) = Grid.CentreOf(next);
                }
            }
            float dx = u.GoalX - u.X, dz = u.GoalZ - u.Z;
            var left = (float)Math.Sqrt(dx * dx + dz * dz);
            if (left <= u.Type.Speed * Dt) { Place(u, u.GoalX, u.GoalZ); u.HasGoal = false; return; }
            Walk(u, tx, tz, float.MaxValue);
        }

        /// <summary>One tick of walking towards (tx, tz), at most <paramref name="maxStep"/> far; slides along blocked cells.</summary>
        private void Walk(Unit u, float tx, float tz, float maxStep)
        {
            float dx = tx - u.X, dz = tz - u.Z, d = (float)Math.Sqrt(dx * dx + dz * dz);
            var step = Math.Min(u.Type.Speed * Dt, Math.Max(0, maxStep));
            if (d < 1e-6f || step <= 0) return;
            u.Phase = Phase.None;
            u.Walking = true;
            Place(u, u.X + dx / d * step, u.Z + dz / d * step);
        }

        private void Place(Unit u, float x, float z)
        {
            if (Grid == null || !Grid.Blocked(x, z)) { u.X = x; u.Z = z; }
            else if (!Grid.Blocked(x, u.Z)) u.X = x;
            else if (!Grid.Blocked(u.X, z)) u.Z = z;
        }

        /// <summary>Pushes overlapping living units apart, half the overlap each (units are discs of their type's radius).</summary>
        private void Separate()
        {
            FillBuckets();
            foreach (var a in _units)
            {
                if (a.Dead) continue;
                ForNear(a.X, a.Z, a.Type.Radius * 2, b =>
                {
                    if (b.Id <= a.Id || b.Dead) return;
                    float dx = b.X - a.X, dz = b.Z - a.Z, d2 = dx * dx + dz * dz, min = a.Type.Radius + b.Type.Radius;
                    if (d2 >= min * min) return;
                    var d = (float)Math.Sqrt(d2);
                    float nx = 1, nz = 0;   // same spot: split along x, lower id to the left
                    if (d > 1e-6f) { nx = dx / d; nz = dz / d; }
                    var push = (min - d) / 2;
                    Place(a, a.X - nx * push, a.Z - nz * push);
                    Place(b, b.X + nx * push, b.Z + nz * push);
                });
            }
        }

        private static long Key(int bx, int bz) => ((long)bx << 32) ^ (uint)bz;

        private void FillBuckets()
        {
            foreach (var list in _buckets.Values) { list.Clear(); _bucketPool.Add(list); }
            _buckets.Clear();
            foreach (var u in _units)
            {
                if (u.Dead) continue;
                var key = Key((int)Math.Floor(u.X / BucketSize), (int)Math.Floor(u.Z / BucketSize));
                if (!_buckets.TryGetValue(key, out var list))
                {
                    if (_bucketPool.Count > 0) { list = _bucketPool[_bucketPool.Count - 1]; _bucketPool.RemoveAt(_bucketPool.Count - 1); }
                    else list = new List<Unit>();
                    _buckets[key] = list;
                }
                list.Add(u);
            }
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
