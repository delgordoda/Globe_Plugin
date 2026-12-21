using System.Text.Json;
using Avalonia;
using Avalonia.VisualTree;
using BSI.MapEngine.Controls.TiledMapControl;
using BSI.SimulationLibrary.Formulas;

namespace MaceGlobe;

// Only the viewport changes. A revision invalidates globe messages still in
// flight when MACE moves, the scene changes mode, or the operator unlinks.
internal sealed class ViewLink(Func<TiledMapControl?> find, Action<string> send)
{
    private TiledMapControl? map;
    private int revision;
    private (double Lat, double Lon, double Zoom)? last;

    public void Invalidate() => last = null;

    public void Clear()
    {
        if (map == null) return;
        map = null;
        last = null;
        revision++;
        send("""{"viewport":null}""");
    }

    private static (double, double, double) Read(TiledMapControl control) =>
        (control.Center.Latitude, control.Center.Longitude, control.Zoom);

    // Measure the projection at the center in meters per logical pixel.
    private static double Scale(TiledMapControl control)
    {
        var p = new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
        var a = control.ViewToGeographic(p);
        var b = control.ViewToGeographic(new Point(p.X + 1, p.Y));
        return 111319.49 * Math.Abs(Math.IEEERemainder(b.Longitude - a.Longitude, 360))
            * Math.Cos(a.Latitude * Math.PI / 180);
    }

    public void Poll()
    {
        if (map != null && !map.IsAttachedToVisualTree()) Clear();
        map ??= find();
        if (map == null || map.Bounds.Width < 2 || map.Bounds.Height < 2) return;
        var state = Read(map);
        if (state == last) return;
        var (lat, lon, _) = state;
        var scale = Scale(map);
        if (!Valid(lat, lon, scale)) return;
        send(JsonSerializer.Serialize(new { viewport = new { lat, lon, scale, revision = ++revision } }));
        last = state;
    }

    private static bool Valid(double lat, double lon, double scale) =>
        lat is >= -90 and <= 90 && lon is >= -180 and <= 180 && scale is > 0 and <= 10000000;

    public void Receive(string message)
    {
        if (map == null || last == null || !map.IsAttachedToVisualTree() || Read(map) != last) return;
        using var doc = JsonDocument.Parse(message);
        var data = doc.RootElement.GetProperty("viewport");
        if (data.ValueKind != JsonValueKind.Array || data.GetArrayLength() != 4 ||
            !data[0].TryGetInt32(out var version) || version != revision ||
            !data[1].TryGetDouble(out var lat) || !data[2].TryGetDouble(out var lon) ||
            !data[3].TryGetDouble(out var scale) || !Valid(lat, lon, scale)) return;

        if (map.Engine?.Projection == MapProjection.WebMercator)
            lat = Math.Clamp(lat, -85.05112878, 85.05112878);
        map.SetCenter(new Geographic(lat, lon, 0));
        var delta = Math.Log2(Scale(map) / scale);
        if (double.IsFinite(delta) && Math.Abs(delta) > 0.002)
            map.Zoom = Math.Clamp(map.Zoom + delta, 0, 24);
        last = Read(map);
    }
}
