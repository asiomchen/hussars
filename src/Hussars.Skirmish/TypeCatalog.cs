using System.IO;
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

        private readonly string? _objectsDir;

        /// <param name="objectsDir">The install's data/objects folder: buildings read their collision mask from it (builder points); null leaves them without.</param>
        public TypeCatalog(GameData data, string nation, string? objectsDir = null) { _data = data; Nation = nation; _objectsDir = objectsDir; }

        public string Nation { get; }

        /// <summary>The English name of a unit, building or nation from the locale table "units" (the original shows it in the panel); the sid when there is none.</summary>
        public string DisplayName(string sid) =>
            _data.Locale.TryGetValue("en", out var en) && en.TryGetValue("units", out var units) && units.TryGetValue(sid, out var name) ? name : sid;

        public NationData NationData => _data.Nations.FirstOrDefault(x => x.Sid == Nation) ?? throw new ArgumentException($"no nation '{Nation}'");

        public bool Has(string sid) => NationData.Objects.Any(o => o.Sid == sid);

        public UnitType Get(string sid)
        {
            if (!_types.TryGetValue(sid, out var t))
            {
                _types[sid] = t = Build(_data, Nation, sid);
                if (t.IsBuilding && _objectsDir != null) t.BuilderPoints = BuilderPointsOf(_objectsDir, sid);
            }
            return t;
        }

        /// <summary>The first object of this nation that satisfies <paramref name="test"/> (by <c>usage</c>, building or not).</summary>
        public UnitType First(Func<ObjectData, bool> test) => Get(NationData.Objects.First(test).Sid);

        public static int UsageOf(ObjectData o) => o.Prop.TryGetValue("usage", out var u) && u != null ? Convert.ToInt32(u) : 0;

        /// <summary>The builder points of a building from the <c>Mask</c> of its .prop (collisionmaskproperty).</summary>
        public static (float X, float Z)[] BuilderPointsOf(string objectsDir, string sid)
        {
            var path = Directory.Exists(objectsDir) ? Directory.EnumerateFiles(objectsDir, sid + ".prop", SearchOption.AllDirectories).FirstOrDefault() : null;
            if (path == null) return Array.Empty<(float, float)>();
            var rows = new List<string>();
            var inMask = false;
            foreach (var line in File.ReadLines(path))
            {
                var t = line.Trim();
                if (t.StartsWith("Mask", StringComparison.Ordinal) && t.Contains("struct.begin")) { inMask = true; continue; }
                if (!inMask) continue;
                if (t.StartsWith("struct.end", StringComparison.Ordinal)) break;
                var eq = t.IndexOf('=');
                if (t.StartsWith("[*]", StringComparison.Ordinal) && eq > 0) rows.Add(t.Substring(eq + 1).Trim());
            }
            return BuilderOutline.FromMask(rows);
        }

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
