"use strict";

function viewLink(C, widget, bridge) {
  const scene = widget.scene;
  const camera = scene.camera;
  let revision = 0, sent = 0, width = 0;
  const matrix = new C.Matrix4();
  const flat = () => scene.mode === C.SceneMode.SCENE2D;
  function remember() {
    C.Matrix4.clone(camera.viewMatrix, matrix);
    width = camera.frustum.width;
  }

  function receive(view) {
    revision = view?.revision ?? 0;
    if (!revision) return;
    widget.resize();
    camera.cancelFlight();
    const {lat, lon, scale} = view;
    const pixels = scene.canvas.clientWidth;
    if (flat()) {
      const span = scale * pixels / Math.max(0.01, Math.cos(C.Math.toRadians(lat)));
      camera.setView({destination: C.Cartesian3.fromDegrees(lon, lat, span)});
    } else {
      const location = C.Cartographic.fromDegrees(lon, lat);
      location.height = scene.globe.getHeight(location) ?? 0;
      const range = scale * scene.canvas.clientHeight / (2 * Math.tan(camera.frustum.fovy / 2));
      const offset = new C.HeadingPitchRange(camera.heading, Math.min(-0.1, camera.pitch),
        C.Math.clamp(range, 10, 4e7));
      camera.lookAt(C.Cartographic.toCartesian(location), offset);
      camera.lookAtTransform(C.Matrix4.IDENTITY);
    }
    remember();
  }

  scene.postRender.addEventListener(() => {
    if (!revision || scene.mode === C.SceneMode.MORPHING ||
        (C.Matrix4.equalsEpsilon(matrix, camera.viewMatrix, 1e-8) && width === camera.frustum.width)) return;
    const now = performance.now();
    if (now - sent < 50) return;
    sent = now;
    remember();
    const {clientWidth: w, clientHeight: h} = scene.canvas;
    const center = new C.Cartesian2(w / 2, h / 2);
    const ray = camera.getPickRay(center);
    const point = (ray && scene.globe.pick(ray, scene)) || camera.pickEllipsoid(center);
    if (!point) return;
    const at = C.Cartographic.fromCartesian(point);
    const scale = flat() ? width * Math.cos(at.latitude) / w :
      2 * C.Cartesian3.distance(camera.positionWC, point) * Math.tan(camera.frustum.fovy / 2) / h;
    if (Number.isFinite(scale) && scale > 0)
      bridge.postMessage({viewport: [revision, C.Math.toDegrees(at.latitude), C.Math.toDegrees(at.longitude), scale]});
  });
  return {receive, active: () => Boolean(revision)};
}
