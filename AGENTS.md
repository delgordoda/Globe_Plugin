# MACE Globe contributor guide

This branch contains the Windows x64 MACE 2026 plug-in. Target .NET 10 only. Keep the project under native/MaceGlobe and reference the installed host assemblies without redistributing them. Keep the entry class and assembly name aligned with MaceGlobePlugIn.

Build directly from source with `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Build-And-Install.ps1`. Stage the Release build in the repository's `compiled` folder, then check whether MACE is running before installing from that folder into `C:\Users\Public\Documents\MACE\Plugins`. If MACE is running, leave it open, skip installation and report that the staged build is ready. Do not generate ZIP files unless the user explicitly requests one. Do not overwrite unrelated plug-ins or host files.

Use MACE as the mission source. Allow operator-driven map selection and explicit native MACE context-menu picks. Only invoke the enabled host callback for the current menu and target. Preserve host permissions, licensing checks and confirmations. Never automate mission actions, accept command IDs from the web page, or issue independent mission commands. Keep all other mission access read-only. Never retain history or export operational data. Keep current state in volatile memory and clear it on disconnect, reset or close. Never persist or log identifiers, coordinates, credentials, packets or mission content. Use synthetic fixtures for verification. Keep the embedded page offline, restrict navigation to the packaged origin and validate bridge messages. No backend, listening socket or external browser.

Separate host integration, mission readout and Cesium rendering. Keep controls accessible and keyboard operable. Consult the installed BSI API documentation for exact signatures. Update the README for setup or behavior changes.

Only create, modify or execute tests on explicit user request. Report build results and distinguish host verification from user-reported results.
