"use strict";

// Orbit look-ahead for a selected space platform, shown in the toolbox. Satellites
// that MACE drives with SGP4 are propagated from the same element set MACE holds,
// so the point follows the orbit track MACE draws. Other space platforms follow the
// route MACE flies: their waypoints, MACE arrival times and intended speeds. MACE
// draws the orbit lines itself, so no path is drawn here. Everything is rebuilt on
// each update and no past positions are kept.
function orbitControl(C, scene) {
  const RE = 6378137, DAY = 86400000, NODES = 3000;
  const V = C.Cartesian3;
  const lines = scene.primitives.add(new C.PolylineCollection());
  const points = scene.primitives.add(new C.PointPrimitiveCollection());
  const section = document.getElementById("orbit");
  const empty = document.getElementById("toolsEmpty");
  const title = document.getElementById("orbitTitle");
  const values = document.getElementById("orbitValues");
  const shape = document.getElementById("orbitShape");
  const shapeTitle = document.getElementById("orbitShapeTitle");
  const MU_KM = 398600.4418, RE_KM = 6378.137;
  let satrec;
  const slider = document.getElementById("lookAhead");
  const sliderText = document.getElementById("lookAheadValue");
  const note = document.getElementById("orbitNote");
  const gold = C.Color.fromCssColorString("#ffd166");
  const drop = C.Material.fromType("PolylineDash", {color: gold, dashLength: 12});
  let enabled = true, plan;
  const reasons = {
    none: "Select a space platform in MACE to see its orbit look-ahead.",
    off: "Orbit look-ahead is off. Check it above to use it.",
    notspace: "The selected platform is not a space platform. The orbit look-ahead works with space platforms.",
    noaltitude: "MACE reports no altitude for the selected space platform, so no look-ahead is available.",
    noroute: "MACE reports no usable waypoint route for the selected space platform, so no look-ahead is available.",
    notime: "MACE mission time is unavailable, so no look-ahead is available.",
    badtle: "The element set MACE holds for the selected satellite could not be loaded for SGP4.",
  };

  const deg = C.Math.toDegrees;
  const num = (v, low, high) => typeof v === "number" && Number.isFinite(v) && v >= low && v <= high;
  const latLon = (lat, lon) => `${Math.abs(lat).toFixed(3)}\u00B0 ${lat < 0 ? "S" : "N"}, ${Math.abs(lon).toFixed(3)}\u00B0 ${lon < 0 ? "W" : "E"}`;
  const km = m => (m / 1000).toLocaleString("en-US", {maximumFractionDigits: 1}) + " km";
  const clock = ms => new Date(ms).toISOString().slice(11, 19) + "Z";

  function valid(route) {
    if (!route || typeof route !== "object" || typeof route.loop !== "boolean" || !Array.isArray(route.w)) return false;
    if (route.w.length < 2 || route.w.length > 500 || !Number.isInteger(route.next) || route.next < 0 || route.next > route.w.length) return false;
    if (route.speed != null && !num(route.speed, 0, 2e5)) return false;
    return route.w.every(p => Array.isArray(p) && p.length === 7 && Number.isInteger(p[6]) && p[6] > 0 && p[6] <= 100000 && num(p[0], -90, 90) && num(p[1], -180, 180) &&
      num(p[2], -1e5, 5e8) && num(p[3], -1e5, 5e8) && (p[4] == null || num(p[4], -8.64e15, 8.64e15)) &&
      (p[5] == null || num(p[5], 0, 2e5)));
  }

  const carto = n => C.Cartographic.fromDegrees(n.lon, n.lat, n.h);
  function distance(a, b) {
    const line = new C.EllipsoidGeodesic(carto(a), carto(b));
    const surface = Number.isFinite(line.surfaceDistance) ? line.surfaceDistance : 0;
    return surface * (RE + (a.h + b.h) / 2) / RE;
  }

  // A timeline from the platform's current position through its remaining waypoints,
  // repeated for loop routes, up to one day ahead. MACE arrival times are used for the
  // first pass when they are in order; otherwise legs are timed by intended speed.
  function timeline(m, route, t) {
    // Start at the waypoint MACE is flying to, matched by its MACE index.
    let start = route.w.findIndex(p => p[6] >= route.next);
    if (start < 0) start = route.loop ? 0 : route.w.length - 1;
    const nodes = [{lat: m.lat, lon: m.lon, msl: m.msl ?? route.w[start][2], h: m.height, time: t}];
    let estimated = false;
    for (let pass = 0; pass < 1000 && nodes.length < NODES; pass++) {
      for (let i = pass ? 0 : start; i < route.w.length && nodes.length < NODES; i++) {
        const [lat, lon, msl, h, arrival, speed, index] = route.w[i];
        const prev = nodes[nodes.length - 1];
        const node = {lat, lon, msl, h, index, pass};
        if (!pass && arrival != null && arrival > prev.time) node.time = arrival;
        else {
          const rate = speed ?? route.speed;
          if (!rate) return {nodes, estimated};
          node.time = prev.time + distance(prev, node) / rate * 1000;
          estimated = true;
        }
        nodes.push(node);
        if (node.time > t + DAY) return {nodes, estimated};
      }
      if (!route.loop) break;
    }
    return {nodes, estimated};
  }

  function at(nodes, time) {
    let i = 0;
    while (i < nodes.length - 2 && nodes[i + 1].time < time) i++;
    const a = nodes[i], b = nodes[i + 1];
    const span = b.time - a.time;
    const f = span > 0 ? Math.max(0, Math.min(1, (time - a.time) / span)) : 1;
    const line = new C.EllipsoidGeodesic(carto(a), carto(b));
    const ok = Number.isFinite(line.surfaceDistance) && line.surfaceDistance > 0;
    const p = ok ? line.interpolateUsingFraction(f) : carto(f < 1 ? a : b);
    const h = a.h + (b.h - a.h) * f;
    let heading = ok ? line.startHeading : undefined;
    if (ok && f > 0 && f < 1) {
      const rest = new C.EllipsoidGeodesic(p, carto(b));
      if (Number.isFinite(rest.startHeading)) heading = rest.startHeading;
    }
    return {lat: deg(p.latitude), lon: deg(p.longitude), h, msl: a.msl + (b.msl - a.msl) * f, heading,
      speed: span > 0 ? distance(a, b) / span * 1000 : undefined, next: b, eta: b.time - time};
  }

  // Constant figures read from the shape of the route MACE flies.
  function figures(route, nodes) {
    const w = route.w;
    const highs = w.map(p => p[2]);
    const apogee = Math.max(...highs), perigee = Math.min(...highs);
    const ra = RE + apogee, rp = RE + perigee;
    let top = 0;
    for (let i = 1; i < w.length; i++) if (Math.abs(w[i][0]) > Math.abs(w[top][0])) top = i;
    const after = w[(top + 1) % w.length];
    const east = ((after[1] - w[top][1] + 540) % 360) - 180;
    const inclination = east < 0 ? 180 - Math.abs(w[top][0]) : Math.abs(w[top][0]);
    let period;
    if (route.loop) {
      const first = nodes.find(n => n.pass === 0 && n.index);
      const again = first && nodes.find(n => n.pass === 1 && n.index === first.index);
      if (again) period = again.time - first.time;
    }
    return {apogee, perigee, e: ra + rp > 0 ? (ra - rp) / (ra + rp) : 0, inclination, period};
  }

  // SGP4 from the MACE element set. The satellite record is kept only for the selected satellite.
  function record(tle) {
    const key = tle[0] + tle[1];
    if (satrec?.key !== key) {
      const sat = window.sgp4?.twoline2satrec(tle[0], tle[1]);
      satrec = sat && !sat.error && sat.no > 0 ? {key, sat} : undefined;
    }
    return satrec?.sat;
  }

  function geodetic(sat, time) {
    const S = window.sgp4, date = new Date(time);
    const pv = S.propagate(sat, date);
    if (!pv?.position || !pv.velocity) return undefined;
    const g = S.eciToGeodetic(pv.position, S.gstime(date));
    if (![g.latitude, g.longitude, g.height].every(Number.isFinite)) return undefined;
    return {lat: deg(g.latitude), lon: deg(C.Math.negativePiToPi(g.longitude)), h: g.height * 1000, r: pv.position, v: pv.velocity};
  }

  // Osculating elements from the SGP4 state (TEME frame, km and km/s).
  function osculating(r, v) {
    const R = new V(r.x, r.y, r.z), W = new V(v.x, v.y, v.z);
    const rm = V.magnitude(R), v2 = V.magnitudeSquared(W), rv = V.dot(R, W);
    const h = V.cross(R, W, new V()), hm = V.magnitude(h);
    const energy = v2 / 2 - MU_KM / rm;
    if (!(energy < 0) || !(hm > 0)) return undefined;
    const a = -MU_KM / (2 * energy);
    const ev = V.subtract(V.multiplyByScalar(R, v2 / MU_KM - 1 / rm, new V()), V.multiplyByScalar(W, rv / MU_KM, new V()), new V());
    const e = V.magnitude(ev);
    const node = new V(-h.y, h.x, 0), nm = V.magnitude(node);
    const angle = (p, q) => Math.acos(Math.max(-1, Math.min(1, V.dot(p, q) / (V.magnitude(p) * V.magnitude(q)))));
    const round = e < 1e-6, flat = nm < 1e-9 * hm;
    const raan = flat ? undefined : (Math.atan2(node.y, node.x) + 2 * Math.PI) % (2 * Math.PI);
    let argp = flat || round ? undefined : angle(node, ev);
    if (argp !== undefined && ev.z < 0) argp = 2 * Math.PI - argp;
    let nu = round ? undefined : angle(ev, R);
    if (nu !== undefined && rv < 0) nu = 2 * Math.PI - nu;
    return {a, e, inc: Math.acos(Math.max(-1, Math.min(1, h.z / hm))), raan, argp, nu,
      apogee: a * (1 + e) - RE_KM, perigee: a * (1 - e) - RE_KM, speed: Math.sqrt(v2)};
  }

  function marker(lat, lon, h) {
    const position = V.fromDegrees(lon, lat, h);
    const ground = V.fromDegrees(lon, lat, 0);
    lines.add({positions: [position, ground], width: 2, material: drop});
    points.add({position, pixelSize: 9, color: gold, outlineColor: C.Color.BLACK, outlineWidth: 1});
    points.add({position: ground, pixelSize: 6, color: gold, outlineColor: C.Color.BLACK, outlineWidth: 1});
  }

  function renderSgp4() {
    const {sat, t, tle} = plan;
    const period = 2 * Math.PI / sat.no;
    const max = Math.max(1, Math.min(1440, Math.ceil(period)));
    slider.disabled = false;
    if (Number(slider.max) !== max) slider.max = String(max);
    if (Number(slider.value) > max) slider.value = String(max);
    const minutes = Number(slider.value);
    const time = t + minutes * 60000;
    const now = geodetic(sat, time);
    const next = now && geodetic(sat, time + 1000);
    const age = (time / DAY + 2440587.5 - sat.jdsatepoch);
    sliderText.textContent = (minutes ? `+${minutes} min` : "Now") + `, mission time ${clock(time)}`;
    if (!now) {
      rows(values, [["Position", "SGP4 could not propagate this element set at this time", "SGP4"]]);
      rows(shape, []);
      note.textContent = "MACE's element set for this satellite cannot be propagated to this time, for example after decay.";
      return;
    }
    marker(now.lat, now.lon, now.h);
    let heading;
    if (next) {
      const line = new C.EllipsoidGeodesic(C.Cartographic.fromDegrees(now.lon, now.lat), C.Cartographic.fromDegrees(next.lon, next.lat));
      if (Number.isFinite(line.startHeading)) heading = (deg(line.startHeading) + 360) % 360;
    }
    const el = osculating(now.r, now.v);
    rows(values, [
      ["Sub-satellite point", latLon(now.lat, now.lon), "SGP4"],
      ["Altitude", km(now.h) + " above the ellipsoid", "SGP4"],
      ["Inertial speed", el ? el.speed.toFixed(3) + " km/s" : "unavailable", "SGP4"],
      ["Ground-track heading", heading === undefined ? "unavailable" : heading.toFixed(1) + "\u00B0 true", "SGP4"],
      ["Element set age", age.toFixed(1) + " days", "MACE TLE"],
    ]);
    shapeTitle.textContent = minutes ? `Orbit at +${minutes} min` : "Orbit now";
    const angleText = r => r === undefined ? "undefined for this orbit" : deg(r).toFixed(2) + "\u00B0";
    rows(shape, el ? [
      ["Apogee", el.apogee.toLocaleString("en-US", {maximumFractionDigits: 1}) + " km", "osculating"],
      ["Perigee", el.perigee.toLocaleString("en-US", {maximumFractionDigits: 1}) + " km", "osculating"],
      ["Inclination", angleText(el.inc), "osculating"],
      ["RAAN", angleText(el.raan), "osculating, TEME"],
      ["Argument of perigee", angleText(el.argp), "osculating"],
      ["Eccentricity", el.e.toFixed(5), "osculating"],
      ["True anomaly", angleText(el.nu), "osculating"],
      ["Period", period.toFixed(1) + " min", "TLE mean motion"],
      ["Mean motion", (1440 / period).toFixed(4) + " rev/day", "TLE mean motion"],
    ] : [["Orbit", "not a closed orbit at this time", "SGP4"]]);
    note.textContent = "Propagated with SGP4 from the element set MACE holds for this satellite (its TLE1 and TLE2 descriptors) " +
      "at MACE mission time, the same model MACE uses, so the point follows MACE's orbit track. " +
      "Orbit figures are osculating values at the chosen time" + (age > 14 || age < 0 ? ". The element set is more than 14 days from this time, so accuracy is reduced." : ".");
  }

  function rows(list, entries) {
    list.replaceChildren(...entries.flatMap(([name, value, source]) => {
      const dt = document.createElement("dt");
      dt.textContent = name;
      const dd = document.createElement("dd");
      dd.textContent = value;
      if (source) {
        const tag = document.createElement("span");
        tag.className = "source";
        tag.textContent = source;
        dd.append(" ", tag);
      }
      return [dt, dd];
    }));
  }

  function show(on, hint) {
    section.hidden = !on;
    empty.hidden = on;
    if (hint) empty.textContent = hint;
  }

  function clear() {
    lines.removeAll();
    points.removeAll();
    plan = undefined;
    satrec = undefined;
    show(false, enabled ? reasons.none : reasons.off);
  }

  function render() {
    lines.removeAll();
    points.removeAll();
    if (!plan) return;
    if (plan.sat) { renderSgp4(); return; }
    shapeTitle.textContent = "Orbit shape";
    const {m, nodes, t, estimated, shapeOf} = plan;
    const ahead = Math.max(0, (nodes[nodes.length - 1].time - t) / 60000);
    const max = Math.max(0, Math.min(1440, Math.floor(ahead)));
    slider.disabled = max < 1;
    if (Number(slider.max) !== Math.max(1, max)) slider.max = String(Math.max(1, max));
    if (Number(slider.value) > max) slider.value = String(max);
    const minutes = Number(slider.value);
    const now = at(nodes, t + minutes * 60000);
    const position = V.fromDegrees(now.lon, now.lat, now.h);
    const ground = V.fromDegrees(now.lon, now.lat, 0);
    lines.add({positions: [position, ground], width: 2, material: drop});
    points.add({position, pixelSize: 9, color: gold, outlineColor: C.Color.BLACK, outlineWidth: 1});
    points.add({position: ground, pixelSize: 6, color: gold, outlineColor: C.Color.BLACK, outlineWidth: 1});
    sliderText.textContent = minutes ? `+${minutes} min, mission time ${clock(t + minutes * 60000)}` : `Now, mission time ${clock(t)}`;
    const source = minutes ? "MACE route" : "MACE";
    rows(values, [
      ["Sub-satellite point", latLon(minutes ? now.lat : m.lat, minutes ? now.lon : m.lon), source],
      ["Altitude", km(minutes ? now.msl : (m.msl ?? now.msl)) + " MSL", source],
      ["Speed", now.speed === undefined ? "unavailable" : (now.speed / 1000).toFixed(3) + " km/s", "MACE route"],
      ["Heading", now.heading === undefined ? "unavailable" : ((deg(now.heading) + 360) % 360).toFixed(1) + "\u00B0 true", "MACE route"],
      ["Next waypoint", `${now.next.index ?? "-"}, in ${(now.eta / 60000).toFixed(1)} min`, "MACE route"],
    ]);
    const f = shapeOf;
    rows(shape, [
      ["Apogee", km(f.apogee), "route estimate"],
      ["Perigee", km(f.perigee), "route estimate"],
      ["Eccentricity", f.e.toFixed(5), "route estimate"],
      ["Inclination", f.inclination.toFixed(2) + "\u00B0", "route estimate"],
      ["Period", f.period ? (f.period / 60000).toFixed(1) + " min" : "single pass, no repeat", "route estimate"],
      ["Mean motion", f.period ? (DAY / f.period).toFixed(4) + " rev/day" : "unavailable", "route estimate"],
    ]);
    note.textContent = "The look-ahead follows the waypoints MACE flies, at their MACE arrival times" +
      (estimated ? " where MACE gives them and their intended speeds elsewhere" : "") +
      ". Orbit shape figures come from the route's waypoint altitudes and latitudes, not a physical orbit model.";
  }

  slider.addEventListener("input", () => { render(); scene.requestRender(); });

  clear();
  return {
    enable(on) {
      enabled = on;
      clear();
    },
    clear,
    // markers: the validated snapshot; selected: current selection IDs; t: MACE mission time in ms.
    update(markers, selected, t) {
      const ids = new Set(Array.isArray(selected) ? selected : []);
      const tleOk = x => Array.isArray(x.tle) && x.tle.length === 2 &&
        x.tle.every((l, i) => typeof l === "string" && l.length === 69 && l[0] === String(i + 1) && /^[0-9A-Za-z .+-]+$/.test(l));
      const sgp = enabled && num(t, -8.64e15, 8.64e15) && window.sgp4 && markers.find(x => ids.has(x.id) && tleOk(x));
      const sat = sgp && record(sgp.tle);
      if (sat) {
        title.textContent = "Orbit: " + (typeof sgp.name === "string" && sgp.name ? sgp.name : "satellite");
        plan = {sat, t, tle: sgp.tle};
        show(true);
        render();
        return;
      }
      const m = enabled && num(t, -8.64e15, 8.64e15) &&
        markers.find(x => ids.has(x.id) && num(x.height, -1e5, 5e8) && num(x.lat, -90, 90) && num(x.lon, -180, 180) &&
          (x.msl == null || Number.isFinite(x.msl)) && valid(x.route));
      if (!m) {
        clear();
        if (!enabled) return;
        const picked = markers.find(x => ids.has(x.id));
        if (picked && !num(t, -8.64e15, 8.64e15)) empty.textContent = reasons.notime;
        else if (picked?.tle) empty.textContent = reasons.badtle;
        else if (picked && Object.hasOwn(reasons, picked.orbit) && !["none", "off"].includes(picked.orbit)) empty.textContent = reasons[picked.orbit];
        return;
      }
      const {nodes, estimated} = timeline(m, m.route, t);
      if (nodes.length < 2) { clear(); return; }
      title.textContent = "Orbit: " + (typeof m.name === "string" && m.name ? m.name : "space platform");
      plan = {m, nodes, t, estimated, shapeOf: figures(m.route, nodes)};
      show(true);
      render();
    },
  };
}
