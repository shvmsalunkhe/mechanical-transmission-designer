# Security policy

## Supported versions

Only the latest release gets security fixes. The app updates itself to it unless you turned
automatic updates off (*Help → Automatic updates*).

## Reporting a vulnerability

Please do **not** open a public issue for a security problem. Report it privately through
GitHub: [Report a vulnerability](https://github.com/shvmsalunkhe/mechanical-transmission-designer/security/advisories/new)
(Security tab → *Report a vulnerability*), or e-mail shvmsalunkhe@gmail.com. Include the app version (*Help → About & licenses*),
what you did, and what happened.

You can expect a first answer within 14 days. This is a one-person, non-commercial project, so
there is no bug bounty.

## What the app does that matters for security

- **Network**: the only automatic connection is the update check to `api.github.com` and, when an
  update exists, the download of the installer from this repository's GitHub Releases. No telemetry.
- **Updates**: an update is installed only if its SHA-256 matches the `SHA256SUMS.txt` published with
  the release, and only if the new version passes a start-up health check; otherwise the previous
  version and your data are restored.
- **Local page server**: the designer page is served to the app's own WebView2 window on
  `127.0.0.1` only (not reachable from other computers).
- **CAD kernel**: a bundled, frozen Python program that the app starts locally; it reads job files
  the app writes and writes STEP/STL files where you choose to save them.
- **Code signing**: the installer is not code-signed yet (see [docs/CODE-SIGNING.md](docs/CODE-SIGNING.md)).
  Download it only from this repository's Releases page and compare its SHA-256 with `SHA256SUMS.txt`.
