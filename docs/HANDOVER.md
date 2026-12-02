# Mechanical Transmission Designer — Windows app

## What runs
`dist/standalone/MechanicalTransmissionDesigner.exe` — one file, no install.
It embeds `app.html` (the original build9 page + the STEP export script, nothing
visual changed), writes it to `%LOCALAPPDATA%\MechDesigner\app.html` and serves it
from a tiny local web server on 127.0.0.1 so the page behaves exactly like in a browser.

## Rebuild
    python mtd-patch/build_patch.py            # original page + mtd-patch/step-export.js
    cp mtd-patch/app.html HtmlAppHost/app.html
    cd HtmlAppHost
    dotnet publish -c Release -r win-x64 --self-contained true \
      -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
      -p:EnableCompressionInSingleFile=true -o ../dist/standalone

`MTD_SELFTEST=1` runs the built-in page test (writes `%LOCALAPPDATA%\MechDesigner\selftest.txt`).
`%LOCALAPPDATA%\MechDesigner\app.log` records every navigation and page message.

## Next: STEP as the parent file
The plan is to generate the geometry as STEP (CadQuery / OpenCascade) from the
parameters first, and derive the 3D preview and STL from that same model.
