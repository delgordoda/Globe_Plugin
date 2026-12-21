using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Input;
using Avalonia.Interactivity;
using BSI.MapEngine.Controls.TiledMapControl;
using BSI.MapEngine.Controls.TiledMapControl.Interaction;
using BSI.MapEngine.Controls.TiledMapControl.Interaction.Gizmos;
using BSI.SimulationLibrary.Formulas;
using Microsoft.Web.WebView2.Core;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace MaceGlobe;

// Forward only Mission Builder catalog gestures to the original map input handlers.
internal sealed class BuilderPlacement : IDisposable
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private readonly TopLevel root;
    private readonly Control surface;
    private readonly Func<CoreWebView2?> page;
    private readonly DataFormat<string>? format;
    private ShapePlacementGizmo? armed;
    private int generation;
    private int toolRevision;
    private readonly Func<BSI.MACE.IMission> mission;
    private bool disposed;
    private readonly IDisposable outsidePress;
    private readonly CatalogDropWindow dropWindow;
    private readonly Action<string> notify;
    private string? pending;
    private BSI.MACE.IMission? pendingMission;
    private TiledMapControl? Map => root.GetType().GetField("_registeredControl", Members)?.GetValue(root) as TiledMapControl;

    public BuilderPlacement(TopLevel root, Control surface, Func<CoreWebView2?> page, Func<BSI.MACE.IMission> mission, Action<string> notify)
    {
        this.root = root;
        this.surface = surface;
        this.page = page;
        this.mission = mission;
        this.notify = notify;
        dropWindow = new(root, surface, Drag);
        outsidePress = InputElement.PointerPressedEvent.AddClassHandler<TopLevel>(
            OnHostPress, RoutingStrategies.Tunnel, handledEventsToo: true);
        format = root.GetType().Assembly.GetType("RW_ACE.Windows.Main.EntityCatalog.MaceEntityDragFormats")?
            .GetField("Entity", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null) as DataFormat<string>;
        DragDrop.SetAllowDrop(surface, true);
        // Avalonia drag events are bubble-only. Observe the catalog drag on the root,
        // but accept a drop only on our own surfaces, never after MACE handled it.
        root.AddHandler(DragDrop.DragOverEvent, ObserveCatalogDrag, RoutingStrategies.Bubble, true);
        surface.AddHandler(DragDrop.DragOverEvent, Drag, RoutingStrategies.Bubble, false);
        surface.AddHandler(DragDrop.DropEvent, Drag, RoutingStrategies.Bubble, false);
    }

    private void OnHostPress(TopLevel sender, PointerPressedEventArgs e)
    {
        if (disposed || sender == root && e.Source is Visual hit &&
            (hit == surface || hit.GetVisualAncestors().Contains(surface))) return;
        // Let the original press continue to the ribbon, settings or popup.
        CancelPlacement();
        if (sender != root) return;
        if (e.Source is not Visual source || !e.GetCurrentPoint(root).Properties.IsLeftButtonPressed) return;
        if (source.GetVisualAncestors().Prepend(source).Any(v =>
            v.GetType().Name.Contains("EntitySelector") || v.GetType().Name.Contains("EntityCatalog")))
            dropWindow.Show();
    }

    private string? CatalogItem()
    {
        var selected = root.GetType().GetProperty("SelectedEntityPayload", Members)?.GetValue(root);
        if (selected == null) return null;
        var kind = selected.GetType().GetProperty("Kind")?.GetValue(selected) as string;
        var name = selected.GetType().GetProperty("Name")?.GetValue(selected) as string;
        if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(name)) return null;
        return root.GetType().Assembly.GetType("RW_ACE.Windows.Main.EntityCatalog.MaceEntityDragFormats")?
            .GetMethod("Encode", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?
            .Invoke(null, [kind, name]) as string;
    }

    public void ArmCatalog()
    {
        try
        {
            if (page() == null || format == null || Map == null || CatalogItem() is not { } item)
            {
                notify("Select a Mission Builder catalog entry and open the primary globe first.");
                return;
            }
            pending = item;
            pendingMission = mission();
            SetCursor(true);
        }
        catch { notify("Mission Builder catalog selection is unavailable."); }
    }

    private void SetCursor(bool on)
    {
        generation++;
        toolRevision++;
        page()?.PostWebMessageAsJson(JsonSerializer.Serialize(new { placing = on, toolRevision }));
    }

    public static void UseHostDrops(IntPtr controller)
    {
        try
        {
            var type = typeof(CoreWebView2).Assembly.GetType("Microsoft.Web.WebView2.Core.Raw.ICoreWebView2Controller4");
            type?.GetProperty("AllowExternalDrop")?.SetValue(Marshal.GetObjectForIUnknown(controller), 0);
        }
        catch { /* Older WebView2 runtimes may retain their own drop target. */ }
    }

    private ShapePlacementGizmo? Active()
    {
        var type = root.GetType();
        if (type.GetField("_placeModeArmed", Members)?.GetValue(root) is not true) return null;
        var controller = type.GetMethod("ThisController", Members)?.Invoke(root, null) as MapInteractionController;
        return controller?.ActiveGizmo as ShapePlacementGizmo;
    }

    public bool CancelPlacement()
    {
        try
        {
            var current = Active();
            if (current == null && pending == null && armed == null) return false;
            pending = null;
            pendingMission = null;
            if (current != null &&
                root.GetType().GetMethod("ThisController", Members)?.Invoke(root, null) is MapInteractionController controller &&
                controller.ActiveGizmo == current)
                controller.CancelActiveGizmo();
            armed = null;
            SetCursor(false);
            return true;
        }
        catch { return false; }
    }

    internal bool IsPlacing => pending != null || Active() != null;

    public void Refresh()
    {
        try
        {
            var core = page();
            if (core == null) generation++;
            var next = core == null ? null : Active();
            if (pending != null)
            {
                if (core != null && ReferenceEquals(mission(), pendingMission) && pending == CatalogItem() && next == armed) return;
                pending = null;
                pendingMission = null;
                SetCursor(next != null);
            }
            if (next == armed) return;
            armed = next;
            SetCursor(next != null);
        }
        catch { armed = null; }
    }

    public void Click(string json)
    {
        try
        {
            if (page() == null || Active() != armed || Map is not { } map) return;
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.GetProperty("toolRevision").GetInt32() != toolRevision) return;
            var point = doc.RootElement.GetProperty("placement");
            if (point.ValueKind == JsonValueKind.Null)
            {
                CancelPlacement();
                return;
            }
            if (pending is { } item)
            {
                if (Location(point) is not Geographic) return;
                var valid = ReferenceEquals(mission(), pendingMission) && item == CatalogItem();
                pending = null;
                pendingMission = null;
                SetCursor(armed != null);
                if (valid && Location(point) is Geographic location) Forward(map, location, item, KeyModifiers.None);
                return;
            }
            if (armed == null) return;
            if (Location(point) is not Geographic geo) return;
            armed.OnMapClick(new MapClickEventArgs { Geographic = geo, ViewPoint = map.GeographicToView(geo, true), ClickCount = 1 });
            Refresh();
        }
        catch { notify("Placement could not be confirmed. Check MACE before retrying."); }
    }

    private static Geographic? Location(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 2) return null;
        var lat = value[0].GetDouble();
        var lon = value[1].GetDouble();
        return Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180 ? new Geographic(lat, lon, 0) : null;
    }

    private void ObserveCatalogDrag(object? sender, DragEventArgs e)
    {
        if (!disposed && format != null && e.DataTransfer.Contains(format) && page() != null)
            dropWindow.Show();
    }

    private async void Drag(object? sender, DragEventArgs e)
    {
        try
        {
            if (disposed || format == null || !e.DataTransfer.Contains(format) || page() is not { } core || Map is not { } map) return;
            var p = dropWindow.Position(e, sender);
            var size = surface.Bounds.Size;
            if (!(p.X >= 0 && p.Y >= 0 && p.X < size.Width && p.Y < size.Height)) return;
            e.Handled = true;
            e.DragEffects = DragDropEffects.Copy;
            if (e.RoutedEvent != DragDrop.DropEvent) return;
            var payload = e.DataTransfer.TryGetValue(format);
            if (string.IsNullOrEmpty(payload))
            {
                notify("MACE supplied no catalog entry for this drop.");
                return;
            }
            var modifiers = e.KeyModifiers;
            var originalMission = mission();
            var originalTool = Active();
            var token = ++generation;
            var point = JsonSerializer.Serialize(new[] { p.X / size.Width, p.Y / size.Height });
            var result = await core.ExecuteScriptAsync($"window.builderDrop?.(...{point})");
            if (disposed || generation != token || page() != core || map != Map || size != surface.Bounds.Size) return;
            if (!ReferenceEquals(mission(), originalMission) || Active() != originalTool) return;
            using var doc = JsonDocument.Parse(result);
            if (Location(doc.RootElement) is not Geographic geo)
            {
                notify("Drop onto visible globe terrain away from controls.");
                return;
            }
            Forward(map, geo, payload, modifiers);
        }
        catch { notify("Catalog drop could not be confirmed. Check the map before retrying."); }
    }

    private void Forward(TiledMapControl map, Geographic geo, string payload, KeyModifiers modifiers)
    {
        if (format == null) return;
        var target = map.GeographicToView(geo, true);
        var back = map.ViewToGeographic(target);
        if (!(Math.Abs(back.Latitude - geo.Latitude) < .000001 &&
              Math.Abs(Math.IEEERemainder(back.Longitude - geo.Longitude, 360)) < .000001))
        {
            notify("The native map could not represent that globe location. No drop was sent.");
            return;
        }
        using var data = new DataTransfer();
        data.Add(DataTransferItem.Create(format, payload));
        var drop = new DragEventArgs(DragDrop.DropEvent, data, map, target, modifiers) { DragEffects = DragDropEffects.Copy };
        root.GetType().GetMethod("OnMapDrop", Members)?.Invoke(root, [map, drop]);
        if (!drop.Handled) notify("MACE did not accept the catalog drop.");
    }

    public void Dispose()
    {
        disposed = true;
        pending = null;
        pendingMission = null;
        dropWindow.Dispose();
        outsidePress.Dispose();
        armed = null;
        root.RemoveHandler(DragDrop.DragOverEvent, ObserveCatalogDrag);
        surface.RemoveHandler(DragDrop.DragOverEvent, Drag);
        surface.RemoveHandler(DragDrop.DropEvent, Drag);
    }
}
