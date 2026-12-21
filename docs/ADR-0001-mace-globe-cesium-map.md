# ADR-0001: MACE Globe, a Cesium 2D/3D map inside MACE

| Field | Value |
|---|---|
| Status | Proposed |
| Date | 2026-12-20 |
| Decision owner | Project owner |
| Scope | A MACE 2026 plug-in for Windows that adds a 2D/3D globe view of the running mission |

## 1. Context

MACE is the primary application. Its 2D map is TatukGIS-based. 3D worlds currently need the separate ARMOR companion program.

The owner wants:
- a **Google Earth–style globe with 2D and 3D built in**, like the Cesium maps RF SIM uses;
- to see MACE's mission on it **inside MACE**;
- no separate web browser, no network socket and no ARMOR;
- a globe that works like the extra map views MACE 2026 already offers.

### Facts this decision relies on

| Fact | Source | Status |
|---|---|---|
| MACE 2026 targets .NET 10 and hosts Avalonia 12.0.3 views inside WinForms | BSI build output; RadarScope plug-in | Built and run (RadarScope) |
| `BSI-Avalonia-Lib` wraps `Avalonia.Controls.WebView` 12.0.1 as `BSIWebView`, exposing `NativeWebView` and a web-message-received event | Metadata scan of the BSI-supplied 2026 build | Inspected; not exercised |
| MACE's 2D map uses TatukGIS DK (`TatukGIS.DK.NET.Windows` 113.1) and BruTile | Same scan | Inspected |
| `BSI-Avalonia3D-Lib` uses Silk.NET OpenGL; no globe component was found | Same scan | Inspected |
| CesiumJS is Apache-2.0, has 2D, 3D and Columbus view with animated switching, and has custom terrain and imagery providers | CesiumJS documentation | Public |
| On Windows, Avalonia's `NativeWebView` is backed by Microsoft WebView2 | Avalonia documentation | **To confirm in step 1** |

## 2. Decision

Build **MACE Globe**, a MACE plug-in that opens a globe view hosting **CesiumJS** in MACE's own embedded web view (`BSIWebView`, using WebView2).
- **MACE is the only source** of mission state and elevation.
- The globe **draws MACE; it never simulates**. It computes nothing that MACE computes.
- The plug-in and the page exchange **in-process WebView2 messages**: no HTTP server, no listening port, no external browser.

### 2.1 What "no browser, no socket" means here

Cesium is JavaScript and WebGL, so it needs a web engine. WebView2 is the Edge engine used as a control inside a desktop app. It runs as child processes of MACE and draws inside the MACE window.

The decision rules out:
- a separate browser application;
- an HTTP, WebSocket or other listening port;
- loading any code or data from the network by default.

A fully native globe without a web engine was considered and rejected (section 6).

### 2.2 Architecture

```mermaid
flowchart LR
  subgraph MACE["MACE.exe (Windows)"]
    K["MACE mission<br/>entities, routes, shapes, sensors,<br/>SGE, mission clock, elevation"]
    subgraph PL["MaceGlobe plug-in (C#)"]
      A["MACE adapters<br/>(event handlers and snapshots)"]
      Q["Publication queue<br/>(coalesced, bounded)"]
      T["Terrain and symbol services"]
      V["Globe view<br/>(Avalonia + BSIWebView)"]
    end
    G["Globe app (CesiumJS)<br/>loaded from the plug-in folder"]
    K -- "MACE events and API" --> A
    A --> Q
    Q --> V
    T --> V
    V <-- "WebView2 messages" --> G
    V -- "actions on the MACE UI thread" --> K
  end
```

**Components:**

- **MACE adapters.** Subscribe to MACE events: platform motion, entity create and delete, mission load and reset, the clock, selection.
  - Each handler only copies fields into plug-in-owned records and enqueues them. No serialization, UI access or blocking.
  - Every handler catches all exceptions; an exception in some MACE handlers unsubscribes every listener.
  - No MACE object crosses into publication or view code.
- **Publication queue.**
  - Holds the latest value per entity for motion, and never drops lifecycle events (create, delete, mission reset).
  - Flushes to the view at a configurable rate (default 10 Hz).
  - Counts and reports what it drops.
- **Globe view.** An Avalonia view with `BSIWebView`, opened as a MACE map view if MACE lets a plug-in register one (Q1), otherwise as a dockable plug-in window.
- **Globe app.** A static CesiumJS application shipped in the plug-in folder. It is loaded through a local hostname mapped to that folder (WebView2 `SetVirtualHostNameToFolderMapping`, Q2), not through a server.
- **Terrain service.** Answers the globe's terrain tile requests from MACE elevation (section 2.4).
- **Symbol service.** Renders MIL-STD-2525 symbols with MACE's own symbol library, so the globe matches the 2D map.

