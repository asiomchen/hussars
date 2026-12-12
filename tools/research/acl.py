#!/usr/bin/env python3
"""Animation cycles (`data/animations/acl/*.acl`) and how a unit finds them. Stdlib only.

Usage (from tools/research):
    uv run acl.py --scan                 # parse every .acl/.lib, check links and clip names, speed table
    uv run acl.py --unit archer          # resolved cycles + speed data of one unit (by .prop name)
    uv run acl.py --unit hussar --foot   # also measure the planted-foot speed of the walk clip (needs oss.py)
    uv run acl.py <file.acl>             # print the cycle table of one file

Chain (docs/formats/acl.md): objects/units/<sid>.prop frameanimationproperty.FrameAnimationCyclesLibName
-> animations/acl/acl*.lib section Name -> FileName (.acl) -> cycles. A cycle is selected by (Name, From):
Name = cycle to switch to, From = cycle that is currently playing. Clip names (AnimationName) are clips
of the .aaf named by the actor. Root is COSSACKS3_PATH or the default Mac Steam path. Only reads.
"""

import collections
import re
import statistics
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import structtext as st  # noqa: E402

G = st.Game()
DATA = G.root / "data"
ACL = DATA / "animations/acl"
LIBS = ["acl", "acl_dlc1", "acl_dlc2", "acl_dlc3", "acl_exp1"]
MOVE_INTERVAL_MS = 25  # objects/ref/refunit.prop moveproperty.MoveStepInterval (unit not declared; ms is the fit)


def cycles(path):
    """[{Name, From, CyclesList, opts{}, g{}, items[{}]}] of an .acl file, refurl chains resolved."""
    flat, cs = G.sections(path)[0][1], collections.defaultdict(dict)
    for k, v in flat.items():
        m = re.match(r"\[(\d+)\]\.(.*)", k)
        cs[int(m[1])][m[2]] = v
    out = []
    for i in sorted(cs):
        c, items = cs[i], collections.defaultdict(dict)
        for k, v in c.items():
            if m := re.match(r"items\[(\d+)\]\.(.*)", k):
                items[int(m[1])][m[2]] = v
        out.append({"Name": c.get("Name", ""), "From": c.get("From", ""), "CyclesList": c.get("CyclesList"),
                    "opts": {k[8:]: v for k, v in c.items() if k.startswith("Options.")},
                    "g": {k[7:]: v for k, v in c.items() if k.startswith("global.")},
                    "items": [items[j] for j in sorted(items)]})
    return out


def libs():
    """{lib name: [acl file name, ...]} over acl.lib and the DLC libs (a name may repeat, always the same file)."""
    out = collections.defaultdict(list)
    for lib in LIBS:
        for _, f in G.sections(ACL / f"{lib}.lib"):
            out[f["Name"]].append(Path(f["FileName"].replace("\\", "/")).name)
    return out


def aaf_clips(name):
    p = DATA / "animations/aaf" / name
    if not p.exists():
        return {}
    lines = [l.strip() for l in p.read_text("latin-1").splitlines()[2:] if l.strip() and not l.startswith("//")]
    return {l.split(",")[0].strip('"'): tuple(int(x) for x in l.split(",")[1:3]) for l in lines}


def find_prop(sid):
    c = [p for p in DATA.glob(f"objects/**/{sid}.prop") if "ref" not in p.parts]
    return sorted(c, key=lambda p: "attach" in p.parts)[0] if c else None


def prop_info(sid):
    """sid -> dict(prop, lib, actor, aaf, scale) from the .prop; the file-level refurl header is the fallback base."""
    p = find_prop(sid)
    if not p:
        return None
    text = p.read_text("latin-1")
    secs = dict(G.sections(p))
    base = {}
    if m := re.match(r"\{refurl=([^;}]+)", text):
        base = dict(G.sections(G.path(m[1].strip())))
    get = lambda sec, key: secs.get(sec, {}).get(key, base.get(sec, {}).get(key))  # noqa: E731
    actor = get("actorproperty", "LODActorName")
    lib = next((f for _, f in G.sections(DATA / "actors/actors.lib") if f.get("LODActorName") == actor), None)
    aaf = None
    if lib:
        aaf = Path(dict(G.sections(G.path(lib["LODActorFileName"])))[None].get("Animations.LoadFromFile", "").replace("\\", "/")).name
    return {"prop": p, "lib": get("frameanimationproperty", "FrameAnimationCyclesLibName"), "actor": actor,
            "aaf": aaf or None, "scale": float(get("scaleproperty", "DefaultScale.X") or 1)}


_GC = None


