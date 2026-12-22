using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BSI.MACE.PlugInNS;
using BSI.Avalonia.Controls;
using BSI.MapEngine.Controls.TiledMapControl;
using BSI.MapEngine.Controls.TiledMapControl.MapViewer;

namespace MaceGlobe;

internal sealed class GlobePresenter : IDisposable
{
    private readonly IMACEPlugInHost host;
    private readonly IMACEPlugInHostAvalonia ui;
    private readonly IDisposable opened;
    private readonly IDisposable pressed;
    private readonly IDisposable keyed;
    // Attached to the MACE map unless the operator switches to a separate window.
    private bool preferEmbedded = true;
    public GlobeOptions Options { get; } = new();
    public bool IsOpen => surface != null;
    public bool Primary => surface == null ? preferEmbedded : target != null;
    // Raised when the globe opens, closes or changes container.
    public event Action? StateChanged;
    private WeakReference<Window>? owner;
    private Window? floating;
    private MapViewerView? target;
    private GlobeLayout? layout;
    public bool Split { get; private set; }

    public void ToggleSplit()
    {
        Split = !Split;
        layout?.SetSplit(Split);
        StateChanged?.Invoke();
    }
    private Control? modalHost;
    private TopLevel? mapRoot;
    private BackstageMenu[] backstageMenus = [];
    private readonly DispatcherTimer overlayTimer = new() { Interval = TimeSpan.FromMilliseconds(32) };
    private GlobeSurface? surface;
    private bool disposed;

