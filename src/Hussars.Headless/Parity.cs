using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Hussars.Importer;

namespace Hussars.Headless
{
    /// <summary>
    /// P1 exit check: imports the game and compares every unit with the Cossacks 3 Almanac's data.json
    /// (https://github.com/Avatarchik/cossacks-3-almanac), field by field, in the almanac's units
    /// (frames and pixels). The almanac file is read from wherever the user downloaded it; it is never
    /// stored in this repo.
    /// </summary>
    public static class Parity
    {
        // Almanac fields that are null when the script leaves the default value.
        private static readonly Dictionary<string, object> NullMeans = new Dictionary<string, object>
        {
            ["costpercent"] = 100.0, ["transport"] = 0.0, ["fishingmax"] = 0.0, ["fishingspeed"] = 0.0,
            ["aiforce"] = 0.0, ["shield"] = 0.0, ["peasantabsorber"] = 0.0, ["walkintervalfactor"] = 1.0,
            ["usage"] = "gc_obj_usage_none",
            ["prot_pike"] = 0.0, ["prot_sword"] = 0.0, ["prot_bullet"] = 0.0, ["prot_cannister"] = 0.0, ["prot_arrow"] = 0.0, ["prot_cannonball"] = 0.0,
        };

        // The almanac writes the script's constant names for these.
        private static readonly Dictionary<string, double> WalkIntervalNames = new Dictionary<string, double>
        {
            ["cWalkIntervalDonkey"] = 1.4, ["cWalkIntervalInf"] = 1.25, ["cWalkIntervalHardHorse"] = 1.25, ["cWalkIntervalFastHorse"] = 1,
        };

        private static readonly string[] Resources = { "food", "wood", "stone", "gold", "iron", "coal" }; // gc_resource_type 1..6
        private static readonly string[] ProtectionKinds = { "pike", "sword", "bullet", "cannister", "arrow", "cannonball" };

        private static readonly string[] ScalarFields =
        {
            "hp", "buildtime_frames", "food", "wood", "stone", "gold", "iron", "coal", "costpercent", "score", "usage",
            "vision", "searchradius_px", "transport", "fishingmax", "fishingspeed", "aiforce", "walkintervalfactor",
            "shield", "speed", "prot_pike", "prot_sword", "prot_bullet", "prot_cannister", "prot_arrow", "prot_cannonball",
            "peasantabsorber", "bnohungry", "bmercenary", "bofficer", "bdrummer", "bpriest", "bartillery", "bartprepare",
            "consume", "weapons", "trained_in", "prereqs", "name_en",
        };

        // Differences where the script (and so the game, and our import) disagrees with the almanac.
        // Each was checked by reading the script. Unit: "sid" (any nation) or "nation/sid"; "*" = all units.
        private const string Commented = "the almanac reads a commented-out assignment; the script doesn't execute it";
        private const string ElseWithoutBegin = "set in an 'else' branch written without begin/end, which the almanac's text walker skips";
        private const string SidSuffix = "per-nation overrides are chosen by the last 3 letters of the unit id, not by the country; the almanac applies the country's override";
        private static readonly (string Units, string Fields, string Reason)[] KnownAlmanacErrors =
        {
            ("cannon framegun howitzer multicannon ferry chaika swordsmansco", "speed", "retuned in .acl: the almanac reads the commented-out gc_obj_speed_* design value; the walk cycle's TrackPointMoveStep (what the engine moves by) was changed afterwards"),
            ("tur/tatar", "speed", "the script block names no speed (the almanac falls back to the default 32); its .acl (hardhorsetatar) walks at the hard-horse step, with walkintervalfactor set to the hard-horse value"),
            ("unitbox", "speed", "a static object: its prop leaves the animation cycles library at the default 'unit', which has no .acl, so it has no walk speed; the almanac lists the script default"),
            ("howitzer", "costpercent", Commented),
            ("dragoon18 dragoon18fra dragoon18net dragoon18pie lightcavalry", "consume", Commented + " (gold upkeep)"),
            ("mortar", "weapons", Commented + " (weaponsid)"),
            ("grenadier grenadierden grenadierpru grenadierbav grenadiersax grenadierhun dragoon18 lightinfantry swordsmansco roundshier cossacksich archer archertur archersco", "aiforce", ElseWithoutBegin),
            ("multicannon", "prot_cannister", "set by a direct protection[] assignment rather than the protection helper, which the almanac misses"),
            ("ukr/chaika", "weapons", "the attack pause is the expression '350 div 2' (= 175); the almanac reads 75"),
            ("spa/pikeman", "hp buildtime_frames food gold iron prot_sword prot_bullet prot_cannister prot_arrow prot_cannonball weapons", SidSuffix),
            ("sco/roundshierdip sco/archerdip sco/archerturdip", "vision walkintervalfactor consume", SidSuffix),
            ("rus/drummer18", "food gold vision", "drummer18 is handled before the per-nation case, so the Russian drummer override never applies to it"),
        };

