#!/usr/bin/env python3
"""Parser + inheritance resolver for Cossacks 3's "struct text" files
(.actor, .lib, .prop, .objects, .mat, .acl ...) and an object -> actor -> mesh -> material -> texture tracer.

Usage (from tools/research):
    uv run structtext.py <file> [--where KEY=VALUE]   # print the file's sections, inheritance resolved, as JSON
    uv run structtext.py --trace archer               # trace an object (by .prop file name or CustomName)
    uv run structtext.py --selftest

<file> is a path, or relative to COSSACKS3_PATH (or the default Mac Steam path)/data,
e.g. actors/units/archer.actor. --where keeps only sections whose resolved KEY equals VALUE
(useful for actors/actors.lib: --where LODActorName=archer). Output keys are flat dotted paths.
Only reads the game files. Grammar and inheritance rules: docs/formats/structtext.md.
"""

import json
import os
import re
import struct
import sys
from pathlib import Path

DEFAULT = Path("~/Library/Application Support/Steam/steamapps/common/Cossacks 3").expanduser()
ROOT = Path(os.environ.get("COSSACKS3_PATH", DEFAULT)).expanduser()

_ATTR = re.compile(r"\{(.*)\}\s*$")
_OPEN = re.compile(r"^(?:(?P<name>[^=:{}]*?)\s*:\s*)?(?P<kind>section|struct)\.begin\b\s*(?P<attrs>\{.*\})?\s*$")


class Section:
    def __init__(self, name, attrs):
        self.name, self.attrs, self.ops = name, attrs, []   # ops: ("set", path, value) | ("open", name, attrs) | ("close",)


def _attrs(s):
    m = _ATTR.search(s or "")
    return dict((k.strip(), v.strip()) for k, _, v in (p.partition("=") for p in m.group(1).split(";") if p.strip())) if m else {}


def parse(text):
    """-> (file_attrs, [Section]). Lines: `//` comments, `{a=b; c=d}` file header, `[name :] section.begin [{..}]`,
    `name : struct.begin [{..}]`, `struct.end`, `section.end`, `key = value` (split on the first '=')."""
    file_attrs, sections, cur = {}, [], None
    for raw in text.splitlines():
        line = raw.strip()
        if not line or line.startswith("//"):
            continue
        m = _OPEN.match(line)
        if m and m["kind"] == "section":
            cur = Section(m["name"] or None, _attrs(m["attrs"]))
            sections.append(cur)
        elif m:
            cur.ops.append(("open", m["name"] or "", _attrs(m["attrs"])))
        elif line == "section.end":
            cur = None
        elif line == "struct.end":
            cur.ops.append(("close",))
        elif line.startswith("{") and cur is None:
            file_attrs = _attrs(line)
        elif "=" in line and cur is not None:
            k, _, v = line.partition("=")
            cur.ops.append(("set", k.strip(), v.strip()))
        else:
            raise ValueError(f"unparsed line: {raw!r}")
    return file_attrs, sections


def _join(prefix, name):
    return name if not prefix else prefix + name if name.startswith("[") else f"{prefix}.{name}"


def _subtree(flat, sub):
    out = {}
    for k, v in flat.items():
        if k == sub:
            out[""] = v
        elif k.startswith(sub) and k[len(sub)] in ".[":
            out[k[len(sub):].lstrip(".")] = v
    return out


