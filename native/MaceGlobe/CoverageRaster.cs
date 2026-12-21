using System.Reflection;
using BSI.MapEngine.Controls.TiledMapControl.Shapes;
using SkiaSharp;

namespace MaceGlobe;

// MACE 2026 exposes mask publishing through IMaskOverlayService, but no reader.
// Consume the visual already projected by MACE, never the plot inputs.
internal sealed record CoverageRaster(SKImage Image, double West, double South, double East, double North, float Opacity)
{
    private static object? Member(object? value, string name)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        return value?.GetType().GetProperty(name, flags)?.GetValue(value)
            ?? value?.GetType().GetField(name, flags)?.GetValue(value);
    }

    public static CoverageRaster? Read(MapShape shape, string? layer)
    {
        var type = shape.GetType().Name;
        if (type is "GeoreferencedCoverageShape" or "ExtentMaskImageShape")
        {
            var visual = Member(shape, "CurrentVisual") ?? Member(shape, "_visual");
            bool extent = type == "ExtentMaskImageShape";
            var bounds = Member(visual, extent ? "Window" : "GeographicBounds");
            if (Member(visual, extent ? "Image" : "GeographicImage") is not SKImage image || bounds == null) return null;
            double Edge(string side, string axis) => (double)Member(bounds, extent ? side : side + axis + "_deg")!;
            return new(image, Edge("West","Longitude"), Edge("South","Latitude"),
                Edge("East","Longitude"), Edge("North","Latitude"), Member(visual,"Opacity") as float? ?? 1);
        }
        if (shape is not MapImageShape { SharedImage: { } picture, WidthMeters: > 0, HeightMeters: > 0 } mask ||
            !IsGround(layer, shape.Name)) return null;
        var center = mask.Location;
        var dy = mask.HeightMeters / 222640;
        var dx = mask.WidthMeters / (222640 * Math.Max(.001, Math.Cos(center.Latitude * Math.PI / 180)));
        return new(picture, center.Longitude-dx, center.Latitude-dy, center.Longitude+dx, center.Latitude+dy, mask.Opacity);
    }

    public static bool IsGround(string? layer, string? name)
    {
        static bool Match(string? s) => s != null && (s.StartsWith("coverage", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("mrt", StringComparison.OrdinalIgnoreCase)
            || s.Contains("detection window", StringComparison.OrdinalIgnoreCase)
            || s.Contains("heatmap", StringComparison.OrdinalIgnoreCase));
        return Match(layer) || Match(name);
    }
}