def gc(name):
    """Constant from dmscript.global (Windows-1251); None if absent."""
    global _GC
    if _GC is None:
        t = (DATA / "scripts/dmscript.global").read_text("cp1251")
        _GC = {m[1]: float(m[2]) for m in re.finditer(r"^\s*(gc_obj_speed_\w+)\s*=\s*([\d.]+)\s*;", t, re.M)}
    return _GC.get(name)


def script_info(sid):
    """From lib/unit.script: the `case` block that names `sid` -> walkintervalfactor values and commented gc_obj_speed_* name."""
    lines = (DATA / "scripts/lib/unit.script").read_text("cp1251").splitlines()
    consts = {m[1]: float(m[2]) for m in re.finditer(r"const (cWalkInterval\w+)\s*=\s*([\d.]+)", "\n".join(lines))}
    start = next((i for i, l in enumerate(lines) if re.match(r" {9}'", l) and re.search(rf"'{re.escape(sid)}'", l.split(": begin")[0])), None)
    if start is None:
        return {}
    end = next((i for i in range(start + 1, len(lines)) if re.match(r" {9}\S", lines[i])), len(lines))
    block = "\n".join(lines[start:end])
    f = [consts.get(v, v) if not re.match(r"[\d.]+$", v) else float(v) for v in re.findall(r"walkintervalfactor\s*:=\s*([\w.]+)", block)]
    c = re.search(r"//\s*objbase\.speed\s*:=\s*(gc_obj_speed_\w+)", block)
    return {"walkintervalfactor": f, "commented_speed_const": c[1] if c else None}


def fmt_item(i):
    a = i.get("Action")
    if a == "actAnimation":
        return f"anim {i.get('AnimationName')} x{i.get('NumberCycle')}"
    if a == "actExecuteState":
        return f"exec {i.get('ExecuteStateName')}"
    return f"move step={i.get('TrackPointMoveStep')} mode={i.get('TrackPointMode')}"


def walk_step(cs):
    """TrackPointMoveStep of the self-loop walk cycle (Name == From == 'walk'); None if the file has none."""
    for c in cs:
        if c["Name"] == c["From"] == "walk":
            return float(c["g"].get("TrackPointMoveStep", 0))
    return None


def show_cycles(cs, brief=False):
    for c in cs:
        o, g = c["opts"], c["g"]
        flags = "".join(k[3] for k, v in o.items() if v == "True" and k != "acoSmoothAnimation")  # S=SkipActions, R=Random*
        gs = f" step={g['TrackPointMoveStep']} {g.get('TrackPointMode', '')}" if g.get("TrackPointMoveStep") not in (None, "0") else ""
        print(f"  {c['Name']:<10} from {c['From']:<10} [{flags}]{gs}" + ("" if brief else "  " + " | ".join(fmt_item(i) for i in c["items"])))


def foot_speed(sid, clip="walk"):
    """Median |dy| per clip frame of mesh vertices on the ground during `clip` (model units; rider + horse mesh)."""
    import oss
    info = prop_info(sid)
    clips = aaf_clips(info["aaf"])
    a, b = clips[clip]
    out = {}
    for tag, path in (("body", DATA / f"actors/units/{sid}.oss"), ("horse", DATA / f"actors/units/attach/{sid}_horse.oss")):
        if not path.exists():
            continue
        m = oss.Oss(path.read_bytes())
        ps = [m.posed(f) for f in range(a, min(b, m.n_frames - 1) + 1)]
        sp = []
        for t in range(len(ps) - 1):
            z0, z1 = min(p[2] for p in ps[t]), min(p[2] for p in ps[t + 1])
            sp += [abs(q[1] - p[1]) for p, q in zip(ps[t], ps[t + 1]) if p[2] < z0 + 0.03 and q[2] < z1 + 0.03]
        cen = [tuple(sum(p[i] for p in P) / len(P) for i in range(3)) for P in ps]
        out[tag] = (statistics.median(sp) if sp else 0.0, [round(cen[-1][i] - cen[0][i], 3) for i in range(3)], b - a + 1)
    return out


