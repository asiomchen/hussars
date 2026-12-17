using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hussars.Sim;

namespace Hussars.AI
{
    /// <summary>The original's <c>gc_ai_unit_*</c> roles (dmscript.global): what a nation's unit or building does for the AI.</summary>
    public static class OreSpots
    {
        /// <summary>The ore deposits of a generated map: objects named minegold, mineiron and minecoal (desert maps use the plural minegolds, mineirons, minecoals).</summary>
        public static System.Collections.Generic.List<OreSpot> From(System.Collections.Generic.IEnumerable<(string Type, float X, float Z)> objects)
        {
            var list = new System.Collections.Generic.List<OreSpot>();
            foreach (var (type, x, z) in objects)
            {
                var t = type.ToLowerInvariant();
                if (t.EndsWith("s", StringComparison.Ordinal)) t = t.Substring(0, t.Length - 1);
                if (t == "minegold") list.Add(new OreSpot(x, z, Hussars.Sim.PlayerState.Gold));
                else if (t == "mineiron") list.Add(new OreSpot(x, z, Hussars.Sim.PlayerState.Iron));
                else if (t == "minecoal") list.Add(new OreSpot(x, z, Hussars.Sim.PlayerState.Coal));
            }
            return list;
        }
    }

    /// <summary>
    /// The per-AI strategy flags rolled once at AI init by <c>_ai_SetupDevelopingStrategy</c> (<c>TAiData.bFlags</c>, <c>progresseconomicai.inc:3783</c>).
    /// The original draws them from the engine's unseeded global Delphi <c>random</c>; the port rolls them deterministically per player.
    /// </summary>
    public sealed class AiStrategyFlags : IEquatable<AiStrategyFlags>
    {
        public bool EconomicExp { get; set; }
        public bool UniqInf17 { get; set; }
        public bool UniqCav17 { get; set; }
        public bool DragCav17 { get; set; }
        public bool UniqInf18 { get; set; }
        public bool Grenadier { get; set; }
        public bool Hussar { get; set; }
        public bool Cuirassiers { get; set; }

        public static AiStrategyFlags None { get; } = new AiStrategyFlags();

        public bool Equals(AiStrategyFlags? other) => other != null &&
            EconomicExp == other.EconomicExp && UniqInf17 == other.UniqInf17 && UniqCav17 == other.UniqCav17 &&
            DragCav17 == other.DragCav17 && UniqInf18 == other.UniqInf18 && Grenadier == other.Grenadier &&
            Hussar == other.Hussar && Cuirassiers == other.Cuirassiers;

        public override bool Equals(object? obj) => Equals(obj as AiStrategyFlags);

        public override int GetHashCode() =>
            (EconomicExp ? 1 : 0) | (UniqInf17 ? 2 : 0) | (UniqCav17 ? 4 : 0) | (DragCav17 ? 8 : 0) |
            (UniqInf18 ? 16 : 0) | (Grenadier ? 32 : 0) | (Hussar ? 64 : 0) | (Cuirassiers ? 128 : 0);

        // shortcut: the original rolls with the engine's global unseeded Delphi `random`; the port keys a private SimRandom to (seed, player) because World exposes no seed and ProgressAi/SkirmishSession pass none (seed defaults to 0, so rolls depend on player id until a caller passes the map seed)
        /// <summary><c>_ai_SetupDevelopingStrategy</c> rolls: economic_exp 10%, uniq_inf17 40%, uniq_cav17 30% / drag_cav17 20% (one draw), uniq_inf18 40% / Scotland 20% grenadier (one draw), hussar 30% / cuirassiers 30% (one draw).</summary>
        public static AiStrategyFlags Roll(int seed, int player, string cid)
        {
            var rng = SimRandom.ForChoices(seed, unchecked(player * 7919 + 20));
            var economic = rng.Next() > 0.9;
            var uniqInf17 = rng.Next() > 0.6;
            var cav17 = rng.Next();
            var uniqCav17 = cav17 < 0.3;
            var dragCav17 = cav17 >= 0.3 && cav17 < 0.5;
            var inf18 = rng.Next();
            var uniqInf18 = inf18 < 0.4;
            var grenadier = inf18 >= 0.4 && inf18 < 0.6 && cid == "sco";
            var cavalry18 = rng.Next();
            var hussar = cavalry18 < 0.3;
            var cuirassiers = cavalry18 >= 0.3 && cavalry18 < 0.6;
            return new AiStrategyFlags
            {
                EconomicExp = economic, UniqInf17 = uniqInf17, UniqCav17 = uniqCav17, DragCav17 = dragCav17,
                UniqInf18 = uniqInf18, Grenadier = grenadier, Hussar = hussar, Cuirassiers = cuirassiers,
            };
        }
    }

