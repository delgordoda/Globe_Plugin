# MACE 2026 API reference and open questions

This matrix records the pre-build investigation for [ADR-0001](ADR-0001-mace-globe-cesium-map.md). See the [current build and verification notes](../README.md) for confirmed behavior.

MACE.exe reports product version 1.2.2.55713. MACE.runtimeconfig.json targets net10.0. The machine has SDK 10.0.301. Match installed Avalonia.Base 12.1.4 and Avalonia.Controls.WebView 12.1.1 instead of the older ADR pins. Recheck on host upgrades.

## Installed evidence and remaining questions

The Public Documents MACE documentation shortcut resolves to the BSI Documentation Browser. Under its _site/api/BSILib directory, look up the fully qualified interface name followed by .html. The index is _site/xrefmap.yml.

| ADR | Evidence | Remaining work |
| --- | --- | --- |
| Q1 | BSI.MACE.PlugInNS.IMACEPlugIn exposes Initialize(IMACEPlugInHost), Show, Close and Name. IMACEPlugInHostAvalonia exposes window placement and keyboard registration. | Start with a tool window. Confirm the installed loader, enablement and UI ownership rules. Ask BSI about map-selector registration and docking if required. Neither follows from window placement support. |
| Q2 | BSI-Avalonia-Lib exposes BSIWebView.NativeWebViewControl and WebMessageReceived. Avalonia.Controls.WebView exposes NativeWebView.TryGetPlatformHandle, InvokeScript and IWindowsWebView2PlatformHandle.CoreWebView2. | Verify handle type and lifetime after initialization, required interop bindings, local virtual-host mapping, worker loading and two-way messages in MACE. |
| Q3 | Offline Natural Earth II and local XYZ folders fit the ADR. | Package assets and notices. Confirm if MBTiles, GeoTIFF or MACE imagery must work at launch. Defer online providers. |
| Q4 | BSI.MACE.IMap.GetElevation is obsolete. IMission.GetLocationData(IGeoPoint location, bool waitForDataLoading = false, bool forceHighestResolution = false) returns GIS.GISLocationData with isValid and ElevationMSL_m. | Confirm safe calling thread, loading versus missing coverage, geoid model and invalidation. Each 65 by 65 tile needs up to 4,225 point reads. Measure before committing to point sampling. Ask about bulk reads if needed. Apply consistent vertical conversion to terrain and MSL entities. |
| Q5 | IMACEPlugInHost.Mission provides IMission.PhysicalEntities, PlatformMotionComplete, AllMotionComplete, MissionCompletingLoad, StateChanged, MissionTime and State. IMap exposes SelectedEntity and SelectedEntities. | Verify collection synchronization, addition/removal signals, clock rate, reset ordering and callback threads. GetStoredPlatformsList returns operator shortcuts, not the full mission. |
| Q6 | MILSTD2525.dll is installed. | Confirm a supported code-to-image API, thread rules and redistribution rights. Use simple markers for the prototype. |
| Q7 | Host Shapes and MapLayers plus IMission.ActiveBullseye, J2PPLIRecords and J3TrackRecords are starting points. | Verify read access, units and change events for routes, airspace, beams, coverage and tracks before promising parity. |
| Q8 | EdgeWebView runtime directories 159.0.4402.55 and 159.0.4402.72 are present. | Confirm actual backend, WebGL acceleration and process cleanup. Check installer prerequisites on a clean target before choosing runtime packaging. |

## First demonstration and decision criteria

1. Open an owned tool window in a synthetic mission. Load only packaged Cesium scripts, workers, widgets and imagery. Disable default online services. Restrict navigation and messages to the mapped origin. Verify 2D and 3D switching offline with no new listener or external requests.
2. Send a current snapshot on ready. Copy only permitted scalar data during safe access, coalesce updates by source and full entity identity, and marshal publication to the UI thread. Bound message sizes and discard obsolete mission generations. Verify motion, pause, removal, reset, close and reopen.
3. Compare terrain and platform heights at known control points. Report missing data. Verify no UI stalls, orphan handlers, retained mission data or WebView profile leakage. Agree on platform count, update frequency and acceptable frame time before load evaluation.

Keep mission data volatile and read-only. Use memory-only terrain caching. Exclude trails, selection writes and editing pending explicit changes to project rules. The embedded web engine may use helper processes. No standalone browser, local server, ARMOR or network feed is required by this design.
