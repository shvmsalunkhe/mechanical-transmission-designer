> **Repository layout note.** These notes were written for the hand-off folder. In this
> repository: `HtmlAppHost/` is `app/`, `mtd-patch/` is `page/`, `cq/` is `kernel/`, and the page is
> embedded straight from `page/app.html` (no copy step). The installed app uses the bundled
> frozen kernel (`kernel\mtd-kernel.exe` next to the app); see `RELEASING.md` for builds.

# Mechanical Transmission Designer — handoff pack

This folder is a complete, self-contained snapshot of the project as of
2026-12-01, so work can continue elsewhere without the original machine.

## What is in here

| Path | What it is |
| --- | --- |
| `dist/MechanicalTransmissionDesigner.exe` | **The built Windows app** — single file, self-contained (no .NET install needed). |
| `dist/app.html` | The page on its own (same bytes the exe embeds). Opens in a browser for design work; STEP export needs the kernel. |
| `HtmlAppHost/` | The WinForms + WebView2 host source (C#). `app.html` is an **embedded resource** — editing the page means copying it here and rebuilding. |
| `HtmlAppHost/CAD-KERNEL.md` | How the page talks to the OpenCascade kernel. |
| `mtd-patch/` | The page's own scripts, kept separately for editing: `app.html`, `cadkernel.js` (page ↔ kernel bridge), `cadgear.js` (the old mesh-based `step-export.js` was removed: STEP now comes only from the CAD kernel). |
| `cq/` | The CAD kernel (Python + CadQuery/OpenCascade): `step_service.py` (stdin/stdout JSON → STEP), `mtd_gear.py` (involute gears), `mtd_part.py` (any part from 2D profiles, helical sweeps, rings), plus tests and sample STEP files. |
| `samples/` | STEP files produced by the current build, for reference. |

## Build it

```
cd HtmlAppHost
dotnet build -c Release                       # or: dotnet publish -c Release -r win-x64 --self-contained true \
                                              #   -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
                                              #   -p:EnableCompressionInSingleFile=true -o ../dist
```

The kernel needs Python with `cadquery`. `CadKernel.cs` finds it through the
CAD menu (folder setting) or by discovering the `cq` folder next to the app.

## Test it

The app contains its own test agent. Run it with an environment variable set:

```
set MTD_AGENT=1
dist\MechanicalTransmissionDesigner.exe
```

It builds all eight mechanisms, exports STEP through the kernel, checks the
export pack, and writes `%LOCALAPPDATA%\MechDesigner\agent-report.txt`
(plus the STEP files it built in `agent-steps\`). Other hooks:
`MTD_SELFTEST=1` (page load test), `MTD_CADTEST=1`, `MTD_CADSELFTEST=1`.

Kernel-only tests: `python cq/test_gear.py`, `python cq/test_mesh.py`.

## State of the work — read this before changing anything (updated 2026-12-01, v2)

**What changed in v2** (details in `CHANGES-v2.md`)
- **Worm exports as a worm.** It is built in the kernel from its parameters
  (`kind: "worm"`: m, q, starts, pressure angle, length, D-bore): the transverse
  section (Archimedean flanks, tip and root arcs) is twisted one turn per lead, so
  the thread flanks are exact helicoids. Face types: BSPLINE thread flanks + CONE
  end chamfers + CYLINDER bore + 2 PLANE ends — no coplanar facets. Its phase matches
  the 3D view: worm ↔ wheel overlap in the assembly STEP is 0.000 mm³.
- **Gears are involute solids.** `G3.gearOutline` / `G3.internalOutline` tag their
  output with the gear parameters; the kernel builds those outlines with
  `cq/mtd_gear.py` (B-spline involute flanks, true tip/root arcs). Helical gears and
  the worm wheel are twisted sweeps (one BSPLINE surface per flank), bevel gears a
  ruled loft to the apex. Every other curved outline (cycloid lobes, bevel teeth,
  flexspline/circular spline, rounded corners) is fitted with arcs and B-splines.
- **Export pack finishes.** The window writes the STEP under the page server's root
  (`%LOCALAPPDATA%\MechDesigner\cad-out\<job>\`) and answers
  `CADOK|<id>|file:cad-out/<job>/<name>.step`; the page fetches it. Base64 is still
  understood from an old window.
- Holes are cut per layer (blind pockets stay blind); a hole through a twisted gear is
  cut straight so a D-flat shaft fits; bought bearings export as revolved envelopes,
  spacers/pins as revolved solids. Every G3 builder is wrapped at load so a profile can
  only belong to the geometry built in the same call (root cause of the old
  "worm carries the wheel's outline" bug).
- Design: q edits never re-solve z2/starts (ratio fixed); the worm is always a
  printed D-bored sleeve with a root wall ≥ max(1.6 mm, 1.2·m) (q is raised to the
  smallest value that fits); "Bevel back thickness" field (default 1.5·m ≥ 2 mm);
  harmonic: special flexible elliptical bearing replaced by two catalogue ball
  bearings as rollers on a printed carrier; cycloidal: no eccentric bearing, the disc
  runs on the printed cam (plain journal, 0.3 mm running clearance, greased).

**Verified in this snapshot (Linux, headless Chromium + CadQuery 2.8, the same page and kernel)**
- 8/8 mechanisms; every part (236) and every assembly exports through the kernel and
  imports back as valid solids; all toothed parts have a through-hole on their axis.
- Gear pairs in the assembly STEP: 0 mm³ overlap (spur, helical, bevel, worm, compound, planetary).
- Export pack: zip completes with a `STEP/` folder (33 STEP files for the harmonic drive).
- Page self-tests 75/75; page interference check: no hits in any mechanism.
- Kernel tests: `cq/test_gear.py`, `cq/test_mesh.py`, `cq/test_parts.py` all OK.

**Not verified here (needs Windows)**: the rebuilt exe and the `MTD_AGENT=1` run. The
C# changes (`MainForm.RunCadForPage`, `TestAgent`, `CadKernel.RunTool`) were reviewed
but not compiled — see "Rebuild and run the agent" below.

**Still open**
- The 3D preview / STL are still meshes (by design); STEP is the parent file.
- Internal teeth of the ring gear / circular spline use the page's own outline fitted
  with splines (the page's verified tooth form), not `mtd_gear`'s internal involute.
- Cycloidal plain journal: wear-limited; for loaded use keep a 6001-class bearing.

## Rebuild and run the agent (Windows)
```
cd HANDOFF\mtd-patch
python assemble.py app.html          # only if you changed cadkernel.js / design.js
node check_blocks.js app.html        # node --check of every <script> block
copy app.html ..\HtmlAppHost\app.html
cd ..\HtmlAppHost
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o ..\dist
copy /Y ..\cq\*.py <the cq folder the app uses>   (CAD menu → CAD kernel status shows it)
set MTD_AGENT=1
..\dist\MechanicalTransmissionDesigner.exe
type %LOCALAPPDATA%\MechDesigner\agent-report.txt
```
The agent now also exports every toothed part per mechanism, checks the worm reaches
the kernel as `kind: worm`, and imports every STEP back with `cq/check_step.py`
(solids, volume, face types) — the RESULT line counts all of these.

## Conventions that matter
- The page must stay otherwise unchanged: additive script blocks only.
- Edit `mtd-patch/app.html`, validate every `<script>` block with
  `node --check`, then copy to `HtmlAppHost/app.html` and rebuild — the exe
  embeds the page, so a page edit alone changes nothing in the app.
- The kernel runs in a separate process; heavy jobs must never freeze the UI.
