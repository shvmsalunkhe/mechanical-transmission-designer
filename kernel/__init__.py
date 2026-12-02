"""STEP-first gear geometry for Mechanical Transmission Designer.

The page's own tooth maths (module, teeth, pressure angle, backlash) produces a
real B-rep gear: B-spline involute flanks, circular tip/root arcs, an extruded
body, plus bore / keyway / hub. The STEP is the parent document; STL and the
on-screen preview are derived from the same tooth formula.
"""
from mtd_gear import (build_gear, export_gear, gear_face, involute_flanks,
                      flank_points)

__all__ = ["build_gear", "export_gear", "gear_face", "involute_flanks",
           "flank_points"]