**Rules carried over from RadarScope:**
- MACE types appear only in the adapters.
- Avalonia stays pinned to MACE's version (12.0.3).
- Colours live in one palette class.

### 2.3 Message contract (plug-in ↔ globe page)

Messages are JSON in v1. Each message carries `schemaVersion`, `missionGeneration` (bumped on each mission load or reset) and `sequence`. The page discards messages from an old mission generation. Switch to a binary format only if measurements show JSON is the bottleneck.

| Direction | Message | Contents |
|---|---|---|
| Plug-in → page | `init` | Settings, imagery sources, palette, units |
| Plug-in → page | `snapshot` | Complete current picture after a mission load or a page reload |
| Plug-in → page | `entities` | Upserts and removals: ID, name, 2525 code or symbol reference, position (degrees, metres MSL), heading, speed, team, state |
| Plug-in → page | `geometry` | Routes, waypoints, shapes, airspaces, range rings (added, changed, removed) |
| Plug-in → page | `sensors` | Beam and coverage geometry, emitter on/off, detections and tracks (stage 4) |
| Plug-in → page | `clock` | Mission time, running or paused, clock multiplier |
| Plug-in → page | `selection` | The entity selected in MACE |
| Plug-in → page | `terrainTile` | Reply to a terrain request (section 2.4) |
| Plug-in → page | `symbol` | Symbol image for a 2525 code, cached by the page |
| Page → plug-in | `ready` | Page loaded; the plug-in replies with `init` and `snapshot` |
| Page → plug-in | `select` | User clicked an entity, applied to MACE's selected entity |
| Page → plug-in | `requestTerrainTile` | Level, x, y and request ID |
| Page → plug-in | `requestSymbol` | 2525 code |
| Page → plug-in | `action` | Context-menu action (stage 5; validated against an allow-list) |
| Page → plug-in | `diagnostic` | Page errors, frame rate, WebGL fallback warnings |

Every page → plug-in message is checked: known type, schema, size limits, and only IDs from the current mission generation. The page is treated as untrusted input.

### 2.4 Terrain: MACE elevation

- The globe uses a Cesium `CustomHeightmapTerrainProvider`. Its callback sends `requestTerrainTile` and resolves with the reply.
- The plug-in fills each 65 × 65 tile, in Cesium's geographic tiling scheme, by reading **MACE's configured elevation sources**. The same data MACE uses for line of sight is the ground you see.
- MACE heights are metres MSL, and Cesium needs ellipsoid heights. The plug-in applies the geoid correction (EGM96 unless MACE says otherwise) before sending.
- Tiles are cached by elevation-configuration fingerprint, level, x and y, in memory and optionally on disk, with a size limit.
- Areas with no MACE elevation are flat and reported as such. No other terrain is substituted.

### 2.5 Imagery

- **Default, offline:** Cesium's bundled Natural Earth II base.
- **Local imagery:** tile folders (`{z}/{x}/{y}`) mapped like the app folder. MBTiles needs either request interception or conversion to a folder (Q3).
- **Optional, online, off by default:** Google Photorealistic 3D Tiles (the true Google Earth look) or Cesium ion. Each needs internet, the provider's API key and acceptance of its terms. Each is shown in the UI as an online source.

### 2.6 Scope by stage

| Stage | Delivers | Changes MACE? |
|---|---|---|
| 1. Globe shell | View opens in MACE; Cesium loads offline with no server; 2D/3D/Columbus switching; MACE terrain; local imagery; clock sync | No |
| 2. Live picture | Platforms with 2525 symbols, labels, heading, trails, smooth motion between updates; selection synced both ways; camera follow | Selection only |
| 3. Mission geometry | Routes and waypoints, shapes, airspaces, vector layers, range rings, bullseye | No |
| 4. Sensors and RF | Radar and jammer beams and coverage, emitter status, detections and tracks, datalink tracks (J2/J3), satellites from the SGP4 plug-in | No |
| 5. Interaction | Context-menu actions that call MACE, then editing (drag waypoints, create platforms) | Yes, through allow-listed MACE API calls |
| 6. 3D models | glTF models per platform type, with symbols as the fallback | No |

Stages 1–4 are display only. Stage 5 depends on which MACE actions a plug-in may call, and needs its own review before it starts.

### 2.7 Non-goals

- Replacing MACE's 2D map. The globe is an extra view.
- Replacing ARMOR as an image generator: out-the-window views, sensor video, CIGI.
- Any simulation or RF calculation in the globe.
- Network access by default.
- Copying RF SIM code. RF SIM is proprietary; this builds on CesiumJS directly.

## 3. Consequences

**Positive**
- 2D and 3D Google Earth–style viewing inside MACE, without ARMOR or a browser.
- No new MACE dependency: BSI already ships the web view.
- Terrain on the globe matches MACE's own elevation.
- Fully offline by default.
- Cesium is free (Apache-2.0) and widely used.

