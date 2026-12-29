// Exposes the SGP4 functions of the packaged satellite.js modules to the classic page scripts.
// Only the propagation, element-set and transform modules are shipped and loaded.
import {twoline2satrec} from "./satellite/io.js";
import {propagate, gstime} from "./satellite/propagation.js";
import {eciToGeodetic} from "./satellite/transforms.js";

window.sgp4 = Object.freeze({twoline2satrec, propagate, gstime, eciToGeodetic});
