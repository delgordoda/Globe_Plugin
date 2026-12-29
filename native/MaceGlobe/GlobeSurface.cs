using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Platform;
using Avalonia.Threading;
using BSI.MACE.PlugInNS;
using BSI.MapEngine.Controls.TiledMapControl;
using Microsoft.Web.WebView2.Core;


namespace MaceGlobe;

internal sealed class GlobeSurface : UserControl, IDisposable
{
    private const string Domain = "mace-globe.invalid";
    private const string Page = "https://" + Domain + "/index.html";
    private readonly NativeWebView view = new();
    internal NativeWebView Browser => view;
    // Hidden while the globe is healthy, so the pane shows only the map.
    private readonly TextBlock status = new() { IsVisible = false };

    private void Problem(string? text)
    {
        status.Text = text ?? "";
        status.IsVisible = text != null;
    }
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly IMACEPlugInHost host;
    private CoreWebView2? core;
    private bool closed;
    private int sequence;
    private bool waiting;
    private long sentAt;
    private readonly TerrainReader terrain;
    private readonly CursorReadout cursor = new();
    private readonly MapImagery imagery;
    private readonly OverlayReader overlays;
    private bool overlaysShown;
    private readonly GlobeOptions options;
    private readonly BeamReader beams = new();
    private readonly ViewLink link;
    private readonly DispatcherTimer linkTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private bool three;

    private void SyncView()
    {
        try
        {
            if (options.Linked && PlacementPage() != null && (!waiting || Environment.TickCount64 - sentAt < 3000))
                link.Poll();
            else link.Clear();
        }
        catch { link.Clear(); }
    }

    private void ClearBeams()
    {
        var visible = beams.HasBeams;
        beams.Reset();
        if (!visible || closed || core?.Source != Page) return;
        try { core.PostWebMessageAsJson("""{"beams":[]}"""); }
        catch { /* The page may already be closing. */ }
    }

    private void SyncBeams()
    {
        if (!options.Three || !options.Overlays) return;
        try
        {
            var page = PlacementPage();
            if (page == null || (waiting && Environment.TickCount64 - sentAt >= 3000))
            {
                ClearBeams();
                return;
            }
            if (beams.Read(overlays.Store()) is { } message) page.PostWebMessageAsJson(message);
        }
        catch { ClearBeams(); }
    }

    private TiledMapControl? brightnessSource;
    private float? sentBrightness;

