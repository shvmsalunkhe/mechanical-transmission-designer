# Releasing

Releases are built on a Windows PC by `scripts/release.ps1`. (The CAD kernel is frozen from a
local CadQuery Python, and the full self-test drives the real app with WebView2 for 10–30
minutes, so this is a local script rather than a CI job. CI on GitHub only checks that the
page scripts parse and the app compiles.)

## One-time setup

```powershell
winget install --id GitHub.cli -e --scope user
winget install --id JRSoftware.InnoSetup -e --scope user
gh auth login --hostname github.com --git-protocol https --web
```

Also needed: the .NET 8 SDK (`%USERPROFILE%\.dotnet` works), a Python with `cadquery` and
`pyinstaller` (default: `%USERPROFILE%\.abacusai-bot\shell-python\Scripts\python.exe`, or set
`MTD_PY`), and optionally node (to syntax-check the page).

## Make a release

1. Commit your changes on `main`.
2. Run, with the next version number (semantic: `major.minor.patch`):

   ```powershell
   .\scripts\release.ps1 -Version 1.0.1 -Notes "Fixes the bevel back face."
   ```

The script stops, and publishes nothing, if any step fails:

| Step | What it checks |
| --- | --- |
| Page scripts | every `<script>` block in `page/app.html` parses |
| Kernel | rebuilt only if a kernel script changed; the frozen exe must match the Python kernel (parity test) |
| App | `dotnet publish` self-contained single file, version stamped |
| Health check | the staged app migrates data, loads the page and gets an answer from the bundled kernel |
| Agent | `MTD_AGENT=1`: every mechanism, every STEP export, every STEP imported back; `RESULT: n passed, 0 failed` required |
| Installer | Inno Setup builds `MechanicalTransmissionDesigner-Setup.exe` + `SHA256SUMS.txt` |
| Publish | tag `vX.Y.Z`, push, GitHub release marked **latest** (stable) |

Self-tests run with `MTD_DATA_DIR=build\testdata`, so they never touch your own projects.

`-NoPublish` builds and tests only. `-Prerelease` publishes a pre-release, which the app's
auto-update ignores (for testers who download it by hand).

## License files

- `legal/EULA.txt` is what the installer's license page and the app's first-run dialog show. Its
  `EULA version: N` line decides who is asked again: raise N whenever the wording changes, and every
  user must accept again on their next start (declining closes the app; data is untouched).
  Acceptance is stored per user in `%LOCALAPPDATA%\MechDesigner\eula-accepted.txt`.
- `THIRD-PARTY-NOTICES.txt` lists every bundled third-party component with its license text. The
  release script stops if it is out of date or a newly bundled Python package is missing from
  `scripts/gen_notices.py`. After changing a dependency, run
  `python scripts/gen_notices.py` with the CadQuery Python, review the diff, and commit it.
- Code signing: not set up yet; see [CODE-SIGNING.md](CODE-SIGNING.md).

## How the app updates

- `app/Updater.cs` asks `https://api.github.com/repos/shvmsalunkhe/mechanical-transmission-designer/releases/latest`
  (6 s timeout; drafts and pre-releases are never returned there and are skipped anyway).
- A newer version's `MechanicalTransmissionDesigner-Setup.exe` is downloaded to
  `%LOCALAPPDATA%\MechDesigner\updates\<version>\` and must match `SHA256SUMS.txt`.
- On "Restart now", `app/UpdateApplier.cs` runs from a temporary copy of the current exe:
  backs up the data folder, moves the program folder aside, runs the installer silently,
  starts the new exe with `--health-check`, and either commits (deletes the old folder) or
  rolls back (old program folder, data backup and uninstall entry restored; that version is
  not offered again). Everything is logged to `%LOCALAPPDATA%\MechDesigner\update.log`.
- The asset name never changes, so
  `https://github.com/shvmsalunkhe/mechanical-transmission-designer/releases/latest/download/MechanicalTransmissionDesigner-Setup.exe`
  always downloads the newest stable installer.

## Changing how data is stored

Bump `DataGuard.CurrentDataVersion` in `app/DataGuard.cs` and add a step to `Migrate`. The
app backs up the data folder before migrating, and restores it if the migration throws.

## Test hooks

| Variable / argument | Effect |
| --- | --- |
| `MTD_DATA_DIR=<folder>` | use another data folder (tests) |
| `MTD_NO_UPDATE=1` | no update check |
| `MTD_UPDATE_API=<url>` | read the "latest release" JSON from another server |
| `MTD_SIMULATE_BAD_UPDATE=1` | the health check fails (exercises rollback) |
| `MTD_KERNEL=python` | use the Python kernel scripts instead of the bundled kernel |
| `MTD_AGENT=1`, `MTD_SELFTEST=1` | full agent run / page self-test |
| `--health-check` | start-up check used by the updater; exit 0 = healthy |
