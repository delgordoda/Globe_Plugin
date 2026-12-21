using BSI.MapEngine.Controls.TiledMapControl;
using BSI.MapEngine.Controls.TiledMapControl.Shapes;
using SkiaSharp;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace MaceGlobe;

// Read only the display image MACE already drew. No sensor or propagation model.
internal sealed class BeamReader
{
    public const string Layer = "entity-emissions";
    private sealed record Profile(bool Sphere, double Bearing, double Length, double[] Widths, int[] Ink);
    private readonly ConditionalWeakTable<SKImage, Profile> profiles = new();
    private string? current;

    public bool HasBeams { get; private set; }

    public void Reset()
    {
        HasBeams = false;
        profiles.Clear();
        current = null;
    }

    // Measure the main lobe in the unrotated image. Distances are fractions of
    // the image diameter. The farthest painted pixels give the forward axis.
    private static Profile Measure(SKImage image)
    {
        using var bitmap = SKBitmap.FromImage(image);
        var cx = (bitmap.Width - 1) / 2.0;
        var cy = (bitmap.Height - 1) / 2.0;
        var radius = Math.Min(bitmap.Width, bitmap.Height) / 2.0;
        SKColor Pixel(double x, double y) => bitmap.GetPixel(
            Math.Clamp((int)Math.Round(cx + x), 0, bitmap.Width - 1),
            Math.Clamp((int)Math.Round(cy - y), 0, bitmap.Height - 1));

        // Weight the outer part of the lobe so small side lobes do not steer it.
        double east = 0, north = 0, reach = 0;
        SKColor ink = default;
        var step = Math.Max(1, (int)(radius / 128));
        for (var y = 0; y < bitmap.Height; y += step)
        for (var x = 0; x < bitmap.Width; x += step)
        {
            var color = bitmap.GetPixel(x, y);
            if (color.Alpha == 0) continue;
            var dx = x - cx;
            var dy = cy - y;
            var r2 = dx * dx + dy * dy;
            var weight = r2 * r2 * color.Alpha;
            east += dx * weight;
            north += dy * weight;
            reach = Math.Max(reach, r2);
            if (color.Alpha > ink.Alpha) ink = color;
        }
        // Only classify images from the emissions layer. A circular footprint
        // reaches the same distance from the anchor in every direction, to
        // within the antialiasing and pixel rounding of the native image.
        var shortest = radius;
        var longest = 0.0;
        var total = 0.0;
        const int spokes = 64;
        for (var i = 0; i < spokes; i++)
        {
            var (sx, sy) = Math.SinCos(i * Math.Tau / spokes);
            var d = radius - 0.5;
            while (d > 0 && Pixel(d * sx, d * sy).Alpha <= ink.Alpha / 4) d -= 1;
            shortest = Math.Min(shortest, d);
            longest = Math.Max(longest, d);
            total += d;
        }
        if (bitmap.Width == bitmap.Height && shortest > 1 &&
            longest - shortest <= Math.Max(2, longest * 0.025))
            return new(true, 0, (total / spokes + 0.5) / (2 * radius), [],
                [ink.Red, ink.Green, ink.Blue, ink.Alpha]);

        var angle = Math.Atan2(east, north);
        var sin = Math.Sin(angle);
        var cos = Math.Cos(angle);
        reach = Math.Min(radius, Math.Sqrt(reach));
        var widths = new double[25];
        for (var i = 1; i < widths.Length - 1; i++)
        {
            var d = reach * i / (widths.Length - 1);
            double Edge(int side)
            {
                double w = 0;
                while (w < radius && Pixel(d * sin + w * side * cos, d * cos - w * side * sin).Alpha > ink.Alpha / 8)
                    w += step;
                return Math.Min(radius, w);
            }
            widths[i] = Math.Round((Edge(1) + Edge(-1)) / (4 * radius), 5);
        }
        return new(false, angle * 180 / Math.PI, reach / (2 * radius), widths,
            [ink.Red, ink.Green, ink.Blue, ink.Alpha]);
    }

    public string? Read(MapShapeStore? store)
    {
        var rows = new List<object>();
        if (store?.FindLayerByName(Layer) is { IsVisible: true } layer)
        {
            foreach (var shape in layer.Shapes)
            {
                if (rows.Count >= 128) break;
                // Also handle explicit circles, but only in the emissions layer.
                if (shape is MapCircleShape { IsVisible: true, HasSaneGeometry: true } circle &&
                    circle.Radius is > 0 and <= 20000000)
                {
                    var center = circle.Center;
                    var color = circle.FillStyle is { Enabled: true, Color.Alpha: > 0 } fill
                        ? fill.Color : circle.StrokeStyle is { Enabled: true } line ? line.Color : default;
                    if (color.Alpha == 0 || center.Latitude is not (>= -90 and <= 90) ||
                        center.Longitude is not (>= -180 and <= 180)) continue;
                    rows.Add(new { id = circle.Id, lat = center.Latitude, lon = center.Longitude,
                        height = center.Altitude == 0 ? null : OverlayHeights.ToEllipsoid(center.Latitude, center.Longitude, center.Altitude),
                        meters = true, size = circle.Radius * 2, sphere = true, angle = 0, opacity = 1,
                        length = 0.5, widths = Array.Empty<double>(), ink = new int[] { color.Red, color.Green, color.Blue, color.Alpha } });
                    continue;
                }
                if (shape is not MapImageShape { IsVisible: true, SharedImage: { } image } beam ||
                    !beam.HasSaneGeometry || beam.Opacity is not (> 0 and <= 1) || !float.IsFinite(beam.Rotation)) continue;
                try
                {
                    var at = beam.Location;
                    var meters = beam.WidthMeters > 0;
                    var size = meters ? beam.WidthMeters : beam.Width;
                    if (size is not (> 0 and <= 40000000) || at.Latitude is not (>= -90 and <= 90) ||
                        at.Longitude is not (>= -180 and <= 180)) continue;
                    var profile = profiles.GetValue(image, Measure);
                    if (profile.Length <= 0 || profile.Ink[3] == 0) continue;
                    var height = at.Altitude == 0 ? null : OverlayHeights.ToEllipsoid(at.Latitude, at.Longitude, at.Altitude);
                    rows.Add(new { id = beam.Id, lat = at.Latitude, lon = at.Longitude, height,
                        meters, size, sphere = profile.Sphere, angle = profile.Sphere ? 0 : beam.Rotation + profile.Bearing, opacity = beam.Opacity,
                        length = profile.Length, widths = profile.Widths, ink = profile.Ink });
                }
                catch { /* MACE can replace a borrowed image during a sweep. */ }
            }
        }
        HasBeams = rows.Count != 0;
        var json = HasBeams ? JsonSerializer.Serialize(new { beams = rows }) : """{"beams":[]}""";
        if (current == json) return null;
        return current = json;
    }
}
