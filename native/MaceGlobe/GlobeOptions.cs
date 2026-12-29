namespace MaceGlobe;

// View settings chosen from the MACE ribbon menu. They outlive the globe view,
// so switching between the primary map and the floating window keeps them.
internal sealed class GlobeOptions
{
    public bool Linked { get; private set; }
    public void ToggleLink() { Linked = !Linked; Changed?.Invoke(); }
    public bool Three { get; private set; } = true;
    public bool Map { get; private set; } = true;
    public bool Terrain { get; private set; } = true;
    public bool Pad { get; private set; } = true;
    public bool Overlays { get; private set; } = true;
    public bool Toolbox { get; private set; } = true;
    public bool Sky { get; private set; } = true;
    public bool Orbits { get; private set; } = true;
    public event Action? Changed;

    public void SetThree(bool on) { if (Three != on) { Three = on; Changed?.Invoke(); } }
    public void ToggleMap() { Map = !Map; Changed?.Invoke(); }
    public void ToggleTerrain() { Terrain = !Terrain; Changed?.Invoke(); }
    public void ToggleOverlays() { Overlays = !Overlays; Changed?.Invoke(); }
    public void TogglePad() { Pad = !Pad; Changed?.Invoke(); }
    public void ToggleToolbox() { Toolbox = !Toolbox; Changed?.Invoke(); }
    public void SetSky(bool on) { if (Sky != on) { Sky = on; Changed?.Invoke(); } }
    public void SetOrbits(bool on) { if (Orbits != on) { Orbits = on; Changed?.Invoke(); } }
    // Tools run only while the toolbox that hosts them is enabled.
    public bool SkyActive => Toolbox && Sky;
    public bool OrbitsActive => Toolbox && Orbits;

    public string Json
    {
        get
        {
            static string B(bool value) => value ? "true" : "false";
            return $"{{\"options\":{{\"three\":{B(Three)},\"map\":{B(Map)},\"terrain\":{B(Terrain)},\"pad\":{B(Pad)},\"overlays\":{B(Overlays)},\"toolbox\":{B(Toolbox)},\"sky\":{B(Sky)},\"orbits\":{B(Orbits)}}}}}";
        }
    }
}
