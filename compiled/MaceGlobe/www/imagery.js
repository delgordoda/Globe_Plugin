"use strict";

// Drapes the MACE map over the base imagery. Each tile is requested from the
// host over the bridge and rendered there by the MACE map engine.
function imageryControl(C, scene, bridge) {
  const pending = new Map();
  let wanted = false;
  let scheme = null;
  let revision;
  let layer;
  let next = 0;
  // Include Natural Earth and any MACE tiles still visible during a refresh.
  // Overlay imagery, text and symbols retain their own colors.
  const maps = new Set([scene.imageryLayers.get(0)]);
  let brightness = 1;

  function remove(old) {
    maps.delete(old);
    scene.imageryLayers.remove(old, true);
  }

  function settle(id, image) {
    const job = pending.get(id);
    if (!job) return;
    pending.delete(id);
    clearTimeout(job.timeout);
    if (image) {
      job.resolve(image);
      return;
    }
    job.reject(new Error("MACE map tile unavailable"));
  }

  function provider(geographic) {
    const tilingScheme = geographic ? new C.GeographicTilingScheme() : new C.WebMercatorTilingScheme();
    const source = {
      tilingScheme,
      rectangle: tilingScheme.rectangle,
      // The host renders 512 pixel tiles. Declaring 256 keeps them sharp on tilted views.
      tileWidth: 256,
      tileHeight: 256,
      minimumLevel: 0,
      maximumLevel: 18,
      hasAlphaChannel: true,
      errorEvent: new C.Event(),
      credit: undefined,
      proxy: undefined,
      tileDiscardPolicy: undefined,
      getTileCredits: () => undefined,
      pickFeatures: () => undefined,
      requestImage(x, y, level) {
        // Returning undefined asks Cesium to try this tile again later.
        if (pending.size >= 8) return undefined;
        const id = ++next;
        return new Promise((resolve, reject) => {
          const timeout = setTimeout(() => settle(id, null), 25000);
          pending.set(id, {resolve, reject, timeout, source});
          bridge.postMessage({map: [id, geographic ? 1 : 0, level, x, y]});
        });
      },
    };
    return source;
  }

  function apply() {
    const old = layer;
    layer = undefined;
    for (const [id, job] of Array.from(pending)) if (job.source.layer === old) settle(id, null);
    if (wanted && scheme !== null) {
      const source = provider(scheme === "g");
      layer = scene.imageryLayers.addImageryProvider(source, Math.min(1, scene.imageryLayers.length));
      layer.brightness = brightness;
      maps.add(layer);
      source.layer = layer;
    }
    if (!old) return;
    // Keep the previous tiles up briefly so a refresh does not flash the base imagery.
    if (layer) setTimeout(() => remove(old), 2500);
    else remove(old);
  }

  return {
    brightness(value) {
      if (!Number.isFinite(value) || value < 0 || value > 1) return;
      brightness = value;
      for (const map of maps) map.brightness = value;
    },
    enable(on) {
      if (on === wanted) return;
      wanted = on;
      apply();
    },
    // The host reports the tile grid in use and a revision that changes with the MACE layers.
    receive(value, version) {
      value = value === "m" || value === "g" ? value : null;
      if (value === scheme && version === revision) return;
      scheme = value;
      revision = version;
      apply();
    },
    tile(data) {
      const id = data.mapTile;
      if (!pending.has(id)) return;
      if (typeof data.image !== "string" || !/^[A-Za-z0-9+/=]+$/.test(data.image) ||
          (data.type !== "webp" && data.type !== "png")) { settle(id, null); return; }
      const image = new Image();
      image.onload = () => settle(id, image);
      image.onerror = () => settle(id, null);
      image.src = "data:image/" + data.type + ";base64," + data.image;
    },
  };
}
