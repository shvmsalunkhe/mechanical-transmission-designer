"""Mesh test: a correctly phased pair must not clash, and a quarter-tooth shift must."""
import math
import cadquery as cq
from mtd_gear import build_gear

m, z1, z2, face, back = 2.0, 20, 40, 8.0, 0.1
g1 = build_gear(m=m, z=z1, face=face, back=back)
g2 = build_gear(m=m, z=z2, face=face, back=back)
cd = m * (z1 + z2) / 2.0

def overlap(frac):
    r = g2.rotate(cq.Vector(0, 0, 0), cq.Vector(0, 0, 1), math.degrees(math.pi / z2 * frac))
    return g1.intersect(r.translate(cq.Vector(cd, 0, 0))).Volume()

good = overlap(1.0)
bad = overlap(0.5)
print(f"correct phase overlap: {good:.4f} mm^3")
print(f"half-tooth phase overlap: {bad:.4f} mm^3")
assert good < 1e-6, "correct phase clashes"
assert bad > 10, "mesh check is not sensitive"
print("MESH OK")
