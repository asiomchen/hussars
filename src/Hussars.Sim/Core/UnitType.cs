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
        public float RangeMin { get; set; }
        public float RangeMax { get; set; }
        public float DetectMin { get; set; }
        public float DetectMax { get; set; } = float.MaxValue;
        /// <summary>Reload pause after a hit (TObjBase.weapon.pause); 0 for melee, whose rate is the attack cycle.</summary>
        public float Pause { get; set; }
        /// <summary>The stance change before the first hit: the clips of the acl entry attackN from idle.</summary>
        public float PrepareTime { get; set; }
        /// <summary>One attack loop (attackN from attackN). The hit lands at its start (OnAclAnimationReachedAttack is its first item).</summary>
        public float CycleTime { get; set; } = 0.5f;
    }

    /// <summary>The rules the simulation needs from a unit's script records (<c>_unit_InitBase</c>), typed.</summary>
    public sealed class UnitType
    {
        public const int KindPike = 1, KindSword = 2, KindBullet = 3, KindArrow = 5, KindFireArrow = 6;
        public const int UsageFastHorse = 8;   // gc_obj_usage_fasthorse
        /// <summary>Attack clips play at the .aaf rate (aaf.md); only walk clips use walkintervalfactor.</summary>
        public const float ClipFps = 32;

        public string Sid { get; set; } = "";
        public int MaxHp { get; set; }
        public int Shield { get; set; }
        /// <summary>Armour per weapon kind (TObjBase.protection), 10 entries.</summary>
        public int[] Protection { get; set; } = new int[10];
        public float Radius { get; set; } = 0.1875f;
        public float SearchRadius { get; set; }
        /// <summary>Enemies nearer than this are not searched for (TObjProp.minattackradius).</summary>
        public float MinAttackRadius { get; set; }
        /// <summary>Tiles per second (acl walk step; acl.md).</summary>
        public float Speed { get; set; }
        public int Usage { get; set; }
        public int Material { get; set; } = 1;
        /// <summary>Which target materials this unit attacks (TObjProp.cankill).</summary>
        public bool[] CanKill { get; set; } = { false, true };
        /// <summary>Enabled weapons in slot order.</summary>
        public IReadOnlyList<WeaponType> Weapons { get; set; } = Array.Empty<WeaponType>();

        public bool Kills(int material) => material >= 0 && material < CanKill.Length && CanKill[material];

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
                    RangeMin = (float)Num(p, "radiusmin"),
                    RangeMax = (float)Num(b, "radiusmax"),
                    DetectMin = (float)Num(p, "detectradiusmin"),
                    DetectMax = p.ContainsKey("detectradiusmax") ? (float)Num(p, "detectradiusmax") : float.MaxValue,
                    Pause = (float)Num(b, "pause"),
                    PrepareTime = EntrySeconds(anim, "idle"),
                    // shortcut: units without an attack clip (or without cycles) get 0.5 s, check them when they first fight
                    CycleTime = cycle > 0 ? cycle : 0.5f,
                });
            }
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
                Material = (int)Num(objProp, "material"),
                CanKill = List(objProp, "cankill").Cast<object?>().Select(o => o is bool v && v).ToArray(),
                Weapons = weapons,
            };
        }

        private static IList List(IDictionary<string, object?>? d, string key) =>
            d != null && d.TryGetValue(key, out var v) && v is IList l ? l : Array.Empty<object>();

        private static double Num(IDictionary<string, object?>? d, string key, double fallback = 0) =>
            d != null && d.TryGetValue(key, out var v) && v != null && !(v is string) && !(v is IList) ? Convert.ToDouble(v) : fallback;

        private static bool Bool(IDictionary<string, object?> d, string key) => d.TryGetValue(key, out var v) && v is bool b && b;
    }
}
