using System.IO;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hussars.Importer;
using Hussars.Sim;

namespace Hussars.Skirmish
{
    /// <summary>
    /// One fixedproduce entry of a producer (building or peasant build list) in record order: the produced/built sid, its panel
    /// control-grid cell (x, y from the country record) and the accesscontrol requirements of that sid.
    /// </summary>
    public readonly struct ProduceSlot
    {
        public ProduceSlot(string producer, string sid, int x, int y, int index, string[] requirements)
        {
            Producer = producer; Sid = sid; X = x; Y = y; Index = index; Requirements = requirements;
        }
        public string Producer { get; }
        public string Sid { get; }
        public int X { get; }
        public int Y { get; }
        /// <summary>0-based position in the producer's fixedproduce build list (the panel draws in this order).</summary>
        public int Index { get; }
        /// <summary>accesscontrol requirements (required building sids or done upgrade ids) for this sid.</summary>
        public string[] Requirements { get; }
    }

    /// <summary>Unit and building types of one nation, built from the imported script records and cached.</summary>
    public sealed class TypeCatalog
    {
        private readonly GameData _data;
        private readonly Dictionary<string, UnitType> _types = new Dictionary<string, UnitType>();

        private readonly string? _objectsDir;

        /// <param name="objectsDir">The install's data/objects folder: buildings read their collision mask from it (builder points); null leaves them without.</param>
        public TypeCatalog(GameData data, string nation, string? objectsDir = null) { _data = data; Nation = nation; _objectsDir = objectsDir; }

        public string Nation { get; }

        private bool _wallsResolved;
        private UnitType? _wall, _gate;
        /// <summary>The nation's wall building from the script data: stone wall (usage 12) when it has one, else the wooden wall (usage 13); null if none.</summary>
        public UnitType? Wall { get { ResolveWalls(); return _wall; } }
        /// <summary>The nation's gate building matching its wall (usage 12 gate when stone, else 13); null if none.</summary>
        public UnitType? Gate { get { ResolveWalls(); return _gate; } }

        private bool _portResolved;
        private UnitType? _port;
        /// <summary>The nation's port building from the script data (gc_obj_usage_port = 19, e.g. eurpor/ruspor/turpor/ukrpor/porpor); null if none.</summary>
        public UnitType? Port
        {
            get
            {
                if (_portResolved) return _port;
                _portResolved = true;
                foreach (var o in NationData.Objects)
                    if (o.IsBuilding && UsageOf(o) == Naval.UsagePort) { _port = Get(o.Sid); break; }
                return _port;
            }
        }

        private Dictionary<string, string[]>? _requires;
        /// <summary><c>accesscontrol</c> entries of the country record: buildings that must stand or upgrades that must be done before a sid is offered.</summary>
        public string[] RequirementsOf(string sid)
        {
            if (_requires == null)
            {
                _requires = new Dictionary<string, string[]>();
                if (NationData.Country.TryGetValue("accesscontrol", out var ac) && ac is IList list)
                    foreach (var o in list)
                        if (o is IDictionary<string, object?> a && a.TryGetValue("id", out var id) && id is string key && key.Length > 0
                            && a.TryGetValue("req", out var rq) && rq is IList req)
                            _requires[key] = req.Cast<object?>().OfType<string>().Where(s => s.Length > 0).ToArray();
            }
            return _requires.TryGetValue(sid, out var requires) ? requires : Array.Empty<string>();
        }