class Game:
    """Loads files under <root>/data and resolves refurl/refkey inheritance (memoised)."""

    def __init__(self, root=ROOT):
        self.root, self._files, self._sections, self.warnings = Path(root), {}, {}, []

    def path(self, ref):                       # ".\data\actors\x.actor" -> <root>/data/actors/x.actor
        p = Path(ref.replace("\\", "/"))
        return p if p.is_absolute() else self.root / p

    def load(self, path):
        path = Path(path)
        if path not in self._files:
            self._files[path] = parse(path.read_text(encoding="latin-1"))
        return self._files[path]

    def sections(self, path):
        """Resolved sections of a file: [(name|None, flat dict)]."""
        path = Path(path)
        return [(s.name, self._resolve(path, i)) for i, s in enumerate(self.load(path)[1])]

    def _resolve(self, path, idx, partial=None):
        key = (path, idx)
        if key in self._sections and partial is None:
            return self._sections[key]
        sec = self.load(path)[1][idx]
        flat = self._ref(path, sec.attrs, partial) if "refurl" in sec.attrs or "refkey" in sec.attrs else {}
        stack = []
        for op in sec.ops:
            if op[0] == "open":
                prefix = self._alloc(flat, _join(stack[-1] if stack else "", op[1]))
                stack.append(prefix)
                if op[2]:
                    for k, v in self._ref(path, op[2], flat).items():
                        flat[_join(prefix, k) if k else prefix] = v
            elif op[0] == "close":
                stack.pop()
            else:
                flat[self._alloc(flat, _join(stack[-1] if stack else "", op[1]))] = op[2]
        self._sections[key] = flat
        return flat

    def _ref(self, path, attrs, current):
        """Resolve {refurl; refkey}: a section (refkey = "name", "name.sub.path" or ".sub.path") of refurl (default: this file)."""
        target = self.path(attrs["refurl"]) if "refurl" in attrs else path
        key = attrs.get("refkey", "")
        name, _, sub = (None, "", key[1:]) if key.startswith(".") else key.partition(".")
        secs = self.load(target)[1]
        idx = next((i for i, s in enumerate(secs) if s.name == name), None) if name else 0
        if idx is None or idx >= len(secs):    # dangling ref (exists in the shipped data): treated as an empty base
            self.warnings.append(f"{path.name}: unresolved {attrs}")
            return {}
        if target == path and "refurl" not in attrs and current is not None:
            flat = current                        # same-file ref inside a block: the section as built so far
        else:
            flat = self._resolve(target, idx)     # section-level same-file ref (or refurl): the named section
        return dict(_subtree(flat, sub)) if sub else dict(flat)

    @staticmethod
    def _alloc(flat, p):
        """Replace each `[*]` with the next free index under its parent path."""
        while "[*]" in p:
            head = p[:p.index("[*]")]
            used = [int(m[1]) for k in flat if k.startswith(head + "[") and (m := re.match(r"\[(\d+)\]", k[len(head):]))]
            p = p.replace("[*]", f"[{max(used) + 1 if used else 0}]", 1)
        return p


def find_file(arg):
    p = Path(arg).expanduser()
    return p if p.exists() else ROOT / "data" / arg


def ddsinfo(path):
    try:
        b = open(path, "rb").read(148)
    except OSError:
        return "MISSING"
    if b[:4] != b"DDS ":
        return "not DDS"
    h, w = struct.unpack_from("<2I", b, 12)
    pf_flags, four = struct.unpack_from("<I4s", b, 80)
    if four == b"DX10":
        return f"{w}x{h} DX10 dxgi={struct.unpack_from('<I', b, 128)[0]}"
    return f"{w}x{h} " + (four.decode("latin-1") if pf_flags & 4 else f"uncompressed {struct.unpack_from('<I', b, 88)[0]}bpp")


