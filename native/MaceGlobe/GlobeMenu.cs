using BSI.MACE.PlugInNS;

namespace MaceGlobe;

// MACE accepts a plug-in-owned tree. Native actions are reachable only through its ItemInvoked event.
internal sealed class GlobeMenu(IMACEPlugInHost host, GlobeOptions options, Action<string> camera, Action originalMap, Action armCatalog, Func<bool> split, Action toggleSplit, Func<BSI.MapEngine.Controls.TiledMapControl.TiledMapControl?> viewer) : IDisposable
{
    private IMapMenuSession? session;
    private NativeMenu? activeTree;
    private Action<string>? onPick;

    private static MapMenuItem Leaf(string id, string label, bool? check = null) =>
        new() { Id = id, Label = label, IsChecked = check };

    public void Open(string? request = null)
    {
        Dispose();
        try
        {
            if (!host.MapMenu.IsReady) return;
            var mission = host.Mission;
            var map = viewer();
            var selected = MapSelection.Current(mission);
            var count = selected.Count;
            var callbacks = activeTree = new NativeMenu();
            var native = callbacks.Read(map, selected, request);
            if (native.Count > 0) native.Add(MapMenuItem.Separator());
            session = host.MapMenu.Show(new MapMenuRequest
            {
                Owner = this, Id = "MaceGlobe.View", WindowId = "mainwindow",
                Items = [
                    .. native,
                    new MapMenuItem { Id = "globe", Label = "MACE Globe", Children = [
                        Leaf("addCatalog", "Add selected platform"),
                        .. (count == 0 ? Array.Empty<MapMenuItem>() : new[] {
                            new MapMenuItem { Id = "selection", Label = $"Selected platforms ({count})", Children = [
                                Leaf("focusSelection", "Zoom to selection"), Leaf("clearSelection", "Clear selection")
                            ] }
                        }),
                        new MapMenuItem { Id = "view", Label = "View", Children = [
                            Leaf("3d", "3D view", options.Three), Leaf("2d", "2D view", !options.Three),
                            Leaf("fit", "Fit mission"), Leaf("home", "World view")
                        ] },
                        new MapMenuItem { Id = "layers", Label = "Map layers", Children = [
                            Leaf("map", "MACE map", options.Map), Leaf("terrain", "MACE terrain", options.Terrain),
                            Leaf("overlays", "MACE overlays", options.Overlays)
                        ] },
                        Leaf("split", "Side by side", split()),
                        Leaf("link", "Link views", options.Linked),
                        Leaf("controls", "Camera controls", options.Pad),
                        Leaf("toolbox", "Toolbox", options.Toolbox),
                        Leaf("original", "Return to MACE map")
                    ] }
                ]
            });
            var opened = session;
            onPick = id =>
            {
                if (opened != session) return;
                if (!callbacks.TryTake(id, out var action)) { Pick(id); return; }
                try
                {
                    if (!ReferenceEquals(host.Mission, mission) || !ReferenceEquals(viewer(), map) ||
                        mission.State is BSI.MACE.IMission.StateEnum.Reset or BSI.MACE.IMission.StateEnum.Loading ||
                        !selected.SetEquals(MapSelection.Current(mission))) return;
                    action?.Invoke();
                }
                catch
                {
                    try { host.DisplayNotification("MACE Globe", "Menu action could not be confirmed. Check MACE before retrying."); }
                    catch { /* Host shutting down. */ }
                }
            };
            opened.ItemInvoked += onPick;
            opened.Closed += Dispose;
        }
        catch { Dispose(); }
    }

    private void Pick(string id)
    {
        switch (id)
        {
            case "addCatalog": armCatalog(); break;
            case "original": originalMap(); break;
            case "3d": options.SetThree(true); break;
            case "2d": options.SetThree(false); break;
            case "clearSelection": MapSelection.Clear(host); break;
            case "focusSelection": case "fit": case "home": camera(id); break;
            case "map": options.ToggleMap(); break;
            case "terrain": options.ToggleTerrain(); break;
            case "overlays": options.ToggleOverlays(); break;
            case "toolbox": options.ToggleToolbox(); break;
            case "split": toggleSplit(); break;
            case "link": options.ToggleLink(); break;
            case "controls": options.TogglePad(); break;
        }
    }

    public void Dispose()
    {
        var old = session;
        session = null;
        var tree = activeTree;
        activeTree = null;
        if (old == null) { tree?.Dispose(); return; }
        old.ItemInvoked -= onPick;
        old.Closed -= Dispose;
        onPick = null;
        try { old.Dispose(); }
        catch { /* Host window already closed. */ }
        finally { tree?.Dispose(); }
    }
}
