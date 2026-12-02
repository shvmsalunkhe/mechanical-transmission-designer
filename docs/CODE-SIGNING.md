# Code signing (not done yet)

The installer and the app are **not code-signed**. On download and first run Windows SmartScreen
shows "Windows protected your PC" (unknown publisher), and some antivirus products are more
suspicious of unsigned installers. Users get past it with *More info → Run anyway*. Nothing is
broken by this; it only costs trust.

Signing puts the publisher's verified name on the installer and lets SmartScreen build reputation
for it. Reputation still grows with downloads, so even a signed installer can show the warning
for a while after the first releases.

## Options (prices are rough, as of late 2026: check before buying)

| Option | Cost | Notes |
| --- | --- | --- |
| **Azure Artifact Signing** (formerly Trusted Signing) | about USD 10 / month | Cheapest real certificate; Microsoft holds the key, signing runs from the release script with `signtool` + a small Azure client. Identity validation for individuals has been limited to some countries: check that yours is eligible. |
| **OV code-signing certificate** for an individual (Sectigo, SSL.com, Certum, DigiCert resellers) | about USD 100–400 / year | Since 2023 the key must live on a hardware token or a cloud HSM, so it ships as a USB token or a cloud-signing subscription. Validation needs ID documents and can take days. |
| **EV certificate** | about USD 300–600 / year | No longer skips SmartScreen reputation (Microsoft changed this in 2024), so it is rarely worth the extra cost for a solo project. Usually needs a registered business. |
| Free signing for open-source projects (SignPath Foundation, Certum Open Source) | free / low | Require an OSI-approved open-source license; this project's non-commercial license does not qualify. |
| **Microsoft Store** | free individual developer account | The Store signs MSIX packages itself. Would need an MSIX package of the app; a plain EXE/MSI listed in the Store still has to be signed by you. |

Recommendation if you decide to sign: Azure Artifact Signing if your country is eligible,
otherwise an OV certificate on a cloud-signing plan (avoids handling a USB token).

## What would change in the release script

1. After `dotnet publish`, sign `MechanicalTransmissionDesigner.exe` and `kernel\mtd-kernel.exe`.
2. Inno Setup signs the installer and its uninstaller: add `SignTool=...` to `[Setup]` and define
   the tool with `ISCC /S"name=signtool sign /fd sha256 /tr http://timestamp.example /td sha256 $f"`.
3. Always timestamp, so signatures stay valid after the certificate expires.
4. Never commit the certificate or its password (`.gitignore` already blocks `*.pfx` / `*.pem`).