        private Dictionary<string, ProduceSlot[]>? _produceSlots;
        /// <summary>
        /// <c>fixedproduce</c> entries of a producer sid in record order (the panel draws these in their x, y cells instead of sorting).
        /// For a peasant this is the building list, for a town hall the peasant, for a barracks its soldiers.
        /// </summary>
        public IReadOnlyList<ProduceSlot> ProduceSlots(string producerSid)
        {
            if (_produceSlots == null)
            {
                var sets = new Dictionary<string, List<ProduceSlot>>();
                if (NationData.Country.TryGetValue("fixedproduce", out var fp) && fp is IList fl)
                    foreach (var o in fl)
                        if (o is IDictionary<string, object?> f && f.TryGetValue("id", out var pid) && pid is string producer && producer.Length > 0
                            && f.TryGetValue("build", out var bl) && bl is IList builds)
                        {
                            if (!sets.TryGetValue(producer, out var list)) sets[producer] = list = new List<ProduceSlot>();
                            foreach (var b in builds)
                                if (b is IDictionary<string, object?> bd && bd.TryGetValue("id", out var bid) && bid is string made && made.Length > 0)
                                    list.Add(new ProduceSlot(producer, made, IntOf(bd, "x"), IntOf(bd, "y"), list.Count, RequirementsOf(made)));
                        }
                _produceSlots = sets.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
            }
            return _produceSlots.TryGetValue(producerSid, out var slots) ? slots : Array.Empty<ProduceSlot>();
        }

        /// <summary>The panel grid cell of a fixedproduce entry, or null when the producer does not list it.</summary>
        public (int X, int Y)? ProduceCell(string producerSid, string sid)
        {
            foreach (var s in ProduceSlots(producerSid)) if (s.Sid == sid) return (s.X, s.Y);
            return null;
        }

        private static int IntOf(IDictionary<string, object?> d, string key) =>
            d.TryGetValue(key, out var v) && v != null && !(v is string) && !(v is bool) ? Convert.ToInt32(v) : 0;

        private UpgradeTable? _upgrades;
        private Dictionary<string, UpgradeType[]>? _upgradeSlots;
        /// <summary>The nation's upgrade table (same records the session passes to <c>World.SetUpgrades</c>), read lazily for panel metadata.</summary>
        public UpgradeTable Upgrades => _upgrades ??= UpgradeTable.FromScript(NationData.Country);

        /// <summary>
        /// Upgrade records belonging to a building sid in country-record order, with their x, y panel cells, level, price, time,
        /// links flags and accesscontrol requirements (the panel draws the building's upgradeplace list by those cells).
        /// </summary>
        public IReadOnlyList<UpgradeType> UpgradesOf(string buildingSid)
        {
            if (_upgradeSlots == null)
            {
                _upgradeSlots = new Dictionary<string, UpgradeType[]>();
                var ids = new Dictionary<string, List<string>>();
                if (NationData.Country.TryGetValue("upgradeplace", out var up) && up is IList upl)
                    foreach (var o in upl)
                        if (o is IDictionary<string, object?> p && p.TryGetValue("id", out var pid) && pid is string place && place.Length > 0
                            && p.TryGetValue("upgrade", out var ul) && ul is IList upList)
                        {
                            if (!ids.TryGetValue(place, out var list)) ids[place] = list = new List<string>();
                            list.AddRange(upList.OfType<string>().Where(s => s.Length > 0));
                        }
                if (ids.Count > 0)
                {
                    foreach (var kv in ids)
                        _upgradeSlots[kv.Key] = kv.Value.Select(id => Upgrades.Get(id)).Where(u => u != null).Select(u => u!).ToArray();
                }
                else if (NationData.Country.TryGetValue("upgrade", out var ur) && ur is IList url)
                {
                    foreach (var o in url)
                    {
                        if (!(o is IDictionary<string, object?> d) || !(d.TryGetValue("id", out var idv) && idv is string id) || id.Length == 0) continue;
                        var t = Upgrades.Get(id);
                        if (t == null) continue;
                        if (!ids.TryGetValue(t.Place, out var list)) ids[t.Place] = list = new List<string>();
                        list.Add(id);
                    }
                    foreach (var kv in ids)
                        _upgradeSlots[kv.Key] = kv.Value.Select(id => Upgrades.Get(id)).Where(u => u != null).Select(u => u!).ToArray();
                }
            }
            return _upgradeSlots.TryGetValue(buildingSid, out var ups) ? ups : Array.Empty<UpgradeType>();
        }

        /// <summary>The panel grid cell (x, y) of an upgrade record, or null when the nation has no such upgrade.</summary>
        public (int X, int Y)? UpgradeCell(string upgradeId)
        {
            var up = Upgrades.Get(upgradeId);
            return up == null ? null : (up.X, up.Y);
        }

