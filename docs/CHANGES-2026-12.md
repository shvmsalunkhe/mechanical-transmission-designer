# v2 changes — 2026-12-01

## Files

| File | Change |
| --- | --- |
| `mtd-patch/cadkernel.js` | Rewritten bridge (v2). Wraps every G3 builder at load (a profile belongs only to the geometry built in the same call), tags `gearOutline` / `internalOutline` with module, teeth, pressure angle and backlash, sends twisted / tapered prisms (helical, worm wheel, bevel), stepped islands with their own z ranges, lathe parts as revolves, bearings as envelopes, pin sets as placed copies. Worm → `kind: "worm"` with its parameters. Answers `CADOK|id|file:<path>` are fetched; base64 still accepted. Single-part export is in the part's own frame (axis = Z, ready to print). |
| `mtd-patch/design.js` | New additive block (DESIGN PATCHES): q edit does not re-solve z2/starts; q raised to the printable minimum for the worm's D-bore; "Bevel back thickness" field. |
| `mtd-patch/app.html` | Assembled page (`python assemble.py app.html`). Builder edits in the main script, each marked `R7`: `B.worm` (always a printed sleeve, D-bore, parametric `wormJob`, input shaft flat under the worm), `B.bevel` (back thickness), `B.harmonic` (roller wave generator), `B.cycloidal` (no eccentric bearing), plus three labels (plan row, mates, BOM checklist). Nothing else in the page changed. |
| `mtd-patch/assemble.py`, `check_blocks.js` | Rebuild the page from the separate files; syntax-check every `<script>` block. |
| `cq/mtd_gear.py` | `gear_wire()` (tip/root override), `internal_space_wire()`; flanks sampled with ≥ 9 points for every tooth count. `build_gear` / `gear_face` unchanged in behaviour. |
| `cq/mtd_part.py` | Gear-tagged loops via `mtd_gear`; dense polylines → arcs + B-splines (checked against the polygon's area, polygon kept as fallback); twisted sweep / ruled taper layers; holes per layer range (blind pockets), straight holes through twisted gears; `build_worm` (exact helicoid), `build_revolve`, `multi`. |
| `cq/step_service.py` | Report adds `kinds` and `faceTypes` per part; a build that yields no solid is reported per part. |
| `cq/check_step.py` | Imports STEP files back: solids, validity, volume, face-type breakdown (used by the agent). |
| `cq/test_parts.py` | Regression test for the new kernel paths. |
| `HtmlAppHost/MainForm.cs` | `RunCadForPage` writes into `<profile>\cad-out\<job>\` (under the page server root) and replies with the path; status text marshalled to the UI thread; old `cad-out` folders cleaned after a day. |
| `HtmlAppHost/TestAgent.cs` | Path hand-over; per-mechanism export of every toothed part; worm-is-a-worm check; STEP import check via `check_step.py`. |
| `HtmlAppHost/CadKernel.cs` | `RunTool()` runs a kernel-folder Python tool in its own process. |
| `HtmlAppHost/app.html`, `dist/app.html` | Copies of `mtd-patch/app.html`. **`dist/MechanicalTransmissionDesigner.exe` is still the old build** — rebuild on Windows. |
| `tools/linux-harness/` | The headless test used for this release (Chromium + a fake WebView2 host + the real kernel). |

## Design decisions

- **Worm radius rule.** The worm is always a printed sleeve on the steel input shaft
  (through shaft, D-flat under the worm). Root wall over the bore ≥ max(1.6 mm, 1.2·m);
  q_min = ceil((bore + 2·wall + 2.5·m) / m). With m = 1 and a Ø10 journal this gives
  q = 16. The ratio (z2 / starts) is never touched by q.
- **Bevel back thickness.** A solid disc under the root circle behind the large end,
  bore straight through; the housing cavity grows by the same amount. 0 = old shape.
- **Harmonic wave generator.** Two catalogue deep-groove bearings (the largest that
  fits, e.g. 623 for the default design) on Ø d dowels at R = Rin + δ − D/2 on a printed
  carrier with the input-shaft D-bore. All bought parts are standard. The page's
  deflection check still passes (tooth penetration 0, minor-axis clearance 0.17 mm).
- **Cycloidal.** The disc runs directly on the printed eccentric cam (plain journal):
  cam Ø = the former bearing OD − XY growth; disc bore = that Ø + seat allowance +
  0.3 mm running clearance; grease it. The plan's "eccentric" row now only sizes the
  journal.

## Shaft and eccentric (cam) as one printed part — FDM assessment

| | One printed part | Steel D-shaft + printed cam (current) |
| --- | --- | --- |
| Print orientation | Axis vertical (round journals) → layer lines across the shaft | Cam printed flat; shaft bought (h6) |
| Torsion / bending | Carried across layer bonds: weakest direction, creep under load | Steel; cam only sees bearing/contact load in its strong plane |
| Bearing seats, ring grooves | ±0.1–0.2 mm on a vertical round feature; DIN 471 grooves not printable reliably | Ground shaft, standard grooves |
| Concentricity of e | Good (one body) | Good (D-flat locates it; e printed in XY) |
| Part count / slip | One part, no flat to slip | Two parts; the D-flat must be a snug fit |

Recommendation: keep the steel shaft + printed cam. A one-piece print is acceptable
only for a light-duty demonstrator (PETG or PA-CF, ≥ 4 perimeters, 100 % infill,
journals reamed, no retaining-ring grooves).
