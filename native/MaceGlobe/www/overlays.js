"use strict";

// Use terrain depth for symbols as well as geometry. Recheck elevated
// anchors after terrain tiles refine so a ground platform cannot sink.
function anchorSymbols(C, scene, ...collections) {
  const point = new C.Cartographic();
  let refresh = 0;
  scene.preUpdate.addEventListener(() => {
    const now = performance.now();
    if (now < refresh || scene.mode !== C.SceneMode.SCENE3D) return;
    refresh = now + 500;
    for (const collection of collections) {
      if (!collection.show) continue;
      for (let i = 0; i < collection.length; i++) {
        const symbol = collection.get(i);
        if (!symbol.position || symbol.heightReference === C.HeightReference.CLAMP_TO_GROUND) continue;
        if (!C.Cartographic.fromCartesian(symbol.position, scene.globe.ellipsoid, point)) continue;
        const ground = scene.globe.getHeight(point);
        if (ground !== undefined) symbol.heightReference = point.height <= ground + 1
          ? C.HeightReference.CLAMP_TO_TERRAIN : C.HeightReference.NONE;
      }
    }
  });
}

// Draws the overlays the host reads from the MACE 2D map: icons, text, lines,
// polygons and circles, with MACE's own sizes, colors and layer visibility.
function overlayControl(C, scene, changed) {
  const billboards = scene.primitives.add(new C.BillboardCollection({scene}));
  const labels = scene.primitives.add(new C.LabelCollection({scene}));
  anchorSymbols(C, scene, billboards, labels);
  const lines = scene.primitives.add(new C.PolylineCollection());
  const fills = scene.primitives.add(new C.PrimitiveCollection());
  const images = new Map();
  const items = new Map();
  const colors = new Map();
  let active = false;
  let moves = [];

  function color(css, fallback) {
    if (typeof css !== "string" || !/^#[0-9a-f]{8}$/.test(css)) return fallback;
    let value = colors.get(css);
    if (!value) colors.set(css, value = C.Color.fromCssColorString(css));
    return value;
  }
  const ok = (lat, lon) => Number.isFinite(lat) && Number.isFinite(lon) && Math.abs(lat) <= 90 && Math.abs(lon) <= 180;

  function path(pts) {
    const out = [];
    if (!Array.isArray(pts) || pts.length % 3 !== 0) return out;
    for (let i = 0; i < pts.length; i += 3) {
      if (!ok(pts[i], pts[i+1])) return [];
      out.push(C.Cartesian3.fromDegrees(pts[i+1], pts[i], pts[i+2] ?? 0));
    }
    return out;
  }
  // Fill missing values by along-track distance from the nearest known ones.
  // Without extend, values before the first and after the last known stay missing.
  function interpolate(nodes, key, extend = true) {
    let left = nodes.findIndex(n => Number.isFinite(n[key]));
    if (left < 0) return;
    if (extend) for (let i = 0; i < left; i++) nodes[i][key] = nodes[left][key];
    for (let i = left + 1; i < nodes.length; i++) {
      if (!Number.isFinite(nodes[i][key])) continue;
      const span = nodes[i].distance - nodes[left].distance;
      for (let j = left + 1; j < i; j++) {
        const t = span ? (nodes[j].distance - nodes[left].distance) / span : 0;
        nodes[j][key] = C.Math.lerp(nodes[left][key], nodes[i][key], t);
      }
      left = i;
    }
    if (extend) for (let i = left + 1; i < nodes.length; i++) nodes[i][key] = nodes[left][key];
  }
  // Route legs hold MACE's intended height above ground. Apply it to the
  // loaded terrain at short spacing so a leg cannot cut through a ridge.
  const clearance = 2, followSpacing = 150, followSamples = 2000, followProbes = 40000;
  // Legs at or above 1,000 ft AGL (MSL over water) are drawn straight at the planned heights.
  const straightAgl = 304.8;
  // A straight 3D segment dips below the curved surface by about length^2 / 8R.
  const chordStep = 1000, chordSag = chordStep * chordStep / (8 * 6356752);
  const surfacePoint = new C.Cartographic();
  function following(agl, count) {
    return Array.isArray(agl) && agl.length === count &&
      !(scene.terrainProvider instanceof C.EllipsoidTerrainProvider);
  }
  // A 2D route can contain extra vertices between altitude-bearing waypoints.
  // Interpolate by along-track distance rather than dropping these to zero.
  function route(pts, agl, lift = 0) {
    if (!Array.isArray(pts) || pts.length < 6 || pts.length % 3) return [];
    if (!pts.some((v, i) => i % 3 === 2 && Number.isFinite(v))) return path(pts);
    const follow = following(agl, pts.length / 3);
    const nodes = [];
    let distance = 0;
    for (let i = 0; i < pts.length; i += 3) {
      if (!ok(pts[i], pts[i+1])) return [];
      const point = C.Cartographic.fromDegrees(pts[i+1], pts[i]);
      const prev = nodes.at(-1);
      const leg = prev && !C.Cartographic.equals(prev.point, point)
        ? new C.EllipsoidGeodesic(prev.point, point) : null;
      distance += leg?.surfaceDistance ?? 0;
      const a = follow ? agl[i/3] : undefined;
      // Keep the AGL MACE supplied apart from the interpolated one for the straight-leg test.
      nodes.push({point, leg, distance, z: pts[i+2], a, known: a});
    }
    interpolate(nodes, "z");
    // Ends without a known AGL, such as the leg from the platform, keep the MSL profile.
    if (follow) interpolate(nodes, "a", false);
    const positions = [];
    if (!follow) {
      // Short segments keep long flight legs above the curved ellipsoid.
      for (const [i, node] of nodes.entries()) {
        const steps = Math.min(128, Math.ceil((node.leg?.surfaceDistance ?? 0) / 5000));
        for (let j = 1; j < steps; j++) {
          const p = node.leg.interpolateUsingFraction(j / steps);
          positions.push(C.Cartesian3.fromRadians(p.longitude, p.latitude,
            C.Math.lerp(nodes[i-1].z, node.z, j / steps)));
        }
        positions.push(C.Cartesian3.fromRadians(node.point.longitude, node.point.latitude, node.z));
      }
      return positions;
    }
    function sample(point, z, a) {
      surfacePoint.longitude = point.longitude;
      surfacePoint.latitude = point.latitude;
      surfacePoint.height = 0;
      const surface = scene.globe.getHeight(surfacePoint);
      // Until terrain loads here, keep the MSL profile.
      const height = surface === undefined ? z
        : Number.isFinite(a) ? surface + Math.max(a, clearance) + lift
        : Math.max(z, surface + clearance + lift);
      return {point, z, a, surface, height};
    }
    function lerpAgl(a0, a1, t) {
      return Number.isFinite(a0) && Number.isFinite(a1) ? C.Math.lerp(a0, a1, t) : NaN;
    }
    // One sampling and one refinement budget per line, shared by all legs.
    const spacing = Math.max(followSpacing, distance / followSamples);
    let samples = followSamples, refinements = followSamples, probes = followProbes;
    // Probe loaded terrain about every 10 m along a chord. Split at the probe that
    // rises furthest into the clearance, then check both halves the same way.
    function refine(leg, from, to, f0, f1, depth) {
      if (depth >= 8 || refinements <= 0) return;
      // Ceiling keeps probes no more than 10 m apart; the line-wide probe budget bounds the cost.
      const count = Math.max(1, Math.ceil(leg.surfaceDistance * (f1 - f0) / 10) - 1);
      let worst, worstGap = 0;
      for (let k = 1; k <= count && probes > 0; k++, probes--) {
        const u = k / (count + 1);
        const probe = sample(leg.interpolateUsingFraction(C.Math.lerp(f0, f1, u)),
          C.Math.lerp(from.z, to.z, u), lerpAgl(from.a, to.a, u));
        if (probe.surface === undefined) continue;
        const gap = probe.surface + clearance + lift - C.Math.lerp(from.height, to.height, u);
        if (gap > worstGap) { worstGap = gap; worst = {probe, u}; }
      }
      if (!worst) return;
      refinements--;
      const t = C.Math.lerp(f0, f1, worst.u);
      refine(leg, from, worst.probe, f0, t, depth + 1);
      positions.push(C.Cartesian3.fromRadians(worst.probe.point.longitude, worst.probe.point.latitude, worst.probe.height));
      refine(leg, worst.probe, to, t, f1, depth + 1);
    }
    // A waypoint without a known AGL uses its height above the loaded surface,
    // which over water is its MSL altitude.
    function high(node, s) {
      return Number.isFinite(node.known) ? node.known >= straightAgl
        : s.surface !== undefined && node.z - s.surface >= straightAgl;
    }
    const ends = nodes.map(node => sample(node.point, node.z, node.a));
    const tall = nodes.map((node, i) => high(node, ends[i]));
    const straight = nodes.map((node, i) => Boolean(node.leg) && tall[i-1] && tall[i]);
    // Only the ends of a straight leg take the planned altitude.
    for (const [i, end] of ends.entries()) {
      if (straight[i] || straight[i+1]) end.height = nodes[i].z;
    }
    let previous;
    for (const [i, node] of nodes.entries()) {
      const end = ends[i];
      if (straight[i]) {
        // Both ends are high: draw a straight climb or descent between the planned
        // altitudes. Where loaded terrain rises into it, the profile becomes the
        // tightest set of straight climbs and descents that clears every probe.
        const leg = node.leg, length = leg.surfaceDistance;
        const wanted = Math.ceil(length / 10) - 1;
        const count = Math.max(0, Math.min(wanted, Math.max(probes, Math.ceil(length / followSpacing) - 1)));
        probes = Math.max(0, probes - count);
        const hull = [{x: 0, y: nodes[i-1].z}];
        const push = (x, y) => {
          // Upper hull: drop points that sit on or below the line to the new one.
          while (hull.length > 1) {
            const [a, b] = [hull.at(-2), hull.at(-1)];
            if ((b.x - a.x) * (y - a.y) - (b.y - a.y) * (x - a.x) < 0) break;
            hull.pop();
          }
          hull.push({x, y});
        };
        for (let k = 1; k <= count; k++) {
          const f = k / (count + 1);
          const p = leg.interpolateUsingFraction(f);
          surfacePoint.longitude = p.longitude;
          surfacePoint.latitude = p.latitude;
          surfacePoint.height = 0;
          const surface = scene.globe.getHeight(surfacePoint);
          const chord = C.Math.lerp(nodes[i-1].z, node.z, f);
          const need = surface === undefined ? undefined : surface + clearance + lift + chordSag;
          // Points below the straight chord can never lift the profile.
          if (need !== undefined && need > chord) push(f * length, need);
        }
        push(length, node.z);
        // Segments of at most 1 km sag no more than chordSag below the profile.
        for (let h = 1; h < hull.length; h++) {
          const a = hull[h-1], b = hull[h];
          const steps = Math.max(1, Math.ceil((b.x - a.x) / chordStep));
          for (let j = 1; j <= steps; j++) {
            if (h === hull.length - 1 && j === steps) break;
            const x = C.Math.lerp(a.x, b.x, j / steps);
            const p = leg.interpolateUsingFraction(x / length);
            positions.push(C.Cartesian3.fromRadians(p.longitude, p.latitude, C.Math.lerp(a.y, b.y, j / steps)));
          }
        }
      } else if (node.leg) {
        const start = nodes[i-1];
        const steps = Math.max(1, Math.min(samples + 1, Math.ceil(node.leg.surfaceDistance / spacing)));
        samples -= steps - 1;
        let from = previous, f0 = 0;
        for (let j = 1; j <= steps; j++) {
          const f = j / steps;
          const to = j === steps ? end : sample(node.leg.interpolateUsingFraction(f),
            C.Math.lerp(start.z, node.z, f), lerpAgl(start.a, node.a, f));
          refine(node.leg, from, to, f0, f, 0);
          if (j < steps) positions.push(C.Cartesian3.fromRadians(to.point.longitude, to.point.latitude, to.height));
          from = to;
          f0 = f;
        }
      }
      positions.push(C.Cartesian3.fromRadians(end.point.longitude, end.point.latitude, end.height));
      previous = end;
    }
    return positions;
  }

  // Terrain refines after a route is drawn. Redraw terrain-following legs once
  // the tile queue settles or the terrain source changes.
  const followers = new Set();
  let followTimer;
  function refollow() {
    if (!followers.size) return;
    clearTimeout(followTimer);
    followTimer = setTimeout(() => {
      for (const item of followers) {
        try { draw.l(item.source, item); } catch { followers.delete(item); }
      }
      scene.requestRender();
    }, 300);
  }
  scene.globe.tileLoadProgressEvent.addEventListener(queued => { if (queued === 0) refollow(); });
  scene.globe.terrainProviderChanged.addEventListener(refollow);
  function ring(lat, lon, meters, height, start = 0, sweep = 360) {
    const out = [];
    const d = meters / 6371008.8, la = C.Math.toRadians(lat), lo = C.Math.toRadians(lon);
    for (let i = 0; i <= 72; i++) {
      const b = C.Math.toRadians(start + sweep*i/72);
      const la2 = Math.asin(Math.sin(la) * Math.cos(d) + Math.cos(la) * Math.sin(d) * Math.cos(b));
      const lo2 = lo + Math.atan2(Math.sin(b) * Math.sin(d) * Math.cos(la), Math.cos(d) - Math.sin(la) * Math.sin(la2));
      out.push(C.Cartesian3.fromRadians(lo2, la2, height ?? 0));
    }
    return out;
  }

  function place(target, p) {
    const lifted = Number.isFinite(p[2]);
    target.position = C.Cartesian3.fromDegrees(p[1], p[0], lifted ? p[2] : 0);
    target.heightReference = lifted ? C.HeightReference.NONE : C.HeightReference.CLAMP_TO_GROUND;
  }
  const offset = s => new C.Cartesian2(Number(s.x) || 0, Number(s.y) || 0);

  function draped(s) {
    return s.t === "c" ? !Number.isFinite(s.p[2])
      : !s.pts.some((v, i) => i % 3 === 2 && Number.isFinite(v));
  }

  const animated = new Set();

  function showFrame(item, key) {
    if (item.key === key) return;
    item.url = images.get(key);
    item.billboard.setImage(key, item.url);
    item.key = key;
  }

  // Use one monotonic clock across position updates. Only swap the texture,
  // keeping the same pick target, heading, dimensions and altitude.
  function animate(item, seconds) {
    const index = Math.floor(seconds / item.period) % item.frames.length;
    showFrame(item, item.frames[index] ?? item.frames[0]);
  }

  scene.preUpdate.addEventListener(() => {
    if (!animated.size) return;
    const seconds = performance.now() / 1000;
    for (const item of animated) animate(item, seconds);
  });

  // One transparent imagery layer for all current spokes. The terrain mesh
  // carries the pixels, so no independent line can intersect the hillside.
  let connectionLayer;
  let connectionsChanged = false;
  function refreshConnections() {
    if (!connectionsChanged) return;
    connectionsChanged = false;
    if (connectionLayer) scene.imageryLayers.remove(connectionLayer, true);
    connectionLayer = undefined;
    const segments = [];
    for (const {connection: s} of items.values()) {
      if (!s) continue;
      for (let i = 2; i < s.pts.length; i += 2) {
        const x = s.pts[i-2], y = s.pts[i-1];
        const dx = C.Math.negativePiToPi(C.Math.toRadians(s.pts[i] - x));
        segments.push({x, y, end: x + C.Math.toDegrees(dx), lat: s.pts[i+1],
          ink: s.c, width: C.Math.clamp(Number(s.w) || 2, 2, 20)});
      }
    }
    if (!segments.length) return;
    const tilingScheme = new C.GeographicTilingScheme();
    const size = 256;
    connectionLayer = scene.imageryLayers.addImageryProvider({
      tilingScheme, rectangle: tilingScheme.rectangle,
      tileWidth: size, tileHeight: size, minimumLevel: 0, maximumLevel: 18,
      hasAlphaChannel: true, errorEvent: new C.Event(),
      getTileCredits: () => undefined, pickFeatures: () => undefined,
      requestImage(x, y, level) {
        const rect = tilingScheme.tileXYToRectangle(x, y, level);
        const west = C.Math.toDegrees(rect.west), north = C.Math.toDegrees(rect.north);
        const scale = size / C.Math.toDegrees(rect.width);
        const canvas = document.createElement("canvas");
        canvas.width = canvas.height = size;
        const ctx = canvas.getContext("2d");
        ctx.lineCap = "round";
        for (const s of segments) {
          // Draw the nearest wrapped copy and clip at the tile edges.
          const shift = 360 * Math.round((west + size / (2*scale) - (s.x+s.end)/2) / 360);
          const ax = (s.x + shift - west)*scale, bx = (s.end + shift - west)*scale;
          const ay = (north - s.y)*scale, by = (north - s.lat)*scale;
          if (Math.max(ax,bx) < -s.width || Math.min(ax,bx) > size+s.width ||
              Math.max(ay,by) < -s.width || Math.min(ay,by) > size+s.width) continue;
          ctx.strokeStyle = s.ink;
          ctx.lineWidth = s.width;
          ctx.beginPath();
          ctx.moveTo(ax, ay);
          ctx.lineTo(bx, by);
          ctx.stroke();
        }
        return Promise.resolve(canvas);
      },
    });
  }

  const V = C.Cartesian3, M = C.Matrix4;
  const handlePink = "#d42a89";
  const handleSize = 13;
  const resizable = item => item.data?.role === "HandleRadius" || item.data?.role === "HandleRacetrack";
  const corners = [[-1,-1,-1],[1,-1,-1],[1,1,-1],[-1,1,-1],
    [-1,-1,1],[1,-1,1],[1,1,1],[-1,1,1],[0,0,1.6]];
  const cube = [0,1,2,3,0,4,5,1,5,6,2,6,7,3,7,4];
  const pyramid = [0,1,2,3,0,8,1,8,2,8,3];
  const circle = Array.from({length:33}, (_,i) =>
    new V(Math.cos(i*Math.PI/16), Math.sin(i*Math.PI/16), 0));

  // Preserve MACE's geographic anchors and its small screen-space offsets.
  scene.preUpdate.addEventListener(() => {
    for (const item of items.values()) {
      if (!item.wire) continue;
      const show = scene.mode === C.SceneMode.SCENE3D;
      item.billboard.show = !show;
      item.wire.show = show;
      if (!show) continue;
      const at = item.preview ?? item.billboard.position;
      const camera = scene.camera;
      const m = camera.getPixelSize(new C.BoundingSphere(at, 0),
        scene.drawingBufferWidth, scene.drawingBufferHeight) *
        scene.drawingBufferWidth / Math.max(1, scene.canvas.clientWidth);
      if (!(m > 0 && Number.isFinite(m))) { item.wire.show = false; continue; }
      const d = item.billboard.pixelOffset;
      const origin = V.add(at, V.multiplyByScalar(camera.rightWC, d.x*m, new V()), new V());
      V.add(origin, V.multiplyByScalar(camera.upWC, -d.y*m, new V()), origin);
      item.pickCenter = origin;
      const frame = C.Transforms.eastNorthUpToFixedFrame(origin);
      M.multiplyByUniformScale(frame, m*handleSize*0.39, frame);
      const vertices = item.data.round ? circle : (item.click ? pyramid : cube).map(i => new V(...corners[i]));
      item.wire.positions = vertices.map(v => M.multiplyByPoint(frame, v, new V()));
    }
  });

  let pendingPreview;
  function clearPreview() {
    pendingPreview = undefined;
    for (const item of items.values()) {
      if (item.preview && item.line) item.line.positions = item.original;
      if (item.preview && item.wire) item.billboard.position = item.anchor;
      item.preview = undefined;
    }
    scene.requestRender();
  }

  // Preview the host samples in a local tangent plane. The input handler
  // sends live resize updates separately. MACE supplies the final path.
  function previewLoiter(target, destination) {
    clearPreview();
    if (!destination) return;
    const selected = items.get(target.key);
    if (!selected || selected.move !== target.token) return;
    const group = [...items.values()].filter(i => i.data?.orbit === selected.data.orbit);
    const handle = role => group.find(i => i.data.role === role)?.anchor;
    const center = handle("HandleCenter") ?? handle("HandleShape");
    if (!center) return;
    const frame = C.Transforms.eastNorthUpToFixedFrame(center);
    const inverse = M.inverseTransformation(frame, new M());
    const local = p => M.multiplyByPoint(inverse, p, new V());
    const world = p => {
      const geo = C.Cartographic.fromCartesian(M.multiplyByPoint(frame, p, new V()));
      return V.fromRadians(geo.longitude, geo.latitude, selected.data.p[2]);
    };
    const end = V.fromDegrees(destination[1], destination[0], selected.data.p[2]);
    const delta = local(end);
    const track = handle("HandleRacetrack");
    const axis = track && local(track);
    const length = axis ? Math.hypot(axis.x, axis.y) : 0;
    const radius = selected.data.radius;
    const moving = selected.data.role === "HandleCenter";
    const extending = selected.data.role === "HandleRacetrack";
    const distance = Math.hypot(delta.x, delta.y);
    const size = moving ? radius : distance;
    if (!(radius > 0 && Number.isFinite(size))) return;
    function transform(point) {
      const p = local(point);
      if (moving) return world(V.add(p, delta, p));
      if (length > 1) {
        const t = C.Math.clamp((p.x*axis.x + p.y*axis.y)/(length*length), 0, 1);
        if (extending) {
          const angle = Math.atan2(delta.y, delta.x) - Math.atan2(axis.y, axis.x);
          const x = p.x - axis.x*t, y = p.y - axis.y*t;
          p.x = delta.x*t + x*Math.cos(angle) - y*Math.sin(angle);
          p.y = delta.y*t + x*Math.sin(angle) + y*Math.cos(angle);
        } else {
          p.x += (p.x - axis.x*t)*(size/radius - 1);
          p.y += (p.y - axis.y*t)*(size/radius - 1);
        }
      } else if (!extending) {
        p.x *= size/radius;
        p.y *= size/radius;
      }
      return world(p);
    }
    for (const item of group) {
      if (item.wire) {
        item.preview = item === selected ? end : transform(item.anchor);
        if (scene.mode !== C.SceneMode.SCENE3D) item.billboard.position = item.preview;
      }
      if (!item.line) continue;
      item.preview = true;
      if (extending && length <= 1) {
        // The second endpoint starts at the center of a circular orbit.
        const angle = Math.atan2(delta.y, delta.x);
        item.line.positions = Array.from({length:67}, (_,i) => {
          const far = i < 33 || i === 66;
          const a = angle - Math.PI/2 + (i % 33)*Math.PI/32 + (far ? 0 : Math.PI);
          return world(new V((far ? delta.x : 0) + radius*Math.cos(a),
            (far ? delta.y : 0) + radius*Math.sin(a), 0));
        });
      } else item.line.positions = item.original.map(transform);
    }
    scene.requestRender();
    pendingPreview = {target, destination};
    return (extending ? "Leg " : "Radius ") + (size/1852).toFixed(2) + " NM";
  }

  const draw = {
    handle(s, item) {
      if (!Array.isArray(s.p) || !ok(s.p[0], s.p[1])) return false;
      const icon = document.createElement("canvas");
      icon.width = icon.height = 36;
      const ctx = icon.getContext("2d");
      if (s.click) {
        ctx.moveTo(18, 4);
        ctx.lineTo(33, 31);
        ctx.lineTo(3, 31);
        ctx.closePath();
      } else if (s.round) ctx.arc(18, 18, 13, 0, 2 * Math.PI);
      else ctx.rect(5, 5, 26, 26);
      ctx.fillStyle = "#300030aa";
      ctx.fill();
      ctx.strokeStyle = handlePink;
      ctx.lineWidth = 4;
      ctx.stroke();
      const b = item.billboard ??= billboards.add({});
      place(b, s.p);
      b.pixelOffset = offset(s);
      b.width = b.height = handleSize;
      b.image = item.url = icon.toDataURL();
      item.data = s;
      item.anchor = V.clone(b.position);
      item.preview = undefined;
      if (s.orbit >= 0 && Number.isFinite(s.p[2])) {
        item.wire ??= lines.add({positions:[], show:false, width:2,
          material:C.Material.fromType("Color", {color:C.Color.fromCssColorString(handlePink)})});
      } else if (item.wire) {
        lines.remove(item.wire);
        item.wire = undefined;
        b.show = true;
      }
      item.move = s.move;
      item.click = s.click;
      return true;
    },
    aggregate(s, item) {
      if (!color(s.c) || !Array.isArray(s.pts) || s.pts.length < 4 || s.pts.length % 2) return false;
      for (let i = 0; i < s.pts.length; i += 2)
        if (!ok(s.pts[i + 1], s.pts[i])) return false;
      item.connection = s;
      connectionsChanged = true;
      return true;
    },
    r(s, item) {
      const url = images.get(s.k);
      if (!url || !Array.isArray(s.bounds) || !s.bounds.every(Number.isFinite)) return false;
      const rectangle = C.Rectangle.fromDegrees(...s.bounds);
      const provider = new C.SingleTileImageryProvider({url, rectangle, tileWidth:s.w, tileHeight:s.h});
      const layer = scene.imageryLayers.addImageryProvider(provider);
      layer.alpha = s.o;
      if (item.raster) scene.imageryLayers.remove(item.raster, true);
      item.raster = layer;
      return true;
    },
    i(s, item) {
      const url = images.get(s.k);
      if (!url || !Array.isArray(s.p) || !ok(s.p[0], s.p[1])) return false;
      const b = item.billboard ??= billboards.add({});
      place(b, s.p);
      b.id = s.platform;
      item.move = s.move;
      if (Array.isArray(s.frames) && s.frames.length > 1 && s.frames.length <= 201 &&
          s.frames[0] === s.k && s.frames.every(key => images.has(key)) &&
          Number.isFinite(s.period) && s.period > 0) {
        item.frames = s.frames;
        item.period = s.period;
        animate(item, performance.now() / 1000);
        animated.add(item);
      } else {
        animated.delete(item);
        item.frames = undefined;
        showFrame(item, s.k);
      }
      b.width = C.Math.clamp(Number(s.w) || 24, 2, 512);
      b.height = C.Math.clamp(Number(s.h) || 24, 2, 512);
      // MACE turns icons clockwise from north in degrees.
      b.alignedAxis = s.r ? C.Cartesian3.UNIT_Z : C.Cartesian3.ZERO;
      b.rotation = s.r ? -C.Math.toRadians(s.r) : 0;
      b.color = C.Color.WHITE.withAlpha(Number.isFinite(s.o) ? s.o : 1);
      b.pixelOffset = offset(s);
      return true;
    },
    t(s, item) {
      if (typeof s.s !== "string" || !Array.isArray(s.p) || !ok(s.p[0], s.p[1])) return false;
      const l = item.label ??= labels.add({});
      place(l, s.p);
      // Cesium groups CRLF as one glyph but indexes line breaks by UTF-16 offset.
      l.text = s.s.replace(/\r\n?/g, "\n");
      const readout = Boolean(s.b);
      const size = C.Math.clamp(Number(s.z) || 12, 6, 72);
      const weight = s.bold && !readout ? "700 " : "400 ";
      l.font = weight + size + (readout ? 'px "Segoe UI", sans-serif' : "px sans-serif");
      const ink = color(s.c, C.Color.WHITE);
      // Keep the bright, opaque fill without thickening the glyphs.
      const bright = readout && ink.alpha > 0;
      const peak = Math.max(ink.red, ink.green, ink.blue);
      const gain = bright && peak > 0 ? Math.min(1.5, 1 / peak) : 1;
      l.fillColor = bright
        ? new C.Color(ink.red * gain, ink.green * gain, ink.blue * gain, 1)
        : ink;
      l.backgroundPadding = readout ? new C.Cartesian2(1, 1) : new C.Cartesian2(7, 5);
      const outline = bright ? undefined : color(s.oc);
      l.style = outline ? C.LabelStyle.FILL_AND_OUTLINE : C.LabelStyle.FILL;
      if (outline) {
        l.outlineColor = outline;
        l.outlineWidth = Number(s.ow) || 1;
      }
      const back = color(s.b);
      l.showBackground = Boolean(back);
      if (back) l.backgroundColor = back;
      // MACE anchors text by its baseline, top left, center or bottom.
      l.verticalOrigin = [C.VerticalOrigin.BASELINE, C.VerticalOrigin.TOP, C.VerticalOrigin.CENTER, C.VerticalOrigin.BOTTOM][s.a] ?? C.VerticalOrigin.BASELINE;
      l.horizontalOrigin = s.a === 1 ? C.HorizontalOrigin.LEFT
        : [C.HorizontalOrigin.LEFT, C.HorizontalOrigin.CENTER, C.HorizontalOrigin.RIGHT][s.al] ?? C.HorizontalOrigin.LEFT;
      l.pixelOffset = offset(s);
      return true;
    },
    dot(s, item) {
      const position = path(s.pts)[0];
      if (!position) return false;
      if (item.dot) labels.remove(item.dot);
      item.dot = labels.add({position, text: "\u25cf", font: C.Math.clamp(s.size || 6, 2, 64) + "px Segoe UI",
        horizontalOrigin: C.HorizontalOrigin.CENTER, verticalOrigin: C.VerticalOrigin.CENTER,
        heightReference: draped(s) ? C.HeightReference.CLAMP_TO_TERRAIN : C.HeightReference.NONE,
        fillColor: color(s.f) || color(s.c) || C.Color.WHITE});
      return true;
    },
    l(s, item) {
      const points = s.evaluation ? s.pts.map((v,i) => i%3 === 2 && Number.isFinite(v) ? v+1 : v) : s.pts;
      const agl = Array.isArray(s.agl) && Array.isArray(s.pts) && s.agl.length * 3 === s.pts.length &&
        s.agl.every(v => v === null || Number.isFinite(v)) ? s.agl : undefined;
      const positions = route(points, agl, s.evaluation ? 1 : 0);
      item.source = s;
      if (agl && !draped(s)) followers.add(item); else followers.delete(item);
      item.data = s.orbit >= 0 ? s : undefined;
      item.original = item.data ? positions : undefined;
      item.preview = undefined;
      return outline(s, item, positions);
    },
    p(s, item) {
      const positions = path(s.pts);
      fill(s, item, positions);
      return outline(s, item, positions) || Boolean(item.fill);
    },
    c(s, item) {
      if (!Array.isArray(s.p) || !ok(s.p[0], s.p[1]) || !(s.m > 0)) return false;
      const positions = ring(s.p[0], s.p[1], s.m, s.p[2], s.start, s.sweep);
      if (Number.isFinite(s.sweep)) {
        if (s.inner > 0) positions.push(...ring(s.p[0], s.p[1], s.inner, 0, s.start, s.sweep).reverse());
        else if (Math.abs(s.sweep) < 360) positions.push(C.Cartesian3.fromDegrees(s.p[1], s.p[0]));
        positions.push(positions[0]);
      }
      fill(s, item, positions);
      return outline(s, item, positions) || Boolean(item.fill);
    },
  };

  // Approximate MACE pixel intervals with Cesium's 16-bit repeating mask.
  const patterns = {
    Dash:     {dashLength: 12, dashPattern: 0x07ff},
    Dot:      {dashLength:  4, dashPattern: 0x00ff},
    DashDot:  {dashLength: 18, dashPattern: 0x187f},
    LongDash: {dashLength: 24, dashPattern: 0x07ff},
  };

  // Orbit lines keep the MACE color and width and gain a soft glow of the opposite lightness,
  // so dark strokes read over oceans and the night side and light ones over bright imagery.
  // The glow fades from the stroke edge to nothing, so the line does not look heavier.
  const glowWidth = 4;
  const haloLight = new C.Color(1, 1, 1, .7), haloDark = new C.Color(0, 0, 0, .55);
  const glowSource = `
    uniform vec4 color;
    uniform vec4 glowColor;
    uniform float core;
    uniform float px;
    czm_material czm_getMaterial(czm_materialInput materialInput) {
      czm_material material = czm_getDefaultMaterial(materialInput);
      // 0 at the centerline, 1 at the outer edge of the glow.
      float d = abs(materialInput.st.t - 0.5) * 2.0;
      // Half a pixel of antialiasing at the stroke edge, without derivatives.
      float edge = px;
      float glow = 1.0 - smoothstep(core, 1.0, d);
      glow *= glow;
      float inside = 1.0 - smoothstep(core - edge, core + edge, d);
      material.diffuse = mix(glowColor.rgb, color.rgb, inside);
      material.alpha = mix(glowColor.a * glow, color.a, inside);
      return material;
    }`;
  function glowMaterial(stroke, halo, core, width) {
    return new C.Material({fabric: {uniforms: {color: stroke, glowColor: halo, core: core / width, px: 1 / width}, source: glowSource}});
  }
  function haloColor(stroke) {
    const luminance = .2126 * stroke.red + .7152 * stroke.green + .0722 * stroke.blue;
    return luminance < .45 ? haloLight : haloDark;
  }

  // Lines that reach above 80 km are satellite orbits or links between space platforms.
  // No aircraft route reaches that height, so the drawn geometry alone identifies them.
  const spaceHeight = 80000;
  function inSpace(s) {
    if (s.t === "c") return Array.isArray(s.p) && s.p[2] > spaceHeight;
    return Array.isArray(s.pts) && s.pts.some((v, i) => i % 3 === 2 && v > spaceHeight);
  }

  function outline(s, item, positions) {
    if (item.groundLine) { fills.remove(item.groundLine); item.groundLine = undefined; }
    const stroke = color(s.c);
    if (!stroke || positions.length < 2) {
      if (item.line) { lines.remove(item.line); item.line = undefined; }
      return false;
    }
    // Never substitute an ellipsoid-height line for a terrain ring.
    if (s.rangeRing && !C.GroundPolylinePrimitive.isSupported(scene)) return false;
    const halo = s.hl === true || inSpace(s) ? haloColor(stroke) : undefined;
    let material = s.gun
      ? C.Material.fromType("PolylineDash", {color: stroke, dashLength: 12, dashPattern: 0x0f0f})
      : patterns[s.d]
      ? C.Material.fromType("PolylineDash", {color: stroke, ...patterns[s.d],
          ...(halo && {gapColor: halo.withAlpha(halo.alpha * .5)})})
      : undefined;
    // The glow is drawn inside the line width, so widen by the glow on both sides.
    const core = C.Math.clamp(Number(s.w) || 1, 1, 20);
    const glowing = halo && !material;
    const width = glowing ? core + 2 * glowWidth : core;
    material ??= glowing ? glowMaterial(stroke, halo, core, width) : C.Material.fromType("Color", {color: stroke});
    if (draped(s) && C.GroundPolylinePrimitive.isSupported(scene)) {
      if (item.line) { lines.remove(item.line); item.line = undefined; }
      item.groundLine = fills.add(new C.GroundPolylinePrimitive({
        geometryInstances: new C.GeometryInstance({
          geometry: new C.GroundPolylineGeometry({positions, width, granularity: s.rangeRing ? 250 : undefined}),
        }),
        appearance: new C.PolylineMaterialAppearance({material}),
        classificationType: C.ClassificationType.TERRAIN,
        allowPicking: false,
      }));
      return true;
    }
    if (item.line) { item.line.positions = positions; item.line.width = width; item.line.material = material; }
    else item.line = lines.add({positions, width, material});
    return true;
  }

  function fill(s, item, positions) {
    if (item.fill) { fills.remove(item.fill); item.fill = undefined; }
    const inside = color(s.f);
    if (!inside || positions.length < 4) return;
    const ground = draped(s) && C.GroundPrimitive.isSupported(scene);
    const Primitive = ground ? C.GroundPrimitive : C.Primitive;
    item.fill = fills.add(new Primitive({
      classificationType: C.ClassificationType.TERRAIN,
      allowPicking: false,
      geometryInstances: new C.GeometryInstance({
        geometry: new C.PolygonGeometry({
          polygonHierarchy: new C.PolygonHierarchy(positions.slice(0, -1),
            (s.holes || []).map(ring => new C.PolygonHierarchy(path(ring)))),
          perPositionHeight: !ground,
          vertexFormat: C.PerInstanceColorAppearance.FLAT_VERTEX_FORMAT,
        }),
        attributes: {color: C.ColorGeometryInstanceAttribute.fromColor(inside)},
      }),
      appearance: new C.PerInstanceColorAppearance({flat: true, translucent: inside.alpha < 1}),
      asynchronous: ground,
    }));
  }

  function band(s, item) {
    if (item.bottom) { remove(item.bottom); item.bottom = undefined; }
    if (item.wall) { fills.remove(item.wall); item.wall = undefined; }
    if (!s.base || s.base.length !== s.pts.length || s.t === "dot") return;
    const lower = {...s, pts: s.base, holes: s.baseHoles};
    item.bottom = {};
    draw[s.t](lower, item.bottom);
    const tint = color(s.f) || color(s.c)?.withAlpha(.18);
    if (!tint) return;
    const heights = pts => pts.filter((_, i) => i % 3 === 2);
    item.wall = fills.add(new C.Primitive({
      geometryInstances: new C.GeometryInstance({
        geometry: new C.WallGeometry({positions: path(s.pts), minimumHeights: heights(s.base),
          maximumHeights: heights(s.pts), vertexFormat: C.PerInstanceColorAppearance.FLAT_VERTEX_FORMAT}),
        attributes: {color: C.ColorGeometryInstanceAttribute.fromColor(tint)}
      }),
      appearance: new C.PerInstanceColorAppearance({flat: true, translucent: true}),
      allowPicking: false, asynchronous: false
    }));
  }

  function remove(item) {
    followers.delete(item);
    if (item.wire) lines.remove(item.wire);
    if (item.dot) labels.remove(item.dot);
    if (item.bottom) remove(item.bottom);
    if (item.wall) fills.remove(item.wall);
    animated.delete(item);
    if (item.connection) connectionsChanged = true;
    if (item.raster) scene.imageryLayers.remove(item.raster, true);
    if (item.groundLine) fills.remove(item.groundLine);
    if (item.billboard) billboards.remove(item.billboard);
    if (item.label) labels.remove(item.label);
    if (item.line) lines.remove(item.line);
    if (item.fill) fills.remove(item.fill);
  }

  return {
    // True while MACE overlays are on the globe, so the built-in markers can step aside.
    get active() { return active; },
    clearPreview, previewLoiter,
    moveTarget(pick, point) {
      const direct = pick?.primitive;
      const horizon = scene.mode === C.SceneMode.SCENE3D
        ? new C.EllipsoidalOccluder(scene.globe.ellipsoid, scene.camera.positionWC) : null;
      // Hollow faces need an interior hit area as well as pickable edges.
      let nearest, limit = 10;
      for (const [key,item] of items) {
        if (!item.wire?.show || !item.pickCenter || !horizon?.isPointVisible(item.pickCenter)) continue;
        const screen = C.SceneTransforms.worldToWindowCoordinates(scene, item.pickCenter);
        const distance = direct === item.wire ? 0 : screen ? C.Cartesian2.distance(point, screen) : Infinity;
        if (distance >= limit) continue;
        limit = distance;
        nearest = {key, token:item.move, click:item.click, resize:resizable(item), height:item.data.p[2],
          offset:item.billboard.pixelOffset, url:item.url, w:handleSize, h:handleSize};
      }
      if (nearest) return nearest;
      for (const [key,item] of items) {
        if (direct && item.move && item.billboard === direct && !moves.some(m => m.token === item.move))
          return {token:item.move, click:item.click, resize:resizable(item), url:item.url, w:direct.width, h:direct.height,
            key:item.wire ? key : undefined, offset:item.wire ? direct.pixelOffset : undefined};
      }
      // Hit-test the native platform rectangles, including their transparent centers.
      let best, distance = Infinity;
      for (const m of moves) {
        const pos = C.Cartesian3.fromDegrees(m.lon, m.lat, m.height ?? 0);
        if (horizon && !horizon.isPointVisible(pos)) continue;
        const p = C.SceneTransforms.worldToWindowCoordinates(scene, pos);
        if (!p || Math.abs(point.x-p.x) > m.w/2 || Math.abs(point.y-p.y) > m.h/2) continue;
        const delta = C.Cartesian2.distance(point,p);
        if (delta < distance) { best = m; distance = delta; }
      }
      if (!best) return;
      const target = {token:best.token, platform:true, w:best.w, h:best.h,
        origin:C.Cartographic.fromDegrees(best.lon,best.lat,best.height ?? 0)};
      for (const item of items.values()) {
        if (!item.billboard || item.move || !item.url) continue;
        if (item.billboard === direct || (best.id && item.billboard.id === best.id)) {
          target.url = item.url;
          target.w = item.billboard.width;
          target.h = item.billboard.height;
          if (item.billboard === direct) break;
        }
      }
      return target;
    },
    platformIcons() {
      const icons = new Map();
      for (const {billboard} of items.values())
        if (billboard?.id && billboard.color.alpha > 0) icons.set(billboard.id, billboard);
      return icons;
    },
    receive(data) {
      if (data.clear) images.clear();
      moves = Array.isArray(data.moves) ? data.moves : [];
      let iconCount = 0;
      for (const key of images.keys()) if (key.startsWith("i")) iconCount++;
      if (data.images && typeof data.images === "object") {
        for (const [key, value] of Object.entries(data.images)) {
          if ((key.startsWith("r") || iconCount < 600) && /^[ir]\d+$/.test(key) && typeof value === "string" && /^[A-Za-z0-9+/=]+$/.test(value)) {
            if (key.startsWith("i") && !images.has(key)) iconCount++;
            images.set(key, "data:image/png;base64," + value);
          }
        }
      }
      const shapes = Array.isArray(data.s) ? data.s.slice(0, 4000) : [];
      const activeRasters = new Set(shapes.filter(s => s?.t === "r").map(s => s.k));
      for (const key of images.keys()) if (key.startsWith("r") && !activeRasters.has(key)) images.delete(key);
      const seen = new Set();
      for (const s of shapes) {
        if (!s || typeof s.id !== "string" || !draw[s.t] || seen.has(s.id)) continue;
        const signature = JSON.stringify(s);
        let item = items.get(s.id);
        if (item?.signature === signature) { seen.add(s.id); continue; }
        if (item && item.type !== s.t) { remove(item); item = undefined; }
        item ??= {type: s.t};
        let drawn = false;
        try { drawn = draw[s.t](s, item); if (drawn && (s.base || item.bottom)) band(s, item); } catch {}
        if (!drawn) { remove(item); items.delete(s.id); continue; }
        // An icon whose image has not arrived yet is retried on the next frame.
        item.signature = signature;
        items.set(s.id, item);
        seen.add(s.id);
      }
      for (const [id, item] of items) {
        if (seen.has(id)) continue;
        remove(item);
        items.delete(id);
      }
      if (pendingPreview) previewLoiter(pendingPreview.target, pendingPreview.destination);
      refreshConnections();
      if (!shapes.length) colors.clear();
      const next = items.size > 0;
      if (next !== active) { active = next; changed(active); }
      scene.requestRender();
    },
  };
}