    public GlobePresenter(IMACEPlugInHost host, IMACEPlugInHostAvalonia ui)
    {
        overlayTimer.Tick += UpdateOverlayVisibility;
        this.host = host;
        this.ui = ui;
        // MACE may host Avalonia without a classic desktop lifetime.
        keyed = InputElement.KeyDownEvent.AddClassHandler<Window>(
            (w, _) => Remember(w), RoutingStrategies.Tunnel, handledEventsToo: true);
        opened = Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) => Remember(w));
        pressed = InputElement.PointerPressedEvent.AddClassHandler<Window>(
            (w, _) => Remember(w), RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private readonly List<IDisposable> menuContributors = [];

    public void RegisterMapMenus()
    {
        if (disposed || menuContributors.Count != 0) return;
        void Contribute(IMapMenuOpeningContext context)
        {
            if (disposed || NativeMenu.Reading || context.WindowId != "mainwindow") return;
            List<MapMenuItem> items = [];
            if (target == null)
                items.Add(new() { Id = "MaceGlobe.Primary", Label = "Open MACE Globe attached to MACE" });
            // Beside an open globe, the native map offers the same layout and link toggles.
            List<MapMenuItem> views = [];
            if (target != null) views.Add(new() { Id = "MaceGlobe.Split", Label = "Side by side", IsChecked = Split });
            if (surface != null) views.Add(new() { Id = "MaceGlobe.Link", Label = "Link views", IsChecked = Options.Linked });
            if (views.Count > 0) items.Add(new() { Id = "MaceGlobe.Views", Label = "MACE Globe", Children = views });
            context.AddItems(items, id => Dispatcher.UIThread.Post(() =>
            {
                if (disposed) return;
                switch (id)
                {
                    case "MaceGlobe.Primary" when target == null: Present(true); break;
                    case "MaceGlobe.Split" when target != null: ToggleSplit(); break;
                    case "MaceGlobe.Link" when surface != null: Options.ToggleLink(); break;
                }
            }));
        }
        try
        {
            var menus = host.MapMenu;
            menuContributors.Add(menus.AddMapMenuContributor(this, Contribute));
            menuContributors.Add(menus.AddEntityMenuContributor(this, Contribute));
            menuContributors.Add(menus.AddSelectionMenuContributor(this, Contribute));
            menuContributors.Add(menus.AddAggregateMenuContributor(this, Contribute));
        }
        catch { /* A host without contributor support still has the ribbon. */ }
    }

    private void Remember(Window w)
    {
        if (w.GetType().FullName == "RW_ACE.Windows.Main.MaceMainWindow")
            owner = new(w);
    }

    private Window? MainWindow()
    {
        var handle = ui.VisibleMainWindowHandle;
        if (handle == 0) return null;
        Window? main = null;
        owner?.TryGetTarget(out main);
        if (main?.TryGetPlatformHandle()?.Handle != handle)
            main = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?
                .Windows.FirstOrDefault(w => w.TryGetPlatformHandle()?.Handle == handle);
        return main;
    }

    // The main MACE map control, read for its imagery engine and overlay shapes.
    private TiledMapControl? FindControl() => disposed ? null :
        (target ?? FindMap())?.MapControl;

    private MapViewerView? FindMap()
    {
        var main = MainWindow();
        if (main is null) return null;
        var maps = main.GetVisualDescendants().OfType<MapViewerView>()
            .Where(c => c.IsEffectivelyVisible &&
                        c.Bounds.Width >= 360 && c.Bounds.Height >= 240).Take(2).ToArray();
        return maps.Length == 1 ? maps[0] : null;
    }

    public void Show()
    {
        if (disposed) return;
        if (floating != null) floating.Activate();
        else if (target != null) Close();
        else Present(preferEmbedded);
    }

    public void Toggle()
    {
        if (disposed) return;
        if (surface != null) Close();
        else Present(preferEmbedded);
    }

    public void SetPrimary(bool primary)
    {
        if (disposed) return;
        preferEmbedded = primary;
        if (surface != null && primary != (target != null)) Present(primary);
        else StateChanged?.Invoke();
    }

    public void ArmCatalog() => surface?.ArmCatalog();

    public void Act(string action) => surface?.Act(action);

    private void Close()
    {
        Clear();
        StateChanged?.Invoke();
    }

    private void Present(bool embed)
    {
        if (disposed) return;
        var map = embed ? FindMap() : null;
        if (map != null && (AdornerLayer.GetAdornerLayer(map) == null || AdornerLayer.GetAdorner(map) != null))
            map = null;
        if (embed && map == null && floating != null)
        {
            floating.Title = "MACE Globe — single visible map unavailable. Click the MACE ribbon and retry.";
            return;
        }
        Clear();
        if (map != null)
        {
            target = map;
            surface = new GlobeSurface(host, Options, FindControl);
            map.DetachedFromVisualTree += MapDetached;
            try
            {
                mapRoot = TopLevel.GetTopLevel(map) ?? throw new InvalidOperationException("Map detached");
                backstageMenus = mapRoot.GetVisualDescendants().OfType<BackstageMenu>().ToArray();
                modalHost = mapRoot.GetVisualDescendants()
                    .OfType<Control>().FirstOrDefault(c => c.GetType().Name == "ModalHost");
                if (modalHost == null) throw new InvalidOperationException("Missing MACE dialog host");
                var embedded = surface;
                surface.BindCursor(mapRoot, () => Dispatcher.UIThread.Post(() =>
                {
                    if (!disposed && surface == embedded) Close();
                }), () => Split, () => Dispatcher.UIThread.Post(() =>
                {
                    if (!disposed && surface == embedded) ToggleSplit();
                }));
                layout = new GlobeLayout(map.MapControl ?? throw new InvalidOperationException("Missing map control"), surface, Split);
                AdornerLayer.SetAdorner(map, layout);
                UpdateOverlayVisibility(null, EventArgs.Empty);
                overlayTimer.Start();
                preferEmbedded = true;
                StateChanged?.Invoke();
                return;
            }
            catch { Clear(); }
        }
        if (!embed) preferEmbedded = false;
        surface = new GlobeSurface(host, Options, FindControl);
        var window = new Window
        {
            Title = embed ? "MACE Globe — cannot attach to the MACE map. Click the MACE ribbon and retry." : "MACE Globe",
            Width = 1100, Height = 740, Content = surface
        };
        floating = window;
        window.Closed += (_, _) =>
        {
            if (floating != window) return;
            floating = null;
            Close();
        };
        window.Show();
        StateChanged?.Invoke();
    }

    private void Restore()
    {
        var previous = surface;
        Dispatcher.UIThread.Post(() => { if (surface == previous) Close(); });
    }

    private void MapDetached(object? sender, VisualTreeAttachmentEventArgs args) => Restore();

    private readonly GlobeClip clip = new();

    private IEnumerable<Visual> Overlays()
    {
        foreach (var menu in backstageMenus)
            if (menu.IsOpen) yield return menu;
        foreach (var popup in mapRoot!.OpenedPopups)
            if (popup.IsOpen && popup.Child is Visual child) yield return child;
        foreach (var dialog in modalHost!.GetVisualDescendants())
        {
            if (dialog.GetType().Name != "ModalDialog" || !dialog.IsEffectivelyVisible) continue;
            // The outer dialog spans the entire dimmed host. Clip only its content panel.
            var panel = dialog.GetVisualDescendants()
                .Where(v => v.IsEffectivelyVisible && v.Bounds.Width > 0 && v.Bounds.Height > 0 &&
                    (v.Bounds.Width < dialog.Bounds.Width - 8 || v.Bounds.Height < dialog.Bounds.Height - 8))
                .MaxBy(v => v.Bounds.Width * v.Bounds.Height);
            if (panel != null) yield return panel;
        }
    }

    private void UpdateOverlayVisibility(object? sender, EventArgs args)
    {
        if (modalHost == null || surface == null || layout == null || mapRoot == null) return;
        clip.Update(layout, surface, mapRoot, Overlays());
    }
    private void Clear()
    {
        overlayTimer.Stop();
        clip.Reset();
        modalHost = null;
        mapRoot = null;
        backstageMenus = [];
        var old = surface;
        surface = null;
        if (target is { } map)
        {
            target = null;
            map.DetachedFromVisualTree -= MapDetached;
            layout?.Dispose();
            if (layout != null && AdornerLayer.GetAdorner(map) == layout)
                AdornerLayer.SetAdorner(map, null);
            layout = null;
        }
        var window = floating;
        floating = null;
        old?.Dispose();
        window?.Close();
    }

    public void Dispose()
    {
        disposed = true;
        foreach (var registration in menuContributors)
        {
            try { registration.Dispose(); } catch { /* Map already closed. */ }
        }
        menuContributors.Clear();
        opened.Dispose();
        pressed.Dispose();
        keyed.Dispose();
        Clear();
    }
}