    private void BrightnessChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TiledMapControl.BrightnessProperty) return;
        try { SendBrightness(); }
        catch { sentBrightness = null; } // Retry on the next frame without interrupting the host.
    }

    private void WatchBrightness(TiledMapControl? source)
    {
        if (brightnessSource == source) return;
        if (brightnessSource != null) brightnessSource.PropertyChanged -= BrightnessChanged;
        brightnessSource = source;
        if (source != null) source.PropertyChanged += BrightnessChanged;
    }

    private void SendBrightness()
    {
        if (closed || !timer.IsEnabled || core?.Source != Page) return;
        var value = brightnessSource?.Brightness ?? 1f;
        if (!float.IsFinite(value)) return;
        value = Math.Clamp(value, 0f, 1f);
        if (sentBrightness == value) return;
        core.PostWebMessageAsJson(System.Text.Json.JsonSerializer.Serialize(new { brightness = value }));
        sentBrightness = value;
    }

    private string? scheme;
    private int revision;
    private long revisionAt;
    private bool schemeSent;
    private GlobeMenu? menu;
    private BuilderPlacement? placement;

    private CoreWebView2? PlacementPage()
    {
        if (closed || !timer.IsEnabled || core?.Source != Page ||
            host.Mission.State is BSI.MACE.IMission.StateEnum.Loading or BSI.MACE.IMission.StateEnum.Reset) return null;
        return core;
    }

    private readonly Func<TiledMapControl?> viewer;
    internal void BindCursor(TopLevel root, Action originalMap, Func<bool> split, Action toggleSplit)
    {
        cursor.Bind(root);
        overlays.Drag = new GlobeDrag(root);
        placement = new(root, view, PlacementPage, () => host.Mission, text => host.DisplayNotification("MACE Globe", text));
        menu = new GlobeMenu(host, options, Act, originalMap, ArmCatalog, split, toggleSplit, viewer);
    }

    public GlobeSurface(IMACEPlugInHost host, GlobeOptions options, Func<TiledMapControl?> mapControl)
    {
        viewer = mapControl;
        link = new(mapControl, json =>
        {
            if (!closed && timer.IsEnabled && core?.Source == Page) core.PostWebMessageAsJson(json);
        });
        linkTimer.Tick += (_, _) => { if (options.Linked) SyncView(); SyncBeams(); };
        view.SizeChanged += (_, _) => link.Invalidate();
        imagery = new(() => mapControl()?.Engine);
        overlays = new(mapControl);
        this.options = options;
        options.Changed += SendOptions;
        Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#142434"));
        Foreground = Avalonia.Media.Brushes.White;
        this.host = host;
        terrain = new(() => host.Mission, json => core?.PostWebMessageAsJson(json));
        DockPanel.SetDock(status, Dock.Bottom);
        Content = new DockPanel { Children = { status, view } };
        view.EnvironmentRequested += (_, e) =>
        {
            if (e is WindowsWebView2EnvironmentRequestedEventArgs settings)
            {
                settings.UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaceGlobe", "WebView2");
                settings.IsInPrivateModeEnabled = true;
            }
        };
        view.AdapterCreated += OnCreated;
        timer.Tick += Publish;
    }

    public void Dispose()
    {
        closed = true;
        WatchBrightness(null);
        placement?.Dispose();
        placement = null;
        menu?.Dispose();
        menu = null;
        options.Changed -= SendOptions;
        timer.Stop(); linkTimer.Stop(); link.Clear(); beams.Reset(); terrain.Clear(); imagery.Clear(); overlays.Clear();
        view.AdapterCreated -= OnCreated;
        if (core != null) core.WebMessageReceived -= Receive;
        core = null;
        Content = null;
    }

    private void OnCreated(object? sender, WebViewAdapterEventArgs args)
    {
        if (closed) return;
        try
        {
            var folder = Path.Combine(Path.GetDirectoryName(typeof(GlobeSurface).Assembly.Location)!, "www");
            var installed = Path.Combine(Path.GetDirectoryName(folder)!, "MaceGlobe", "www");
            if (Directory.Exists(installed)) folder = installed;
            if (!File.Exists(Path.Combine(folder, "index.html")) ||
                args.TryGetPlatformHandle() is not IWindowsWebView2PlatformHandle handle)
                throw new InvalidOperationException();
            core = CoreWebView2.CreateFromComICoreWebView2(handle.CoreWebView2);
            if (placement != null) BuilderPlacement.UseHostDrops(handle.CoreWebView2Controller);
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.SetVirtualHostNameToFolderMapping(Domain, folder, CoreWebView2HostResourceAccessKind.Deny);
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.NavigationStarting += (_, e) =>
            {
                e.Cancel = e.Uri != Page;
                timer.Stop(); linkTimer.Stop(); link.Clear(); beams.Reset(); terrain.Clear();
            };
            core.WebMessageReceived += Receive;
            core.Navigate(Page);
        }
        catch { Problem("Cannot initialize WebView2. Check runtime and packaged globe files."); }
    }

    private void Receive(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (closed || e.Source != Page || core?.Source != Page) return;
        var message = e.WebMessageAsJson;
        if (message.Length < 160 && message.StartsWith("{\"viewport\":", StringComparison.Ordinal))
        {
            try { if (options.Linked && PlacementPage() != null) link.Receive(message); }
            catch { /* Ignore invalid data or a disappearing map. */ }
            return;
        }
        var resize = message.StartsWith("{\"resize\":", StringComparison.Ordinal);
        if (message.Length < 160 && (resize || message.StartsWith("{\"move\":", StringComparison.Ordinal)))
        {
            try
            {
                if (PlacementPage() != null && options.Overlays && placement is { IsPlacing: false } &&
                    viewer() is { } map && overlays.Drag is { } drag && !drag.Drop(map, message, resize) && !resize)
                    host.DisplayNotification("MACE Globe", "Move cancelled. Check the current map tool and target.");
            }
            catch { Problem("Could not confirm the move. Check the map before retrying."); }
            return;
        }
        if (message.Length < 160 && message.StartsWith("{\"placement\":", StringComparison.Ordinal))
        {
            placement?.Click(message);
            return;
        }
        if (message.StartsWith("{\"selection\":", StringComparison.Ordinal))
        {
            if (timer.IsEnabled && menu != null) MapSelection.Receive(host, message);
            return;
        }
        if (message.Length < 256 && message.StartsWith("{\"contextMenu\":", StringComparison.Ordinal))
        {
            if (timer.IsEnabled && placement?.CancelPlacement() != true) menu?.Open(message);
            return;
        }
        // Tool switches from the toolbox are matched exactly; nothing else in a tool message is accepted.
        switch (message)
        {
            case """{"tool":"sky","on":true}""": options.SetSky(true); return;
            case """{"tool":"sky","on":false}""": options.SetSky(false); return;
            case """{"tool":"orbits","on":true}""": options.SetOrbits(true); return;
            case """{"tool":"orbits","on":false}""": options.SetOrbits(false); return;
        }
        if (message == "\"contextMenu\"")
        {
            if (timer.IsEnabled && placement?.CancelPlacement() != true) menu?.Open();
            return;
        }
        if (message.StartsWith("{"))
        {
            if (!timer.IsEnabled) return;
            if (message.StartsWith("{\"map\"")) ServeTile(message);
            else cursor.Receive(message);
            return;
        }
        if (message.StartsWith("[")) { if (timer.IsEnabled) terrain.Request(message); return; }
        if (message == "\"clearTerrain\"") { terrain.Clear(); return; }
        if (message == "\"error\"")
        {
            timer.Stop(); linkTimer.Stop(); link.Clear(); beams.Reset(); terrain.Clear();
            Problem("Globe unavailable. Check WebGL and local assets.");
            return;
        }
        if (message == "\"reloadOverlays\"") { beams.Reset(); overlays.Restart(); return; }
        if (message == "\"ready\"") { sentBrightness = null; schemeSent = false; overlays.Restart(); timer.Start(); SendOptions(); }
        else if (message != sequence.ToString()) return;
        waiting = false;
    }

    // Answer a tile request from the packaged page with the MACE map. Nothing is cached.
    private async void ServeTile(string message)
    {
        try
        {
            var reply = await imagery.Render(message);
            if (reply != null && !closed && core?.Source == Page) core.PostWebMessageAsJson(reply);
        }
        catch { /* The view closed while the tile was rendering. */ }
    }

    private void SendOptions()
    {
        if (closed || !timer.IsEnabled || core?.Source != Page) return;
        if (three != options.Three) link.Clear();
        three = options.Three;
        core.PostWebMessageAsJson(options.Json);
        linkTimer.IsEnabled = options.Linked || (three && options.Overlays);
        beams.Reset();
        SyncView();
    }

    // One-shot camera commands from the ribbon menu: "fit" or "home".
    internal void ArmCatalog() => placement?.ArmCatalog();

    internal void Act(string action)
    {
        if (!closed && timer.IsEnabled && core?.Source == Page && action is "fit" or "home" or "focusSelection")
            core.PostWebMessageAsJson($"{{\"action\":\"{action}\"}}");
    }

    private void Publish(object? sender, EventArgs args)
    {
        if (closed || core?.Source != Page) return;
        try
        {
            if (host.Mission.State is BSI.MACE.IMission.StateEnum.Reset or BSI.MACE.IMission.StateEnum.Loading)
                menu?.Dispose();
        }
        catch { menu?.Dispose(); }
        placement?.Refresh();
        if (waiting)
        {
            if (Environment.TickCount64 - sentAt > 3000)
                Problem("Globe unresponsive. Reopen the window if this persists.");
            return;
        }
        try
        {
            if (brightnessSource?.IsAttachedToVisualTree() != true) WatchBrightness(viewer());
            SendBrightness();
            var available = imagery.Scheme;
            var version = imagery.Revision;
            // Layer edits arrive in bursts. Refresh the drape at most every two seconds.
            if (version != revision && Environment.TickCount64 - revisionAt < 2000) version = revision;
            if (!schemeSent || available != scheme || version != revision)
            {
                revisionAt = Environment.TickCount64;
                scheme = available;
                revision = version;
                schemeSent = true;
                core.PostWebMessageAsJson(available == null
                    ? "{\"imagery\":null}" : $"{{\"imagery\":\"{available}\",\"revision\":{version}}}");
            }
            var frame = MissionReader.Read(host.Mission, ++sequence, options.Overlays && sequence % 2 == 0, menu != null, options.SkyActive, options.OrbitsActive);
            core.PostWebMessageAsJson(frame.Json);
            sentAt = Environment.TickCount64;
            waiting = true;
            // Mirror the MACE map overlays every other tick, and clear them once when switched off.
            var showOverlays = options.Overlays && host.Mission.State is not
                (BSI.MACE.IMission.StateEnum.Reset or BSI.MACE.IMission.StateEnum.Loading);
            if (showOverlays && sequence % 2 == 0)
            {
                overlaysShown = true;
                if (overlays.Read(frame.Heights, options.Three) is { } overlay) core.PostWebMessageAsJson(overlay);
            }
            else if (!showOverlays && overlaysShown)
            {
                overlaysShown = false;
                overlays.Restart();
                core.PostWebMessageAsJson("{\"overlay\":{\"clear\":true,\"s\":[]}}");
            }
            Problem(imagery.Problem);
        }
        catch { ClearBeams(); link.Clear(); overlays.Drag?.Clear(); menu?.Dispose(); Problem("Mission unavailable. Retrying..."); }
    }
}
