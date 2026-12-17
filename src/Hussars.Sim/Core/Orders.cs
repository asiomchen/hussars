using System.Collections.Generic;

namespace Hussars.Sim
{
    /// <summary>Persistent order modes that run every tick until replaced or stopped (docs/behavior/orders.md).</summary>
    internal enum OrderMode : byte { None, Guard, Patrol, AttackGround }

    internal enum PendingKind : byte { Move, AttackMove, Attack, AttackGround, Patrol, Guard, Gather, Build, Mine, Repair }

    /// <summary>One queued (Shift) order of a unit; targets are sim objects, so replay stays deterministic.</summary>
    internal struct PendingOrder
    {
        public PendingKind Kind;
        public float X, Z;
        public Unit? Target;
        public ResourceNode? Node;
    }

    public sealed partial class World
    {
        // shortcut: queue capped at 12 entries (gc_obj_MaxOrderCount = 12; the active order is not counted)
        private const int MaxQueuedOrders = 12;
        private const float GuardFollowRadius = 2.5f, GuardStandRadius = 1.8f;
        private const float AttackPointRangeFraction = 0.9f;

        private static bool Busy(Unit u) =>
            u.Job != Job.None || u.HasGoal || u.Running || u.Target != null || u.Mode != OrderMode.None || u.Inside != null;

        private static void ClearStance(Unit u)
        {
            u.Mode = OrderMode.None;
            u.GuardTarget = null;
            u.OrderPlayer = u.Player;
        }

        private static void Enqueue(Unit u, PendingOrder o)
        {
            u.Pending ??= new List<PendingOrder>();
            if (u.Pending.Count < MaxQueuedOrders) u.Pending.Add(o);
        }

        private void Submit(Unit u, PendingOrder o, bool queue)
        {
            if (queue && (Busy(u) || (u.Pending != null && u.Pending.Count > 0))) { Enqueue(u, o); return; }
            if (!queue) u.Pending?.Clear();
            Start(u, o);
        }

        private void Start(Unit u, PendingOrder o)
        {
            CancelFishing(u);
            switch (o.Kind)
            {
                case PendingKind.Move: BeginMove(u, o.X, o.Z, false); break;
                case PendingKind.AttackMove: BeginMove(u, o.X, o.Z, true); break;
                case PendingKind.Attack: BeginAttack(u, o.Target!); break;
                case PendingKind.AttackGround: BeginAttackGround(u, o.X, o.Z); break;
                case PendingKind.Patrol: BeginPatrol(u, o.X, o.Z); break;
                case PendingKind.Guard: BeginGuard(u, o.Target!); break;
                case PendingKind.Gather: ClearStance(u); ClearJob(u); u.Job = Job.Gather; u.Node = o.Node!; u.JobX = o.Node!.X; u.JobZ = o.Node.Z; break;
                case PendingKind.Build: ClearStance(u); ClearJob(u); u.Job = Job.Build; u.Site = o.Target; break;
                case PendingKind.Mine: ClearStance(u); ClearJob(u); u.Job = Job.Mine; u.Site = o.Target; break;
                case PendingKind.Repair: ClearStance(u); ClearJob(u); u.Job = Job.Repair; u.Site = o.Target; break;
            }
        }

        private void BeginMove(Unit u, float x, float z, bool attack)
        {
            ClearStance(u);
            u.StandGround = false;
            if (u.Job != Job.None) ClearJob(u);
            u.GoalX = x; u.GoalZ = z; u.HasGoal = true; u.AttackMove = attack;
            if (!attack) { u.Target = null; u.Phase = Phase.None; }
        }

        private void BeginAttack(Unit u, Unit target)
        {
            ClearStance(u);
            u.StandGround = false;
            if (u.Job != Job.None) ClearJob(u);
            u.HasGoal = false;
            u.Target = target;
            u.Phase = Phase.None;
        }

        private void BeginGuard(Unit u, Unit target)
        {
            ClearStance(u);
            u.Mode = OrderMode.Guard; u.GuardTarget = target; u.OrderPlayer = u.Player;
            u.StandGround = false;
            if (u.Job != Job.None) ClearJob(u);
            u.HasGoal = false; u.AttackMove = false; u.Target = null; u.Phase = Phase.None; u.Running = false;
        }

        private void BeginPatrol(Unit u, float x, float z)
        {
            ClearStance(u);
            u.Mode = OrderMode.Patrol; u.OrderPlayer = u.Player;
            u.PatrolX = u.X; u.PatrolZ = u.Z; u.OrderX = x; u.OrderZ = z; u.PatrolToEnd = true;
            u.StandGround = false;
            if (u.Job != Job.None) ClearJob(u);
            u.GoalX = x; u.GoalZ = z; u.HasGoal = true; u.AttackMove = true;
            u.Target = null; u.Phase = Phase.None; u.Running = false;
        }

