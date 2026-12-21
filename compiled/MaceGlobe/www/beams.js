"use strict";

// Rotate the measured 2D outline around its long axis to give the sweep
// visual depth. Neither the vertical spread nor the inner glow is sensor data.
function beamControl(C, scene) {
  const group = scene.primitives.add(new C.PrimitiveCollection());
  const active = new Map();
  const heights = new Map();
  const location = (lat, lon) => Math.round(lat * 1e6) + "," + Math.round(lon * 1e6);

  function platforms(markers) {
    heights.clear();
    for (const {lat, lon, height} of markers) {
      if (Number.isFinite(height)) heights.set(location(lat, lon), height);
    }
  }
  const M = C.Matrix4;
  const unit = 10000;
  // Keep model vertices away from the ellipsoid origin for Cesium's 2D
  // projection pass. Undo this offset when placing the model in local ENU.
  const unshift = M.fromTranslation(new C.Cartesian3(0, -unit * 2, 0));

  // Sample the currently drawn terrain down the middle and either side of
  // a sweep. Keep the highest rise per unit distance along each lane so a
  // blocked part of the beam cannot reappear immediately behind a ridge.
  const steps = 12;
  const local = new C.Cartesian3(), world = new C.Cartesian3(), geo = new C.Cartographic();
  function terrainCut(item, frame, size, now) {
    const {row, model} = item;
    if (row.sphere) return;
    const uniforms = model.appearance.uniforms;
    const moving = item.cutAngle !== item.angle || item.cutSize !== size;
    if (!moving && now < item.refreshAt) return;
    item.cutAngle = item.angle;
    item.cutSize = size;
    item.refreshAt = now + 250;
    const slopes = [-Infinity, -Infinity, -Infinity];
    const reach = row.length * size;
    for (let i = 1; i <= steps; i++) {
      const distance = reach * i / steps;
      const cut = uniforms.u_cut[i];
      for (let lane = 0; lane < 3; lane++) {
        C.Cartesian3.fromElements((lane - 1) * distance * uniforms.u_spread, distance, 0, local);
        M.multiplyByPoint(frame, local, world);
        C.Cartographic.fromCartesian(world, scene.globe.ellipsoid, geo);
        const rise = (scene.globe.getHeight(geo) ?? 0) - geo.height;
        slopes[lane] = Math.max(slopes[lane], rise / distance);
        cut[["x", "y", "z"][lane]] = slopes[lane] * distance / size;
      }
    }
  }

  function shell(row) {
    const positions = [], indices = [], colors = [], samples = [];
    const [r, g, b, a] = row.ink;
    const sides = row.sphere ? 48 : 20;
    const sections = row.sphere ? 32 : row.widths.length - 1;
    // Three nested transparent surfaces give the center a brighter core.
    for (const fraction of [1, 0.64, 0.28]) {
      const base = positions.length / 3;
      for (let i = 0; i <= sections; i++) {
        const t = i / sections;
        const axis = row.sphere ? -Math.cos(t * Math.PI) * fraction : t;
        const radius = unit * fraction * (row.sphere ? Math.sin(t * Math.PI) * row.length : row.widths[i]);
        const glow = (1 - fraction) * 0.48;
        for (let j = 0; j < sides; j++) {
          const theta = 2 * Math.PI * j / sides;
          positions.push(radius * Math.cos(theta), unit * (2 + axis * row.length), radius * Math.sin(theta));
          samples.push(t * steps, radius * Math.cos(theta) / unit,
            radius * Math.sin(theta) / unit, axis * row.length);
          colors.push(r + (255 - r) * glow, g + (255 - g) * glow, b + (255 - b) * glow,
            a * (row.sphere ? 0.32 : 0.49 - 0.25 * t));
          if (!i) continue;
          const p = base + i * sides + j, q = base + i * sides + (j + 1) % sides;
          indices.push(p - sides, p, q, p - sides, q, q - sides);
        }
      }
    }
    const geometry = new C.Geometry({
      attributes: {
        position: new C.GeometryAttribute({componentDatatype: C.ComponentDatatype.DOUBLE,
          componentsPerAttribute: 3, values: new Float64Array(positions)}),
        section: new C.GeometryAttribute({componentDatatype: C.ComponentDatatype.FLOAT,
          componentsPerAttribute: 4, values: new Float32Array(samples)}),
        color: new C.GeometryAttribute({componentDatatype: C.ComponentDatatype.UNSIGNED_BYTE,
          componentsPerAttribute: 4, normalize: true, values: new Uint8Array(colors)}),
      },
      indices: new Uint16Array(indices), primitiveType: C.PrimitiveType.TRIANGLES,
      boundingSphere: C.BoundingSphere.fromVertices(positions),
    });
    return group.add(new C.Primitive({
      geometryInstances: new C.GeometryInstance({geometry}),
      appearance: new C.PerInstanceColorAppearance({flat: true, translucent: true,
        vertexShaderSource: `
          in vec3 position3DHigh;
          in vec3 position3DLow;
          in vec4 color;
          in vec4 section;
          in float batchId;
          uniform vec3 u_cut[${steps + 1}];
          uniform float u_spread;
          out vec4 v_color;
          out float v_clearance;
          void main() {
            v_color = color;
            v_clearance = 1.0;
            if (u_spread > 0.0) {
              int i = int(section.x);
              vec3 h = mix(u_cut[i], u_cut[min(i+1, ${steps})], fract(section.x));
              float lane = clamp(section.y / max(0.000001, section.w * u_spread), -1.0, 1.0);
              v_clearance = section.z - mix(h.y, lane < 0.0 ? h.x : h.z, abs(lane));
            }
            gl_Position = czm_modelViewProjectionRelativeToEye * czm_computePosition();
          }`,
        fragmentShaderSource: `in vec4 v_color;
          in float v_clearance;
          uniform float fade;
          void main() {
            if (v_clearance < 0.0) discard;
            out_FragColor = czm_gammaCorrect(vec4(v_color.rgb, v_color.a * fade));
          }`}),
      allowPicking: false, asynchronous: false, compressVertices: false,
    }));
  }

  function receive(rows) {
    const seen = new Set();
    const now = performance.now();
    for (const row of rows.slice(0, 128)) {
      if (typeof row.id !== "string" || !Array.isArray(row.widths) || row.widths.length !== (row.sphere ? 0 : 25) ||
          !row.widths.every(w => Number.isFinite(w) && w >= 0 && w <= 0.5) ||
          !Array.isArray(row.ink) || row.ink.length !== 4 || !row.ink.every(Number.isFinite) ||
          ![row.lat, row.lon, row.angle, row.length, row.size, row.opacity].every(Number.isFinite) ||
          Math.abs(row.lat) > 90 || Math.abs(row.lon) > 180 || row.size <= 0 || row.opacity <= 0 || row.length <= 0 || row.length > 0.5) continue;
      const signature = JSON.stringify([row.sphere, row.length, row.widths, row.ink]);
      let item = active.get(row.id);
      if (item?.signature !== signature) {
        if (item) group.remove(item.model);
        item = {signature, model: shell(row), angle: row.angle};
        const spread = row.sphere ? 0 : Math.max(0.001, ...row.widths.map((w, i) =>
          i ? w * (row.widths.length - 1) / (i * row.length) : 0));
        item.model.appearance.uniforms = {
          fade: row.opacity, u_spread: spread,
          u_cut: Array.from({length: steps + 1}, () => new C.Cartesian3()),
        };
        active.set(row.id, item);
      }
      item.model.appearance.uniforms.fade = row.opacity;
      if (item.row?.lat !== row.lat || item.row?.lon !== row.lon) item.refreshAt = 0;
      item.row = row;
      item.start = now;
      item.from = item.angle;
      item.delta = C.Math.negativePiToPi(C.Math.toRadians(row.angle - item.angle));
      item.location = location(row.lat, row.lon);
      item.at = C.Cartographic.fromDegrees(row.lon, row.lat);
      seen.add(row.id);
    }
    for (const [id, item] of active) {
      if (seen.has(id)) continue;
      group.remove(item.model);
      active.delete(id);
    }
  }

  scene.preUpdate.addEventListener(() => {
    group.show = scene.mode === C.SceneMode.SCENE3D;
    if (!group.show || !active.size) return;
    const now = performance.now();
    for (const item of active.values()) {
      const {row, at, model} = item;
      const ground = scene.globe.getHeight(at) ?? 0;
      const height = heights.get(item.location) ?? row.height ?? ground;
      const origin = C.Cartesian3.fromDegrees(row.lon, row.lat, Math.max(ground, height) + 1);
      const size = row.meters ? row.size :
        row.size * scene.camera.getPixelSize(new C.BoundingSphere(origin, 1), scene.drawingBufferWidth, scene.drawingBufferHeight);
      model.show = Number.isFinite(size) && size > 0 && size <= 4e7;
      if (!model.show) continue;
      // Interpolate the shortest arc, stopping at the latest host angle.
      const t = Math.min(1, (now - item.start) / 50);
      item.angle = item.from + C.Math.toDegrees(item.delta) * t;
      const frame = C.Transforms.eastNorthUpToFixedFrame(origin);
      const rotation = C.Matrix3.fromRotationZ(-C.Math.toRadians(item.angle));
      M.multiplyByMatrix3(frame, rotation, frame);
      terrainCut(item, frame, size, now);
      M.multiplyByUniformScale(frame, size / unit, frame);
      M.multiplyTransformation(frame, unshift, model.modelMatrix);
    }
  });
  return {receive, platforms};
}
