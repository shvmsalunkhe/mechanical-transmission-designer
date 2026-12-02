"""Regression test for the CadQuery gear: every module / tooth count must give a valid solid."""
import math
import cadquery as cq
from mtd_gear import build_gear, gear_face

CASES = [(2, 20, 20, 0.0), (2, 20, 20, 0.1), (1, 12, 20, 0.0), (1.5, 30, 20, 0.0),
         (3, 10, 20, 0.0), (2, 8, 20, 0.0), (0.5, 50, 20, 0.0), (0.5, 80, 20, 0.0),
         (0.3, 100, 20, 0.0), (2, 20, 25, 0.0), (4, 7, 20, 0.2), (3, 60, 20, 0.0),
         (0.8, 30, 14.5, 0.0), (2, 3, 20, 0.0), (5, 12, 20, 0.05), (1, 120, 20, 0.0)]

def main():
    bad = []
    for m, z, pa, back in CASES:
        try:
            f = gear_face(m, z, pa, back, 9)
            s = build_gear(m=m, z=z, pa=pa, back=back, face=8, bore=4)
            ok = f.isValid() and s.isValid() and s.Volume() > 0
            print(f"m={m:<4} z={z:<4} pa={pa:<5} back={back:<4} "
                  f"face={f.isValid()} solid={s.isValid()} V={s.Volume():.1f}")
            if not ok:
                bad.append((m, z))
        except Exception as e:
            print(f"m={m} z={z} ERR {e}")
            bad.append((m, z))
    # geometry sanity: tip circle must equal rp + m
    for m, z in [(2, 20), (1, 12), (0.5, 80)]:
        f = gear_face(m, z, 20, 0, 9)
        bb = f.BoundingBox()
        expect = 2 * (m * z / 2 + m)
        assert abs(bb.xlen - expect) < 1e-6, (m, z, bb.xlen, expect)
        print(f"tip diameter m={m} z={z}: {bb.xlen:.4f} == {expect:.4f} OK")
    print("FAILED:" if bad else "ALL OK", bad if bad else "")

if __name__ == "__main__":
    main()
