"use strict";

// Compact on-map camera controls and keyboard shortcuts, for use with or without a mouse.
function navigationControl(C, scene, fit) {
  const camera = scene.camera;
  const pad = document.getElementById("pad");
  const needle = document.getElementById("needle");
  const drag = document.getElementById("dragMode");
  const spin = C.Math.toRadians(3);
  const flat = () => scene.mode !== C.SceneMode.SCENE3D;

  function pan(right, up) {
    const at = camera.positionCartographic;
    const step = Math.min(0.2, Math.max(1e-7, at.height / 6378137 * 0.06));
    const heading = flat() ? 0 : camera.heading;
    const north = step * (up * Math.cos(heading) - right * Math.sin(heading));
    const east = step * (up * Math.sin(heading) + right * Math.cos(heading));
    const limit = C.Math.toRadians(89.5);
    const lat = C.Math.clamp(at.latitude + north, -limit, limit);
    const lon = C.Math.negativePiToPi(at.longitude + east / Math.max(0.05, Math.cos(lat)));
    camera.setView({
      destination: C.Cartesian3.fromRadians(lon, lat, at.height),
      orientation: {heading: camera.heading, pitch: camera.pitch, roll: camera.roll},
    });
  }

  function zoom(inward) {
    const height = camera.positionCartographic.height;
    if (inward && height > 60) camera.zoomIn(height * 0.08);
    else if (!inward && height < 4e7) camera.zoomOut(height * 0.08);
  }

  // Turn or tilt around the point at the center of the view so it stays in place.
  function orbit(heading, pitch) {
    if (flat()) return;
    const canvas = scene.canvas;
    const target = camera.pickEllipsoid(
      new C.Cartesian2(canvas.clientWidth / 2, canvas.clientHeight / 2), scene.globe.ellipsoid);
    heading = heading === null ? 0 : camera.heading + heading;
    pitch = C.Math.clamp(camera.pitch + pitch, C.Math.toRadians(-90), C.Math.toRadians(-8));
    if (!target) {
      camera.setView({orientation: {heading, pitch, roll: 0}});
      return;
    }
    const range = Math.max(10, C.Cartesian3.distance(camera.positionWC, target));
    camera.lookAt(target, new C.HeadingPitchRange(heading, pitch, range));
    camera.lookAtTransform(C.Matrix4.IDENTITY);
  }

  // Choose what a primary-button or one-finger drag does: move the map, or turn and tilt it.
  let rotating = false;
  function dragMode(rotate) {
    rotating = rotate && !flat();
    const control = scene.screenSpaceCameraController;
    const E = C.CameraEventType;
    control.rotateEventTypes = rotating ? [E.MIDDLE_DRAG] : [E.LEFT_DRAG];
    // Reserve Ctrl+left for MACE platform and waypoint moves in both camera modes.
    control.tiltEventTypes = [
      rotating ? E.LEFT_DRAG : E.MIDDLE_DRAG, E.PINCH,
      {eventType: E.RIGHT_DRAG, modifier: C.KeyboardEventModifier.SHIFT},
      {eventType: E.RIGHT_DRAG, modifier: C.KeyboardEventModifier.CTRL}
    ];
    drag.setAttribute("aria-pressed", String(rotating));
  }

  const actions = {
    up: () => pan(0, 1), down: () => pan(0, -1), left: () => pan(-1, 0), right: () => pan(1, 0),
    zoomIn: () => zoom(true), zoomOut: () => zoom(false),
    turnLeft: () => orbit(-spin, 0), turnRight: () => orbit(spin, 0),
    tiltUp: () => orbit(0, spin), tiltDown: () => orbit(0, -spin),
    north: () => orbit(null, 0),
    drag: () => dragMode(!rotating),
    fit,
  };
  function run(name) {
    try { actions[name]?.(); scene.requestRender(); } catch {}
  }

  // Zoom repeats while held. Keyboard activation arrives as a click with no pointer.
  let repeat;
  const stop = () => { clearInterval(repeat); repeat = undefined; };
  for (const button of pad.querySelectorAll("button")) {
    const name = button.dataset.move;
    const held = button.hasAttribute("data-hold");
    button.addEventListener("pointerdown", e => {
      if (e.button !== 0 || button.disabled) return;
      stop();
      run(name);
      if (held) repeat = setInterval(() => run(name), 50);
    });
    for (const end of ["pointerup", "pointerleave", "pointercancel", "blur"]) button.addEventListener(end, stop);
    button.addEventListener("click", e => { if (e.detail === 0) run(name); });
  }
  window.addEventListener("blur", stop);

  // The compass needle points north on screen.
  let shown;
  scene.postRender.addEventListener(() => {
    const heading = flat() ? 0 : camera.heading;
    if (pad.hidden || Math.abs(heading - shown) < 0.005) return;
    shown = heading;
    needle.style.transform = "rotate(" + (-heading) + "rad)";
  });

  const keys = {
    ArrowUp: ["up", "tiltUp"], ArrowDown: ["down", "tiltDown"],
    ArrowLeft: ["left", "turnLeft"], ArrowRight: ["right", "turnRight"],
    "+": ["zoomIn"], "=": ["zoomIn"], "-": ["zoomOut"], "_": ["zoomOut"],
    n: ["north"], N: ["north"],
  };
  document.getElementById("map").addEventListener("keydown", e => {
    const pair = keys[e.key];
    if (!pair || e.ctrlKey || e.altKey || e.metaKey) return;
    e.preventDefault();
    run(e.shiftKey && pair[1] ? pair[1] : pair[0]);
  });

  dragMode(false);
  return {
    show(on) {
      pad.hidden = !on;
      shown = undefined;
      if (!on) stop();
    },
    mode(three) {
      for (const button of pad.querySelectorAll("[data-orbit]")) button.disabled = !three;
      if (!three) dragMode(false);
    },
  };
}
