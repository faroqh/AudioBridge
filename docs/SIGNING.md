# AudioBridge Signing & Distribution

## Do you need signing to run AudioBridge?

No. AudioBridge installs and runs unsigned:

- **No kernel driver, no virtual audio device, no system service** → no driver
  signing (WHQL/attestation) is required, and **Windows test mode is NOT needed**.
  (If a future version added a kernel component, that would change — see below.)
- The per-user MSI requires **no elevation**.

Unsigned distribution means SmartScreen may show a "unknown publisher" prompt on first
run. Signing removes the prompt for trusted certificates and is recommended for
public distribution.

## Code signing the app and installer (recommended for distribution)

1. Obtain a code signing certificate:
   - OV (Individual Business) — cheapest; SmartScreen reputation builds over time.
   - EV — immediate SmartScreen trust (hardware token required).
2. Sign the published executable and the MSI (timestamped):

```powershell
# after build\package.ps1
signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 `
    artifacts\publish\AudioBridge.exe

signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 `
    artifacts\AudioBridge-0.1.0-win-x64-Setup.msi
```

3. Optional: sign the MSI inside WiX via the `WixQuietExec`/dsoftare `Smc` ids — the
   simplest reliable approach is signing the produced .msi file as above (Windows
   verifies the signature at install time).

## CI signing (GitHub Actions example shape)

```yaml
- name: Sign
  uses: azure/artifact-signing-action@v2   # or sign-tool via Azure Trusted Signing
  # store: Azure Trusted Signing / EV token via secrets
```

(Keep certificates in CI secrets; never in the repository — the repo contains no
secrets by design.)

## If a driver is ever added (not in v0.1)

A kernel-mode audio driver would require:

- Microsoft attestation or WHQL signing (Partner Center account, HLK/HLK tests for
  WHQL),
- and for development-only testing, `bcdedit /set testsigning on` (dev machine only,
  Secure Boot off). This is documented for completeness; AudioBridge v0.1 needs none
  of it.

## Verifying an unsigned build is genuine

Build from source with `build\build.ps1 -Release` and compare hashes; the source tree
contains no prebuilt binaries.