# MACE Globe roadmap

## Core integration

- Validate embedded and floating views through mission resets, map changes, resizing, multiple DPI settings, menus and keyboard navigation.
- Verify live military symbols, altitude conversion and terrain coverage with synthetic missions and enabled MACE elevation sources.
- Measure UI responsiveness and tile latency at the current entity limit before increasing it.

## Pinned — MACE right-click menu on the globe

Primary mode now requests a native menu for right-click and Alt-click. Verify placement and clipping above WebView2 in MACE. The installed IMapMenuService.Show API takes a caller-supplied tree. The contributor APIs add items to host menus. No documented getter for the built-in tree was found. Verify the internal menu builders for background, platform and group picks, including lazy submenus, enabled callbacks and disabled items and fallback after host updates.

Platform clicks and Shift-drag use IMap operator selection. Verify both directions of selection sync, the native menu contributions and switching maps. Aggregate picking remains pending. Check with BSI for a supported way to open the corresponding built-in submenus without internal reflection. Verify tools requiring subsequent map clicks.

- Add MACE vector layers such as roads and buildings to the draped map. The snapshot call currently returns raster layers only.

## After core integration — composition-based WebView2 rendering

Investigate a WebView2 composition controller integrated into the Avalonia rendering path. The goal is for MACE menus, dialogs and translucent effects to draw over a continuously visible globe without native window cutouts. The WPF composition control is not a direct Avalonia replacement.

Prototype GPU surface sharing, input routing, focus, accessibility, DPI changes, device loss and teardown. Compare frame time, memory and input latency against the clipped window implementation. Preserve the offline origin and private profile. Retain the current implementation until the prototype passes the same host checks.
