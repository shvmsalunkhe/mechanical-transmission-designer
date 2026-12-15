<p align="center"><img src="assets/logo-256.png" alt="Transmopal logo: an orange gear ring around a T" width="128" height="128"></p>

# Transmopal

Design gear transmissions on Windows: spur, helical, bevel, worm, compound, planetary,
harmonic and cycloidal drives. The app sizes the gears, shafts and bearings, shows the
mechanism in 3D, checks interference, and exports real CAD: STEP solids built with
OpenCascade (involute flanks, exact helicoids), plus STL and a full export pack.

## Download

**[Download the installer for Windows (latest version)](https://github.com/shvmsalunkhe/transmopal/releases/latest/download/Transmopal-Setup.exe)**

- Windows 10 (1809) or Windows 11, 64-bit.
- Installs for your user account only, no administrator rights needed.
- Everything is included: the app, the CAD kernel (CadQuery/OpenCascade) and its runtimes.
  The Microsoft Edge WebView2 Runtime ships with Windows 11; on an older PC the installer
  adds it if it is missing.
- Start it from the Start menu: *Transmopal*.
- Uninstall from *Settings → Apps*. Your projects are kept unless you choose to delete them.

All versions and their notes: [Releases](https://github.com/shvmsalunkhe/transmopal/releases).
Each installer's SHA-256 is in the `SHA256SUMS.txt` next to it.

The installer is not code-signed yet, so Windows SmartScreen may say "Windows protected your PC"
the first time. Choose *More info → Run anyway* (check the SHA-256 first if you want to be sure the
file is the one published here). Before installing you are asked to accept the license agreement.

## Renamed from Mechanical Transmission Designer

Transmopal is the new name of the app formerly called *Mechanical Transmission Designer*. If you
have a version older than 1.4.0, it cannot find updates under the new name: download the installer
above once and run it. It replaces the old program, removes the old shortcuts and keeps all your
projects and settings.

## Updates

When the app starts it checks this repository's latest release in the background:

- Only stable releases are offered; pre-releases are ignored.
- The update is downloaded and checked against its SHA-256 before you are asked to restart.
- Before installing, your data is backed up. The new version must pass a start-up check
  (page loads, data opens, CAD kernel answers); if it doesn't, the previous version and your
  data are put back automatically.
- Offline or GitHub unreachable: the check gives up after a few seconds and the app carries on
  as normal.
- Turn it off under *Help → Automatic updates*; *Help → Check for updates* checks on demand.

## Your data

Projects and settings live in `%LOCALAPPDATA%\MechDesigner`, separate from the program
folder (`%LOCALAPPDATA%\Programs\Transmopal`). Installs and updates never
delete it. Automatic backups (before every update or data upgrade, last five kept) are in
`%LOCALAPPDATA%\MechDesigner\backups`, also reachable from *Help → Open backups folder*.

## Repository layout

| Folder | What it is |
| --- | --- |
| `app/` | The Windows app (C#, .NET 8, WinForms + WebView2): window, local page server, CAD-kernel bridge, updater, data backups, self-tests. |
| `page/` | The designer itself: one HTML page (`app.html`) plus the separately edited scripts that are assembled into it. |
| `kernel/` | The CAD kernel (Python + CadQuery/OpenCascade): STEP export, involute gears, worm, bevel, part builder, and the PyInstaller build that freezes it for the installer. |
| `installer/` | Inno Setup script for the per-user installer. |
| `scripts/release.ps1` | Builds, self-tests and publishes a release. |
| `native/` | Work in progress: a native WPF version of the app (not shipped yet). |
| `docs/` | Developer notes, kernel protocol, change history, release process. |

## Building

See [docs/RELEASING.md](docs/RELEASING.md). In short, on Windows with the .NET 8 SDK, Inno Setup 6,
the GitHub CLI and a Python with `cadquery` + `pyinstaller`:

```powershell
.\scripts\release.ps1 -Version 1.0.1 -NoPublish   # build + full self-test, no upload
.\scripts\release.ps1 -Version 1.0.1 -Notes "What changed"   # build, test, tag, publish
```

## Robot tester

`tools/tester/run-tester.ps1` uses the designer like a person would (types into the fields, clicks
the buttons) for every mechanism with a ratio, checks rules that must always hold, and writes
`tools/tester/report.md`. It is an ordinary local program: no AI service and no cost.
`run-tester.ps1 -Human` looks at the screens like a person instead: controls that overlap or fall off
the window, unreadable text, broken text such as NaN, odd input, slow or flickering screens, keyboard
use, whether the journey can be finished with the defaults, whether typed values survive a reload,
and screens that changed since the last baseline. It writes `tools/tester/report-human.md`.

## License

Copyright (c) 2026 Shivam Kishor Salunkhe. All rights reserved except as granted below.

- **Free for non-commercial use only**: personal projects, hobby, study, teaching and non-profit
  research. Using the app or its output for paid work, for a business or for products that are sold
  needs a separate written commercial license: write to [shvmsalunkhe@gmail.com](mailto:shvmsalunkhe@gmail.com).
- **The installed app** is covered by the [End User License Agreement](legal/EULA.txt), which the
  installer and the app ask you to accept. It does not allow selling, renting or re-hosting the
  installer; share the download link instead.
- **The source code** in this repository is available under the
  [PolyForm Noncommercial License 1.0.0](LICENSE).
- **Earlier versions**: 1.0.0 and 1.0.1 were published under the MIT License, and copies of those
  two versions obtained under it keep that license. Every later version is under the terms above.
- **Third-party components** (Open CASCADE Technology, CadQuery, Python, three.js, .NET and others)
  keep their own licenses: see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) or
  *Help → About & licenses* in the app. This application makes use of facilities provided by the
  Open CASCADE Technology software.

## Provider and contact

Transmopal is provided by Shivam Kishor Salunkhe.
Contact (questions, licensing, privacy): [shvmsalunkhe@gmail.com](mailto:shvmsalunkhe@gmail.com).
Bugs and ideas: the [issues page](https://github.com/shvmsalunkhe/transmopal/issues).

Legal documents: [End User License Agreement](legal/EULA.txt) · [Privacy notice](legal/PRIVACY.txt) ·
[Third-party notices](THIRD-PARTY-NOTICES.txt) · [Licence audit](docs/LICENCE-AUDIT.md).

## Engineering disclaimer

**All results are estimates. Verify them yourself before you build, print, sell or rely on anything made with the app.**
The app is a preliminary design aid. Its calculations, geometry and CAD output are not certified
for any purpose and may contain errors. Check every result independently (loads, stresses,
tolerances, fits, materials, failure modes) before you make or use anything, and never rely on it
alone for safety-critical parts. The software is provided as is, without warranty; see the EULA.

## Privacy

No telemetry, analytics, ads or accounts. Your projects stay on your PC. The only connection the
app makes on its own is the update check described above (GitHub's API and, when there is an update,
the installer download from GitHub Releases); turn it off under *Help → Automatic updates*. The
Microsoft Edge WebView2 component that draws the window follows your Windows diagnostic-data settings.
The full list of what is and is not sent is in the [privacy notice](legal/PRIVACY.txt).

## Trademarks

SOLIDWORKS, Fusion and the bearing, fastener and machine-element brands named in the app (SKF,
Schaeffler, NSK, NTN, MISUMI, Bossard and others) are trademarks of their respective owners. They are
named only to describe file compatibility or as reference sources; this project is not affiliated
with, endorsed by or sponsored by any of them.

## Security

See [SECURITY.md](SECURITY.md) to report a vulnerability.
