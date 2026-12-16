using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Hussars.Formats
{
    /// <summary>One resolved section: ordered flat <c>path -> value</c> pairs (refurl/refkey inheritance applied).</summary>
    public sealed class StructSection
    {
        private readonly Dictionary<string, string> _map;
        private readonly List<string> _order;

        internal StructSection(string? name, Dictionary<string, string> map, List<string> order)
        {
            Name = name;
            _map = map;
            _order = order;
        }

        /// <summary>Section name, or null for an anonymous section.</summary>
        public string? Name { get; }

        /// <summary>Keys in first-assignment order (inherited keys first).</summary>
        public IReadOnlyList<string> Keys => _order;

        public int Count => _order.Count;

        /// <summary>The value at a flat path such as <c>ActorList.Items[0].Name</c>, or null if unset.</summary>
        public string? Get(string key) => _map.TryGetValue(key, out var v) ? v : null;

        public bool Contains(string key) => _map.ContainsKey(key);
    }

    /// <summary>
    /// Reader and inheritance resolver for the "struct text" files (.actor .lib .prop .objects .mat), see docs/formats/structtext.md.
    /// One instance caches every file it parses and every section it resolves. Port of tools/research/structtext.py.
    /// </summary>
    public sealed class StructText
    {
        private static readonly Regex Open = new Regex(
            @"^(?:(?<name>[^=:{}]*?)\s*:\s*)?(?<kind>section|struct)\.begin\b\s*(?<attrs>\{.*\})?\s*$", RegexOptions.Compiled);
        private static readonly Regex AttrBody = new Regex(@"\{(.*)\}\s*$", RegexOptions.Compiled);

        private enum OpKind { Set, Open, Close }

        private sealed class Op
        {
            public OpKind Kind;
            public string Key = "", Value = "";
            public Dictionary<string, string>? Attrs;
        }

        private sealed class RawSection
        {
            public string? Name;
            public Dictionary<string, string> Attrs = new Dictionary<string, string>();
            public List<Op> Ops = new List<Op>();
        }

        /// <summary>An insertion-ordered map; overwriting keeps the original position.</summary>
        private sealed class Flat
        {
            public readonly Dictionary<string, string> Map = new Dictionary<string, string>();
            public readonly List<string> Order = new List<string>();

            public void Set(string key, string value)
            {
                if (!Map.ContainsKey(key)) Order.Add(key);
                Map[key] = value;
            }

            public Flat Clone()
            {
                var c = new Flat();
                foreach (var k in Order) c.Set(k, Map[k]);
                return c;
            }
        }

        private readonly string _root;
        private readonly List<string>? _problems;
        private readonly Dictionary<string, List<RawSection>> _files = new Dictionary<string, List<RawSection>>();
        private readonly Dictionary<(string, int), Flat> _resolved = new Dictionary<(string, int), Flat>();
        private readonly HashSet<(string, int)> _active = new HashSet<(string, int)>();
        private readonly Dictionary<string, Dictionary<string, string>?> _dirs = new Dictionary<string, Dictionary<string, string>?>();
        private readonly Dictionary<string, string?> _mapped = new Dictionary<string, string?>();

        /// <param name="root">The game root (the folder containing <c>data</c>).</param>
        /// <param name="problems">Receives recoverable problems: dangling refs, missing files, unparsed lines.</param>
        public StructText(string root, List<string>? problems = null)
        {
            _root = root;
            _problems = problems;
        }

        /// <summary>
        /// Maps a game path (<c>.\data\actors\x.actor</c>) to the real file, matching each segment
        /// case-insensitively (exact match preferred). Returns null if it does not exist.
        /// </summary>
        public string? MapPath(string gamePath)
        {
            if (_mapped.TryGetValue(gamePath, out var cached)) return cached;
            var current = _root;
            string? result = current;
            // shortcut: two siblings differing only by case resolve to the first one listed; upgrade if an install ships such pairs
            foreach (var seg in gamePath.Replace('\\', '/').Split('/'))
            {
                if (seg.Length == 0 || seg == ".") continue;
                if (!DirEntries(current).TryGetValue(seg, out var real)) { result = null; break; }
                current = Path.Combine(current, real);
            }
            if (result != null) result = current;
            _mapped[gamePath] = result;
            return result;
        }

        private Dictionary<string, string> DirEntries(string dir)
        {
            if (_dirs.TryGetValue(dir, out var d) && d != null) return d;
            d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(dir))
                foreach (var e in Directory.EnumerateFileSystemEntries(dir))
                {
                    var n = Path.GetFileName(e);
                    if (!d.ContainsKey(n)) d[n] = n;
                }
            _dirs[dir] = d;
            return d;
        }

        /// <summary>Resolved sections of a file given by game path (<c>.\data\...</c>). Empty list (and a problem) if the file is missing.</summary>
        public IReadOnlyList<StructSection> Sections(string gamePath)
        {
            var path = MapPath(gamePath);
            if (path == null || !File.Exists(path))
            {
                _problems?.Add($"structtext: file not found: {gamePath}");
                return Array.Empty<StructSection>();
            }
            var raw = Raw(path);
            var list = new List<StructSection>(raw.Count);
            for (var i = 0; i < raw.Count; i++)
            {
                var f = Resolve(path, i);
                list.Add(new StructSection(raw[i].Name, f.Map, f.Order));
            }
            return list;
        }

        private List<RawSection> Raw(string path)
        {
            if (_files.TryGetValue(path, out var cached)) return cached;
            var sections = new List<RawSection>();
            RawSection? cur = null;
            foreach (var raw in GameEncoding.ReadText(path).Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
                var m = Open.Match(line);
                if (m.Success && m.Groups["kind"].Value == "section")
                {
                    var name = m.Groups["name"].Value;
                    cur = new RawSection { Name = name.Length > 0 ? name : null, Attrs = ParseAttrs(m.Groups["attrs"].Value) };
                    sections.Add(cur);
                }
                else if (m.Success && cur != null)
                    cur.Ops.Add(new Op { Kind = OpKind.Open, Key = m.Groups["name"].Value, Attrs = ParseAttrs(m.Groups["attrs"].Value) });
                else if (line == "section.end") cur = null;
                else if (line == "struct.end" && cur != null) cur.Ops.Add(new Op { Kind = OpKind.Close });
                else if (cur == null && line.StartsWith("{", StringComparison.Ordinal)) { } // file header: not applied (see structtext.md)
                else if (cur != null && line.IndexOf('=') > 0)
                {
                    var eq = line.IndexOf('=');
                    cur.Ops.Add(new Op { Kind = OpKind.Set, Key = line.Substring(0, eq).Trim(), Value = line.Substring(eq + 1).Trim() });
                }
                else _problems?.Add($"structtext: {Path.GetFileName(path)}: unparsed line: {line}");
            }
            _files[path] = sections;
            return sections;
        }

        private static Dictionary<string, string> ParseAttrs(string text)
        {
            var attrs = new Dictionary<string, string>();
            var m = AttrBody.Match(text);
            if (!m.Success) return attrs;
            foreach (var part in m.Groups[1].Value.Split(';'))
            {
                if (part.Trim().Length == 0) continue;
                var eq = part.IndexOf('=');
                attrs[(eq < 0 ? part : part.Substring(0, eq)).Trim()] = eq < 0 ? "" : part.Substring(eq + 1).Trim();
            }
            return attrs;
        }

        private static string Join(string prefix, string name) =>
            prefix.Length == 0 ? name : name.StartsWith("[", StringComparison.Ordinal) ? prefix + name : prefix + "." + name;

        private Flat Resolve(string path, int idx)
        {
            var key = (path, idx);
            if (_resolved.TryGetValue(key, out var done)) return done;
            if (!_active.Add(key))
            {
                _problems?.Add($"structtext: {Path.GetFileName(path)}: reference cycle");
                return new Flat();
            }
            var sec = Raw(path)[idx];
            var flat = sec.Attrs.ContainsKey("refurl") || sec.Attrs.ContainsKey("refkey") ? Ref(path, sec.Attrs, null) : new Flat();
            var stack = new List<string>();
            foreach (var op in sec.Ops)
            {
                var top = stack.Count > 0 ? stack[stack.Count - 1] : "";
                if (op.Kind == OpKind.Open)
                {
                    var prefix = Alloc(flat, Join(top, op.Key));
                    stack.Add(prefix);
                    if (op.Attrs!.Count > 0)
                    {
                        var baseFlat = Ref(path, op.Attrs, flat);
                        foreach (var k in baseFlat.Order) flat.Set(k.Length > 0 ? Join(prefix, k) : prefix, baseFlat.Map[k]);
                    }
                }
                else if (op.Kind == OpKind.Close) { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); }
                else flat.Set(Alloc(flat, Join(top, op.Key)), op.Value);
            }
            _active.Remove(key);
            _resolved[key] = flat;
            return flat;
        }

        /// <summary>
        /// Resolves {refurl; refkey}: refkey is "name", "name.sub.path" or ".sub.path" of refurl's file (default: this file).
        /// Returns a private copy of the target (or its subtree). Dangling refs give an empty base and a problem.
        /// </summary>
        private Flat Ref(string path, Dictionary<string, string> attrs, Flat? current)
        {
            var hasUrl = attrs.TryGetValue("refurl", out var url);
            string? target = hasUrl ? MapPath(url!) : path;
            attrs.TryGetValue("refkey", out var rk);
            var refkey = rk ?? "";
            string? name = null, sub;
            if (refkey.StartsWith(".", StringComparison.Ordinal)) sub = refkey.Substring(1);
            else
            {
                var dot = refkey.IndexOf('.');
                name = dot < 0 ? refkey : refkey.Substring(0, dot);
                sub = dot < 0 ? "" : refkey.Substring(dot + 1);
                if (name.Length == 0) name = null; // python: `if name` is falsy for ""
            }
            if (target == null || !File.Exists(target))
            {
                _problems?.Add($"structtext: {Path.GetFileName(path)}: missing ref file {url}");
                return new Flat();
            }
            var secs = Raw(target);
            var idx = -1;
            if (name == null) idx = 0;
            else for (var i = 0; i < secs.Count; i++) if (secs[i].Name == name) { idx = i; break; }
            if (idx < 0 || idx >= secs.Count)
            {
                // the shipped data has 100+ of these; treated as an empty base
                _problems?.Add($"structtext: {Path.GetFileName(path)}: unresolved ref {url} {refkey}");
                return new Flat();
            }
            // same-file ref inside a block uses the section as built so far; at section level (no current) it resolves the named section
            var sameFilePartial = target == path && !hasUrl;
            var flat = sameFilePartial && current != null ? current : Resolve(target, idx);
            if (sub.Length == 0) return flat.Clone();
            var outFlat = new Flat();
            foreach (var k in flat.Order)
            {
                if (k == sub) outFlat.Set("", flat.Map[k]);
                else if (k.Length > sub.Length && k.StartsWith(sub, StringComparison.Ordinal) && (k[sub.Length] == '.' || k[sub.Length] == '['))
                    outFlat.Set(k.Substring(sub.Length).TrimStart('.'), flat.Map[k]);
            }
            return outFlat;
        }

        /// <summary>Replaces each <c>[*]</c> with the next free index under its parent path.</summary>
        // shortcut: scans every key per [*]; fine for the shipped files (largest list ~630 appends), index it if a mod ships 10k+
        private static string Alloc(Flat flat, string p)
        {
            int star;
            while ((star = p.IndexOf("[*]", StringComparison.Ordinal)) >= 0)
            {
                var head = p.Substring(0, star);
                var next = 0;
                foreach (var k in flat.Order)
                {
                    if (k.Length <= head.Length + 1 || !k.StartsWith(head + "[", StringComparison.Ordinal)) continue;
                    var end = k.IndexOf(']', head.Length);
                    if (end > head.Length + 1 && int.TryParse(k.Substring(head.Length + 1, end - head.Length - 1), out var n) && n >= next) next = n + 1;
                }
                p = p.Substring(0, star) + "[" + next + "]" + p.Substring(star + 3);
            }
            return p;
        }
    }
}
