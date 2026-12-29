"use strict";

// The toolbox button at the top right opens a floating window for add-on tools
// and collapses it back to the button. The window can be dragged by its title bar.
function toolboxControl(bridge) {
  const button = document.getElementById("toolbox");
  const panel = document.getElementById("tools");
  const header = panel.querySelector("header");
  const collapse = document.getElementById("toolsCollapse");
  const switches = {sky: document.getElementById("toolSky"), orbits: document.getElementById("toolOrbits")};
  // Each tool's switch asks the host to change that one setting; the host echoes the result.
  for (const [tool, box] of Object.entries(switches))
    box.addEventListener("change", () => bridge.postMessage({tool, on: box.checked}));
  let drag;

  function open(on, focus) {
    panel.hidden = !on;
    button.setAttribute("aria-expanded", String(on));
    if (on) keepInside();
    if (focus) (on ? collapse : button).focus();
  }

  function keepInside() {
    if (!panel.style.left) return;
    const box = panel.getBoundingClientRect();
    panel.style.left = Math.max(0, Math.min(innerWidth - box.width, box.left)) + "px";
    panel.style.top = Math.max(0, Math.min(innerHeight - 32, box.top)) + "px";
  }

  button.addEventListener("click", () => open(panel.hidden, true));
  collapse.addEventListener("click", () => open(false, true));
  panel.addEventListener("keydown", e => {
    if (e.key !== "Escape") return;
    e.stopPropagation();
    open(false, true);
  });
  header.addEventListener("pointerdown", e => {
    if (e.button !== 0 || e.target.closest("button")) return;
    const box = panel.getBoundingClientRect();
    drag = {id: e.pointerId, dx: e.clientX - box.left, dy: e.clientY - box.top};
    header.setPointerCapture(e.pointerId);
  });
  header.addEventListener("pointermove", e => {
    if (drag?.id !== e.pointerId) return;
    panel.style.right = "auto";
    panel.style.left = e.clientX - drag.dx + "px";
    panel.style.top = e.clientY - drag.dy + "px";
    keepInside();
  });
  for (const type of ["pointerup", "pointercancel", "lostpointercapture"])
    header.addEventListener(type, e => { if (drag?.id === e.pointerId) drag = undefined; });
  addEventListener("resize", keepInside);
  return {
    open,
    // Follow the host settings: the MACE ribbon or menu enables the toolbox itself.
    setOptions(o) {
      button.hidden = !o.toolbox;
      if (!o.toolbox) open(false, panel.contains(document.activeElement));
      switches.sky.checked = Boolean(o.sky);
      switches.orbits.checked = Boolean(o.orbits);
    },
  };
}