        private void ResolveWalls()
        {
            if (_wallsResolved) return;
            _wallsResolved = true;
            static bool Flag(ObjectData o, string key) => o.Prop != null && o.Prop.TryGetValue(key, out var v) && v is bool b && b;
            static int Rank(ObjectData o) { var u = UsageOf(o); return u == 12 ? 0 : u == 13 ? 1 : 2; }   // gc_obj_usage_hardwall=12, weakwall=13
            ObjectData? wall = null, gate = null;
            foreach (var o in NationData.Objects)
            {
                if (!o.IsBuilding || !Flag(o, "bwall")) continue;
                if (Flag(o, "bgate"))
                {
                    if (gate == null || Rank(o) < Rank(gate)) gate = o;
                }
                else if (wall == null || Rank(o) < Rank(wall)) wall = o;
            }
            if (wall == null)
            {
                foreach (var o in NationData.Objects)
                    if (o.IsBuilding && Flag(o, "bgate") && (gate == null || Rank(o) < Rank(gate))) gate = o;
            }
            else if (gate != null && UsageOf(gate) != UsageOf(wall))
            {
                foreach (var o in NationData.Objects)
                    if (o.IsBuilding && Flag(o, "bgate") && UsageOf(o) == UsageOf(wall)) { gate = o; break; }
            }
            _wall = wall != null ? Get(wall.Sid) : null;
            _gate = gate != null ? Get(gate.Sid) : null;
        }

        /// <summary>The English name of a unit, building or nation from the locale tables (the original shows it in the panel); the sid when there is none.</summary>
        public string DisplayName(string sid) => LocaleName(_data, sid);

        /// <summary>
        /// <c>_misc_GetUnitNameBySID</c> (data/scripts/lib/misc.script): the units table by the full sid, then the sid without its
        /// three-letter prefix under <c>%nat%</c>, then under <c>%com%</c>; then the same three in the misc table; else the sid.
        /// That is how buildings get names: engcen and ruscen are <c>%nat%cen</c> ("Town Hall"), eurmil is <c>%com%mil</c> ("Mill").
        /// </summary>
        public static string LocaleName(GameData data, string sid, string lang = "en")
        {
            if (!data.Locale.TryGetValue(lang, out var tables)) return sid;
            var rest = sid.Length > 3 ? sid.Substring(3) : sid;
            foreach (var table in new[] { "units", "misc" })
            {
                if (!tables.TryGetValue(table, out var entries)) continue;
                foreach (var key in new[] { sid, "%nat%" + rest, "%com%" + rest })
                    if (entries.TryGetValue(key, out var name) && name.Length > 0) return name;
            }
            return sid;
        }

        /// <summary>A text from a locale table (<c>gui|restype.1</c> = Food ...), or <paramref name="fallback"/> when missing.</summary>
        public static string LocaleText(GameData data, string table, string key, string fallback, string lang = "en") =>
            data.Locale.TryGetValue(lang, out var tables) && tables.TryGetValue(table, out var entries) && entries.TryGetValue(key, out var text) && text.Length > 0
                ? text : fallback;

        /// <summary><c>_misc_GetUnitDescriptionBySID</c>: the units/misc table entry under &lt;sid&gt;.ext, then %nat%/%com% tail + .ext; "" when none.</summary>
        public static string LocaleDescription(GameData data, string sid, int farm = 0, string lang = "en")
        {
            if (!data.Locale.TryGetValue(lang, out var tables)) return "";
            var rest = sid.Length > 3 ? sid.Substring(3) : sid;
            foreach (var table in new[] { "units", "misc" })
            {
                if (!tables.TryGetValue(table, out var entries)) continue;
                foreach (var key in new[] { sid, "%nat%" + rest, "%com%" + rest })
                    if (entries.TryGetValue(key + ".ext", out var text) && text.Length > 0)
                        return CleanMarkup(text.Replace("%farm%", farm.ToString()));
            }
            return "";
        }

