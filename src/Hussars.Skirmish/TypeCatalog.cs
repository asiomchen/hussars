using System;
using System.Collections.Generic;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim;

namespace Hussars.Skirmish
{
    /// <summary>Unit and building types of one nation, built from the imported script records and cached.</summary>
    public sealed class TypeCatalog
    {
        private readonly GameData _data;
        private readonly Dictionary<string, UnitType> _types = new Dictionary<string, UnitType>();

        public TypeCatalog(GameData data, string nation) { _data = data; Nation = nation; }

        public string Nation { get; }

        public NationData NationData => _data.Nations.FirstOrDefault(x => x.Sid == Nation) ?? throw new ArgumentException($"no nation '{Nation}'");

        public bool Has(string sid) => NationData.Objects.Any(o => o.Sid == sid);

        public UnitType Get(string sid)
        {
            if (!_types.TryGetValue(sid, out var t)) _types[sid] = t = Build(_data, Nation, sid);
            return t;
        }

        /// <summary>The first object of this nation that satisfies <paramref name="test"/> (by <c>usage</c>, building or not).</summary>
        public UnitType First(Func<ObjectData, bool> test) => Get(NationData.Objects.First(test).Sid);

        public static int UsageOf(ObjectData o) => o.Prop.TryGetValue("usage", out var u) && u != null ? Convert.ToInt32(u) : 0;

        public static UnitType Build(GameData data, string nation, string sid)
        {
            var n = data.Nations.FirstOrDefault(x => x.Sid == nation) ?? throw new ArgumentException($"no nation '{nation}' ({string.Join(", ", data.Nations.Select(x => x.Sid))})");
            var o = n.Objects.FirstOrDefault(x => x.Sid == sid) ?? throw new ArgumentException($"{nation} has no unit or building '{sid}'");
            data.Cycles.TryGetValue(o.Motion?.AclFile ?? "", out var cycles);
            // shortcut: the clip table is looked up by unit sid, then acl lib name; the real link goes through the actor (ActorCatalog)
            if (!data.Animations.TryGetValue(sid, out var clips)) data.Animations.TryGetValue(o.Motion?.AclLib ?? "", out clips);
            return UnitType.FromScript(sid, o.Base, o.Prop, o.Motion?.WalkUnitsPerSecond ?? 0, cycles, clips);
        }
    }
}
