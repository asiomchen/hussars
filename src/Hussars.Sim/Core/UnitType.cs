using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hussars.Formats;

namespace Hussars.Sim
{
    /// <summary>One weapon slot of a unit type: TObjBase.weapon[i] and TObjProp.weapon[i] of the scripts, distances in tiles, times in seconds.</summary>
    public sealed class WeaponType
    {
        public int Slot { get; set; }
        /// <summary>gc_obj_weapon_kind_*: indexes the target's protection.</summary>
        public int Kind { get; set; }
        public int Damage { get; set; }
        /// <summary>TObjBase.weapon.damageinit, the damage upgrades start from; <c>damage = floor((init + static) * (1 + percent / 100))</c>.</summary>
        public int DamageInit { get; set; }
        public int DamageStatic { get; set; }
        public int DamagePercent { get; set; }
        public float RangeMin { get; set; }
        public float RangeMax { get; set; }
        public float DetectMin { get; set; }
        public float DetectMax { get; set; } = float.MaxValue;
        /// <summary>Reload pause after a hit (TObjBase.weapon.pause); 0 for melee, whose rate is the attack cycle.</summary>
        public float Pause { get; set; }
        /// <summary>The stance change before the first hit: the clips of the acl entry attackN from idle.</summary>
        public float PrepareTime { get; set; }
        /// <summary>Projectile registry id (TObjProp.weapon.weaponid); 0 for melee. See <see cref="ProjectileType"/>.</summary>
        public int ProjectileId { get; set; }
        /// <summary>TObjBase.weapon.dispertion in tiles: the aim point moves by up to distance * dispersion * 53.33 / 2000 in x and z.</summary>
        public float Dispersion { get; set; }
        /// <summary>One attack loop (attackN from attackN). The hit lands at its start (OnAclAnimationReachedAttack is its first item).</summary>
        public float CycleTime { get; set; } = 0.5f;
        /// <summary>Resources each shot takes (TObjProp.weapon.cost, by gc_resource_type_*); muskets 2 iron and 4 coal.</summary>
        public int[] Cost { get; set; } = Array.Empty<int>();
        /// <summary>TObjProp.weapon.attmask: when not 0 the weapon is for targets of these kinds only (the fire arrow: buildings, wood, walls).</summary>
        public int AttMask { get; set; }

        public WeaponType Clone() { var c = (WeaponType)MemberwiseClone(); c.Cost = (int[])Cost.Clone(); return c; }
    }

    /// <summary>The rules the simulation needs from a unit's script records (<c>_unit_InitBase</c>), typed.</summary>
    public sealed class UnitType
    {
        public const int KindPike = 1, KindSword = 2, KindBullet = 3, KindArrow = 5, KindFireArrow = 6, KindHeal = 9;
        public const int UsageFastHorse = 8, UsageHardHorse = 22, UsageHorseShooter = 24, UsagePeasant = 23;   // gc_obj_usage_fasthorse, _hardhorse, _horseshooter
        /// <summary>Attack clips play at the .aaf rate (aaf.md); only walk clips use walkintervalfactor.</summary>
        public const float ClipFps = 32;
        /// <summary>ontagstates.inc: while a unit attacks, <c>animinterval</c> is 0.8, so attack clips (prepare and loop) play at 25.6 frames/s. Measured in the original: pikeman loop 0.611 s (15 frames), musketeer prepare 1.071 s (27 frames).</summary>
        public const float AttackIntervalFactor = 0.8f;