        /// <summary><c>_country_GetUpgradeNameBySID</c> for the upgrades table: the id, then %nat%/%com% tail, %value% replaced.</summary>
        public static string UpgradeName(GameData data, string id, double value = 0, string lang = "en")
        {
            if (!data.Locale.TryGetValue(lang, out var tables)) return id;
            var rest = id.Length > 3 ? id.Substring(3) : id;
            var rest3 = id.Contains(".") ? id.Substring(id.IndexOf('.') + 1) : id;
            foreach (var table in new[] { "upgrades", "misc" })
            {
                if (!tables.TryGetValue(table, out var entries)) continue;
                foreach (var key in new[] { id, "%nat%" + rest, "%com%" + rest, "%nat%" + rest3, "%com%" + rest3 })
                    if (entries.TryGetValue(key, out var text) && text.Length > 0)
                        return CleanMarkup(text.Replace("%value%", value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)));
            }
            return id;
        }

        /// <summary>Original engine text markers (%def%/%pos%/%neg% bullets, %color(HEX)% switches that last until the next switch) to Unity rich text.</summary>
        private static string CleanMarkup(string text)
        {
            text = text.Replace("%def%", "- ").Replace("%pos%", "+ ").Replace("%neg%", "- ").Replace("%include(style;upgradevalue)%", "");
            if (!text.Contains("%color(")) return text;
            var sb = new System.Text.StringBuilder();
            var pos = 0;
            string? open = null;
            while (true)
            {
                var at = text.IndexOf("%color(", pos, StringComparison.Ordinal);
                var end = at < 0 ? text.Length : at;
                if (end > pos)
                {
                    if (open != null) sb.Append("<color=#").Append(open).Append('>');
                    sb.Append(text.Substring(pos, end - pos));
                    if (open != null) sb.Append("</color>");
                }
                if (at < 0) break;
                var close = text.IndexOf(')', at);
                if (close < 0 || close - at != 13)
                {
                    pos = at + 7;
                    open = null;
                    continue;
                }
                open = text.Substring(at + 7, 6);
                pos = close + (close + 1 < text.Length && text[close + 1] == '%' ? 2 : 1);
            }
            return sb.ToString();
        }

        public string Text(string table, string key, string fallback) => LocaleText(_data, table, key, fallback);
        public string Description(string sid, int farm = 0) => LocaleDescription(_data, sid, farm);
        public string UpgradeName(string id, double value = 0) => UpgradeName(_data, id, value);

        public NationData NationData => _data.Nations.FirstOrDefault(x => x.Sid == Nation) ?? throw new ArgumentException($"no nation '{Nation}'");

        public bool Has(string sid) => NationData.Objects.Any(o => o.Sid == sid);

        public UnitType Get(string sid)
        {
            if (!_types.TryGetValue(sid, out var t))
            {
                _types[sid] = t = Build(_data, Nation, sid);
                if (t.IsBuilding && _objectsDir != null)
                {
                    t.Mask = MaskOf(_objectsDir, sid);
                    t.BuilderPoints = BuilderOutline.FromMask(t.Mask);
                }
            }
            return t;
        }

        /// <summary>The first object of this nation that satisfies <paramref name="test"/> (by <c>usage</c>, building or not).</summary>
        public UnitType First(Func<ObjectData, bool> test) => Get(NationData.Objects.First(test).Sid);

        public static int UsageOf(ObjectData o) => o.Prop.TryGetValue("usage", out var u) && u != null ? Convert.ToInt32(u) : 0;

        /// <summary>The builder points of a building from the <c>Mask</c> of its .prop (collisionmaskproperty).</summary>
        public static (float X, float Z)[] BuilderPointsOf(string objectsDir, string sid) => BuilderOutline.FromMask(MaskOf(objectsDir, sid));

        /// <summary>The rows of '0'/'1' of <c>collisionmaskproperty.Mask</c> in a building's .prop; empty when not found.</summary>
        public static string[] MaskOf(string objectsDir, string sid)
        {
            var path = Directory.Exists(objectsDir) ? Directory.EnumerateFiles(objectsDir, sid + ".prop", SearchOption.AllDirectories).FirstOrDefault() : null;
            if (path == null) return Array.Empty<string>();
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
            return rows.ToArray();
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