def trace(sid):
    g = Game()
    data = ROOT / "data"
    props = sorted(data.glob(f"objects/**/{sid}.prop"), key=lambda p: ("ref" in p.parts, "attach" in p.parts, str(p)))
    props = [p for p in props if "ref" not in p.parts]
    if not props:
        for p in data.glob("objects/**/*.prop"):
            if "ref" not in p.parts and re.search(rf"^\s*(CustomName|BaseName)\s*=\s*{re.escape(sid)}\s*$", p.read_text("latin-1"), re.M):
                props = [p]
                break
    if not props:
        print(f"no .prop for {sid!r}")
        return 1
    prop = props[0]
    rel = lambda p: str(Path(p).relative_to(ROOT)) if str(p).startswith(str(ROOT)) else str(p)
    print(f"object      {sid}")
    for objs in sorted(data.glob("objects/**/*.objects")):
        if prop.name.lower() in objs.read_text("latin-1").lower().replace("\\", "/"):
            print(f"  listed in {rel(objs)}  (via objects/objects.lib ObjectCollection.LoadFromFile)")
    secs = {n: f for n, f in g.sections(prop)}
    print(f"  prop      {rel(prop)}")
    m, a = secs.get("mainproperty", {}), secs.get("actorproperty", {})
    print(f"  mainproperty: CustomName={m.get('CustomName')} BaseName={m.get('BaseName')} RaceName={m.get('RaceName')}")
    actor_name = a.get("LODActorName")
    print(f"  actorproperty: LODActorName={actor_name} DefaultMeshName={a.get('DefaultMeshName')}")
    mat = secs.get("materialproperty", {})
    lib = next((f for _, f in g.sections(data / "actors/actors.lib") if f.get("LODActorName") == actor_name), None)
    if not lib:
        print("  no actors.lib entry")
        return 1
    print(f"actor       actors.lib: LODActorName={actor_name} -> {lib['LODActorFileName']} (material library '{lib['MaterialLibraryInterfaceName']}')")
    actor = dict(g.sections(g.path(lib["LODActorFileName"]))[0][1])
    for k in ("Animations.LoadFromFile", "TransformationFrameList.LoadFromFile"):
        if actor.get(k):
            print(f"  {k} = {actor[k]}")
    matlib = next(f["MaterialLibraryInterfaceFileName"] for _, f in g.sections(data / "materials/materials.lib")
                  if f["MaterialLibraryInterfaceName"] == lib["MaterialLibraryInterfaceName"])
    materials = {f.get("Material.Name"): f for _, f in g.sections(g.path(matlib))}
    print(f"  material library {lib['MaterialLibraryInterfaceName']} -> {matlib}")
    for i in sorted({int(x) for k in actor if (x := (re.match(r"ActorList\.Items\[(\d+)\]\.Name$", k) or [0, None])[1]) is not None}):
        pre = f"ActorList.Items[{i}]"
        meshes = {k.split(".LODList.Items[")[1].split("]")[0]: v for k, v in actor.items()
                  if k.startswith(pre + ".LODList.Items[") and k.endswith(".MeshObjects.LoadFromFile") and v}
        mname = mat.get(f"Mesh[{i}].DefaultMaterialName")
        img = (materials.get(mname) or {}).get("Material.Texture.image")
        print(f"  mesh[{i}] {actor[pre + '.Name']}  LODs {meshes}")
        print(f"      material {mname!r} -> texture {img}  [{ddsinfo(g.path(img)) if img else '-'}]")
    return 0


def selftest():
    import tempfile
    with tempfile.TemporaryDirectory() as d:
        d = Path(d)
        (d / "base.t").write_text("section.begin\n A.B[0] = 1\n L : struct.begin\n  [*] = x\n struct.end\nsection.end\n")
        (d / "kid.t").write_text("// c\nsection.begin {refurl=base.t}\n A.B[0] = 2\n L[*] = y\n"
                                 " I[*] : struct.begin {refurl=base.t; refkey=.A}\n  C = 3\n struct.end\nsection.end\n")
        flat = Game(d).sections(d / "kid.t")[0][1]
    assert flat == {"A.B[0]": "2", "L[0]": "x", "L[1]": "y", "I[0].B[0]": "1", "I[0].C": "3"}, flat
    print("ok")


def main(argv):
    if not argv:
        print(__doc__)
        return 2
    if argv[0] == "--selftest":
        return selftest() or 0
    if argv[0] == "--trace":
        return trace(argv[1])
    where = argv[argv.index("--where") + 1].split("=", 1) if "--where" in argv else None
    out = [{"name": n, "values": f} for n, f in Game().sections(find_file(argv[0]))
           if not where or f.get(where[0]) == where[1]]
    print(json.dumps(out, indent=1))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
