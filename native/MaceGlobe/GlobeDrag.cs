using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia.Controls;
using BSI.MapEngine.Controls.TiledMapControl;
using BSI.MapEngine.Controls.TiledMapControl.Interaction;
using BSI.MapEngine.Controls.TiledMapControl.Shapes;
using BSI.SimulationLibrary.Formulas;

namespace MaceGlobe;

// A token is valid only for the same live MACE visual, target and drag binding.
internal sealed class GlobeDrag(TopLevel root)
{
    private sealed record Binding(string Token, object? Target, MapInteractor Handler);
    private readonly ConditionalWeakTable<MapShape, Binding> bindings = new();
    private readonly MethodInfo? controllerMethod = root.GetType().GetMethod("ThisController",
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

    public void Clear() => bindings.Clear();

    private MapInteractionController? Controller => controllerMethod?.Invoke(root, null) as MapInteractionController;

    private static string? LoiterRole(MapShape shape, MapInteractor handler)
    {
        var tag = shape.Tag;
        if (tag?.GetType().FullName != "RW_ACE.MapOverlay.Sources.Loiter.LoiterHandleTag") return null;
        var role = tag.GetType().GetProperty("Role", BindingFlags.Instance | BindingFlags.Public |
            BindingFlags.NonPublic)?.GetValue(tag)?.ToString();
        if (role == "HandleShape" && handler.Enabled.HasFlag(MapGestures.Click) &&
            handler.ClickGate == null && handler.Clicked?.Method.Name == "OnShapeClicked") return role;
        return role is "HandleCenter" or "HandleRadius" or "HandleRacetrack" && handler.Enabled.HasFlag(MapGestures.Drag) &&
            handler.DragConstraints is not { Count: > 0 } && handler.DragDelta?.Method.Name == "OnHandleDragDelta" &&
            handler.DragCompleted?.Method.Name == "OnHandleDragCompleted" ? role : null;
    }

    public string? LoiterToken(MapShape shape, out string? role)
    {
        role = null;
        if (!shape.Interactable || Controller?.GetInteractor(shape) is not { } handler ||
            (role = LoiterRole(shape, handler)) == null) return null;
        return Bind(shape, handler).Token;
    }

    private static bool Movable(MapInteractor? handler) =>
        handler != null && handler.Enabled.HasFlag(MapGestures.Drag) &&
        handler.DragStarted != null && handler.DragCompleted != null &&
        handler.DragDelta?.Method.Name is "OnPlatformDragDelta" or "OnNodeDragDelta" &&
        handler.DragConstraints is not { Count: > 0 };

    private Binding Bind(MapShape shape, MapInteractor handler)
    {
        if (!bindings.TryGetValue(shape, out var binding) || binding.Handler != handler ||
            !ReferenceEquals(shape.Tag, binding.Target))
        {
            binding = new(Guid.NewGuid().ToString("N"), shape.Tag, handler);
            bindings.AddOrUpdate(shape, binding);
        }
        return binding;
    }

    // MACE binds platform movement to the hit chip. Its image may be transparent
    // or absent, so collect it separately from the visible symbol at the same site.
    internal sealed record Chip(string token, double lat, double lon, double? height, double w, double h, string? id);

    public void CollectChip(MapShape shape, OverlayHeights heights, List<Chip> moves)
    {
        if (shape is not MapImageShape chip || !shape.Interactable || shape.Tag == null ||
            moves.Count >= 500 || Controller?.GetInteractor(chip) is not { } handler ||
            handler.DragDelta?.Method.Name != "OnPlatformDragDelta" || !Movable(handler)) return;
        var lat = chip.Location.Latitude;
        var lon = chip.Location.Longitude;
        if (!(Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180 && double.IsFinite(chip.Width) &&
              double.IsFinite(chip.Height))) return;
        // The symbol texture, chip tag and mission adapter can be separate objects.
        // The native binding alone identifies the target. IDs are only for preview art.
        moves.Add(new(Bind(chip, handler).Token, lat, lon, heights.Match(lat, lon),
            Math.Clamp(chip.Width, 12, 128), Math.Clamp(chip.Height, 12, 128),
            heights.PlatformForTag(chip.Tag) ?? heights.PlatformId(lat, lon)));
    }

    public void Describe(Utf8JsonWriter writer, MapShape shape)
    {
        try
        {
            if (!shape.Interactable || Controller?.GetInteractor(shape) is not { } handler || !Movable(handler)) return;
            writer.WriteString("move", Bind(shape, handler).Token);
        }
        catch { /* A missing host binding leaves this visual display-only. */ }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetKeyState(int key);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    // GetAsyncKeyState uses physical buttons. WebView reports the logical primary button.
    private static bool PrimaryDown() => GetAsyncKeyState(GetSystemMetrics(23 /* SM_SWAPBUTTON */) != 0 ? 0x02 : 0x01) < 0;

    public bool Drop(TiledMapControl map, string message, bool resize)
    {
        using var document = JsonDocument.Parse(message, new JsonDocumentOptions { MaxDepth = 2 });
        var values = document.RootElement.GetProperty(resize ? "resize" : "move");
        var click = values.GetArrayLength() == 1;
        if ((!click && values.GetArrayLength() != 3) || values[0].GetString() is not { Length: 32 } token) return false;
        var lat = click ? 0 : values[1].GetDouble();
        var lon = click ? 0 : values[2].GetDouble();
        if (!(Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180)) return false;
        if (Controller is not { ActiveGizmo: null, IsDragging: false } controller ||
            map.SharedShapeStore is not { IsDisposed: false } store) return false;
        foreach (var layer in store.Layers)
        {
            if (!layer.IsVisible) continue;
            foreach (var shape in layer.Shapes)
            {
                if (!bindings.TryGetValue(shape, out var binding) || binding.Token != token) continue;
                var handler = binding.Handler;
                if (!shape.IsVisible || !shape.Interactable || !ReferenceEquals(shape.Tag, binding.Target) ||
                    controller.GetInteractor(shape) != handler) return false;
                var role = LoiterRole(shape, handler);
                var sizeHandle = role is "HandleRadius" or "HandleRacetrack";
                if (resize && (!sizeHandle || !PrimaryDown())) return false;
                // Match MACE's Ctrl-only gate before invoking either half of
                // a resize. A queued sample may arrive after key release.
                if (sizeHandle && (GetKeyState(0x11) >= 0 || GetKeyState(0x10) < 0 ||
                    GetKeyState(0x12) < 0)) return true;
                if (click != (role == "HandleShape") || (role == null && !Movable(handler))) return false;
                var start = shape switch {
                    MapScreenCircleShape circle => circle.Center,
                    MapScreenRectangleShape rect => rect.Center,
                    MapScreenCustomPathShape path => path.Location,
                    MapImageShape image => image.Location,
                    AnimatedSpriteMapShape sprite => sprite.Location,
                    _ => throw new InvalidOperationException()
                };
                var end = new Geographic(lat, lon, start.Altitude);
                var origin = map.GeographicToView(start, true);
                if (click)
                {
                    bindings.Remove(shape);
                    handler.Clicked!(new() { Shape = shape, Geographic = start, ViewPoint = origin,
                        Modifiers = MapInputModifiers.Ctrl });
                    return true;
                }
                MapDragEventArgs Args(Geographic point) => new() {
                    Shape = shape, StartGeographic = start, Geographic = point,
                    StartViewPoint = origin, ViewPoint = map.GeographicToView(point, true),
                    Modifiers = handler.DragModifier,
                    DeltaGeographic = new Geographic(point.Latitude-start.Latitude,
                        Math.IEEERemainder(point.Longitude-start.Longitude, 360), 0)
                };
                var finish = Args(end);
                if (!resize) bindings.Remove(shape);
                handler.DragStarted?.Invoke(Args(start));
                try { handler.DragDelta!(finish); }
                finally { handler.DragCompleted!(finish); }
                return true;
            }
        }
        return false;
    }
}
