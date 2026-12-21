"use strict";

function terrainControl(C, scene, bridge) {
  const pending = new Map();
  const size = 17;
  let next = 0;
  // Keep depth occlusion even when only the ellipsoid is available.
  scene.globe.depthTestAgainstTerrain = true;
  let enabled = false;
  const flat = () => new Float32Array(size * size);

  function finish(id, heights, missing) {
    const job = pending.get(id);
    if (!job) return;
    pending.delete(id);
    clearTimeout(job.timeout);
    job.resolve(heights);
  }

  function request(x, y, level) {
    if (!enabled || level < 7 || level > 18) return flat();
    if (pending.size >= 6) return undefined;
    const id = ++next;
    return new Promise(resolve => {
      const timeout = setTimeout(() => finish(id, flat(), true), 10000);
      pending.set(id, { resolve, timeout });
      bridge.postMessage([id, x, y, level]);
    });
  }

  // Mark level 18 as terminal so Cesium upsamples the last real mesh
  // instead of replacing it with zero-height children on close approaches.
  class MaceTerrain extends C.CustomHeightmapTerrainProvider {
    getTileDataAvailable(x, y, level) { return level <= 18; }

    requestTileGeometry(x, y, level) {
      const samples = request(x, y, level);
      if (samples === undefined) return undefined;
      return Promise.resolve(samples).then(buffer => new C.HeightmapTerrainData({
        buffer, width: size, height: size, childTileMask: level >= 18 ? 0 : 15,
      }));
    }
  }

  function setEnabled(on) {
    enabled = on;
    for (const id of pending.keys()) finish(id, flat(), false);
    bridge.postMessage("clearTerrain");
    scene.terrainProvider = on
      ? new MaceTerrain({ width: size, height: size, callback: request })
      : new C.EllipsoidTerrainProvider();
  }

  return {
    enable(on) { if (on !== enabled) setEnabled(on); },
    // Start coverage again after the mission resets or its updates stop.
    reset() { if (enabled) setEnabled(true); },
    receive(data) {
      if (!pending.has(data.tile)) return;
      if (Array.isArray(data.heights) && data.heights.length === size * size &&
          data.heights.every(Number.isFinite)) {
        finish(data.tile, Float32Array.from(data.heights), data.missing);
      }
    },
  };
}