    public static class AiRole
    {
        public const int None = 0, Peasant = 1, Boat = 2, Center = 3, Mill = 4, Barracks17 = 5, Barracks18 = 6, Store = 7, Academy = 8, Stable = 9,
            DipCenter = 10, ArtDepot = 11, Market = 12, Tower = 13, Smith = 14, Temple = 15, Port = 16, House = 17,
            MineGold = 18, MineIron = 19, MineCoal = 20, Officer17 = 21, Drummer17 = 22, Infantry17 = 23, GrenDip = 24, Musketeer17 = 25, Reitar = 26, Cuirassier = 27, Grenadier = 28, Musketeer18 = 29,
            Cannon = 30, Howitzer = 31, Mortar = 32, CossackDip = 33, Archer = 34, DragunDip = 35, Priest = 36, MBarrel = 37, Dragoon18 = 38,
            Frigate = 39, Galley = 40, Yacht = 41, Lineship = 42, Ferry = 43, UniqInf17 = 44, UniqInf18 = 45, UniqCav17 = 46, UniqCav18 = 47,
            Hussar = 48, Dragoon17 = 49, Officer18 = 50, Drummer18 = 51, LightDip = 52, RoundDip = 53, Pikeman18 = 54;
    }

    /// <summary>An ore deposit on the map (the generator's minegold/minegolds, mineiron/mineirons and minecoal/minecoals objects): a mine is built on it.</summary>
    public sealed class OreSpot
    {
        public OreSpot(float x, float z, int type) { X = x; Z = z; Type = type; }
        public float X { get; }
        public float Z { get; }
        public int Type { get; }
    }

    /// <summary>One nation as the AI sees it: which unit type plays each role (<c>aiunit</c>, from the country's members and their airole) and what each building needs (<c>accesscontrol</c>).</summary>
    public sealed class AiNation
    {
        private readonly Dictionary<int, UnitType> _byRole = new Dictionary<int, UnitType>();
        private readonly Dictionary<string, string[]> _requires = new Dictionary<string, string[]>();
        private readonly Dictionary<string, string> _producer = new Dictionary<string, string>();
        private readonly Dictionary<(string Producer, string Made), (int X, int Y)> _cells = new Dictionary<(string, string), (int, int)>();

        public UnitType? Role(int role) => _byRole.TryGetValue(role, out var t) ? t : null;

        /// <summary>Sids of the buildings that must stand before <paramref name="sid"/> may be built or used (accesscontrol).</summary>
        /// <summary>The building that trains this unit (fixedproduce; the last entry that lists it wins, as in _ai_GetProductionBuildingId).</summary>
        public string? ProducerOf(string sid) => _producer.TryGetValue(sid, out var p) ? p : null;

        /// <summary>The unit sids this building trains (fixedproduce).</summary>
        public IEnumerable<string> Produces(string producerSid) => _producer.Where(kv => kv.Value == producerSid).Select(kv => kv.Key);

        /// <summary>The control-grid cell (column, row) of a unit or building in its producer's panel (the x and y of the fixedproduce record).</summary>
        public (int X, int Y) CellOf(string producerSid, string sid) => _cells.TryGetValue((producerSid, sid), out var c) ? c : (0, 0);

        private static int Cell(IDictionary<string, object?> d, string key) => d.TryGetValue(key, out var v) && v != null && !(v is string) && !(v is bool) ? Convert.ToInt32(v) : 0;

        public string[] Requires(string sid) => _requires.TryGetValue(sid, out var r) ? r : Array.Empty<string>();

        public static AiNation FromScript(IDictionary<string, object?> country, Func<string, UnitType?> typeOf)
        {
            var nation = new AiNation();
            var members = country.TryGetValue("members", out var m) && m is IList ml ? ml : new List<object?>();
            var roles = country.TryGetValue("membersairole", out var r) && r is IList rl ? rl : new List<object?>();
            for (var i = 0; i < Math.Min(members.Count, roles.Count); i++)
            {
                var role = Convert.ToInt32(roles[i] ?? 0);
                if (role == AiRole.None || !(members[i] is string sid)) continue;
                var type = typeOf(sid);
                if (type != null) nation._byRole[role] = type;   // the last member with a role wins, as in _ai_InitInitialLists (Spain's pikemanspa replaces its disabled pikeman)
            }
            if (country.TryGetValue("fixedproduce", out var fp) && fp is IList fl)
                foreach (var o in fl)
                    if (o is IDictionary<string, object?> f && f.TryGetValue("id", out var pid) && pid is string producer && producer.Length > 0 && f.TryGetValue("build", out var bl) && bl is IList builds)
                        foreach (var b in builds)
                            if (b is IDictionary<string, object?> bd && bd.TryGetValue("id", out var bid) && bid is string made && made.Length > 0)
                            {
                                nation._producer[made] = producer;
                                nation._cells[(producer, made)] = (Cell(bd, "x"), Cell(bd, "y"));
                            }
            if (country.TryGetValue("accesscontrol", out var ac) && ac is IList al)
                foreach (var o in al)
                    if (o is IDictionary<string, object?> a && a.TryGetValue("id", out var id) && id is string sid && a.TryGetValue("req", out var req) && req is IList rq)
                        nation._requires[sid] = rq.Cast<object?>().OfType<string>().Where(s => s.Length > 0).ToArray();
            return nation;
        }
    }
}