        private void BeginAttackGround(Unit u, float x, float z)
        {
            ClearStance(u);
            u.Mode = OrderMode.AttackGround; u.OrderPlayer = u.Player;
            u.OrderX = x; u.OrderZ = z;
            u.StandGround = false;
            if (u.Job != Job.None) ClearJob(u);
            u.GoalX = x; u.GoalZ = z; u.HasGoal = true; u.AttackMove = true;
            u.Target = null; u.Phase = Phase.None; u.Running = false;
        }

        /// <summary>Move to (x, z); with <paramref name="queue"/> the order waits behind the current one (Shift).</summary>
        public void OrderMove(Unit u, float x, float z, bool attack, bool queue) =>
            Submit(u, new PendingOrder { Kind = attack ? PendingKind.AttackMove : PendingKind.Move, X = x, Z = z }, queue);

        /// <summary>Attack a specific target; with <paramref name="queue"/> it waits behind the current order.</summary>
        public void OrderAttack(Unit u, Unit target, bool queue)
        {
            if (IsPeace || target.Dead || AreAllies(u.Player, target.Player)) return;
            Submit(u, new PendingOrder { Kind = PendingKind.Attack, Target = target }, queue);
        }

        public void OrderGather(Unit u, ResourceNode node, bool queue) =>
            Submit(u, new PendingOrder { Kind = PendingKind.Gather, Node = node }, queue);

        public void OrderBuild(Unit u, Unit site, bool queue) =>
            Submit(u, new PendingOrder { Kind = PendingKind.Build, Target = site }, queue);

        public void OrderEnter(Unit u, Unit mine, bool queue) =>
            Submit(u, new PendingOrder { Kind = PendingKind.Mine, Target = mine }, queue);

        public void OrderRepair(Unit u, Unit building, bool queue)
        {
            if (building.Dead || !building.Built || building.Hp >= building.Type.MaxHp || u.Type.Usage != UnitType.UsagePeasant) return;
            Submit(u, new PendingOrder { Kind = PendingKind.Repair, Target = building }, queue);
        }

        public void OrderGuard(Unit u, Unit target, bool queue) =>
            Submit(u, new PendingOrder { Kind = PendingKind.Guard, Target = target }, queue);

        public void OrderPatrol(Unit u, float x, float z, bool queue) =>
            Submit(u, new PendingOrder { Kind = PendingKind.Patrol, X = x, Z = z }, queue);

        /// <summary>Attack-ground / attack-point: walk until the ordered point is in weapon range (engaging enemies on the way) and fire at it.</summary>
        public void OrderAttackGround(Unit u, float x, float z, bool queue) =>
            Submit(u, new PendingOrder { Kind = PendingKind.AttackGround, X = x, Z = z }, queue);

        /// <summary>Queued squad move: every member gets its slot target behind its current order; the squad marker moves at once.</summary>
        public void QueueSquadMove(Squad sq, float x, float z, float facing, bool attack)
        {
            sq.X = x; sq.Z = z; sq.Facing = facing;
            sq.HoldMode = false; sq.HoldProgress = 0;
            for (var i = 0; i < sq.Formation.Height; i++)
                for (var j = 0; j < sq.Formation.Width; j++)
                {
                    var u = sq.Grid[i, j];
                    if (u == null || u.Dead) continue;
                    var (sx, sz) = SlotPosition(sq, i, j);
                    OrderMove(u, sx, sz, attack, true);
                }
        }

        /// <summary><c>_unit_Stop</c>: clear orders, queue, goals and target so the unit stands idle where it is.</summary>
        public void Stop(Unit u)
        {
            CancelFishing(u);
            u.Pending?.Clear();
            ClearStance(u);
            if (u.Job != Job.None) ClearJob(u);
            u.HasGoal = false; u.AttackMove = false; u.Running = false;
            u.Target = null; u.Phase = Phase.None; u.Stance = -1; u.CorpseUntil = 0;
        }

        /// <summary>Called from Update for every living non-building: starts the next queued order when idle and steps the order modes.</summary>
        private void StepOrders(Unit u)
        {
            // a captured unit loses the old owner's orders (ChangePlayer clears the job/queue fields we cannot see there)
            if (u.OrderPlayer != u.Player)
            {
                u.Pending?.Clear();
                u.Mode = OrderMode.None; u.GuardTarget = null; u.OrderPlayer = u.Player;
            }
            if (u.Mode == OrderMode.None && u.Job == Job.None && !u.HasGoal && !u.Running && u.Target == null && u.Inside == null
                && u.Pending != null && u.Pending.Count > 0)
            {
                var next = u.Pending[0];
                u.Pending.RemoveAt(0);
                Start(u, next);
            }
            if (u.Mode == OrderMode.Guard) StepGuard(u);
            else if (u.Mode == OrderMode.Patrol) StepPatrol(u);
            else if (u.Mode == OrderMode.AttackGround) StepAttackGround(u);
        }