        public string Sid { get; set; } = "";
        public int MaxHp { get; set; }
        public int Shield { get; set; }
        /// <summary>Armour per weapon kind (TObjBase.protection), 10 entries.</summary>
        public int[] Protection { get; set; } = new int[10];
        public float Radius { get; set; } = 0.1875f;
        /// <summary>
        /// How much of <see cref="Radius"/> counts when units push each other apart while they move or fight. Measured in the original
        /// (nearest-neighbour distance of an army): marching and fighting pikemen keep about 0.32 tiles (radius 0.1875, so 0.85 of
        /// the pair's radii); hussars (radius 0.28) pack down to 0.06 to 0.2 tiles.
        /// </summary>
        public float SeparationScale => Usage == UsageFastHorse || Usage == UsageHardHorse || Usage == UsageHorseShooter ? MountedSeparationScale : FootSeparationScale;
        public const float FootSeparationScale = 0.85f, MountedSeparationScale = 0.35f;
        public float SearchRadius { get; set; }
        /// <summary>Enemies nearer than this are not searched for (TObjProp.minattackradius).</summary>
        public float MinAttackRadius { get; set; }
        /// <summary>Raw <c>objprop.vision</c> (0..8): sight radius in tiles is <c>floor(20 + 4 * vision)</c> (<c>_unit_GetVision</c>, measured with run-sight.ps1).</summary>
        public int Vision { get; set; }
        public float VisionRadius => 20f + 4f * Vision;
        /// <summary>Tiles per second (acl walk step; acl.md).</summary>
        public float Speed { get; set; }
        /// <summary>TObjBase.speed: the factor speed upgrades put on the move and turn step intervals (1 = none). <c>1 / (factor * (1 + v / 100))</c> per upgrade, so a second one undoes the first.</summary>
        public float SpeedFactor { get; set; } = 1;
        public int Usage { get; set; }
        public int Material { get; set; } = 1;
        /// <summary>Added to an explosion's radius when it tests this unit (TObjProp.explradius; guns 0.47).</summary>
        public float ExplRadius { get; set; }
        /// <summary>gc_obj_explmedia_* an explosion on this unit counts as (0 default, 5 wood for guns).</summary>
        public int ExplMedia { get; set; }
        /// <summary>What this unit is, as a bit mask (TObjProp.mmask; 2 = soldier, 32 = gun).</summary>
        public int Mmask { get; set; } = 2;
        /// <summary>What it searches for (TObjProp.kmask): an enemy qualifies when <c>enemy.Mmask &amp; Kmask</c> is not 0.</summary>
        public int Kmask { get; set; } = 2;
        /// <summary>Degrees per second: the acl TrackPointTurnStep once per 50 ms (refunit.prop TurnStepInterval). 0 turns at once.</summary>
        public float TurnRate { get; set; }
        /// <summary>Which target materials this unit attacks (TObjProp.cankill).</summary>
        public bool[] CanKill { get; set; } = { false, true };
        /// <summary>Enabled weapons in slot order.</summary>
        public IReadOnlyList<WeaponType> Weapons { get; set; } = Array.Empty<WeaponType>();

