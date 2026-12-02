"""Import STEP files back and report what they really contain.

    python check_step.py <file-or-folder> [...]

For every solid: validity, volume and the face-type breakdown. A part whose faces
are hundreds of coplanar PLANEs is still a mesh; a real gear shows BSPLINE /
EXTRUSION flanks and CYLINDER tips, roots and bores.
"""
from __future__ import annotations

import glob
import json
import os
import sys
from collections import Counter

import cadquery as cq


def describe(path: str) -> dict:
    shape = cq.importers.importStep(path).val()
    sols = shape.Solids()
    out = {"file": os.path.basename(path), "valid": bool(shape.isValid()), "solids": len(sols),
           "bodies": []}
    for s in sols:
        ft = Counter(f.geomType() for f in s.Faces())
        out["bodies"].append({"valid": bool(s.isValid()), "volume": round(s.Volume(), 1),
                              "faces": sum(ft.values()), "types": dict(ft)})
    return out


def main(argv: list[str]) -> int:
    files: list[str] = []
    for a in argv or ["."]:
        files += sorted(glob.glob(os.path.join(a, "*.step"))) if os.path.isdir(a) else [a]
    bad = 0
    for f in files:
        try:
            d = describe(f)
        except Exception as e:      # an unreadable file is a failure, not a crash
            d = {"file": os.path.basename(f), "valid": False, "error": str(e)}
        if not d.get("valid") or not d.get("solids"):
            bad += 1
        print(json.dumps(d))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
