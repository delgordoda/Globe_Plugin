# ARMOR content and MACE Globe

Reviewed BSI?s ARMOR Content Project Getting Started guide v0.92 and the Unity package in the local UnityContentProject download without importing assets.

The project builds Unity Addressables for entity prefabs and terrain. Geographic.cs, NativeOrigin.cs and TerrainTileID.cs provide references for geographic coordinates, local origins and terrain tile indexing. The inspected package did not expose a live MACE waypoint, loiter or context menu adapter. Use the MACE mission and active GIS provider for those heights.

For future 3D symbols, first check whether BSI supplies licensed source models or glTF equivalents and a mapping from MACE platform types to prefabs. Compare model axes, scale and pivot against the Unity prefab before placing it at a MACE pose. CesiumJS cannot load Unity Addressables directly. No Unity runtime or BSI assets were added to the plug-in.