        private const string MeleeMinRange = "dmscript.source turns on gbool_use_nomeleeminradius, which zeroes minimum ranges below gc_unit_meleeattackradius; the almanac ignores it";

        private static string? KnownReason(string nation, string sid, string field)
        {
            foreach (var (units, fields, reason) in KnownAlmanacErrors)
            {
                if (!fields.Split(' ').Contains(field)) continue;
                if (units == "*" || units.Split(' ').Any(u => u == sid || u == nation + "/" + sid)) return reason;
            }
            return null;
        }

        private static double _meleeRadiusPx;

        public static int Run(string almanacPath, GameInstall install)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(almanacPath));
            var almanacUnits = doc.RootElement.GetProperty("units").EnumerateArray().ToList();
            var data = GameImporter.Import(install);
            var c = data.Constants;
            double px = Convert.ToDouble(c["gc_pixels_to_tile"], CultureInfo.InvariantCulture);
            double frame = Convert.ToDouble(c["gc_frames_to_time"], CultureInfo.InvariantCulture);
            _meleeRadiusPx = Convert.ToDouble(c["gc_unit_meleeattackradius"], CultureInfo.InvariantCulture) * px;

            var ours = new Dictionary<(string nation, string sid), Dictionary<string, object?>>();
            foreach (var nation in data.Nations)
                foreach (var obj in nation.Objects.Where(o => !o.IsBuilding))
                    ours[(nation.Sid, obj.Sid)] = AlmanacShape(obj, nation, c, px, frame);

            var mismatchesByField = new SortedDictionary<string, List<string>>();
            var explained = new SortedDictionary<string, List<string>>();
            var missing = new List<string>();
            var matchedUnits = 0;
            foreach (var a in almanacUnits)
            {
                var key = (a.GetProperty("nation").GetString()!, a.GetProperty("sid").GetString()!);
                if (!ours.TryGetValue(key, out var mine))
                {
                    missing.Add($"{key.Item1}/{key.Item2}");
                    continue;
                }
                var clean = true;
                foreach (var field in ScalarFields)
                {
                    var expected = a.TryGetProperty(field, out var e) ? e : default;
                    if (Same(field, expected, mine[field], strict: true)) continue;
                    var reason = KnownReason(key.Item1, key.Item2, field)
                                 ?? (field == "weapons" && Same(field, expected, mine[field], strict: false) ? MeleeMinRange : null);
                    var line = $"{key.Item1}/{key.Item2} {field}: almanac {Show(expected)}, imported {ShowOurs(mine[field])}";
                    if (reason != null)
                    {
                        if (!explained.TryGetValue(reason, out var ex)) explained[reason] = ex = new List<string>();
                        ex.Add(line);
                        continue;
                    }
                    clean = false;
                    if (!mismatchesByField.TryGetValue(field, out var list)) mismatchesByField[field] = list = new List<string>();
                    list.Add(line);
                }
                if (clean) matchedUnits++;
            }
            var almanacKeys = new HashSet<(string, string)>(almanacUnits.Select(a => (a.GetProperty("nation").GetString()!, a.GetProperty("sid").GetString()!)));
            var extra = ours.Keys.Where(k => !almanacKeys.Contains(k) && k.nation != "mis").Select(k => $"{k.nation}/{k.sid}").ToList();

