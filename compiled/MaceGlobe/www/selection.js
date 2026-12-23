"use strict";

function platformSelection(C, scene, current, bridge, overlays) {
  const canvas = scene.canvas;
  // MACE already renders selection under its icons. Only supply a halo for fallback symbols.
  const halos = scene.primitives.add(new C.BillboardCollection({scene}), 0);
  const glow = document.createElement("canvas");
  glow.width = glow.height = 64;
  const ctx = glow.getContext("2d");
  const gradient = ctx.createRadialGradient(32, 32, 0, 32, 32, 32);
  gradient.addColorStop(0, "rgba(94,220,94,.45)");
  gradient.addColorStop(.55, "rgba(94,220,94,.28)");
  gradient.addColorStop(1, "rgba(94,220,94,0)");
  ctx.fillStyle = gradient;
  ctx.fillRect(0, 0, 64, 64);
  const box = document.createElement("div");
  box.style.cssText = "position:fixed;pointer-events:none;z-index:1000;border:1px solid #67deff;background:#37cfff26";
  box.hidden = true;
  const preview = document.createElement("img");
  preview.alt = "";
  preview.hidden = true;
  preview.style.cssText = "position:fixed;pointer-events:none;z-index:1001;transform:translate(-50%,-50%);opacity:.8";
  const ruler = document.createElement("div");
  ruler.style.cssText = "position:fixed;pointer-events:none;z-index:999;height:4px;background:#90cce8;transform-origin:left center";
  const anchor = document.createElement("div");
  anchor.style.cssText = "position:absolute;top:-2px;left:-4px;width:8px;height:8px;background:inherit";
  ruler.append(anchor);
  const readout = document.createElement("div");
  readout.style.cssText = "position:fixed;pointer-events:none;z-index:1002;font:600 12px Segoe UI,sans-serif;color:#9be64e;background:#101810da;padding:2px 5px;border-radius:2px;white-space:nowrap";
  ruler.hidden = readout.hidden = true;
  document.body.append(box, ruler, preview, readout);

  function measure(target, point, event) {
    ruler.hidden = readout.hidden = true;
    const destination = ground(point);
    if (!destination) return;
    const start = C.SceneTransforms.worldToWindowCoordinates(scene,
      C.Cartesian3.fromRadians(target.origin.longitude, target.origin.latitude, target.origin.height));
    if (!start) return;
    const rect = canvas.getBoundingClientRect();
    const dx = point.x - start.x, dy = point.y - start.y;
    if (Math.hypot(dx,dy) < 1) return;
    Object.assign(ruler.style, {left:rect.left+start.x+"px", top:rect.top+start.y-2+"px",
      width:Math.hypot(dx,dy)+"px", transform:"rotate("+Math.atan2(dy,dx)+"rad)"});
    ruler.hidden = false;
    try {
      const end = C.Cartographic.fromDegrees(destination[1], destination[0]);
      const line = new C.EllipsoidGeodesic(target.origin, end);
      const bearing = (Math.round(C.Math.toDegrees(line.startHeading)) + 360) % 360;
      if (!Number.isFinite(bearing) || !Number.isFinite(line.surfaceDistance)) return;
      readout.textContent = String(bearing).padStart(3,"0")+"\u00B0T   "+(line.surfaceDistance/1852).toFixed(2)+" NM";
      readout.hidden = false;
      readout.style.left = Math.max(0,Math.min(event.clientX+18,innerWidth-readout.offsetWidth-4))+"px";
      readout.style.top = Math.max(0,Math.min(event.clientY+12,innerHeight-readout.offsetHeight-4))+"px";
    } catch { /* No unique bearing for antipodal points. */ }
  }
  let selected = new Set(), primary = false, drag;

  function sync(ids, enabled) {
    primary = enabled;
    selected = new Set(ids.filter(id => current.has(id)));
    halos.removeAll();
    if (!overlays.active) {
      for (const id of selected)
        halos.add({position: current.get(id).dot.position, heightReference: current.get(id).dot.heightReference, image: glow, width: 48, height: 48});
    }
  }

  function select(ids) {
    sync(ids, primary);
    bridge.postMessage({selection: ids});
  }

  function project(item, horizon) {
    const pos = item.dot.position;
    if (horizon && !horizon.isPointVisible(pos)) return;
    const p = C.SceneTransforms.worldToWindowCoordinates(scene, pos);
    if (p && p.x >= 0 && p.x <= canvas.clientWidth && p.y >= 0 && p.y <= canvas.clientHeight) return p;
  }

  function hits(a, b, area) {
    if (!area) {
      const id = scene.pick(b)?.id;
      if (current.has(id)) return [id];
    }
    // MACE overlay icons can be drawn independently of the platform billboards.
    const horizon = scene.mode === C.SceneMode.SCENE3D
      ? new C.EllipsoidalOccluder(scene.globe.ellipsoid, scene.camera.positionWC) : null;
    const result = [];
    const icons = overlays.active ? overlays.platformIcons() : null;
    let distance = 18;
    for (const [id, item] of current) {
      const icon = icons?.get(id);
      if (icons && !icon) continue;
      const p = project(item, horizon);
      if (!p) continue;
      if (icon) C.Cartesian2.add(p, icon.pixelOffset, p);
      if (area) {
        if (p.x >= Math.min(a.x,b.x) && p.x <= Math.max(a.x,b.x) &&
            p.y >= Math.min(a.y,b.y) && p.y <= Math.max(a.y,b.y)) result.push(id);
      } else {
        const d = C.Cartesian2.distance(p, b);
        if (d < distance) { distance = d; result[0] = id; }
      }
    }
    return result;
  }

  let placing = false, toolRevision = 0;
  function setPlacement(active, revision = 0) {
    toolRevision = revision;
    placing = active;
    canvas.style.cursor = active ? "crosshair" : "";
  }

  function ground(point, height) {
    const ray = scene.camera.getPickRay(point);
    let hit;
    if (ray && Number.isFinite(height)) {
      const r = scene.globe.ellipsoid.radii;
      const shell = new C.Ellipsoid(r.x + height, r.y + height, r.z + height);
      const interval = C.IntersectionTests.rayEllipsoid(ray, shell);
      if (interval) hit = C.Ray.getPoint(ray, interval.start || interval.stop);
    } else if (ray) hit = scene.globe.pick(ray, scene);
    if (!hit) return null;
    const geo = C.Cartographic.fromCartesian(hit);
    return [C.Math.toDegrees(geo.latitude), C.Math.toDegrees(geo.longitude)];
  }

  // Only the native catalog drop handler requests this projection. No payload enters the page.
  window.builderDrop = (u, v) => {
    if (!primary || !(u >= 0 && u < 1 && v >= 0 && v < 1)) return null;
    const x = u * innerWidth, y = v * innerHeight;
    if (document.elementFromPoint(x, y) !== canvas) return null;
    const rect = canvas.getBoundingClientRect();
    return ground(new C.Cartesian2(x - rect.left, y - rect.top));
  };

  function local(e) {
    const r = canvas.getBoundingClientRect();
    return new C.Cartesian2(e.clientX - r.left, e.clientY - r.top);
  }

  function dropPoint(point, target) {
    const at = target.offset ? C.Cartesian2.subtract(point, target.offset, new C.Cartesian2()) : point;
    return ground(at, target.height);
  }

  function cancel() {
    const old = drag;
    if (old?.target?.key) overlays.clearPreview();
    drag = undefined;
    box.hidden = true;
    ruler.hidden = readout.hidden = preview.hidden = true;
    readout.textContent = "";
    preview.removeAttribute("src");
    if (old?.area || old?.target) {
      scene.screenSpaceCameraController.enableInputs = old.inputs;
      if (canvas.hasPointerCapture(old.id)) canvas.releasePointerCapture(old.id);
    }
  }

  canvas.addEventListener("contextmenu", e => e.preventDefault());
  canvas.addEventListener("pointerdown", e => {
    if (!primary || !e.isPrimary || (e.button !== 0 && e.button !== 2)) return;
    cancel();
    const menu = e.button === 2 || e.altKey;
    drag = {placing, toolRevision, id:e.pointerId, start:local(e), button:e.button, menu, area:!menu && e.shiftKey,
      inputs:scene.screenSpaceCameraController.enableInputs};
    if (e.isTrusted && e.ctrlKey && !menu && !drag.area && !placing && overlays.active) {
      // Prefer exact waypoint/shape hits. Transparent parts of platform symbols
      // use the same host identity and screen hit tolerance as normal selection.
      drag.target = overlays.moveTarget(scene.pick(drag.start, 1, 1), drag.start);
      if (drag.target) {
        preview.src = drag.target.url ?? glow.toDataURL();
        preview.width = drag.target.w;
        preview.height = drag.target.h;
      }
    }
    if (drag.area || drag.target) {
      e.preventDefault();
      e.stopImmediatePropagation();
      canvas.setPointerCapture(e.pointerId);
      scene.screenSpaceCameraController.enableInputs = false;
    }
  }, true);
  canvas.addEventListener("pointermove", e => {
    if (drag?.id !== e.pointerId) return;
    if (drag.target && !e.ctrlKey) { cancel(); return; }
    const a = drag.start, b = local(e);
    if (C.Cartesian2.distance(a,b) >= 5) drag.moved = true;
    if (drag.target && drag.moved) {
      if (drag.target.click) return;
      if (drag.target.resize) {
        if (!e.isTrusted || e.buttons !== 1 || e.altKey || e.shiftKey || placing ||
            !primary || !overlays.active) { cancel(); return; }
        // MACE checks physical Ctrl during the delta. Apply bounded updates
        // while both inputs are down so either release can end the gesture.
        if (e.timeStamp >= (drag.nextResize ?? 0) &&
            document.elementFromPoint(e.clientX,e.clientY) === canvas) {
          const destination = dropPoint(b, drag.target);
          if (destination) {
            bridge.postMessage({resize:[drag.target.token, ...destination]});
            drag.nextResize = e.timeStamp + 33;
          }
        }
      }
      if (drag.target.key) {
        const label = overlays.previewLoiter(drag.target, dropPoint(b, drag.target));
        readout.hidden = !label;
        readout.textContent = label ?? "";
        readout.style.left = Math.max(0, Math.min(e.clientX+18, innerWidth-readout.offsetWidth-4))+"px";
        readout.style.top = Math.max(0, Math.min(e.clientY+12, innerHeight-readout.offsetHeight-4))+"px";
        return;
      }
      if (drag.target.platform) measure(drag.target, b, e);
      preview.style.left = e.clientX + "px";
      preview.style.top = e.clientY + "px";
      preview.hidden = false;
      return;
    }
    if (!drag.area || !drag.moved) return;
    const r = canvas.getBoundingClientRect();
    Object.assign(box.style, {
      left: r.left + Math.min(a.x,b.x) + "px", top: r.top + Math.min(a.y,b.y) + "px",
      width: Math.abs(a.x-b.x) + "px", height: Math.abs(a.y-b.y) + "px"
    });
    box.hidden = false;
  }, true);
  canvas.addEventListener("pointerup", e => {
    if (drag?.id !== e.pointerId) return;
    const gesture = drag;
    cancel();
    if (gesture.button !== e.button) return;
    const end = local(e);
    const moved = gesture.moved || C.Cartesian2.distance(gesture.start,end) >= 5;
    if (gesture.target?.click) {
      if (!moved && e.isTrusted && e.ctrlKey && !placing && primary && overlays.active &&
          document.elementFromPoint(e.clientX,e.clientY) === canvas &&
          overlays.moveTarget(scene.pick(end, 1, 1), end)?.token === gesture.target.token)
        bridge.postMessage({move:[gesture.target.token]});
      return;
    }
    if (moved && gesture.target) {
      if (!e.isTrusted || !e.ctrlKey || placing || !primary || !overlays.active ||
          document.elementFromPoint(e.clientX,e.clientY) !== canvas) return;
      if (gesture.target.resize && (e.altKey || e.shiftKey)) return;
      const destination = dropPoint(end, gesture.target);
      if (destination) bridge.postMessage({move:[gesture.target.token, ...destination]});
      return;
    }
    if (moved && !gesture.area) return;
    if (!gesture.menu && !gesture.area && (gesture.placing || placing)) {
      if (!moved && gesture.placing && placing && gesture.toolRevision === toolRevision && e.isTrusted) {
        const placement = ground(end);
        if (placement) bridge.postMessage({placement, toolRevision});
      }
      return;
    }
    if (gesture.menu && (gesture.placing || placing)) {
      if (e.isTrusted && placing && gesture.toolRevision === toolRevision)
        bridge.postMessage({placement:null, toolRevision});
      return;
    }
    const ids = hits(gesture.start, end, moved);
    if (gesture.menu) {
      if (ids.length && !selected.has(ids[0])) select(ids);
      const ray = scene.camera.getPickRay(end);
      const hit = (ray && scene.globe.pick(ray, scene)) || scene.camera.pickEllipsoid(end);
      const location = ids.length ? current.get(ids[0]).dot.position : hit;
      if (location) {
        const geo = C.Cartographic.fromCartesian(location);
        bridge.postMessage({contextMenu: [!!ids.length, C.Math.toDegrees(geo.latitude),
          C.Math.toDegrees(geo.longitude), end.x, end.y]});
      } else bridge.postMessage("contextMenu");
    } else if (gesture.area && !moved && ids.length) {
      if (!selected.delete(ids[0])) selected.add(ids[0]);
      select([...selected]);
    } else select(ids);
  }, true);
  for (const type of ["pointercancel", "lostpointercapture"])
    canvas.addEventListener(type, e => { if (drag?.id === e.pointerId) cancel(); });
  window.addEventListener("blur", cancel);
  window.addEventListener("keyup", e => {
    if (drag?.target && e.key === "Control" && !e.ctrlKey) cancel();
  });
  window.addEventListener("keydown", e => {
    if (!primary) return;
    if (e.key === "Escape") {
      if (drag) cancel();
      else if (placing && e.isTrusted) bridge.postMessage({placement:null, toolRevision});
      else select([]);
    } else if (e.key === "ContextMenu" || (e.shiftKey && e.key === "F10")) {
      e.preventDefault();
      bridge.postMessage("contextMenu");
    }
  });
  function focus() {
    const positions = [...selected].map(id => current.get(id)?.dot.position).filter(Boolean);
    if (!positions.length) return;
    const bounds = C.BoundingSphere.fromPoints(positions);
    bounds.radius = Math.max(500, bounds.radius);
    scene.camera.flyToBoundingSphere(bounds, {duration:0.7});
  }
  return {sync, focus, setPlacement, reset() { setPlacement(false); cancel(); sync([], false); }};
}