        public bool IsBuilding { get; set; }
        /// <summary>A ship (TObjProp.media = gc_obj_media_water): moves on water only, turns before it sails.</summary>
        public bool Water { get; set; }
        /// <summary>A gun (mmask 32): enemy soldiers that get close capture it (<c>_misc_CheckCapture</c>) instead of killing it.</summary>
        public bool IsGun => (Mmask & 32) != 0;
        /// <summary>Shoots arrows (and carries a fire arrow for buildings).</summary>
        public bool IsArcher => Weapons.Any(w => w.Kind == KindArrow);
        /// <summary>Heals wounded friends instead of attacking (priest, pope, mullah, padre).</summary>
        public bool IsHealer => Weapons.Any(w => w.Kind == KindHeal);
        /// <summary>TObjProp.bcapture: peasants, guns and most economy buildings can be taken by an enemy soldier (docs/behavior/combat.md "Capture").</summary>
        public bool BCapture { get; set; }
        /// <summary>TObjProp.bcancapture: a non-building unit that can capture an enemy target.</summary>
        public bool BCanCapture { get; set; }
        /// <summary>TObjProp.bprotector: a non-building unit that keeps a friendly capturable target from being taken.</summary>
        public bool BProtector { get; set; }
        /// <summary>TObjProp.bmarket: a built market opens the trade panel for its human owner.</summary>
        public bool BMarket { get; set; }
        /// <summary>TObjProp.bwall: walls and gates (building defensive structures, usages 12/13).</summary>
        public bool BWall { get; set; }
        /// <summary>TObjProp.bgate: a gate in a wall (BWall is true too).</summary>
        public bool BGate { get; set; }
        /// <summary>TObjProp.bslowdeath: a built building captured from the AI can be left at 1999 hp or less instead of changing owner.</summary>
        public bool BSlowDeath { get; set; }
        /// <summary>TObjProp.bartillery: artillery checks for capture every 0.475 s instead of 1.875 s.</summary>
        public bool BArtillery { get; set; }
        /// <summary>Short alias for the old sim heuristic: whether this unit can capture.</summary>
        public bool CanCapture => BCanCapture;
        /// <summary>Guns on the flanks (bshotdirection with bshotleftflank / bshotrightflank): it turns broadside to fire.</summary>
        public bool ShotFlanks { get; set; }
        /// <summary>TObjBase.price by gc_resource_type_*, and costpercent: each one the player has multiplies it by costpercent/100.</summary>
        public int[] Price { get; set; } = Array.Empty<int>();
        public float CostPercent { get; set; } = 100;
        /// <summary>TObjProp.score: the end-game score of one object (unit.script SetObjBaseSearchBuildVisionScore / SetObjBuildingBaseSettings).</summary>
        public int Score { get; set; }
        /// <summary>TObjProp.bmercenary: losing it while rebelling costs 3x score instead of 2x.</summary>
        public bool Mercenary { get; set; }
        /// <summary>Seconds to train, or build with one hammer hit per <see cref="ConstructTime"/> (TObjBase.buildtime, converted).</summary>
        public float BuildTime { get; set; }
        /// <summary>Living places a finished building gives (TObjProp.farm).</summary>
        public int Farm { get; set; }
        /// <summary>Upkeep and mine output counters by resource (TObjProp.consume, produce: per peasant inside).</summary>
        public int[] Consume { get; set; } = Array.Empty<int>();
        public int[] Produce { get; set; } = Array.Empty<int>();
        public int PeasantAbsorber { get; set; }
        /// <summary>Which resources peasants may drop off here (TObjProp.resourcebase).</summary>
        public bool[] ResourceBase { get; set; } = Array.Empty<bool>();
        /// <summary>Eats no food (TObjProp.bnohungry).</summary>
        public bool NoHungry { get; set; }
        /// <summary>One work loop per resource type (the workfood / workwood / workstone clips), and one hammer loop (construct).</summary>
        public float[] WorkTime { get; set; } = new float[7];
        public float ConstructTime { get; set; }
        /// <summary>Where builders stand round a building (<see cref="BuilderOutline"/>); empty when the footprint is unknown, then they go to its centre.</summary>
        public (float X, float Z)[] BuilderPoints { get; set; } = Array.Empty<(float, float)>();
        /// <summary>
        /// The building's collision mask from <c>collisionmaskproperty.Mask</c> in its .prop: rows of '0'/'1' cells of 0.5 tiles,
        /// rows north-to-south (docs/behavior/buildings.md). Empty for units and unknown masks.
        /// </summary>
        public string[] Mask { get; set; } = Array.Empty<string>();

        /// <summary>
        /// Cell centres of <see cref="Mask"/> around a building placed at (x, z), using the script's mapping:
        /// odd width (j - (w-1)/2)/2, even width (j - w/2)/2 (docs/behavior/buildings.md "Placement constraints").
        /// </summary>
        public (float X, float Z)[] MaskCells(float x, float z)
        {
            var h = Mask.Length;
            if (h == 0) return Array.Empty<(float, float)>();
            var w = 0;
            foreach (var row in Mask) if (row.Length > w) w = row.Length;
            var cells = new List<(float X, float Z)>();
            for (var i = 0; i < h; i++)
                for (var j = 0; j < Mask[i].Length; j++)
                {
                    if (Mask[i][j] != '1') continue;
                    var cx = w % 2 == 1 ? x + (j - (w - 1) / 2f) * 0.5f : x + (j - w / 2f) * 0.5f;
                    var cz = h % 2 == 1 ? z + (i - (h - 1) / 2f) * 0.5f : z + (i - h / 2f) * 0.5f;
                    cells.Add((cx, cz));
                }
            return cells.ToArray();
        }

