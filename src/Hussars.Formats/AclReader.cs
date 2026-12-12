using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Hussars.Formats
{
    /// <summary>One step of a cycle: play a clip, run a script state, or change the track-point movement (docs/formats/acl.md).</summary>
    public sealed class AclItem
    {
        /// <summary><c>actAnimation</c>, <c>actExecuteState</c> or <c>actTrackPoint</c>.</summary>
        public string Action { get; set; } = "";
        /// <summary>Clip name in the unit's .aaf (actAnimation).</summary>
        public string? AnimationName { get; set; }
        public int? NumberCycle { get; set; }
        /// <summary>Script state to run, e.g. OnAclAnimationReachedAttack (actExecuteState).</summary>
        public string? ExecuteStateName { get; set; }
        /// <summary>actTrackPoint: movement set from here on.</summary>
        public double? MoveStep { get; set; }
        public double? TurnStep { get; set; }
        public string? Mode { get; set; }
        public string? IdleName { get; set; }
    }

    /// <summary>One cycle entry of an .acl file. <c>(Name, From)</c> is the key; <c>Name == From</c> is the loop.</summary>
    public sealed class AclCycle
    {
        public string Name { get; set; } = "";
        public string From { get; set; } = "";
        public bool IsLoop => Name == From;
        /// <summary><c>Options.*</c> as written (acoSkipActions, acoRandomCycle, ...).</summary>
        public Dictionary<string, string> Options { get; set; } = new Dictionary<string, string>();
        /// <summary><c>global.TrackPointMoveStep</c>: movement per move interval while the cycle runs; null when the cycle has no <c>global</c> block.</summary>
        public double? MoveStep { get; set; }
        public double? TurnStep { get; set; }
        public string? Mode { get; set; }
        public string? IdleName { get; set; }
        public List<AclItem> Items { get; set; } = new List<AclItem>();
    }

    /// <summary>data/animations/acl/*.acl: a struct-text array of cycle entries (docs/formats/acl.md).</summary>
    public static class AclReader
    {
        private static readonly Regex Entry = new Regex(@"^\[(\d+)\]\.(.*)$", RegexOptions.Compiled);
        private static readonly Regex Item = new Regex(@"^items\[(\d+)\]\.(.*)$", RegexOptions.Compiled);

        /// <summary>Reads the cycles of an .acl file given by game path (<c>.\data\animations\acl\x.acl</c>); empty if missing.</summary>
        public static List<AclCycle> Read(StructText st, string gamePath)
        {
            var secs = st.Sections(gamePath);
            return secs.Count == 0 ? new List<AclCycle>() : Parse(secs[0]);
        }

        public static List<AclCycle> Parse(StructSection section)
        {
            var indices = new SortedSet<int>();
            foreach (var k in section.Keys)
            {
                var m = Entry.Match(k);
                if (m.Success) indices.Add(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
            }
            var cycles = new List<AclCycle>();
            foreach (var i in indices)
            {
                var p = $"[{i}].";
                var c = new AclCycle
                {
                    Name = section.Get(p + "Name") ?? "",
                    From = section.Get(p + "From") ?? "",
                    MoveStep = Num(section.Get(p + "global.TrackPointMoveStep")),
                    TurnStep = Num(section.Get(p + "global.TrackPointTurnStep")),
                    Mode = section.Get(p + "global.TrackPointMode"),
                    IdleName = section.Get(p + "global.TrackPointIdleName"),
                };
                var items = new SortedSet<int>();
                foreach (var k in section.Keys)
                {
                    if (!k.StartsWith(p, StringComparison.Ordinal)) continue;
                    var rest = k.Substring(p.Length);
                    if (rest.StartsWith("Options.", StringComparison.Ordinal)) c.Options[rest.Substring(8)] = section.Get(k)!;
                    else if (Item.Match(rest) is Match m && m.Success) items.Add(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
                }
                foreach (var j in items)
                {
                    var q = $"{p}items[{j}].";
                    c.Items.Add(new AclItem
                    {
                        Action = section.Get(q + "Action") ?? "",
                        AnimationName = section.Get(q + "AnimationName"),
                        NumberCycle = Num(section.Get(q + "NumberCycle")) is double n ? (int)n : (int?)null,
                        ExecuteStateName = section.Get(q + "ExecuteStateName"),
                        MoveStep = Num(section.Get(q + "TrackPointMoveStep")),
                        TurnStep = Num(section.Get(q + "TrackPointTurnStep")),
                        Mode = section.Get(q + "TrackPointMode"),
                        IdleName = section.Get(q + "TrackPointIdleName"),
                    });
                }
                cycles.Add(c);
            }
            return cycles;
        }

        /// <summary>The walk loop (<c>walk</c> from <c>walk</c>), or null if the file has none.</summary>
        public static AclCycle? WalkLoop(IEnumerable<AclCycle> cycles)
        {
            foreach (var c in cycles)
                if (c.Name == "walk" && c.From == "walk") return c;
            return null;
        }

        private static double? Num(string? s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : (double?)null;
    }
}
