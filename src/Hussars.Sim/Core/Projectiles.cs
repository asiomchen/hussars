using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Hussars.Sim
{
    /// <summary>A spawn rule of a projectile: count = min + floor(random * (1 + max - min)) picks from <see cref="List"/>.</summary>
    public sealed class SpawnList
    {
        public int Min { get; set; }
        public int Max { get; set; }
        public int[] List { get; set; } = Array.Empty<int>();
        public bool Empty => List.Length == 0;
    }

    /// <summary>One entry of the script's projectile registry (gWeapons after <c>_weapon_Init</c>).</summary>
    public sealed class ProjectileType
    {
        public const int Stand = 0, SlightUp = 1, Random = 2, Fly = 3, Immediate = 4, Angle = 5, Random1 = 6, RandomSimulate = 7;

        public int Id { get; set; }
        public string Sid { get; set; } = "";
        public int Damage { get; set; }
        public float Radius { get; set; }
        /// <summary>gc_weapon_gravity_* code (0..5).</summary>
        public int GravityCode { get; set; }
        public int Propagation { get; set; }
        /// <summary>Launch angle in degrees (propagation angle).</summary>
        public float LaunchAngle { get; set; }
        /// <summary>The script's physvalue, in pixels per frame / 1000 (see <see cref="SpeedTilesPerSecond"/>).</summary>
        public float Speed { get; set; }
        /// <summary>0: explodes where it is created; -1: when it lands; above 0: after that many seconds.</summary>
        public float Time { get; set; }
        /// <summary>The explosion uses the firing unit's weapon damage instead of <see cref="Damage"/> (arrows, grenades).</summary>
        public bool UseOwnerDamage { get; set; }
        public SpawnList Children { get; set; } = new SpawnList();
        /// <summary>Spawned per gc_obj_explmedia_* (index) of what the explosion hit.</summary>
        public SpawnList[] CustomExplosions { get; set; } = Array.Empty<SpawnList>();
        /// <summary>Created together with this one, at its explosion point, aimed at the same target (cannon: fx + ball).</summary>
        public int[] Sync { get; set; } = Array.Empty<int>();

        /// <summary><c>_weapon_InitProjectile</c>: PixelsToTiles(floor(speed * 1000)) * 0.001 * 32.</summary>
        public float SpeedTilesPerSecond => (float)(Math.Floor(Speed * 1000) / 53.3333333 * 0.001 * 32);

        /// <summary><c>_weapon_InitProjectile</c> gravity per code; flying arrows (gravity 2, propagation fly) fall at 11.5.</summary>
        public float Gravity
        {
            get
            {
                if (Propagation == Fly && GravityCode == 2) return 11.5f;
                switch (GravityCode)
                {
                    case 1: return 2.5f;
                    case 2: return 3.75f;
                    case 3: return 7f;
                    case 4: return 9.25f;
                    case 5: return 11.5f;
                    default: return 2f;
                }
            }
        }

        /// <summary>Does nothing a fight can see: no damage and nothing spawned (shot effects, arrows stuck in the ground).</summary>
        public bool Inert => Damage <= 0 && !UseOwnerDamage && Children.Empty && Sync.Length == 0 && CustomExplosions.All(c => c.Empty);

        /// <summary>The registry from the imported gWeapons records (GameData.Weapons), keyed by id.</summary>
        public static Dictionary<int, ProjectileType> FromScript(IEnumerable<IDictionary<string, object?>> weapons)
        {
            SpawnList Spawn(object? o)
            {
                var d = o as IDictionary<string, object?>;
                return new SpawnList { Min = (int)Num(d, "mincount"), Max = (int)Num(d, "maxcount"), List = Ints(d != null && d.TryGetValue("list", out var l) ? l : null) };
            }
            var result = new Dictionary<int, ProjectileType>();
            foreach (var w in weapons)
            {
                var p = new ProjectileType
                {
                    Id = (int)Num(w, "id"),
                    Sid = w.TryGetValue("sid", out var sid) ? sid as string ?? "" : "",
                    Damage = (int)Num(w, "damage"),
                    Radius = (float)Num(w, "radius"),
                    GravityCode = (int)Num(w, "gravity"),
                    Propagation = (int)Num(w, "propagation"),
                    LaunchAngle = (float)Num(w, "angle"),
                    Speed = (float)Num(w, "speed"),
                    Time = (float)Num(w, "time"),
                    UseOwnerDamage = w.TryGetValue("buseownerdamage", out var own) && own is bool b && b,
                    Children = Spawn(w.TryGetValue("childs", out var c) ? c : null),
                    CustomExplosions = (w.TryGetValue("customexplosions", out var ce) && ce is IList l ? l.Cast<object?>() : Enumerable.Empty<object?>()).Select(Spawn).ToArray(),
                    Sync = Ints(w.TryGetValue("syncweaponslist", out var sy) ? sy : null),
                };
                result[p.Id] = p;
            }
            return result;
        }

        private static int[] Ints(object? o) => o is IList l ? l.Cast<object?>().Select(x => (int)Convert.ToDouble(x)).ToArray() : Array.Empty<int>();

        private static double Num(IDictionary<string, object?>? d, string key) =>
            d != null && d.TryGetValue(key, out var v) && v != null && !(v is string) && !(v is IList) && !(v is IDictionary) ? Convert.ToDouble(v) : 0;
    }

    /// <summary>A projectile in flight: a ballistic arc from its launch point (ground is y = 0).</summary>
    internal sealed class Projectile
    {
        public ProjectileType Type = null!;
        public Unit Owner = null!;
        public WeaponType Weapon = null!;
        public float X0, Y0, Z0, Vx, Vy, Vz, G, Age;
        public float AimX, AimZ;
        /// <summary>The building this shot was aimed at (the script's <c>trg</c>); null for everything else.</summary>
        public Unit? Target;
    }

    public sealed partial class World
    {
        private const int MediaDefault = 0, MediaWater = 1, MediaGrass = 4;
        private readonly List<Projectile> _projectiles = new List<Projectile>();
        private readonly List<(float Due, float X, float Z, ProjectileType Type, Unit Owner)> _fragments = new List<(float, float, float, ProjectileType, Unit)>();

        /// <summary>Projectile registry; needed for any weapon with a projectile id other than the immediate musket shot.</summary>
        public IReadOnlyDictionary<int, ProjectileType>? Projectiles { get; set; }

        public int ProjectilesInFlight => _projectiles.Count + _fragments.Count;

        /// <summary><c>_unit_DoProjectile</c>: disperse the aim point, then create the unit's weapon projectile at its feet.</summary>
        private void Shoot(Unit u, Unit t, WeaponType w, ProjectileType p)
        {
            float tx = t.X, tz = t.Z;
            if (w.Dispersion > 0)
            {
                float dx = tx - u.X, dz = tz - u.Z;
                var maxDisp = (float)Math.Sqrt(dx * dx + dz * dz) * w.Dispersion * 53.3333333f / 2000;   // _weapon_CalcShotDispertion
                tx += (1 - (float)_rng.Next() * 2) * maxDisp;
                tz += (1 - (float)_rng.Next() * 2) * maxDisp;
            }
            Create(p, u, w, u.X, 0.05f, u.Z, tx, tz, t.Type.IsBuilding ? t : null);   // only a building is a projectile's target (trg)
        }

        /// <summary><c>_weapon_CreateProjectileByWeaponID</c> + <c>_weapon_InitProjectile</c>. <paramref name="target"/> is the building aimed at.</summary>
        private void Create(ProjectileType p, Unit owner, WeaponType w, float x, float y, float z, float tx, float tz, Unit? target = null)
        {
            if (p.Time == 0) { Explode(p, owner, w, x, y, z, tx, tz, target); return; }   // gc_weapon_time_cPlayOnce
            if (p.Inert) return;
            var pr = new Projectile { Type = p, Owner = owner, Weapon = w, X0 = x, Y0 = y, Z0 = z, G = p.Gravity, AimX = tx, AimZ = tz, Target = target };
            float dx = tx - x, dz = tz - z, d = (float)Math.Sqrt(dx * dx + dz * dz), h = -y;   // targets stand on the ground
            float ux = d > 1e-6f ? dx / d : 0, uz = d > 1e-6f ? dz / d : 0;
            switch (p.Propagation)
            {
                case ProjectileType.Angle:
                {
                    // shortcut: the engine's TXThrowBehaviour is not public; this is the plain ballistic solution for a fixed angle (speed from distance)
                    var a = p.LaunchAngle * Math.PI / 180;
                    var denom = 2 * Math.Cos(a) * Math.Cos(a) * (d * Math.Tan(a) - h);
                    var v = denom > 0 ? (float)Math.Sqrt(pr.G * d * d / denom) : 0;
                    pr.Vx = ux * v * (float)Math.Cos(a); pr.Vz = uz * v * (float)Math.Cos(a); pr.Vy = v * (float)Math.Sin(a);
                    break;
                }
                case ProjectileType.Fly:
                {
                    var s = p.SpeedTilesPerSecond;
                    var tFlight = s > 0 ? d / s : 0;
                    pr.Vx = ux * s; pr.Vz = uz * s;
                    pr.Vy = tFlight > 0 ? (h + pr.G * tFlight * tFlight / 2) / tFlight : 0;
                    break;
                }
                case ProjectileType.Random:
                case ProjectileType.Random1:
                case ProjectileType.RandomSimulate:
                {
                    var s = p.SpeedTilesPerSecond;   // _weapon_ThrowRandom
                    pr.Vx = 2 * ((float)_rng.Next() - 0.5f) * s;
                    pr.Vy = (float)_rng.Next() * s;
                    pr.Vz = 2 * ((float)_rng.Next() - 0.5f) * s;
                    break;
                }
            }
            _projectiles.Add(pr);
        }

        private void StepProjectiles()
        {
            for (var i = 0; i < _projectiles.Count; i++)
            {
                var p = _projectiles[i];
                p.Age += Dt;
                var t = p.Age;
                var timed = p.Type.Time > 0 && t >= p.Type.Time;
                var y = p.Y0 + p.Vy * t - p.G * t * t / 2;
                var landed = p.Type.Propagation != ProjectileType.Stand && y <= 0;
                if (!timed && !landed) continue;
                if (!timed)
                {
                    // landed during this tick: use the exact ground contact
                    var disc = p.Vy * p.Vy + 2 * p.G * p.Y0;
                    if (disc >= 0) t = (p.Vy + (float)Math.Sqrt(disc)) / p.G;
                    y = 0;
                }
                _projectiles.RemoveAt(i--);
                float ex = p.X0 + p.Vx * t, ez = p.Z0 + p.Vz * t;
                // DoExplode: a flying shot keeps its building as target only if it lands on the building's collision cells
                var target = p.Target != null && (p.Type.UseOwnerDamage || OnFootprint(p.Target, ex, ez)) ? p.Target : null;
                Explode(p.Type, p.Owner, p.Weapon, ex, Math.Max(0, y), ez, p.AimX, p.AimZ, target);
            }
            for (var i = 0; i < _fragments.Count; i++)
            {
                var f = _fragments[i];
                if (Time < f.Due) continue;
                _fragments.RemoveAt(i--);
                RoundDamage(f.X, f.Z, f.Type.Radius, f.Type.Damage, f.Owner, 0, simulation: true);
            }
        }

        /// <summary>A projectile can damage a building it targets only for these propagations (<c>_weapon_CheckWeaponTargetable</c>).</summary>
        private static bool Targetable(ProjectileType p) =>
            p.Propagation == ProjectileType.Immediate || p.Propagation == ProjectileType.Fly || p.Propagation == ProjectileType.Angle
            || p.Propagation == ProjectileType.Random || p.Propagation == ProjectileType.RandomSimulate;

        /// <summary>
        /// <c>GetMapCollisionTagInRadius(x, z, 1)</c> = building: the point is on one of the building's collision cells or a cell away.
        /// shortcut: the engine's radius unit is open (buildings.md), taken as 0.75 tiles from a cell centre (cell half-width 0.25 plus 0.5); no mask known: 2 tiles from the centre.
        /// </summary>
        private static bool OnFootprint(Unit b, float x, float z)
        {
            var cells = b.Type.MaskCells(b.X, b.Z);
            if (cells.Length == 0) return (x - b.X) * (x - b.X) + (z - b.Z) * (z - b.Z) < 4;
            foreach (var c in cells)
                if (Math.Abs(c.X - x) <= 0.75f && Math.Abs(c.Z - z) <= 0.75f) return true;
            return false;
        }

        /// <summary>
        /// <c>misc/projectile.inc/DoExplode</c> and <c>DoExplodeCustom</c> (a child exploded in place, which is this method again).
        /// <paramref name="trg"/> is the building the shot hit: it takes the shot's damage directly when the projectile is targetable,
        /// and children that are not random1 or slight-up explode in place on it with their own damage (a mortar's 500, a howitzer's fragments).
        /// shortcut: the nested kinds of DoExplodeCustom (kind none) use the owner weapon's kind; buildings have no protection against either.
        /// shortcut: only a targetable projectile (the ball itself) explodes its children in place on the building. Read literally, the script also lets the
        /// 20 to 40 fragments of the slight-up building blast (PUEXPBLD, 100 damage each) hit it, about 3000 a cannonball against the registry's 340 and a mortar's 500;
        /// that looks unintended, and docs/behavior/combat.md quotes 340 / 500 / 800 as the direct hit. Measure it (`v_*` rows) before enabling the fragments.
        /// </summary>
        private void Explode(ProjectileType p, Unit owner, WeaponType w, float x, float y, float z, float aimX, float aimZ, Unit? trg = null)
        {
            var damage = p.UseOwnerDamage ? w.Damage : p.Damage;
            var media = MediaDefault;
            var skipDead = trg != null && trg.Dead;   // bskipdead: a target that was already dead gets no in-place children
            if (damage > 0)
            {
                if (p.Radius > 0) media = RoundDamage(x, z, p.Radius, damage, owner, w.Kind, simulation: false);
                if (trg != null && !trg.Dead && Targetable(p) && trg != owner) Apply(owner, trg, damage, w.Kind);
            }
            if (media == MediaDefault && trg != null) media = trg.Type.ExplMedia;
            // DoExplode: with no unit hit, a ball that lands on water makes the water explosion (a splash, no blast or shrapnel), else the ground one
            if (media == MediaDefault) media = OnWater(owner, x, z) ? MediaWater : MediaGrass;
            var height = Math.Max(y, 0.0025f);
            var inPlace = !skipDead && Targetable(p);   // shortcut: see Explode summary
            if (media < p.CustomExplosions.Length) Spawn(p.CustomExplosions[media], owner, w, x, height, z, aimX, aimZ, trg, inPlace, customList: true);
            Spawn(p.Children, owner, w, x, height, z, aimX, aimZ, trg, inPlace, customList: false);
            foreach (var id in p.Sync)
                if (Projectiles!.TryGetValue(id, out var s)) Create(s, owner, w, x, y, z, aimX, aimZ, trg);
        }

        /// <summary>RayCastWater, for a ship's shot: with no map every spot is sea; on a map, the water grid says where a hull can float.</summary>
        private bool OnWater(Unit owner, float x, float z)
        {
            if (!owner.Type.Water) return false;   // shortcut: shots from land onto a lake or the sea take the ground explosion until the water height map is read
            var g = GridFor(owner);
            return g == null || !g.Blocked(x, z);
        }

        /// <param name="trg">The live building this explosion hit, or null.</param>
        /// <param name="customList">The list is a custom explosion (in place when targetable) and not the children (in place unless random1 or slight-up).</param>
        private void Spawn(SpawnList list, Unit owner, WeaponType w, float x, float y, float z, float aimX, float aimZ, Unit? trg, bool inPlaceOk, bool customList)
        {
            if (list.Empty) return;
            var count = list.Min + (int)Math.Floor(_rng.Next() * (1 + list.Max - list.Min));
            for (var i = 0; i < count; i++)
            {
                var id = list.List[(int)Math.Floor(_rng.Next() * list.List.Length)];
                if (!Projectiles!.TryGetValue(id, out var child)) continue;
                var random1 = child.Propagation == ProjectileType.Random1;
                var inPlace = inPlaceOk && trg != null && (customList ? Targetable(child) : !random1 && child.Propagation != ProjectileType.SlightUp);
                if (inPlace) Explode(child, owner, w, x, y, z, aimX, aimZ, trg);
                else if (child.Propagation == ProjectileType.RandomSimulate) SimulatePoint(child, owner, x, z);
                else Create(child, owner, w, x, child.Propagation == ProjectileType.SlightUp ? y : Math.Max(y, 0.0025f), z, aimX, aimZ, random1 ? null : trg);
            }
        }

        /// <summary><c>_misc_ProjSimulatePoint</c>: a fragment that is not flown, only lands 0..1.3 tiles away after 0.275..0.64 s.</summary>
        private void SimulatePoint(ProjectileType p, Unit owner, float x, float z)
        {
            // shortcut: the script draws a Gaussian from its own LCG seeded by RandomExt; ours draws from the world stream with the same shape
            var rnd = 0.36 + Clamp(Gauss() * 0.425 / 2, -2, 2);
            if (rnd < 0) rnd = 1 + rnd; else if (rnd > 1) rnd = 1 - (rnd - 1);
            const double minTime = 0.275, maxTime = 0.64, maxDst = 1.3;
            var newMax = minTime + (maxTime - minTime) * 0.5 + (maxTime - minTime) * rnd * 0.5;
            var delta = rnd * (newMax - minTime);
            var due = minTime + delta + _rng.Next() * (newMax - minTime - delta);
            var angle = _rng.Next() * 2 * Math.PI;
            var dst = rnd * maxDst;
            _fragments.Add((Time + (float)due, x + (float)(dst * Math.Cos(angle)), z + (float)(dst * Math.Sin(angle)), p, owner));
        }

        private double Gauss()
        {
            double s, v1, v2;
            do { v1 = 2 * _rng.Next() - 1; v2 = 2 * _rng.Next() - 1; s = v1 * v1 + v2 * v2; } while (s >= 1 || s == 0);
            return v2 * Math.Sqrt(-2 * Math.Log(s) / s);
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

        /// <summary>
        /// <c>_misc_DoRoundDamage</c>: every unit but the owner within r (plus its explradius, except for arrows), friends too,
        /// at most floor(1 + (r / 0.35)^2) of them. Returns the explosion media of the last unit hit that has one.
        /// </summary>
        private int RoundDamage(float x, float z, float r, int damage, Unit owner, int kind, bool simulation)
        {
            var arrow = kind == UnitType.KindArrow && !simulation;
            var media = MediaDefault;
            var hits = new List<Unit>();
            ForNear(x, z, r + 1, t => { if (!t.Dead && t != owner && !t.Type.IsBuilding) hits.Add(t); });   // buildings only take the direct hit of Explode
            hits.Sort((a, b) => b.Id.CompareTo(a.Id));   // the script walks its list from the end
            // shortcut: the script's cap is floor(1 + (r / 0.35)^2) = 2 for an arrow (r 0.375), yet the original's archers land 0.74 hits per
            // shot into a packed block of pikemen against 1.1 with the cap of 2 (100 archers, seed 1); one hit per arrow matches. Not understood.
            int limit = arrow ? 1 : (int)Math.Floor(1 + (r / 0.35) * (r / 0.35)), damaged = 0;
            foreach (var t in hits)
            {
                float dx = t.X - x, dz = t.Z - z, reach = arrow ? r : r + t.Type.ExplRadius;
                if (dx * dx + dz * dz >= reach * reach) continue;
                if (!arrow && t.Type.ExplMedia != MediaDefault) media = t.Type.ExplMedia;
                Apply(owner, t, damage, kind);
                if (++damaged >= limit) break;
            }
            return media;
        }
    }
}
