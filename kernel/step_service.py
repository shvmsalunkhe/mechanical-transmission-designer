# Real involute gear solids (STEP-first) for Mechanical Transmission Designer.
#
# The page sends the gear parameters; this writes a genuine B-rep STEP built in
# OpenCascade (CadQuery) and prints the result path on stdout as a JSON line:
#   {"ok": true, "step": "...", "stl": "...", "report": {...}}
# or {"ok": false, "error": "..."} — never a broken file.
from __future__ import annotations

import json
import math
import os
import sys
import traceback

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import cadquery as cq  # noqa: E402

from mtd_gear import build_gear, gear_face  # noqa: E402
from mtd_gear_demo import place_pair  # noqa: E402
from mtd_part import build_solid, apply_xf  # noqa: E402


def _num(d, key, default, lo=None, hi=None):
    v = d.get(key, default)
    try:
        v = float(v)
    except (TypeError, ValueError):
        v = float(default)
    if not math.isfinite(v):
        v = float(default)
    if lo is not None:
        v = max(lo, v)
    if hi is not None:
        v = min(hi, v)
    return v


def _export_stl(solid: cq.Solid, path: str) -> None:
    cq.exporters.export(cq.Workplane("XY").newObject([solid]), path,
                        tolerance=0.01, angularTolerance=0.1)


def build(d: dict, out_dir: str) -> dict:
    m = _num(d, "m", 2.0, 0.3, 20.0)
    z1 = int(round(_num(d, "z1", 20, 3, 400)))
    z2 = int(round(_num(d, "z2", 40, 3, 1000)))
    pa = _num(d, "pa", 20.0, 14.5, 30.0)
    face = _num(d, "face", 10.0, 0.5, 300.0)
    back = _num(d, "back", 0.1, 0.0, 2.0)
    bore1 = _num(d, "bore1", 0.0, 0.0, None)
    bore2 = _num(d, "bore2", 0.0, 0.0, None)
    keyway = _num(d, "keyway", 0.0, 0.0, None)
    flank_pts = int(round(_num(d, "flankPts", 9, 3, 40)))
    what = str(d.get("what", "pair"))

    os.makedirs(out_dir, exist_ok=True)
    stem = str(d.get("name") or ("gear" if what in ("pair", "both", "gear1", "gear2") else "assembly"))
    stem = "".join(ch for ch in stem if ch.isalnum() or ch in "._- ").strip() or "gear"

    report: dict = {"m": m, "z1": z1, "z2": z2, "pa": pa, "face": face,
                    "back": back, "flankPts": flank_pts, "warnings": []}
    if 2 * bore1 >= m * z1:
        report["warnings"].append("bore 1 is larger than the root circle - ignored")
        bore1 = 0.0
    if 2 * bore2 >= m * z2:
        report["warnings"].append("bore 2 is larger than the root circle - ignored")
        bore2 = 0.0

    out = {"ok": True}
    if what in ("part", "assembly") and d.get("parts"):
        solids, bad, kinds = [], [], []
        for spec in d["parts"]:
            name = str(spec.get("name") or "part")
            try:
                solid = apply_xf(build_solid(spec), spec.get("xf"))
                if not solid.isValid():
                    raise RuntimeError("the built body is not valid")
                if not solid.Solids():
                    raise RuntimeError("the build produced no solid")
                solids.append((name, solid))
                kinds.append(str(spec.get("kind", "disc")))
            except Exception as e:      # one part never stops the whole file
                bad.append(f"{name}: {e}")
        if not solids:
            raise RuntimeError("no part could be built: " + "; ".join(bad[:3]))
        path = os.path.join(out_dir, f"{stem}.step")
        cq.exporters.export(cq.Workplane("XY").newObject([s for _, s in solids]), path,
                            exportType="STEP")
        out["step"] = path
        report["parts"] = len(solids)
        report["skipped"] = bad
        report["volumes"] = [round(s.Volume(), 1) for _, s in solids][:40]
        report["names"] = [n for n, _ in solids][:60]
        report["kinds"] = kinds[:60]
        from collections import Counter
        report["faceTypes"] = [dict(Counter(f.geomType() for f in s.Faces())) for _, s in solids][:60]
    elif what in ("pair", "both"):
        asm, cd = place_pair(m=m, z1=z1, z2=z2, pa=pa, face=face, back=back,
                             bore=bore1, keyway=keyway)
        path = os.path.join(out_dir, f"{stem}.step")
        asm.save(path, "STEP")
        out["step"] = path
        report["centreDistance"] = cd
        report["ratio"] = z2 / z1
        # A tessellated twin of the assembly, for anyone who wants the same model as a mesh.
        try:
            g1 = build_gear(m=m, z=z1, pa=pa, face=face, back=back, bore=bore1,
                            keyway=keyway)
            g2 = build_gear(m=m, z=z2, pa=pa, face=face, back=back, bore=bore2,
                            keyway=keyway)
            g2 = g2.rotate(cq.Vector(0, 0, 0), cq.Vector(0, 0, 1),
                           math.degrees(math.pi / z2)).translate(cq.Vector(cd, 0, 0))
            stl = os.path.join(out_dir, f"{stem}_assembly.stl")
            cq.exporters.export(cq.Workplane("XY").newObject([g1, g2]), stl,
                                tolerance=0.01, angularTolerance=0.1)
            out["stl"] = stl
            report["volumes"] = [round(g1.Volume(), 1), round(g2.Volume(), 1)]
        except Exception as e:  # the STEP is the deliverable; the STL is a bonus
            report["warnings"].append(f"assembly STL skipped: {e}")
    else:
        which = 1 if what in ("gear1", "part1", "1") else 2
        z = z1 if which == 1 else z2
        bore = bore1 if which == 1 else bore2
        solid = build_gear(m=m, z=z, pa=pa, face=face, back=back, bore=bore,
                           keyway=keyway, flank_pts=flank_pts)
        path = os.path.join(out_dir, f"{stem}.step")
        cq.exporters.export(cq.Workplane("XY").newObject([solid]), path,
                            exportType="STEP")
        out["step"] = path
        report["gear"] = which
        report["z"] = z
        report["volume"] = round(solid.Volume(), 1)
        try:
            stl = os.path.join(out_dir, f"{stem}.stl")
            _export_stl(solid, stl)
            out["stl"] = stl
        except Exception as e:
            report["warnings"].append(f"STL skipped: {e}")

    # honest check: what did OpenCascade actually write?
    shape = cq.importers.importStep(out["step"]).val()
    solids = shape.Solids()
    report["solids"] = len(solids)
    report["valid"] = bool(shape.isValid()) and len(solids) > 0
    report["faces"] = len(shape.Faces())
    bb = shape.BoundingBox()
    report["bbox"] = [round(bb.xlen, 3), round(bb.ylen, 3), round(bb.zlen, 3)]
    report["bytes"] = os.path.getsize(out["step"])
    out["report"] = report
    if not report["valid"]:
        raise RuntimeError("OpenCascade produced an invalid solid - nothing was saved")
    return out


def main() -> int:
    try:
        payload = json.loads(sys.stdin.read() or "{}")
        out = build(payload, payload.get("outDir") or HERE)
    except Exception as e:
        print(json.dumps({"ok": False, "error": str(e),
                          "detail": traceback.format_exc(limit=3)}))
        return 1
    print(json.dumps(out))
    return 0


if __name__ == "__main__":
    sys.exit(main())
