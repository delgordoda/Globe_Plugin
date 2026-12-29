"use strict";

// Stars, sun, moon and day/night lighting, driven only by the mission time and
// subsolar point MACE sends. Until a valid frame arrives, and after a reset,
// nothing here is shown, so the PC clock never sets the sky.
function skyControl(C, scene, clock) {
  const globe = scene.globe;
  scene.skyBox = C.SkyBox.createEarthSkyBox();
  scene.sun = new C.Sun();
  scene.moon = new C.Moon();
  clock.shouldAnimate = false;
  const neutral = scene.light;
  const sunlight = new C.DirectionalLight({direction: new C.Cartesian3(0, 0, -1)});
  const caption = document.getElementById("moon");
  let enabled = true;
  let state;

  const range = (v, low, high) => typeof v === "number" && Number.isFinite(v) && v >= low && v <= high;
  function valid(sky) {
    if (!sky || typeof sky !== "object" || !range(sky.t, -8.64e15, 8.64e15)) return undefined;
    if (!Array.isArray(sky.sun) || sky.sun.length !== 2 || !range(sky.sun[0], -90, 90) || !range(sky.sun[1], -180, 180))
      return undefined;
    if (sky.moon != null && !range(sky.moon, 0, 1)) return undefined;
    return {t: sky.t, lat: sky.sun[0], lon: sky.sun[1], moon: sky.moon ?? undefined};
  }

  function apply() {
    const on = enabled && state !== undefined;
    scene.skyBox.show = scene.sun.show = scene.moon.show = on;
    // Lighting and the atmosphere's day side follow the MACE sun only in 3D.
    const lit = on && scene.mode === C.SceneMode.SCENE3D;
    globe.enableLighting = globe.dynamicAtmosphereLighting = lit;
    scene.light = lit ? sunlight : neutral;
    if (on && state.moon !== undefined) {
      // MACE reports the position in the 29.5-day cycle; 0 is taken as new moon.
      const percent = Math.round(50 * (1 - Math.cos(2 * Math.PI * state.moon)));
      caption.textContent = `Moon ${percent}% lit`;
      caption.hidden = false;
    } else caption.hidden = true;
    scene.requestRender();
  }

  scene.morphComplete.addEventListener(apply);
  apply();

  return {
    enable(on) {
      if (enabled === on) return;
      enabled = on;
      apply();
    },
    receive(sky) {
      const next = valid(sky);
      if (next === undefined) {
        if (state !== undefined) { state = undefined; apply(); }
        return;
      }
      if (state && state.t === next.t && state.lat === next.lat && state.lon === next.lon && state.moon === next.moon) return;
      state = next;
      // The sun disc, moon and stars are placed by Cesium for this instant.
      clock.currentTime = C.JulianDate.fromDate(new Date(next.t), clock.currentTime);
      // Light travels away from the subsolar point MACE computes.
      const lat = C.Math.toRadians(next.lat), lon = C.Math.toRadians(next.lon);
      sunlight.direction = new C.Cartesian3(-Math.cos(lat) * Math.cos(lon), -Math.cos(lat) * Math.sin(lon), -Math.sin(lat));
      apply();
    },
  };
}
