using Avalonia.Threading;
using BSI.MACE.PlugInNS;
using SubItem = BSI.MACE.PlugInNS.IMACEPlugInHostAvalonia.ButtonSubItemInfo;

namespace MaceGlobe;

public sealed class MaceGlobePlugIn : IMACEPlugIn
{
    private IMACEPlugInHost? host;
    private GlobePresenter? presenter;
    public string Name => "MACE Globe";

    public bool Initialize(IMACEPlugInHost value)
    {
        if (value is not IMACEPlugInHostAvalonia ui) return false;
        var root = Path.GetDirectoryName(typeof(MaceGlobePlugIn).Assembly.Location)!;
        var dependency = Path.Combine(root, "MaceGlobe", "Microsoft.Web.WebView2.Core.dll");
        if (File.Exists(dependency))
            System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(GetType().Assembly)!
                .LoadFromAssemblyPath(dependency);
        host = value;
        presenter = new GlobePresenter(value, ui);
        var added = Register(ui, presenter);
        if (!added) { Close(); return false; }
        presenter.StateChanged += Refresh;
        presenter.Options.Changed += Refresh;
        var active = presenter;
        Dispatcher.UIThread.Post(() => DispatcherTimer.Run(() =>
        {
            if (host is null || presenter != active) return false;
            if (!host.IsInitializationComplete) return true;
            // The globe never opens by itself. The operator starts it from the ribbon or a map menu.
            active.RegisterMapMenus();
            return false;
        }, TimeSpan.FromSeconds(1)));
        return added;
    }

    // The host draws a button that has an icon without a caption, so this text is the tooltip only.
    private const string ButtonText = "Globe Plugin";
    private static readonly MaceButtonIcon? Icon = LoadIcon();

    private static MaceButtonIcon? LoadIcon()
    {
        using var source = typeof(MaceGlobePlugIn).Assembly.GetManifestResourceStream("MaceGlobe.RibbonIcon.svg");
        if (source is null) return null;
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        return MaceButtonIcon.FromSvgBytes(bytes.ToArray());
    }

    // The ribbon button opens or closes the globe. Its dropdown holds every view setting.
    private bool Register(IMACEPlugInHostAvalonia ui, GlobePresenter globe)
    {
        var o = globe.Options;
        SubItem Item(string name, string text, string description, Action action, bool check = false, bool enabled = true) => new()
        {
            Name = "MaceGlobe." + name, Text = text, Description = description, Checked = check, Enabled = enabled,
            Callback = () => Dispatcher.UIThread.Post(() => { if (presenter == globe) action(); })
        };
        return ui.AddOrUpdateButtons(this, "View", ButtonText, ButtonText, Icon!, Show,
            Item("Open", "Show globe", "Open or close the MACE Globe view", globe.Toggle, globe.IsOpen),
            Item("Primary", "Attach to MACE", "Show the globe in place of the MACE map instead of in its own window",
                () => globe.SetPrimary(!globe.Primary), globe.Primary),
            Item("Split", "Side by side", "Show the native map on the left and globe on the right",
                globe.ToggleSplit, globe.Split, globe.Primary),
            Item("Link", "Link views", "Follow the center and approximate scale of either map, starting from MACE",
                o.ToggleLink, o.Linked),
            Item("AddCatalog", "Add selected platform", "Place the selected Mission Builder entry with the next globe click", globe.ArmCatalog, enabled: globe.IsOpen && globe.Primary),
            Item("Three", "3D view", "Show the mission on a 3D globe", () => o.SetThree(true), o.Three),
            Item("Two", "2D view", "Show the mission on a flat map", () => o.SetThree(false), !o.Three),
            Item("Map", "MACE map", "Drape the MACE map layers over the globe", o.ToggleMap, o.Map),
            Item("Overlays", "MACE overlays", "Show the icons, labels and graphics from the MACE map, following the MACE layer manager",
                o.ToggleOverlays, o.Overlays),
            Item("Terrain", "MACE terrain", "Shape the globe with MACE elevation data", o.ToggleTerrain, o.Terrain),
            Item("Sky", "Sky and sunlight", "Show stars, the sun and moon, and light the globe for the MACE mission time", o.ToggleSky, o.Sky),
            Item("Pad", "Camera controls", "Show on-screen pan, zoom, turn and tilt buttons", o.TogglePad, o.Pad),
            Item("Fit", "Fit mission", "Move the camera to show every platform", () => globe.Act("fit"), enabled: globe.IsOpen),
            Item("World", "World view", "Move the camera back to the whole globe", () => globe.Act("home"), enabled: globe.IsOpen));
    }

    private void Refresh() => Dispatcher.UIThread.Post(() =>
    {
        if (host is IMACEPlugInHostAvalonia ui && presenter is { } globe) Register(ui, globe);
    });

    public void Show() => Dispatcher.UIThread.Post(() => presenter?.Show());

    public void Close()
    {
        var ui = host as IMACEPlugInHostAvalonia;
        var previous = presenter;
        if (previous != null)
        {
            previous.StateChanged -= Refresh;
            previous.Options.Changed -= Refresh;
        }
        presenter = null;
        host = null;
        Dispatcher.UIThread.Post(() =>
        {
            previous?.Dispose();
            ui?.RemoveButton(this);
        });
    }
}