**Negative**
- Depends on WebView2. It is built into Windows 11; Windows 10 and air-gapped machines need the runtime installed or shipped with the plug-in.
- WebGL needs a real GPU. Over RDP or in VMs it falls back to software rendering and is slow.
- Terrain over messages adds latency on a cold cache.
- Two languages: C# plug-in and JavaScript globe app.
- Matching every MACE map feature is large. Feature parity is reached by stages, not at once.

## 4. Validation plan

| Check | Pass criterion |
|---|---|
| Offline load | Globe loads with the network disabled; no request leaves the machine (WebView2 request log) |
| No listener | No new listening port while MACE Globe is open (`netstat`) |
| Lifecycle | Open, close, reopen, mission reload and MACE exit leave no orphaned WebView2 processes or handlers |
| Position accuracy | Platform positions on the globe match MACE's readouts at control points |
| Terrain datum | A surveyed benchmark or airfield elevation sits at the right height in 3D |
| Selection | Selecting in the globe selects in MACE, and the reverse |
| Load | A mission with a target number of platforms (to be set) keeps the globe smooth and MACE's frame time unaffected; drops are reported |
| Message validation | Malformed, oversized or stale-generation page messages are rejected and logged |
| Graphics fallback | Software-rendering fallback is detected and shown to the user |

## 5. Open questions (for BSI unless noted)

1. **Map registration:** can a plug-in register a view in MACE 2026's map selector, like the existing extra map views? If not, MACE Globe is a dockable plug-in window.
2. **Local loading:** does `BSIWebView` or `NativeWebView` expose the underlying WebView2 object, for folder mapping and request interception? If not, how do BSI's own web views load local content?
3. **Local imagery:** which formats must be supported (tile folders, MBTiles, GeoTIFF, MACE's own imagery)? Owner and BSI.
4. **Elevation API:** the in-process call that reads elevation through MACE's configured sources, and how fast it is in bulk.
5. **Events and threads:** the public events for platform motion, entity lifecycle, mission reset and clock, and the threads they fire on.
6. **Symbols:** the public entry point in `MILSTD2525`/`Symbols` for rendering a 2525 code to an image.
7. **Geometry and sensors:** public access to routes, shapes, airspaces, beam patterns and coverage volumes for stages 3–4.
8. **WebView2 deployment:** is WebView2 installed by MACE, or must the plug-in ship the fixed-version runtime?

## 6. Alternatives considered

| Alternative | Why not chosen |
|---|---|
| ArcGIS Maps SDK for .NET (native MapView and SceneView, hosted through WPF in MACE's WinForms) | Fully native and high quality, but needs an Esri runtime licence per deployment and has no Avalonia support. Kept as the fallback if WebView2 is not acceptable. |
| TatukGIS 3D (MACE already licenses TatukGIS DK) | No new licence and native, but not Google Earth quality, and it depends on BSI's TatukGIS integration exposing 3D. |
| Cesium Native (C++) with a custom OpenGL renderer | Months of renderer work for what CesiumJS already does. |
| ArcGIS web client served by an embedded HTTP/WebSocket host inside MACE (earlier plan) | Needs a listening port and a separate browser, both ruled out. Its API-evidence phase and snapshot/queue rules are reused here. |
| A separate browser pointed at MACE's Websocket plug-in | Ruled out by the owner: browser and socket. |

## 7. Implementation order

| Step | Done when |
|---|---|
| 1. Test plug-in | A MACE Globe window opens in MACE. Cesium loads from disk with no server and switches 2D/3D. A few MACE platforms move in sync. Q2, Q8 and the WebView2 assumption are answered. |
| 2. API evidence | Q1 and Q4–Q7 answered against the installed MACE API, recorded as a capability matrix |
| 3. Stage 1 complete | MACE terrain with datum test, local imagery, clock sync, lifecycle and offline checks |
| 4. Stage 2 | Live picture and selection, with load test |
| 5. Stages 3–4 | Mission geometry, then sensors and RF |
| 6. Release | Installer for the plug-in, the Cesium assets and, if needed, the WebView2 runtime; third-party notices (CesiumJS Apache-2.0) |
| 7. Stages 5–6 | Interaction and 3D models, after their own review |

## 8. References

- CesiumJS: <https://cesium.com/platform/cesiumjs/> (Apache-2.0).
- Microsoft WebView2: <https://learn.microsoft.com/microsoft-edge/webview2/>.
- MACE Developers API Guide; MACE Plug-In User's Manual 2024R1; MACE Web Application Framework (June 2024).
- RadarScope plug-in: `docs/ARCHITECTURE.md`, `docs/MACE_SGE_MAPPING.md` (event-handler and threading rules).
- `MACE_ArcGIS_Native_Plugin_Implementation_Plan.html` (earlier plan; its API-evidence phase and data-isolation rules are reused).
