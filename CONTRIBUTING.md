# Contributing to MACE Globe

Bug reports, ideas and pull requests are welcome.

## Keep mission data out of GitHub

This repository is public. Never post classified, controlled or operational information. That includes mission files, real identifiers or coordinates, credentials, network captures, and screenshots or logs that show them. Reproduce problems with a synthetic mission.

Do not attach MACE program files or other BSI material.

## Before you start

- You need Windows x64, a licensed MACE 2026 installation, the .NET 10 SDK, and Node 22.17 or later with npm.
- Read [AGENTS.md](AGENTS.md) for the project's design and safety rules.
- For a large change, open an issue first so the approach can be agreed.

## Build

From the repository root:

```powershell
npm.cmd --prefix native/MaceGlobe ci --ignore-scripts
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Build-And-Install.ps1
```

The script stages the build in `compiled`. If MACE is closed, it also installs the plug-in into `C:\Users\Public\Documents\MACE\Plugins`.

## Pull requests

- Keep each pull request to one change.
- Update the README when setup or behavior changes.
- Say what you checked in a running MACE and what you did not.
- Do not commit MACE assemblies.
- If you add or update a third-party component, update [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and include its license text.

Unless you state otherwise, contributions you submit are licensed under the [Apache License 2.0](LICENSE), as described in section 5 of that license.
