# Mechanical Transmission Designer

Design gear transmissions on Windows: spur, helical, bevel, worm, compound, planetary,
harmonic and cycloidal drives. The app sizes the gears, shafts and bearings, shows the
mechanism in 3D, checks interference, and exports real CAD: STEP solids built with
OpenCascade (involute flanks, exact helicoids), plus STL and a full export pack.

## Download

**[Download the installer for Windows (latest version)](https://github.com/shvmsalunkhe/mechanical-transmission-designer/releases/latest/download/MechanicalTransmissionDesigner-Setup.exe)**

- Windows 10 (1809) or Windows 11, 64-bit.
- Installs for your user account only, no administrator rights needed.
- Everything is included: the app, the CAD kernel (CadQuery/OpenCascade) and its runtimes.
  The Microsoft Edge WebView2 Runtime ships with Windows 11; on an older PC the installer
  adds it if it is missing.
- Start it from the Start menu: *Mechanical Transmission Designer*.
- Uninstall from *Settings → Apps*. Your projects are kept unless you choose to delete them.

All versions and their notes: [Releases](https://github.com/shvmsalunkhe/mechanical-transmission-designer/releases).
Each installer's SHA-256 is in the `SHA256SUMS.txt` next to it.

The installer is not code-signed yet, so Windows SmartScreen may say "Windows protected your PC"
the first time. Choose *More info → Run anyway*.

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
folder (`%LOCALAPPDATA%\Programs\Mechanical Transmission Designer`). Installs and updates never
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

## License

MIT, see [LICENSE](LICENSE).
