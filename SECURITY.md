# Security Policy

AudioBridge is a local-only Windows utility: it has no network code, no accounts, no
telemetry and no third-party runtime dependencies. The installers are per-user and do
not require elevation.

## Reporting a vulnerability

If you believe you found a security issue (for example unsafe file handling, a registry
or installer problem, or a way the app could be made to access data it shouldn't),
please **do not open a public issue with exploit details**. Use GitHub's private
vulnerability reporting on this repository (Security → Report a vulnerability) or
contact the maintainer listed on the repository profile. Please include:

- affected version and app (Nova or Classic),
- Windows version,
- reproduction steps and impact.

## Scope

- The unsigned MSI installers and executables, their per-user file and registry writes,
  IPC (named pipe, local only), and log/settings handling.
- Out of scope: issues that require an already-administered machine or third-party
  Bluetooth driver vulnerabilities.

## Code signing

Release builds are currently unsigned. If you redistribute builds, sign them with your
own certificate; see docs/SIGNING.md.
