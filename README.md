# MACE Globe for MACE 2026

[![Release](https://img.shields.io/github/v/release/delgordoda/Globe_Plugin)](https://github.com/delgordoda/Globe_Plugin/releases/latest) [![License: Apache 2.0](https://img.shields.io/badge/license-Apache%202.0-blue)](LICENSE)

MACE Globe is a plug-in that shows your MACE mission on a 2D and 3D globe inside MACE. It runs offline on Windows x64 with MACE 2026.

![MACE Globe showing a test mission in 3D inside the MACE window](docs/guide/img/globe-3d-terrain.jpg)

**[Download the latest release](https://github.com/delgordoda/Globe_Plugin/releases/latest)** · **[Read the illustrated guide](https://delgordoda.github.io/Globe_Plugin/)** ([PDF](docs/guide/MACE-Globe-Guide.pdf)) · **[Licensing](#license)**

## Features

- 3D and 2D views, attached to the MACE window or in a separate window
- Side-by-side layout and views linked with the native MACE map
- MACE map imagery, terrain, symbols and overlays on the globe
- Stars, sun, moon and day/night lighting for the MACE mission time
- A toolbox with an orbit look-ahead for selected space platforms
- Map Editor and ACO drawings with altitude bands
- Animated emission beams, engagement rings and mission rehearsal graphics
- MACE's own right-click menus, platform moves and Mission Builder placement
- No server, listening port or external browser

Some features have not been fully verified in MACE. The sections below say which.

## Install the release

You need a licensed MACE 2026 installation, the Microsoft Edge WebView2 Runtime and a GPU with WebGL. Use a non-operational MACE installation first.

1. Close MACE.
2. Extract the release ZIP into `C:\Users\Public\Documents\MACE\Plugins`. Keep `MaceGlobePlugIn.dll` beside the `MaceGlobe` folder.
3. Start MACE, search for *globe* in the ribbon and enable **MaceGlobePlugIn** if it is disabled.

## Build from source

The project uses the host Avalonia NativeWebView directly to avoid browser navigation controls. The managed WebView2 SDK wraps the existing native handle. Cesium supplies offline rendering and Natural Earth II without the ArcGIS browser shell. See the [API review](docs/mace-2026-plugin-feasibility.md) for background.

From the repository root with .NET 10 SDK, Node 22.17 or later and npm installed, run

```powershell
npm.cmd --prefix native/MaceGlobe ci --ignore-scripts
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Build-And-Install.ps1
```

The script builds Release and stages the plug-in in [compiled](compiled/). If MACE is closed, it copies the staged files to `C:\Users\Public\Documents\MACE\Plugins`. If MACE is running, it leaves the installation untouched. Close MACE and rerun the script to install. Use `-MaceDir "D:\MACE"` to reference a different host installation. No MACE assemblies ship with this build.

## First activation

For the prebuilt Windows x64 release, close MACE and copy both items inside [compiled](compiled/) directly into `C:\Users\Public\Documents\MACE\Plugins`. Keep `MaceGlobePlugIn.dll` beside the `MaceGlobe` folder. Skip the source build and manual file layout below.

Use a non-operational MACE installation with WebView2 and WebGL available. With MACE closed, copy `MaceGlobePlugIn.dll` from `native/MaceGlobe/bin/Release/net10.0-windows` to `C:\Users\Public\Documents\MACE\Plugins`. From the same build folder, copy `Microsoft.Web.WebView2.Core.dll`, `notices` and `www` into the `MaceGlobe` subfolder there. Enable MACE Globe in the user plug-in settings. To roll back, disable it, exit MACE, then remove only that DLL and the MaceGlobe subfolder.

Search for globe in the MACE ribbon search. Enable MaceGlobePlugIn if disabled, then choose Globe Plugin. The globe never opens by itself. Start it from the ribbon button or the map menu each time. With views unlinked, the first nonempty snapshot frames the mission. Fit mission recenters it and World returns to global view. The status line shows MACE time and state. Zoom in for names. The preview samples up to 500 current physical entities at 4 Hz using the mission dictionary keys. The globe can change the operator’s map selection. Operator-selected native menu actions can change the mission.

## Ribbon menu

The plug-in adds a small icon-only button to the View ribbon: a globe with a mission track on the blue MACE plug-in badge. It has no caption and its tooltip reads **Globe Plugin**. The icon is `native/MaceGlobe/RibbonIcon.svg`, embedded in the DLL and drawn by the host at the size of the neighboring ribbon icons. Every globe setting is on the dropdown of that button. Nothing is drawn over the map except the optional map controls. Clicking the button itself opens or closes the globe. The dropdown holds **Show globe**, **Attach to MACE**, **Side by side**, **Link views**, **3D view**, **2D view**, **MACE map**, **MACE overlays**, **MACE terrain**, **Camera controls**, **Toolbox**, **Fit mission** and **World view**, with check marks for the current state. **Attach to MACE**, **3D view**, **MACE map**, **MACE overlays**, **MACE terrain**, **Camera controls** and **Toolbox** are all on by default. Settings are kept while MACE runs, including across switches between the primary map and the floating window, and are not saved to disk. The operator reported on December 20, 2026 that the dropdown works.

## Primary map preview

**Attach to MACE** in the ribbon dropdown is on by default, so the globe opens in place of the MACE map. The plug-in requests an Avalonia overlay anchored to the central MACE map. The original map remains underneath. Click the Globe Plugin ribbon button again, or clear **Show globe**, to remove the overlay. Clear **Attach to MACE** to use a separate window. Switching containers recreates the view and resets the camera. The settings are kept.

The plug-in looks for one visible MapViewerView in the main window and an available adorner layer. If it cannot identify that target, it keeps the floating view. Interact with the main ribbon and retry if MACE was already open when the plug-in initialized.

This preview depends on the MACE 2026 visual layout. It does not register a replacement map engine or forward editing tools to Cesium. Return to the original map before editing. The plug-in clips the WebView2 child window and Avalonia overlay around the File menu, open popups and dialog panels. The rest of the globe remains visible. The operator reported on December 20, 2026 that menus, toolbar flyouts and dialogs display correctly over the globe. On the installed MACE 2026 host, primary startup, viewport alignment, resizing, 2D switching, floating, re-embedding, returning to the native map and canceling the quit dialog were verified with an empty mission. The operator reported on December 26, 2026 that other dialogs, keyboard focus and populated missions work in embedded mode.

## Side by side and linked views

With **Attach to MACE** checked, choose **Side by side** to put the native MACE map on the left and the globe on the right. Drag the narrow black divider or focus it and use the Left and Right arrow keys. A fine white line highlights the divider on hover. Clear **Side by side** to expand the globe across the viewport without reopening it. The plug-in temporarily increases the native map control's right margin and restores it when leaving the split. **2D view** changes how Cesium renders its own pane.

**Link views** starts from the current MACE view and replaces automatic mission framing while linked. Pan or zoom either map to move the other. Linking also works with the globe covering the native map or in a separate window. **Fit mission** and **World view** can therefore move the native view too. Clear **Link views** for independent navigation. Both options default to off.

Both toggles are also in the **MACE Globe** submenu of the right-click menu, with check marks for the current state. While the globe is attached, right-clicking the native map in the left pane offers the same two toggles. With the globe in a separate window, the native map menu offers **Link views** only, because the split needs the attached globe. The operator reported on December 26, 2026 that the right-click toggles work.

The link follows the ground point at screen center and approximate scale. Tilt and heading stay local to Cesium. Terrain, projection limits and different pane sizes can produce different visible extents. If the globe center points into space, updates to MACE pause until ground is visible there again. The operator reported on December 26, 2026 that the split and camera link work in the running MACE host.

## Cursor read-out

In primary map mode only, the globe passes the visible terrain point under the pointer (falling back to the ellipsoid) to MACE's own status bar read-out, the same one the native map feeds. MACE then formats the location, elevation and bullseye fields itself, so coordinate format, units, terrain source label, colors and tooltips match the native map, and the last read-out stays when the pointer leaves. MACE 2026 has no plug-in interface for this, so the plug-in reaches the main window's read-out provider by name, including one non-public field. If a MACE update moves it, the read-out stops updating. The floating window never touches the MACE status bar and has no read-out. Alt-hover bearing to the current platform is not forwarded. Values are display-only and are not retained. The operator reported on December 20, 2026 that the read-out works in primary mode.

## Map controls

A compact column of controls sits at the top left of the globe: zoom in, zoom out, drag mode, compass and fit mission. Zoom repeats while held. Drag mode switches a primary-button or one-finger drag between moving the map and turning and tilting it, which helps on a trackpad. The compass needle points north and a click faces the view north. Drag mode and the compass are disabled in 2D. **Camera controls** in the ribbon dropdown hides or shows the column. With keyboard focus on the globe, arrow keys pan, `+` and `-` zoom, Shift with the arrow keys tilts and turns, and `N` faces north. The buttons are also reachable with Tab and activate with Enter or Space. The operator reported on December 20, 2026 that the controls work.

The globe pane shows only the map and these controls. The plug-in shows a one-line message under the map only when something is wrong, such as WebView2 failing to start, the mission being unavailable or no MACE map tiles loading. Terrain coverage gaps are filled silently at ellipsoid height 0 m. Cesium ion is not used and its credit display is hidden. Licenses ship in the `notices` folder.

## MACE map imagery

The brightness control on the MACE **View** ribbon also adjusts the globe’s map imagery, including the Natural Earth fallback. This works independently of **Link views** in split, full viewport and floating layouts. Platform symbols and labels retain their own brightness.

**MACE map** in the ribbon dropdown drapes the MACE map over the globe. It is on by default whenever the main MACE map can be found, in both primary and floating modes. The page requests each tile over the validated bridge. The plug-in answers by asking the MACE map engine to render that tile area with the raster layers and styling MACE currently shows, so no map files are read or reprojected by the plug-in. Tiles are rendered at 512 pixels on demand and held in memory only. MACE vector layers such as roads and buildings are not included yet. The tile grid follows the MACE map projection, Web Mercator or geographic. Natural Earth stays underneath as a fallback where MACE has nothing to draw.

When layers or their settings change in MACE, the map engine reports that its tiles are stale and the globe requests them again, at most every two seconds. The map engine's snapshot call is public in the installed MACE 2026 assemblies but is not covered by the BSI API documentation, so a MACE update may change it. If it does, the globe keeps Natural Earth. The operator reported on December 20, 2026 that the MACE map drapes on the globe.

Terrain needs an elevation source in MACE, such as ARMOR terrain through the HM10 plug-in. Outside the coverage of the enabled sources **MACE terrain** stays flat.

## MACE overlays

**MACE overlays** in the ribbon dropdown, on by default, mirrors what the MACE 2D map draws. Twice a second the plug-in reads the visible layers of the main map's shared shape store and sends their icons, text, lines, polygons and circles to the globe with MACE's own images, sizes, colors, rotation and pixel offsets. Layers switched off in MACE disappear from the globe, and the MACE icon size and text size settings carry over because they are properties of the shapes themselves. Multiline labels normalize Windows line breaks before Cesium lays out the text. Single-line and multiline readouts with a background use compact padding, regular-weight Segoe UI and bright, opaque text without a thickened edge. Terrain hides symbols and labels behind hills. Ground anchors follow loaded terrain as tiles refine. The host controls hue and font size. Icons and text use the current platform altitude at a matching location. Waypoints and route vertices use MACE intended MSL altitude, which includes local terrain for AGL waypoints. The active MACE GIS provider (including ARMOR when selected) supplies missing point elevations. Route segments interpolate between known heights. When **MACE terrain** is on, route and waypoint-leg lines hold MACE's intended height above ground (AGL) for each waypoint, interpolated along each leg. The globe samples loaded terrain at most 150 m apart and keeps the line at that height, at least 2 m above the surface. Between samples it checks loaded terrain at most 10 m apart and splits the segment at the highest point that rises into that clearance, repeating on each part. Each line uses at most 2,000 spacing samples, 40,000 fine terrain checks and 2,000 extra splits, so very rough or very long routes can still touch peaks narrower than about 10 m or beyond those limits. Lines redraw as terrain tiles refine, and detail depends on the terrain tiles loaded at the current view. Orbit and loiter lines are excluded. A leg whose two ends are both at or above 1,000 ft (304.8 m) AGL is drawn as a straight climb or descent between the waypoint altitudes. Where loaded terrain rises to within 2 m of that line, the leg instead uses the tightest set of straight climbs and descents that clears the terrain by at least 2 m, so it passes over the peak and stays on the route's ground track. These legs check loaded terrain about every 10 m while the line's shared 40,000-check budget lasts. After that they keep checking at most 150 m apart, beyond that budget. They are drawn in segments of at most 1 km so the line cannot sag toward the terrain on long legs. Over water, AGL equals MSL, so the same threshold applies to MSL altitude. A waypoint without an AGL from MACE uses its height above the loaded surface. Where a high leg meets a lower one, the high waypoint keeps its planned altitude. Where terrain has not loaded yet, or with terrain off, legs use the interpolated MSL profile. A leg without a known AGL at one end, such as the leg from the platform to its first waypoint, keeps the MSL profile but stays at least 2 m above loaded terrain. Matching is by coordinates, so stacked waypoints at one location can be ambiguous. Other symbols and drawings use MACE Geographic altitude in meters MSL, converted to ellipsoid height. Ground lines, polygon fills and rings use Cesium terrain draping. Active loiter circles and sampled arcs matching the controller center and radius use aircraft MSL altitude. Closed circular paths centered on a planned waypoint can use its intended altitude. Missing vertex heights can also come from drawing altitude limits in MSL or AGL feet. Unresolved all-zero paths remain on terrain. Noncircular orbits and overlapping routes can be ambiguous. Recognized routes and orbit outlines draw solid, including circles centered on waypoints. Orbit lines keep their MACE color and width and gain a soft 4-pixel glow of the opposite lightness that fades out from the stroke, white around dark strokes and black around light ones, so black orbits stay visible over oceans, dark imagery and the night side. This covers active loiter rings, matched orbit circles and paths, layers or shapes named orbit or loiter, and Map Editor orbit outlines. Any mirrored line or circle that reaches above 80 km is treated as a satellite orbit or space link and gets the same halo, because no aircraft route reaches that height. Satellite orbits are also recognized when a mirrored line passes through at least two waypoints of a space platform, read through the documented `IPhysicalEntity.Domain`, `IPhysicalEntity.Waypoints` and `IWaypoint.Position` members. They hold their MACE altitudes and skip the terrain clearance applied to route lines. Only space platforms within the 500-platform snapshot are recognized. The orbit lines themselves, their stroke settings, the `MapOrbitShape` type and the `loiter-ring` layer name all come from the map engine's shared shape store, which the BSI API documentation does not cover. The operator accepted this dependency; a MACE update may rename or change these members and quietly turn orbit highlighting off. The operator reported on December 27, 2026 that the soft glow works in MACE, including on satellite orbit lines. Dashed orbit outlines keep their dashes and fill the gaps with a faint glow color. Routes, data links, range rings and other lines are unchanged. Orbit lines are depth tested, so the globe and terrain still hide the parts behind them. Zero within a path containing other heights means sea level. Rings use the matched platform height or their center height. The 2D store cannot distinguish omitted Z from an explicit all-zero sea-level drawing. While MACE overlays are on the globe, the built-in MIL-STD-2525C symbols and labels are hidden so platforms are not drawn twice. Switch **MACE overlays** off to get them back.

**Map Editor and ACO drawings** refresh twice per second while MACE overlays are enabled. The globe reads visible geographic shapes from the shared and main map local stores, including corridors with optional centerlines, orbits, rectangles, ellipses, sectors, arcs, multipart lines and point markers. Drafts appear once MACE exposes usable geometry. MACE supplies the footprints and altitude limits. Nonzero bands take precedence over vertex heights. The globe draws available upper and lower boundaries with side walls and uses the host terrain elevation for AGL. Flight levels use the host-converted meters as approximate MSL. Without a band, buffered corridors and orbits interpolate Z along the nearest axis segment. Missing terrain samples can leave only one boundary or a draped footprint. Boundaries and centerlines follow their individual MACE stroke settings. Solid lines stay continuous. Cesium approximates dash, dot, dash-dot and long-dash spacing. Multipoint symbols use simple dots. This display is read-only and does not publish to ARMOR.

When MACE shows **Aggregate** connections, the globe draws each visible parent-to-member line in the host color, as a continuous stroke at least two texture pixels wide on a transparent terrain imagery layer. Apparent width varies with tilt and tile detail. The plug-in also recognizes noninteractive dashed two-point lines in the same pale aggregate color, so a drawing with that exact style may also follow terrain. Turning those connections off in MACE removes them from the globe on the next overlay refresh. These lines are independent of radio links.

SAM TDL links and their outlines also draw solid and follow terrain. Other tactical data links draw solid and follow terrain when both endpoints match unambiguous land platforms. Otherwise they retain the usual overlay heights. These lines do not indicate radio line of sight.

In Primary mode, right-click or Alt-click the globe to open the native menu with available icons and color swatches. Globe-only actions are grouped under **MACE Globe** at the bottom. Right-drag still zooms. Click a platform to select it in MACE. Shift-click toggles membership. Shift-drag replaces the selection with the displayed platform centers in the box. Click empty space or press Escape to clear. Selection uses the native MACE highlight or a subtle green halo with fallback symbols. Right-clicking a selected platform preserves the group. Use **MACE Globe › Selected platforms** to zoom to the group or clear it. Shift+F10 also opens the menu.

Choose **MACE Globe › Return to MACE map** to close the globe and use the original 2D command menus. The plug-in contributes **Open MACE Globe attached to MACE** to the original map background, entity, aggregate and selection menus. The globe attempts to display the original MACE platform, group and background submenu trees above its own controls. Selecting an enabled native item invokes its MACE callback. Reopen the menu if the selection changes. Use the original map for tools that require further 2D clicks, waypoint placement or viewer follow. This adapter depends on internal MACE 2026 menu builders. If unavailable, the globe falls back to its own menu. Selection is limited to the current 500-platform snapshot. Overlapping icons can be ambiguous. See [ARMOR content findings](docs/armor-content.md).

With **MACE overlays** enabled, the globe plays powered animated icons such as helicopter rotors using the decoded MACE images and frame period. Playback uses the globe’s local clock at up to 30 frames per second, so the two maps may show different animation phases. Stationary icons use the first frame while loading or when powered off. The plug-in shares images in memory, allowing 400 primary images and 200 additional animation frames. Incomplete sequences stay on the first frame. Access to decoded frames depends on the installed map engine’s private _images field.

Not mirrored yet: shapes MACE draws with custom code rather than standard shape types, screen-anchored items such as the scale bar and HUD text, per-window text such as hover labels, fill patterns and arrowheads. A frame carries at most 4000 shapes and 1500 points per shape. The shape store is public in the installed MACE 2026 assemblies but is not covered by the BSI API documentation. Overlay data is held in memory only. The operator reported on December 26, 2026 that MACE overlays are mirrored onto the globe.

## Sky and sunlight

**Sky and sunlight** is a tool in the globe toolbox, checked by default. It runs only while the toolbox is enabled. It shows a star field, the sun and the moon behind the globe and lights the globe from the sun. MACE is the only time source: nothing appears until MACE reports a mission time, so the PC clock never sets the sky. Twice a second the plug-in reads the mission time from the documented `IMissionSettings.Ionosphere.MissionTimeUtc` and passes it to `Calculations.CalcSubsolarPoint`, the documented MACE function for the point where the sun is overhead. The globe's day side, night side, terminator and the day side of the atmosphere follow that point. Pausing, stepping or jumping mission time moves them at the next update. Cesium places the sun disc, the moon and the stars for the same mission time from its own ephemerides, because MACE reports no sun or moon position in space. MACE's sun model is accurate to within a few degrees, so the sun disc and the lit side can differ slightly. The moon's shading also comes from Cesium's geometry. A caption at the bottom right shows how much of the moon is lit, calculated from the documented `IWeather.GetMoonCyclePercentage`. The globe treats that value as a percentage of the 29.5-day cycle that starts at new moon, because the documentation does not say where the cycle starts. Cesium has no separate night-light term, so moonlight does not brighten the night side. Lighting is shown in 3D only. Following Cesium's defaults, it fades out as the camera descends from about 20,000 km to 10,000 km above the globe, so imagery at mission scale stays bright and symbols, labels and lines are never darkened. Clear **Sky and sunlight** in the toolbox, or disable the toolbox, to remove the sky and lighting. With it off, the atmosphere is drawn evenly instead of following the PC clock's sun as it did before. The star field and moon textures ship with Cesium in the plug-in folder and load from the packaged origin. The time and sun and moon values are held in memory only, cleared on reset, disconnect or close, and never logged or saved. The operator reported on December 28, 2026 that the sky works in MACE.

## Toolbox and orbit look-ahead

A toolbox button at the top right of the globe, styled like the map controls, holds the add-on tools. **Toolbox** in the ribbon dropdown, or **MACE Globe › Toolbox** in the globe's right-click menu, enables or disables it, and it is on by default. Disabling it hides the button and the window and turns off every tool in it. Click it, or press Tab to it and then Enter or Space, to open a floating **Tools** window below it. Drag the window by its title bar to move it. The minus button in the title bar, the toolbox button or Escape collapses it back to the toolbox. Escape inside the window does not clear the MACE selection. The window starts collapsed each time the globe opens. At its top, **Show tools** has a check box for each tool: **Sky and sunlight** and **Orbit look-ahead**, both checked by default. A check box sends only that tool's on or off setting to the plug-in, which accepts the four exact messages and nothing else. The settings last while MACE runs and are not saved to disk.

With **Orbit look-ahead** checked, select a space platform in MACE and open the toolbox. The **Look ahead** slider, in minutes, moves a yellow point along the platform's predicted path and drops a dashed line to the ground point below it. The readings and orbit figures follow the slider. If the selected platform has no look-ahead, the window says why: it is not a space platform, its element set cannot be loaded, MACE reports no altitude or no usable waypoint route for it, or the mission time is unavailable. A platform counts as a space platform when its documented `IPhysicalEntity.Domain` flags include Space, even alongside other domains.

**Satellites driven by SGP4.** Satellites imported with the MACE Satellite Ephemeris (SGP4) plug-in are moved by SGP4 from a NORAD element set, which that plug-in stores on the entity as the descriptors `TLE1` and `TLE2`, as its user's manual documents. Twice a second, for the selected space platform only, the plug-in reads those two lines through the documented `IPhysicalEntity.Descriptors` and passes them on only when both are well-formed 69-character lines for the same catalog number. The page runs SGP4 on them at MACE mission time with the bundled [satellite.js](https://github.com/shashwatak/satellite-js), the same propagation model MACE uses, so the point follows the orbit track MACE draws. The slider reaches one orbital period, up to one day. The window shows the sub-satellite point, altitude above the WGS-84 ellipsoid, inertial speed, ground-track heading and the element set's age at the chosen time. Below them it lists apogee, perigee, inclination, RAAN (in the TEME frame SGP4 uses), argument of perigee, eccentricity and true anomaly as osculating values at that time, with period and mean motion from the element set. When the element set is more than 14 days from the chosen time the note warns that accuracy is reduced. Only satellite.js's SGP4, element-set and coordinate modules are packaged and loaded. Its WebAssembly bulk propagator is not.

**Other space platforms.** A space platform without an element set follows the route MACE flies instead. The plug-in reads the documented `IPhysicalEntity.Waypoints`, `NextWaypoint`, `IsLoopRoute` and `Speed_mps`, and for each waypoint `IWaypoint.Index`, `Position`, `IntendedAltitudeMSL_m`, `IntendedSpeed_mps` and `TimeOfArrival`. The point moves from the current position through the remaining waypoints at MACE's arrival times. Where MACE gives no usable arrival time, and on later passes of a loop route, legs are timed by the waypoint's intended speed, or the platform speed, along the geodesic scaled to the leg's altitude, and the note says so. Between waypoints the point follows the geodesic and interpolates altitude linearly. For these platforms the window shows the sub-satellite point, MSL altitude, speed, heading and the next waypoint, and **Orbit shape** gives apogee, perigee, eccentricity, inclination, period and mean motion estimated from the route's waypoints. Waypoints without a position are skipped, a waypoint without an intended altitude uses the platform's current altitude, and routes over 500 waypoints are skipped.

MACE draws the orbit lines itself, so the globe draws no orbit path. The element set, route and look-ahead are held in memory only, cleared on reset, disconnect or close, and never logged or saved. The operator reported on December 28, 2026 that the toolbox and the SGP4 look-ahead work in MACE. The waypoint-route look-ahead has not been verified in MACE yet.

## Animated beams

With **3D view** and **MACE overlays** enabled, visible MACE emissions appear as translucent volumes with a brighter core. The plug-in reads the native map’s emission images and rotations up to 20 times per second. It moves each beam along the shortest arc to the latest reported angle and stops there. Turning off the native emissions layer hides the beams. The native map remains unchanged.

Circular emission and listening indicators become translucent spheres centered on the platform. The ground hides the buried part, so a surface emitter looks like a dome. This applies only to the emissions layer. Range rings, orbit circles and map drawings keep their original shapes.

Directional beams use the main lobe of the 2D image, including its color, opacity and ground or screen size. The globe revolves that outline around a horizontal axis for visual depth. It samples the displayed terrain along the center and sides to clip the portion blocked by a ridge. This visual approximation can miss narrow features and depends on loaded terrain detail. Missing terrain uses the ellipsoid. It does not calculate signal propagation or detection range. The display is limited to 128 beams and depends on the MACE 2026 `entity-emissions` layer. The operator reported on December 22, 2026 that live beam playback works.

## Symbols and heights

MACE converts CoT types to MIL-STD-2525C codes. The bundled milsymbol renderer draws them locally. Blue maps to friendly, red to hostile and neutral to neutral. Missing codes use a generic domain frame. This mapping is provisional and may differ from a mission-specific affiliation scheme.

Labels show meters above mean sea level. The globe adds the MACE geoid height to obtain ellipsoid height for 3D positioning. Missing height data falls back to the ellipsoid with a label warning.

Choose **MACE terrain** from the ribbon dropdown and zoom in. The preview samples a 17 by 17 geographic grid per tile at levels 7 through 18, with up to six outstanding requests. Coarser tiles use the ellipsoid. Finer views upsample the level 18 mesh. Missing samples and timed-out requests use zero ellipsoid height. Toggle terrain off and on to refresh coverage after GIS sources load. The preview uses nonblocking loading options and yields between batches, but an individual MACE GIS call can still delay the UI.

WebView2 uses an InPrivate session and a dedicated LocalAppData/MaceGlobe profile. The packaged Cesium bundle requires dynamic evaluation and blob scripts for its worker bootstrap. Keep the packaged page isolated from remote content. Use synthetic data until host threading, offline behavior, runtime profile privacy, close/reopen cleanup and mission reset behavior are verified. The page accepts current snapshots only and drops markers after three seconds without updates. The plug-in uses a local virtual hostname and no server. WebView2 runtime behavior outside the page has not been audited.

## Verification

MACE loaded the plug-in and displayed local Natural Earth imagery in both 2D and 3D. The operator manually verified live platform synchronization on December 20, 2026. On December 22, 2026 the operator also reported that Ctrl-drag moves, Mission Builder placement and emission beams work. The new symbols, terrain, altitude and load limits beyond the current preview remain unverified.

See the [roadmap](docs/roadmap.md) for composition-based WebView2 rendering after core integration.

## Mission Rehearsal Tool graphics

Enable **MACE overlays** and display the desired plot in MRT. Globe reads visible MACE coverage and extent mask images and drapes them above the base map with the host opacity. LOS, RF and detection-window graphics must be published to the shared map layers. No analysis is recomputed. Meter-sized images use an approximate footprint. Screen-only graphics and rasters larger than 8192 pixels on either side are unsupported.

Colored waypoint-leg runs use MACE stroke colors and interpolate missing heights along matching route legs. The renderer raises these lines one meter to reduce overlap with the base route. They follow terrain the same way as the base route. Coincident routes at different altitudes can be ambiguous. Mask visuals depend on MACE 2026 internal types. Verify alignment and visibility after host updates.

## Mission Builder placement

In Primary mode, drag a Mission Builder catalog entry onto visible terrain. A temporary transparent window receives native catalog drops above WebView2. Both the window and the embedded view handle Avalonia?s bubbling drop events. Drops already handled by MACE are ignored.

For click placement, select a catalog entry, then choose **Add selected platform** from the **MACE Globe** submenu of the right-click menu or **View › MACE Globe** dropdown. Click visible terrain when the crosshair appears. This option works independently of the host?s repeat-placement mode, which can arm after a successful drop. Right-click, Alt-click or press Escape to exit placement. The next right-click opens the normal menu. Clicking outside the globe, including the ribbon or settings, also ends placement and lets the clicked control respond. The globe passes the operator's gesture to MACE's existing drop handler or armed placement tool. Host preferences govern repeated placement. No platform definition or command comes from the embedded page.

This integration uses MACE 2026 internal input handlers. Catalog drops require Avalonia to receive the drag over WebView2 and the underlying 2D map to represent the picked location. Drops that fail the coordinate round trip are ignored. Existing platform moves, files and group-template member drags are outside this handler. The operator reported on December 22, 2026 that Mission Builder placement works.

## Engagement rings

MACE range rings follow the terrain and retain their original color and width. A ring matching a gun's maximum engagement range draws dotted. Other range rings draw solid, including missiles and ambiguous matches. Matching uses the platform center and radius with a tolerance of one meter or 0.1 percent, whichever is greater. This also affects manual and radar circles in the shared range-rings layer. The globe omits these outlines if terrain draping is unavailable. Orbit heights and MRT graphics are independent of this rule.

## Editing a platform loiter

In Primary mode with **MACE overlays** enabled, select the platform and look for small dark pink controls. Ctrl-drag a wireframe cube to adjust the radius or racetrack. MACE applies size changes as you drag. Release Ctrl or the left mouse button first to finish at the last applied size. Escape stops further updates and leaves applied changes in place.

Ctrl-drag the center circle to move the loiter or Ctrl-click the wireframe pyramid near the center to change type. For these two gestures, keep Ctrl held through mouse release. Escape cancels a pending center move. In 2D, use the squares and triangle.

The globe uses the platform's MSL altitude for matched live loiters, including figure eights. Controls keep the native map anchors and pixel offsets. During a drag the outline previews the edit and a label estimates radius or leg length in nautical miles. MACE supplies the final geometry. If ownership is ambiguous, flat markers remain available without the live preview. The operator confirmed that the updated loiter controls work as intended in MACE.

## Moving existing platforms and waypoints

With Primary mode and MACE overlays enabled, hold Ctrl and left-drag a platform icon or waypoint node. Release the mouse over terrain while still holding Ctrl. A translucent copy follows the pointer. Platform moves display a light blue line from the original position with WGS84 surface distance in nautical miles and initial bearing in degrees true. MACE receives the move only on release through the icon's native drag callbacks. MACE controls any altitude changes, prompts and restrictions. Releasing Ctrl early cancels the move. Plain left-drag uses the current camera mode, including over icons. Shift+right-drag tilts and rotates in 3D. Shift+left-drag remains box selection.

Escape, loss of focus and releasing off the globe cancel the preview. Exit placement or other map tools before moving an icon. Waypoint nodes use direct icon hits. Platform moves use the projected MACE hit rectangles independently of visible icon pixels. The nearest eligible center wins when rectangles overlap. Only enabled handlers without extra drag constraints are eligible. Fallback symbols are display-only for dragging. The operator reported on December 22, 2026 that Ctrl-drag moves of platforms and waypoints work.

## Contributing and support

See [CONTRIBUTING.md](CONTRIBUTING.md) to build and submit changes. Report bugs in [Issues](https://github.com/delgordoda/Globe_Plugin/issues) and vulnerabilities through the [security policy](SECURITY.md). Never post classified, controlled or operational information.

## License

MACE Globe's original code is licensed under the [Apache License 2.0](LICENSE). Copyright 2026 MACE Globe contributors.

| Material | License |
| --- | --- |
| MACE Globe | [Apache 2.0](LICENSE) |
| CesiumJS and its bundled components | [Apache 2.0 and others](LICENSE-CesiumJS.md) |
| milsymbol | [MIT](LICENSE-milsymbol.txt) |
| satellite.js | [MIT](LICENSE-satellite.js.md) |
| Microsoft Edge WebView2 SDK | [BSD-style](LICENSE-WebView2.txt) |
| MACE Developers API Guide, and the MACE interface and icons in screenshots | Copyright Battlespace Simulations, not covered by the Apache License |

See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for versions and details.

MACE Globe is an independent project. It is not a Battlespace Simulations product. Battlespace Simulations and MACE are registered trademarks of Battlespace Simulations, Inc. MACE itself is not included and needs its own license.