def unit(sid, foot=False):
    info = prop_info(sid)
    if not info:
        print(f"no .prop for {sid!r}")
        return 1
    L = libs()
    print(f"{sid}: {info['prop'].relative_to(DATA)}  FrameAnimationCyclesLibName={info['lib']!r}  actor={info['actor']}  aaf={info['aaf']}  scale={info['scale']}")
    files = L.get(info["lib"] or "", [])
    if not files:
        print("  no acl.lib entry (static object, or the default 'unit' name)")
        return 0
    f = files[0]
    cs = cycles(ACL / f)
    clips = aaf_clips(info["aaf"] or "")
    print(f"  acl.lib -> {f}  ({len(cs)} cycle entries, {len({c['Name'] for c in cs})} names)")
    show_cycles(cs, brief=True)
    miss = sorted({i["AnimationName"] for c in cs for i in c["items"] if i.get("Action") == "actAnimation" and i["AnimationName"] not in clips})
    print(f"  clip names missing from {info['aaf']}: {miss or 'none'}")
    step, s = walk_step(cs), script_info(sid)
    print(f"  walk TrackPointMoveStep={step}  script walkintervalfactor={s.get('walkintervalfactor')}  commented speed const={s.get('commented_speed_const')}"
          f" ({gc(s.get('commented_speed_const') or '')})")
    if step:
        print(f"  -> {step * 1000 / MOVE_INTERVAL_MS:.3f} world units/s (step / {MOVE_INTERVAL_MS} ms; likely, see docs)")
    if foot and "walk" in clips:
        f_ = s.get("walkintervalfactor") or [1.0]  # script default 1; later values are per-nation overrides (last 3 letters of the sid)
        f_ = [f_[-1] if len(f_) > 1 and sid[-3:] == "sco" else f_[0]]
        for tag, (v, drift, n) in foot_speed(sid).items():
            pred = step * (1000 / 32 / f_[-1] / MOVE_INTERVAL_MS) / info["scale"] if step else 0
            print(f"  foot[{tag}] planted vertices move {v:.4f} model units per clip frame; predicted {pred:.4f} "
                  f"(step x frame ms {1000 / 32 / f_[-1]:.1f} / {MOVE_INTERVAL_MS} / scale); centroid drift over {n} frames {drift}")
    return 0


def scan():
    L, bad = libs(), 0
    files = sorted(ACL.glob("*.acl"))
    n = sum(len(cycles(f)) for f in files)
    print(f"{len(files)} .acl files, {n} cycle entries; {sum(len(v) for v in L.values())} lib entries / {len(L)} names in {len(LIBS)} libs")
    dis = {k: v for k, v in L.items() if len(set(v)) > 1}
    print(f"names mapped to different files by different libs: {dis or 'none'}")
    used, missing, clipmiss, nowalk = collections.Counter(), [], collections.Counter(), []
    for p in sorted(DATA.glob("objects/**/*.prop")):
        if "ref" in p.parts:
            continue
        info = prop_info(p.stem)
        if not info or not info["lib"]:
            continue
        if info["lib"] not in L:
            missing.append((p.stem, info["lib"]))
            continue
        used[L[info["lib"]][0]] += 1
        clips = aaf_clips(info["aaf"] or "")
        names = {i["AnimationName"] for c in cycles(ACL / L[info["lib"]][0]) for i in c["items"] if i.get("Action") == "actAnimation"}
        clipmiss.update(names - set(clips))  # the acl files are shared by many units; the game checks _unit_IsAnimationExists
        if not {"walk", "idle"} <= set(clips) and "ship" not in info["lib"]:
            nowalk.append(p.stem)
    print(f"props with a cycles lib name: {sum(used.values())} resolve; unresolved: {missing}")
    print(f"clip names an acl uses but the unit's .aaf lacks (prop count): {dict(clipmiss.most_common(8))}; props without walk/idle clip: {nowalk}")
    print(f"\n{'acl file':<26}{'props':>5} {'walk step':>10} {'u/s':>6}  gc_obj_speed_* that step/0.0009375 matches")
    for f in files:
        step = walk_step(cycles(f))
        ratio = (step / 0.0009375) if step else None
        near = [k[13:] for k in ("gc_obj_speed_" + x for x in ("default", "peasant", "hardhorse", "fasthorse", "cannon", "mortar", "howitzer", "multicannon", "fishboat",
                "ferry", "yacht", "yachttur", "chaika", "galley", "frigate", "xebec", "battleship")) if ratio and abs((gc(k) or 0) - ratio) < 0.01]
        print(f"{f.name:<26}{used[f.name]:>5} {step if step is not None else '-':>10} {step * 40 if step else 0:>6.3f}  step/0.0009375={ratio and round(ratio, 2)} {near}")
    return 0


def main(argv):
    if not argv or argv[0] in ("-h", "--help"):
        print(__doc__)
        return 0
    if argv[0] == "--scan":
        return scan()
    if argv[0] == "--unit":
        return unit(argv[1], "--foot" in argv)
    show_cycles(cycles(ACL / argv[0] if (ACL / argv[0]).exists() else st.find_file(argv[0])))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