            Console.WriteLine($"Almanac: {almanacUnits.Count} units. Imported: {ours.Count} units in {data.Nations.Count} nations.");
            Console.WriteLine($"Matching (after known almanac errors): {matchedUnits}/{almanacUnits.Count}");
            if (missing.Count > 0) Console.WriteLine($"In the almanac but not imported ({missing.Count}): {string.Join(", ", missing.Take(30))}");
            if (extra.Count > 0) Console.WriteLine($"Imported but not in the almanac ({extra.Count}, not counted): {string.Join(", ", extra.Take(30))}{(extra.Count > 30 ? ", …" : "")}");
            var showAll = Environment.GetEnvironmentVariable("HUSSARS_PARITY_ALL") == "1";
            if (explained.Count > 0) Console.WriteLine($"Known almanac errors ({explained.Values.Sum(v => v.Count)} field values; the import follows the script):");
            foreach (var kv in explained)
            {
                Console.WriteLine($"  {kv.Value.Count,4} × {kv.Key}");
                foreach (var m in kv.Value.Take(showAll ? int.MaxValue : 2)) Console.WriteLine($"         e.g. {Clip(m)}");
            }
            if (mismatchesByField.Count > 0) Console.WriteLine("UNEXPLAINED mismatches:");
            foreach (var kv in mismatchesByField)
            {
                Console.WriteLine($"  {kv.Key}: {kv.Value.Count} mismatches");
                foreach (var m in kv.Value.Take(showAll ? int.MaxValue : 5)) Console.WriteLine($"      {Clip(m)}");
            }
            if (data.Problems.Count > 0) Console.WriteLine($"Import problems: {data.Problems.Count} (run 'import' to list them)");
            var pass = missing.Count == 0 && mismatchesByField.Count == 0;
            Console.WriteLine(pass ? "PARITY OK" : "PARITY FAILED");
            return pass ? 0 : 1;
        }

        /// <summary>Our unit in the almanac's field names and units.</summary>
        private static Dictionary<string, object?> AlmanacShape(ObjectData o, NationData nation, IDictionary<string, object?> c, double px, double frame)
        {
            var b = o.Base;
            var p = o.Prop;
            var d = new Dictionary<string, object?>
            {
                ["hp"] = b["maxhp"],
                ["buildtime_frames"] = Math.Round(D(b["buildtime"]) / frame),
                ["costpercent"] = p["costpercent"],
                ["score"] = p["score"],
                ["usage"] = ConstantName(c, "gc_obj_usage_", p["usage"]),
                ["vision"] = p["vision"],
                ["searchradius_px"] = D(p["searchradius"]) * px,
                ["transport"] = p["transport"],
                ["fishingmax"] = b["fishingmax"],
                ["fishingspeed"] = b["fishingspeed"],
                ["aiforce"] = p["aiforce"],
                ["walkintervalfactor"] = p["walkintervalfactor"],
                ["shield"] = b["shield"],
                ["speed"] = MotionSpeed(o), // not in the script (it only holds a multiplier): the .acl walk step in the almanac's units
                ["peasantabsorber"] = p["peasantabsorber"],
                ["name_en"] = o.Name,
            };
            for (var i = 0; i < Resources.Length; i++) d[Resources[i]] = At(b["price"], i + 1);
            foreach (var kind in ProtectionKinds) d["prot_" + kind] = At(b["protection"], (int)(long)c["gc_obj_weapon_kind_" + kind]!);
            foreach (var flag in new[] { "bnohungry", "bmercenary", "bofficer", "bdrummer", "bpriest", "bartillery", "bartprepare" })
                d[flag] = p[flag];
            d["consume"] = ResourceMap(p["consume"]);

            var weapons = new List<Dictionary<string, object?>>();
            for (var i = 0; i < 4; i++)
            {
                if (!(At(p["weapon"], i) is Dictionary<string, object?> ws) || !(ws["enabled"] is bool en) || !en) continue;
                var wb = At(b["weapon"], i) as Dictionary<string, object?> ?? new Dictionary<string, object?>();
                weapons.Add(new Dictionary<string, object?>
                {
                    ["index"] = (long)i,
                    ["damage"] = wb.GetValueOrDefault("damage"),
                    ["pause_frames"] = Math.Round(D(wb.GetValueOrDefault("pause")) / frame),
                    ["radiusmin_px"] = D(ws["radiusmin"]) * px,
                    ["radiusmax_px"] = D(wb.GetValueOrDefault("radiusmax")) * px,
                    ["dispertion_px"] = D(wb.GetValueOrDefault("dispertion")) * px,
                    ["kind"] = D(ws["kind"]) == 0 ? null : ConstantName(c, "gc_obj_weapon_kind_", ws["kind"])?.Replace("gc_obj_weapon_kind_", ""),
                    ["weaponsid"] = ws["weaponsid"],
                    ["cost"] = ResourceMap(ws["cost"]),
                });
            }
            d["weapons"] = weapons;

            // production: fixedproduce[k] = { id: producer, build: [{ id: what it makes }] }; prerequisites: accesscontrol[k] = { id, req: [...] }
            d["trained_in"] = List(nation.Country["fixedproduce"])
                .OfType<Dictionary<string, object?>>()
                .Where(f => List(f["build"]).OfType<Dictionary<string, object?>>().Any(x => (string?)x["id"] == o.Sid))
                .Select(f => (string?)f["id"])
                .Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
            d["prereqs"] = List(nation.Country["accesscontrol"])
                .OfType<Dictionary<string, object?>>()
                .Where(a => (string?)a["id"] == o.Sid)
                .SelectMany(a => List(a["req"]).OfType<string>())
                .Where(s => s.Length > 0).Distinct().ToList();
            return d;
        }

        // gc_obj_speed_* x 0.0009375 (= 0.03 / 32) = TrackPointMoveStep for 12 of the 17 design constants (docs/formats/acl.md).
        private const double MoveStepPerSpeedUnit = 0.0009375;
        private static double? MotionSpeed(ObjectData o) => o.Motion == null ? (double?)null : Math.Round(o.Motion.WalkMoveStep / MoveStepPerSpeedUnit, 6);

        private static List<object?> List(object? v) => v as List<object?> ?? new List<object?>();
        private static object? At(object? list, int i) => list is List<object?> l && i < l.Count ? l[i] : null; // trimmed tail = default
        private static double D(object? x) => x == null ? 0 : Convert.ToDouble(x, CultureInfo.InvariantCulture);

        private static Dictionary<string, double> ResourceMap(object? array)
        {
            var map = new Dictionary<string, double>();
            for (var i = 0; i < Resources.Length; i++)
                if (D(At(array, i + 1)) != 0) map[Resources[i]] = D(At(array, i + 1));
            return map;
        }

        private static string? ConstantName(IDictionary<string, object?> constants, string prefix, object? value)
        {
            foreach (var kv in constants)
                if (kv.Key.StartsWith(prefix, StringComparison.Ordinal) && !kv.Key.EndsWith("_count", StringComparison.Ordinal) && kv.Value is long l && D(value) == l)
                    return kv.Key;
            return null;
        }

        // ---- comparison ----

        private static string Clip(string s) => s.Length <= 220 ? s : s.Substring(0, 220) + "…";

        /// <param name="strict">false: treat almanac melee minimum ranges as the 0 the game uses</param>
        private static bool Same(string field, JsonElement expected, object? ours, bool strict)
        {
            if (expected.ValueKind == JsonValueKind.Undefined || expected.ValueKind == JsonValueKind.Null)
            {
                if (field == "consume") return ours is Dictionary<string, double> m && m.Count == 0;
                if (field == "name_en") return ours == null;
                return NullMeans.TryGetValue(field, out var def) && SameScalar(def, ours, field);
            }
            switch (field)
            {
                case "walkintervalfactor" when expected.ValueKind == JsonValueKind.String:
                    return WalkIntervalNames.TryGetValue(expected.GetString()!, out var w) && Math.Abs(w - D(ours)) < 1e-9;
                case "consume":
                    return SameMap(expected, ours as Dictionary<string, double>);
                case "trained_in":
                case "prereqs":
                {
                    var exp = expected.EnumerateArray().Select(x => x.GetString()).OrderBy(x => x).ToList();
                    var got = ((List<string?>)ours!).OrderBy(x => x).ToList();
                    return exp.SequenceEqual(got);
                }
                case "weapons":
                {
                    var exp = expected.EnumerateArray().ToList();
                    var got = (List<Dictionary<string, object?>>)ours!;
                    if (exp.Count != got.Count) return false;
                    for (var i = 0; i < exp.Count; i++)
                        foreach (var wf in new[] { "index", "damage", "pause_frames", "radiusmin_px", "radiusmax_px", "dispertion_px", "kind", "weaponsid", "cost" })
                        {
                            var e = exp[i].TryGetProperty(wf, out var x) ? x : default;
                            if (!strict && wf == "radiusmin_px" && e.ValueKind == JsonValueKind.Number && e.GetDouble() < _meleeRadiusPx && D(got[i][wf]) == 0)
                                continue;
                            if (wf == "cost" ? !SameMap(e, got[i][wf] as Dictionary<string, double>) : !SameScalar(e, got[i][wf], wf)) return false;
                        }
                    return true;
                }
            }
            return SameScalar(expected, ours, field);
        }

        private static bool SameMap(JsonElement expected, Dictionary<string, double>? ours)
        {
            ours ??= new Dictionary<string, double>();
            if (expected.ValueKind != JsonValueKind.Object) return ours.Count == 0;
            var exp = expected.EnumerateObject().Where(p => p.Value.GetDouble() != 0).ToDictionary(p => p.Name, p => p.Value.GetDouble());
            return exp.Count == ours.Count && exp.All(kv => ours.TryGetValue(kv.Key, out var v) && Math.Abs(v - kv.Value) < 1e-6);
        }

        private static bool SameScalar(object expected, object? ours, string field)
        {
            object? e = expected is JsonElement je ? je.ValueKind switch
            {
                JsonValueKind.Number => je.GetDouble(),
                JsonValueKind.String => je.GetString(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null,
            } : expected;
            if (e == null) return ours == null || SameScalar(0.0, ours, field) || Equals(ours, ""); // almanac null = default
            if (e is double ed)
            {
                if (!(ours is long || ours is double)) return ed == 0 && ours == null;
                // pixel values: the almanac rounds tiles×53.33 to whole pixels
                var tolerance = field.EndsWith("_px", StringComparison.Ordinal) ? 1.0 : 1e-6;
                return Math.Abs(ed - D(ours)) <= tolerance;
            }
            return Equals(e, ours);
        }

        private static string Show(JsonElement e) =>
            e.ValueKind == JsonValueKind.Undefined ? "(absent)" : JsonSerializer.Serialize(e); // re-serialised: compact
        private static string ShowOurs(object? v) => JsonSerializer.Serialize(v);
    }
}
