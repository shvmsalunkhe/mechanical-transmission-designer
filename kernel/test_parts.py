"""Regression test for the v2 kernel paths (worm, helical, internal, bevel taper, smooth
outlines, revolve, blind pockets). Run: python test_parts.py  -> ALL OK"""
import math
from collections import Counter
import cadquery as cq
from mtd_part import build_solid

G = {"k": "g", "m": 1, "z": 20, "pa": 20, "back": 0.05}


def faces(s):
    return Counter(f.geomType() for f in s.Faces())


def cyc_pts(N=11, R=30, e=1, rpp=2.6, K=330):
    out = []
    for i in range(K):
        t = 2 * math.pi * i / K
        den = math.sqrt(R * R + (e * N) ** 2 - 2 * R * e * N * math.cos((N - 1) * t))
        out.append([R * math.cos(t) - e * math.cos(N * t) - rpp * (R * math.cos(t) - e * N * math.cos(N * t)) / den,
                    R * math.sin(t) - e * math.sin(N * t) - rpp * (R * math.sin(t) - e * N * math.sin(N * t)) / den])
    return out


CASES = [
    ("worm 1-start", {"kind": "worm", "m": 1, "q": 10, "starts": 1, "z0": -15, "z1": 15},
     lambda f: f["BSPLINE"] >= 4 and f["PLANE"] <= 3),
    ("worm 3-start D-bore", {"kind": "worm", "m": 1.5, "q": 11, "starts": 3, "z0": -20, "z1": 20,
                             "holes": [{"k": "c", "r": 2.6}]}, lambda f: f["BSPLINE"] >= 12 and f["CYLINDER"] >= 1),
    ("spur involute", {"layers": [{"z0": -4, "z1": 4, "outer": G, "holes": [{"k": "c", "r": 2.6}]}]},
     lambda f: f["EXTRUSION"] == 40 and f["CYLINDER"] == 41),
    ("helical twisted", {"layers": [{"z0": -4, "z1": 4, "outer": G, "twist": 0.3, "holes": [{"k": "c", "r": 2.6}]}]},
     lambda f: f["BSPLINE"] >= 80 and f["CYLINDER"] == 1),
    ("ring internal", {"layers": [{"z0": -4, "z1": 4, "outer": {"k": "c", "r": 38},
                                   "holes": [{"k": "gi", "m": 1, "z": 60, "pa": 20, "back": 0.1}]}]},
     lambda f: f["EXTRUSION"] == 120),
    ("bevel taper", {"layers": [{"z0": 0, "z1": 6, "outer": G, "scaleTop": 0.8, "holes": [{"k": "c", "r": 2.6}],
                                 "holesFinal": True}]}, lambda f: f["BSPLINE"] >= 40 and f["CYLINDER"] == 1),
    ("cycloid smooth", {"layers": [{"z0": -3, "z1": 3, "outer": {"k": "p", "pts": cyc_pts()},
                                    "holes": [{"k": "c", "r": 9}]}]}, lambda f: sum(f.values()) < 10),
    ("revolve", {"kind": "revolve", "loop": [[2.5, 0], [5, 0], [5, 3], [2.5, 3]]},
     lambda f: f["CYLINDER"] == 2),
    ("blind pocket", {"layers": [{"z0": 0, "z1": 5, "outer": {"k": "c", "r": 20}, "holes": []},
                                 {"z0": 5, "z1": 10, "outer": {"k": "c", "r": 20}, "holes": [{"k": "c", "r": 8}]}]},
     lambda f: f["PLANE"] == 3),
]


def main():
    bad = []
    for name, spec, check in CASES:
        try:
            s = build_solid(spec)
            f = faces(s)
            ok = s.isValid() and len(s.Solids()) == 1 and s.Volume() > 0 and check(f)
            print(f"{name:22s} valid={s.isValid()} V={s.Volume():9.1f} {dict(f)} {'OK' if ok else 'FAIL'}")
            if not ok:
                bad.append(name)
        except Exception as e:
            print(f"{name:22s} ERR {e}")
            bad.append(name)
    print("FAILED:" if bad else "ALL OK", bad if bad else "")
    return 1 if bad else 0


if __name__ == "__main__":
    raise SystemExit(main())