        /// <summary>Guard: stay about two tiles from the guarded unit, engage whoever attacks it, and search around itself.</summary>
        // shortcut: guard uses the unit's normal search radius; gc_gameplay_meleeguardmaxsearchdist (2.5 tiles) is not applied yet
        private void StepGuard(Unit u)
        {
            var g = u.GuardTarget;
            if (g == null || g.Dead)
            {
                u.Mode = OrderMode.None; u.GuardTarget = null;
                u.HasGoal = false; u.AttackMove = false;
                return;
            }
            if (u.Target == null && g.Target != null && !g.Target.Dead && !AreAllies(u.Player, g.Target.Player) && u.Type.Kills(g.Target.Type.Material))
            {
                u.Target = g.Target; u.Phase = Phase.None;
            }
            float dx = u.X - g.X, dz = u.Z - g.Z, d = (float)System.Math.Sqrt(dx * dx + dz * dz);
            if (d > GuardFollowRadius)
            {
                float nx = d > 1e-6f ? dx / d : 1, nz = d > 1e-6f ? dz / d : 0;
                u.GoalX = g.X + nx * GuardStandRadius; u.GoalZ = g.Z + nz * GuardStandRadius;
                u.HasGoal = true; u.AttackMove = true;
            }
            else if (u.HasGoal) u.HasGoal = false;
        }

        /// <summary>Patrol: walk between the start point and the ordered point in attack-move mode, fighting on the way.</summary>
        // shortcut: patrol uses attack-move's automatic enemy search instead of _misc_ForceSearchEnemyUseParams
        private void StepPatrol(Unit u)
        {
            if (u.HasGoal || u.Target != null) return;
            u.PatrolToEnd = !u.PatrolToEnd;
            u.GoalX = u.PatrolToEnd ? u.OrderX : u.PatrolX;
            u.GoalZ = u.PatrolToEnd ? u.OrderZ : u.PatrolZ;
            u.HasGoal = true; u.AttackMove = true;
        }

        /// <summary>Attack-ground (attackpoint): close to firing range of the point, then fire the selected projectile weapon at it every pause.</summary>
        private void StepAttackGround(Unit u)
        {
            float dx = u.OrderX - u.X, dz = u.OrderZ - u.Z, dist = (float)System.Math.Sqrt(dx * dx + dz * dz);
            if (!PointWeapon(u.Type, dist, out var w, out var p))
            {
                // no projectile weapon on this type: the order is an attack-move to the point and finishes there
                if (!u.HasGoal && u.Target == null) { u.Mode = OrderMode.None; u.AttackMove = false; }
                return;
            }
            if (u.HasGoal)
            {
                if (dist <= w!.RangeMax * AttackPointRangeFraction) u.HasGoal = false;
                return;
            }
            if (u.Target != null) return;
            if (dist > w!.RangeMax * 1.02f)
            {
                u.GoalX = u.OrderX; u.GoalZ = u.OrderZ; u.HasGoal = true; u.AttackMove = true;
                return;
            }
            var aim = (float)System.Math.Atan2(dz, dx);
            if (!TurnTowards(u, aim)) return;
            if (u.AttackDelay > 0 || !Player(u.Player).CanPay(w.Cost)) return;
            Player(u.Player).Pay(w.Cost);
            u.Weapon = w; u.Hits++;
            u.AttackDelay = w.Pause;
            // shortcut: no dispersion on the ordered point; buildings only take a direct hit through the usual blast rules
            Create(p!, u, w, u.X, 0.05f, u.Z, u.OrderX, u.OrderZ);
        }

        /// <summary>Weapon and its projectile for firing at a ground point, or false when the unit has no projectile weapon.</summary>
        private bool PointWeapon(UnitType type, float dist, out WeaponType? weapon, out ProjectileType? projectile)
        {
            weapon = null; projectile = null;
            if (Projectiles == null) return false;
            var bestGap = float.MaxValue;
            foreach (var w in type.Weapons)
            {
                if (w.Damage <= 0 || w.Kind == UnitType.KindHeal || w.RangeMax <= 0 || w.ProjectileId == 0) continue;
                if (!Projectiles.TryGetValue(w.ProjectileId, out var p) || p.Inert) continue;
                if (dist >= w.RangeMin && dist < w.RangeMax) { weapon = w; projectile = p; return true; }
                var gap = System.Math.Min(System.Math.Abs(w.RangeMin - dist), System.Math.Abs(w.RangeMax - dist));
                if (gap < bestGap) { bestGap = gap; weapon = w; projectile = p; }
            }
            return weapon != null;
        }
    }
}
