# Mechanical Transmission Designer — CAD kernel in the app

The gear geometry is built as a **real STEP model first** (CadQuery / OpenCascade), and
the app offers it from inside the gear tab. Nothing in the page's own layout, CSS or
3D code was touched: two script blocks are appended before `</body>`.

## What was added

| File | What it does |
|---|---|
| `cq/mtd_gear.py` | One involute spur gear → B-rep solid. Flank = one B-spline through the page's own involute, tip and root = true circular arcs, body extruded, optional bore / keyway / hub. |
| `cq/mtd_gear_demo.py` | Two gears of a pair, meshed at the computed centre distance and phased half a pitch. |
| `cq/step_service.py` | The bridge: reads a JSON job on stdin, writes the STEP (and an STL twin), prints a JSON report. This is what the app calls. |
| `cq/test_gear.py` | Regression over 16 module / tooth-count / pressure-angle combinations. |
| `mtd-patch/cadgear.js` | Page-side module: the "Real gear solids (CAD kernel)" card in the gear tab, the button in Rack & pinion, and the desktop handshake. |
| `HtmlAppHost/CadKernel.cs` | Runs `step_service.py` in a separate process with this app's Python, 10-minute cap, reports a kernel crash as a message. |
| `HtmlAppHost/MainForm.cs` | `CAD` menu (set/check the kernel folder), the CADBUILD → CADTARGET → build → CADINFO/CADFAIL handshake, and the "Real STEP" card's save path. |

## The bug that was fixed on the way
For coarse pitches (m ≳ 2) the base circle lies *outside* the root circle, so the flank
has to run straight down to the root circle from its base-circle end. The old profile ran
the root arc backwards there and OpenCascade rejected the wire
(`BRepBuilderAPI_WireError`). `test_gear.py` now covers those cases: 16/16 pass, and the
tip diameter equals m·z + 2m exactly.

## Using it
1. Start the app, go to **Gear generator**.
2. In the results column, card **Real gear solids (CAD kernel)** → *Build real STEP pair
   (OpenCascade)* (or *Gear 1 only*). The rack & pinion tab has the same button for its pinion.
3. Pick where to save; the STEP is written there and the card reports solids, faces,
   size and centre distance.
4. First run only: **CAD → Set CAD kernel folder…** → pick `…\MechanicalTransmissionDesigner\cq`
   if the app could not find it by itself.

## What is honest about it
- Spur pairs and the rack's pinion are real B-rep solids. Helical is modelled as the
  transverse spur equivalent; bevel and worm are refused with a message (they need their
  own kernel paths) — the 3D view's STL/STEP buttons still work for those.
- The hex drive bore is modelled round at its across-corners size, because a hex socket is
  a printed-part feature; the app says so when it builds.
- The kernel needs CadQuery. The app looks for AbacusAI Bot's Python
  (`%USERPROFILE%\.abacusai-bot\shell-python\Scripts\python.exe`) first, then a normal
  Python install, and tells you in the CAD menu which one it found.
- The 3D preview and the STL are still mesh approximations; the STEP is now the parent file.

## Rebuild
    python - <<'EOF'   # re-embed mtd-patch/cadgear.js into mtd-patch/app.html
    ...
    EOF
    cp mtd-patch/app.html HtmlAppHost/app.html
    cd HtmlAppHost
    "%USERPROFILE%\.dotnet\dotnet.exe" build -c Release        # .NET 8 SDK is in %USERPROFILE%\.dotnet
    "%USERPROFILE%\.dotnet\dotnet.exe" publish -c Release -r win-x64 --self-contained true \
      -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
      -p:EnableCompressionInSingleFile=true -o ../dist/standalone

Test hooks: `MTD_SELFTEST=1` (page smoke test → `%LOCALAPPDATA%\MechDesigner\selftest.txt`),
`MTD_CADTEST=1` (CAD bridge → `cadtrace.txt`), `MTD_CADSELFTEST=1` (no save dialog, writes
`cad-test.step`). The `CADPING` message is a channel check: the page posts it and the window
answers `CADINFO|ping …`.
