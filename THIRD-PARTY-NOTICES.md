# Licensing and third-party notices

The original MACE Globe source code, documentation text and ribbon icon are licensed under the [Apache License 2.0](LICENSE). Everything listed below keeps its own terms.

## Included in this repository and the release

| Component | Version | License | Where it is |
| --- | --- | --- | --- |
| [CesiumJS](https://github.com/CesiumGS/cesium) | 1.148.1 | [Apache 2.0](LICENSE-CesiumJS.md) | `compiled/MaceGlobe/www/cesium` |
| [milsymbol](https://github.com/spatialillusions/milsymbol) | 3.0.6 | [MIT](LICENSE-milsymbol.txt) | `compiled/MaceGlobe/www/milsymbol.js` |
| [satellite.js](https://github.com/shashwatak/satellite-js) | 7.2.0 | [MIT](LICENSE-satellite.js.md) | `compiled/MaceGlobe/www/satellite` (SGP4 modules only) |
| [Microsoft Edge WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.3537.50) | 1.0.3537.50 | [BSD-style](LICENSE-WebView2.txt) | `compiled/MaceGlobe/Microsoft.Web.WebView2.Core.dll` |

CesiumJS bundles other libraries, images and data under their own licenses. [LICENSE-CesiumJS.md](LICENSE-CesiumJS.md) and [ThirdParty.json](compiled/MaceGlobe/notices/ThirdParty.json) list them. The bundled Natural Earth II base map is public domain data from [Natural Earth](https://www.naturalearthdata.com/).

These license texts and the MACE Globe license ship with the plug-in in `MaceGlobe\notices`.

## Battlespace Simulations material

Battlespace Simulations and MACE are registered trademarks of Battlespace Simulations, Inc. (BSI). The Apache License does not cover the following:

- **[MACE Developers API Guide](docs/MACE%20Developers%20API%20Guide.pdf):** Copyright (c) 2022 Battlespace Simulations, Inc. All rights reserved.
- **Screenshots in the [guide](docs/guide/MACE-Globe-Guide.html):** the MACE interface and icons belong to BSI. Map imagery belongs to its providers.

Contact BSI about reusing its material.

## Required but not included

- **MACE 2026** is commercial software under BSI's license agreement. You need your own licensed installation to build or run MACE Globe. The project references assemblies from that installation, including third-party libraries that ship with MACE, and does not redistribute them.
- **Microsoft Edge WebView2 Runtime** comes from Microsoft under its own terms.

BSI's agreement states that MACE is subject to U.S. export control laws. You are responsible for following the terms that apply to you.