        public bool Kills(int material) => material >= 0 && material < CanKill.Length && CanKill[material];

        /// <summary>A copy a player's upgrades can change without touching the shared type: arrays and weapons are copied too.</summary>
        public UnitType Fork()
        {
            var copy = (UnitType)MemberwiseClone();
            copy.Protection = (int[])Protection.Clone();
            copy.Price = (int[])Price.Clone();
            copy.Weapons = Weapons.Select(w => w.Clone()).ToArray();
            return copy;
        }

        /// <summary>A copy that never fights back, for targets in parity scenarios (the original's units stand still on a "do nothing" order).</summary>
        public UnitType Unarmed(int maxHp = 0)
        {
            var copy = (UnitType)MemberwiseClone();
            copy.Weapons = Array.Empty<WeaponType>();
            if (maxHp > 0) copy.MaxHp = maxHp;
            return copy;
        }

        /// <summary>
        /// Builds the type from TObjBase/TObjProp as the importer stores them, the unit's acl cycles and its .aaf clips
        /// (both may be null: attack timing then falls back to <see cref="WeaponType.CycleTime"/>'s default).
        /// </summary>
        public static UnitType FromScript(string sid, IDictionary<string, object?> objBase, IDictionary<string, object?> objProp,
            double speed, IReadOnlyList<AclCycle>? cycles, IReadOnlyList<AnimationClip>? clips)
        {
            float ClipSeconds(string? name)
            {
                var clip = clips?.FirstOrDefault(c => c.Name == name);
                return clip == null ? 0 : (clip.End - clip.Start + 1) / ClipFps;
            }
            float EntrySeconds(string name, string from)
            {
                var entry = cycles?.FirstOrDefault(c => c.Name == name && c.From == from);
                return entry == null ? 0 : entry.Items.Where(i => i.AnimationName != null).Sum(i => ClipSeconds(i.AnimationName) * Math.Max(1, i.NumberCycle ?? 1));
            }

            var baseWeapons = List(objBase, "weapon");
            var propWeapons = List(objProp, "weapon");
            var weapons = new List<WeaponType>();
            for (var i = 0; i < propWeapons.Count; i++)
            {
                if (!(propWeapons[i] is IDictionary<string, object?> p) || !Bool(p, "enabled")) continue;
                var b = i < baseWeapons.Count ? baseWeapons[i] as IDictionary<string, object?> : null;
                var anim = "attack" + i;
                var cycle = EntrySeconds(anim, anim);
                weapons.Add(new WeaponType
                {
                    Slot = i,
                    Kind = (int)Num(p, "kind"),
                    Damage = (int)Num(b, "damage"),
                    DamageInit = (int)Num(b, "damage"),
                    RangeMin = (float)Num(p, "radiusmin"),
                    RangeMax = (float)Num(b, "radiusmax"),
                    DetectMin = (float)Num(p, "detectradiusmin"),
                    DetectMax = p.ContainsKey("detectradiusmax") ? (float)Num(p, "detectradiusmax") : float.MaxValue,
                    Pause = (float)Num(b, "pause"),
                    ProjectileId = (int)Num(p, "weaponid"),
                    AttMask = (int)Num(p, "attmask"),
                    Dispersion = (float)Num(b, "dispertion"),
                    PrepareTime = EntrySeconds(anim, "idle") / AttackIntervalFactor,
                    // shortcut: units without an attack clip (or without cycles) get 0.5 s, check them when they first fight
                    CycleTime = cycle > 0 ? cycle / AttackIntervalFactor : 0.5f,
                    Cost = Ints(p, "cost"),
                });
            }
            // shortcut: the original's archers shoot every pause + 0.78 s (3.28 s against 2.5 s, 22 consecutive shots over two runs), which is
            // exactly the pause of the fire arrow they carry. The script call that adds it is not found; so an arrow weapon owes the pause of the
            // other weapon that has an attack mask (measured for archerdip only).
            foreach (var arrow in weapons.Where(x => x.AttMask == 0 && x.Kind == KindArrow))
                arrow.Pause += weapons.Where(x => x.AttMask != 0).Select(x => x.Pause).DefaultIfEmpty(0).Max();
            var protection = new int[10];
            var prot = List(objBase, "protection");
            for (var k = 0; k < Math.Min(prot.Count, protection.Length); k++) protection[k] = (int)Convert.ToDouble(prot[k] ?? 0);
            return new UnitType
            {
                Sid = sid,
                MaxHp = (int)Num(objBase, "maxhp"),
                Shield = (int)Num(objBase, "shield"),
                Protection = protection,
                Radius = (float)Num(objProp, "radius"),
                SearchRadius = (float)Num(objProp, "searchradius"),
                MinAttackRadius = (float)Num(objProp, "minattackradius"),
                Speed = (float)(speed * Num(objBase, "speed", 1)),
                Usage = (int)Num(objProp, "usage"),
                Vision = (int)Num(objProp, "vision"),
                Material = (int)Num(objProp, "material"),
                ExplRadius = (float)Num(objProp, "explradius"),
                ExplMedia = (int)Num(objProp, "explmedia"),
                Mmask = (int)Num(objProp, "mmask", 2),
                Kmask = (int)Num(objProp, "kmask", 2),
                TurnRate = (float)(1000 / 50.0 * (cycles?.FirstOrDefault(c => c.Name == "idle" && c.IsLoop)?.TurnStep
                    ?? cycles?.FirstOrDefault(c => c.Name == "walk" && c.IsLoop)?.TurnStep ?? 0)),
                CanKill = List(objProp, "cankill").Cast<object?>().Select(o => o is bool v && v).ToArray(),
                Weapons = weapons,
                IsBuilding = Bool(objProp, "bbuilding"),
                BCapture = Bool(objProp, "bcapture"),
                BMarket = Bool(objProp, "bmarket"),
                BCanCapture = Bool(objProp, "bcancapture"),
                BProtector = Bool(objProp, "bprotector"),
                BWall = Bool(objProp, "bwall"),
                BGate = Bool(objProp, "bgate"),
                BSlowDeath = Bool(objProp, "bslowdeath"),
                BArtillery = Bool(objProp, "bartillery"),
                Water = (int)Num(objProp, "media") == 1,
                ShotFlanks = Bool(objProp, "bshotdirection") && (Bool(objProp, "bshotleftflank") || Bool(objProp, "bshotrightflank")),
                Price = Ints(objBase, "price"),
                CostPercent = (float)Num(objProp, "costpercent", 100),
                Score = (int)Num(objProp, "score"),
                Mercenary = Bool(objProp, "bmercenary"),
                BuildTime = (float)Num(objBase, "buildtime"),
                Farm = (int)Num(objProp, "farm"),
                Consume = Ints(objProp, "consume"),
                Produce = Ints(objProp, "produce"),
                PeasantAbsorber = (int)Num(objProp, "peasantabsorber"),
                ResourceBase = List(objProp, "resourcebase").Cast<object?>().Select(o => o is bool v && v).ToArray(),
                NoHungry = Bool(objProp, "bnohungry"),
                WorkTime = new[] { 0, ClipSeconds("workfood"), ClipSeconds("workwood"), ClipSeconds("workstone"), 0, 0, 0 },
                ConstructTime = ClipSeconds("construct"),
            };
        }

        private static IList List(IDictionary<string, object?>? d, string key) =>
            d != null && d.TryGetValue(key, out var v) && v is IList l ? l : Array.Empty<object>();

        private static double Num(IDictionary<string, object?>? d, string key, double fallback = 0) =>
            d != null && d.TryGetValue(key, out var v) && v != null && !(v is string) && !(v is IList) ? Convert.ToDouble(v) : fallback;

        private static int[] Ints(IDictionary<string, object?>? d, string key) =>
            List(d, key).Cast<object?>().Select(o => (int)Convert.ToDouble(o ?? 0)).ToArray();

        private static bool Bool(IDictionary<string, object?> d, string key) => d.TryGetValue(key, out var v) && v is bool b && b;
    }
}
