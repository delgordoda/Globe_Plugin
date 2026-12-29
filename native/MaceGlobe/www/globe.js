"use strict";

const bridge = window.chrome.webview;
const fail = () => bridge.postMessage("error");

function start(C) {
  const imagery = new C.UrlTemplateImageryProvider({
    url: "https://mace-globe.invalid/cesium/Assets/Textures/NaturalEarthII/{z}/{x}/{reverseY}.jpg",
    tilingScheme: new C.GeographicTilingScheme(),
    maximumLevel: 2,
    credit: "Natural Earth II",
    enablePickFeatures: false,
  });
  const widget = new C.CesiumWidget("map", {
    baseLayer: new C.ImageryLayer(imagery),
    // The sky module adds stars, sun and moon once MACE sends a mission time.
    skyBox: false,
    targetFrameRate: 30,
    showRenderLoopErrors: false,
    // Cesium ion is not used. Licenses ship in the notices folder.
    creditContainer: document.createElement("div"),
  });
  const scene = widget.scene;
  scene.renderError.addEventListener(fail);
  const terrain = terrainControl(C, scene, bridge);
  const maceMap = imageryControl(C, scene, bridge);
  const points = scene.primitives.add(new C.BillboardCollection({scene}));
  function icon(dot, sidc) {
    let symbol;
    try { symbol = new ms.Symbol(sidc, { size: 26, outlineWidth: 2 }); } catch {}
    if (!symbol?.isValid()) {
      sidc = "S" + sidc[1] + "ZP-----------";
      symbol = new ms.Symbol(sidc, { size: 26, outlineWidth: 2 });
    }
    dot.setImage(sidc, () => symbol.asCanvas());
  }
  const labels = scene.primitives.add(new C.LabelCollection({scene}));
  anchorSymbols(C, scene, points, labels);
  // The built-in symbols step aside while the MACE map's own overlays are shown.
  const overlays = overlayControl(C, scene, on => { points.show = labels.show = !on; });
  const beams = beamControl(C, scene);
  const sky = skyControl(C, scene, widget.clock);
  const tools = toolboxControl(bridge);
  const orbits = orbitControl(C, scene);
  const current = new Map();
  const navigation = navigationControl(C, scene, () => fit());
  const link = viewLink(C, widget, bridge);
  let three = true;
  function mode(next) {
    three = next;
    navigation.mode(three);
    if (three) scene.morphTo3D(0);
    else scene.morphTo2D(0);
  }
  function fit() {
    if (!current.size) return;
    const bounds = C.BoundingSphere.fromPoints(Array.from(current.values(), item => item.dot.position));
    bounds.radius = Math.max(5000, bounds.radius);
    scene.camera.flyToBoundingSphere(bounds, { duration: 0.8 });
  }
  const selection = platformSelection(C, scene, current, bridge, overlays);
  let first = true;
  let expiry;
  bridge.addEventListener("message", ({data}) => {
    try {
      if (typeof data.placing === "boolean") { selection.setPlacement(data.placing, data.toolRevision); return; }
      if (data.tile !== undefined) { terrain.receive(data); return; }
      if (data.mapTile !== undefined) { maceMap.tile(data); return; }
      if (Array.isArray(data.beams)) { beams.receive(data.beams); return; }
      if (data.overlay) { overlays.receive(data.overlay); return; }
      if (data.brightness !== undefined) { maceMap.brightness(data.brightness); return; }
      if (data.imagery !== undefined) { maceMap.receive(data.imagery, data.revision); return; }
      // The MACE ribbon menu owns these settings and sends them here.
      if (data.viewport !== undefined) { link.receive(data.viewport); return; }
      if (data.options) {
        const o = data.options;
        if (!o.three || !o.overlays) beams.receive([]);
        if (Boolean(o.three) !== three) mode(Boolean(o.three));
        maceMap.enable(Boolean(o.map));
        terrain.enable(Boolean(o.terrain));
        navigation.show(Boolean(o.pad));
        tools.setOptions(o);
        sky.enable(Boolean(o.toolbox && o.sky));
        orbits.enable(Boolean(o.toolbox && o.orbits));
        return;
      }
      if (data.action === "focusSelection") { selection.focus(); return; }
      if (data.action === "fit") { fit(); return; }
      if (data.action === "home") { scene.camera.flyHome(0.7); return; }
      if (!Number.isInteger(data.sequence) || !Array.isArray(data.markers) || data.markers.length > 500) return;
      beams.platforms(data.markers);
      sky.receive(data.sky);
      if (data.reset) { terrain.reset(); beams.receive([]); }
      clearTimeout(expiry);
      expiry = setTimeout(() => {
        terrain.reset();
        beams.receive([]);
        beams.platforms([]);
        sky.receive(null);
        orbits.clear();
        overlays.receive({clear: true, s: []});
        bridge.postMessage("reloadOverlays");
        points.removeAll();
        labels.removeAll();
        current.clear();
        selection.reset();
        first = true;
      }, 3000);
      const seen = new Set();
      for (const {id, name, lat, lon, height, msl, sidc} of data.markers) {
        if (!Number.isFinite(lat) || !Number.isFinite(lon) || !/^[A-Z0-9*-]{15}$/.test(sidc)) continue;
        seen.add(id);
        const position = C.Cartesian3.fromDegrees(lon, lat, height ?? 0);
        let item = current.get(id);
        if (!item) {
          item = {
            dot: points.add({position, id}),
            label: labels.add({position, id, font: "400 14px sans-serif", showBackground: true,
              pixelOffset: new C.Cartesian2(24, 0),
              distanceDisplayCondition: new C.DistanceDisplayCondition(0, 1800000)}),
          };
          current.set(id, item);
        }
        item.dot.position = item.label.position = position;
        if (height == null) {
          item.dot.heightReference = item.label.heightReference = C.HeightReference.CLAMP_TO_GROUND;
        } else if (item.dot.heightReference === C.HeightReference.CLAMP_TO_GROUND) {
          item.dot.heightReference = item.label.heightReference = C.HeightReference.NONE;
        }
        if (item.sidc !== sidc) {
          icon(item.dot, sidc);
          item.sidc = sidc;
        }
        item.label.text = name + (msl == null ? " | altitude unavailable" : " | " + Math.round(msl) + " m MSL")
          + (height == null ? " (surface fallback)" : "");
      }
      for (const [id, item] of current) {
        if (seen.has(id)) continue;
        points.remove(item.dot);
        labels.remove(item.label);
        current.delete(id);
      }
      if (data.reset) selection.reset();
      orbits.update(data.markers.filter(m => seen.has(m.id)), data.selected, data.t);
      selection.sync(data.selected, data.primary);
      if (first && current.size && !link.active()) fit();
      first = !current.size;
      bridge.postMessage(data.sequence);
    } catch { fail(); }
  });
  // Report the position under the pointer so the host can fill MACE's own status bar.
  let pointer, pending, sent = 0;
  function report() {
    pending = undefined;
    sent = performance.now();
    let spot;
    try {
      const ray = pointer && scene.camera.getPickRay(pointer);
      spot = (ray && scene.globe.pick(ray, scene)) ||
        (pointer && scene.camera.pickEllipsoid(pointer, scene.globe.ellipsoid));
    } catch {}
    const geo = spot && C.Cartographic.fromCartesian(spot);
    const lat = geo && C.Math.toDegrees(geo.latitude), lon = geo && C.Math.toDegrees(geo.longitude);
    bridge.postMessage({cursor: Number.isFinite(lat) && Number.isFinite(lon) ? [lat, lon] : null});
  }
  function track(next) {
    pointer = next;
    if (!pending) pending = setTimeout(report, Math.max(0, 50 - (performance.now() - sent)));
  }
  scene.canvas.addEventListener("pointermove", e => {
    const box = scene.canvas.getBoundingClientRect();
    track(new C.Cartesian2(e.clientX - box.left, e.clientY - box.top));
  });
  scene.canvas.addEventListener("pointerleave", () => track(null));
  scene.camera.changed.addEventListener(() => { if (pointer) track(pointer); });
  window.addEventListener("pagehide", () => widget.destroy(), {once: true});
  bridge.postMessage("ready");
}

try { start(window.Cesium); } catch { fail(); }
