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

    public bool Drop(TiledMapControl map, string message)
    {
        using var document = JsonDocument.Parse(message, new JsonDocumentOptions { MaxDepth = 2 });
        var values = document.RootElement.GetProperty("move");
        if (values.GetArrayLength() != 3 || values[0].GetString() is not { Length: 32 } token) return false;
        var lat = values[1].GetDouble();
        var lon = values[2].GetDouble();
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
                    controller.GetInteractor(shape) != handler || !Movable(handler)) return false;
                var start = shape switch {
                    MapImageShape image => image.Location,
                    AnimatedSpriteMapShape sprite => sprite.Location,
                    _ => throw new InvalidOperationException()
                };
                var end = new Geographic(lat, lon, start.Altitude);
                var origin = map.GeographicToView(start, true);
                MapDragEventArgs Args(Geographic point) => new() {
                    Shape = shape, StartGeographic = start, Geographic = point,
                    StartViewPoint = origin, ViewPoint = map.GeographicToView(point, true),
                    Modifiers = handler.DragModifier,
                    DeltaGeographic = new Geographic(point.Latitude-start.Latitude,
                        Math.IEEERemainder(point.Longitude-start.Longitude, 360), 0)
                };
                var finish = Args(end);
                bindings.Remove(shape);
                handler.DragStarted!(Args(start));
                try { handler.DragDelta!(finish); }
                finally { handler.DragCompleted!(finish); }
                return true;
            }
        }
        return false;
    }
}
