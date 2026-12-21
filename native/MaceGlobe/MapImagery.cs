using BSI.MapEngine.Controls.TiledMapControl;
using BSI.SimulationLibrary.Formulas;
using SkiaSharp;
using System.Text.Json;

namespace MaceGlobe;

// Renders tiles of the MACE map, with whatever layers MACE currently shows,
// for the globe to drape. Tiles exist only in memory for the life of a request.
internal sealed class MapImagery(Func<MapEngine?> find)
{
    // Twice the 256 pixel grid the page declares, for sharper imagery.
    private const int Size = 512;
    private static readonly MapSnapshotOptions Options = new(SKColors.Transparent, false, true);
    private readonly SemaphoreSlim slots = new(6);
    private int revision;
    private MapEngine? engine;
    private long looked = -5000;

    private MapEngine? Engine()
    {
        var now = Environment.TickCount64;
        if (now - looked < (engine == null ? 2000 : 30000)) return engine;
        looked = now;
        MapEngine? found = null;
        try { found = find(); } catch { /* Main map not available yet. */ }
        Watch(found);
        return engine;
    }

    // MACE raises this when layers or their settings change, so tiles are stale.
    private void Invalidated() => Interlocked.Increment(ref revision);

    private void Watch(MapEngine? next)
    {
        if (ReferenceEquals(next, engine)) return;
        try { if (engine != null) engine.CacheInvalidated -= Invalidated; } catch { /* Engine already disposed. */ }
        engine = next;
        Interlocked.Increment(ref revision);
        try { if (engine != null) engine.CacheInvalidated += Invalidated; } catch { engine = null; }
    }

    // Changes whenever the page should request its tiles again.
    public int Revision => Volatile.Read(ref revision);

    public void Clear() { Watch(null); looked = -5000; requests = served = 0; failure = null; }

    // "m" for Web Mercator tiles, "g" for geographic tiles, null when unavailable.
    public string? Scheme
    {
        get
        {
            try
            {
                return Engine()?.Projection switch
                {
                    MapProjection.WebMercator => "m",
                    MapProjection.Geographic => "g",
                    _ => null
                };
            }
            catch { return null; }
        }
    }

    // Shown on screen only, so a failing map explains itself. Never logged.
    private int requests, served;
    private string? failure;
    public string? Problem => served > 0 || requests < 8 ? null :
        "MACE map unavailable" + (failure == null ? "." : $" ({failure}).");

    // The page sends {"map":[id, geographic 0 or 1, level, x, y]}. Returns the reply.
    public async Task<string?> Render(string message)
    {
        if (message.Length > 96) return null;
        int[]? a;
        try
        {
            using var json = JsonDocument.Parse(message);
            a = json.RootElement.GetProperty("map").Deserialize<int[]>();
        }
        catch { return null; }
        if (a is not [> 0, 0 or 1, >= 0 and <= 20, >= 0, >= 0]) return null;
        requests++;
        (byte[] Data, string Type)? tile = null;
        try { tile = await RenderTile(a[1] == 0, a[2], a[3], a[4]); }
        catch (Exception e)
        {
            var text = e.Message.Length > 90 ? e.Message[..90] : e.Message;
            failure = $"{e.GetType().Name}: {text}";
        }
        if (tile == null) return $"{{\"mapTile\":{a[0]}}}";
        served++;
        return $"{{\"mapTile\":{a[0]},\"type\":\"{tile.Value.Type}\",\"image\":\"{Convert.ToBase64String(tile.Value.Data)}\"}}";
    }

    private async Task<(byte[] Data, string Type)?> RenderTile(bool mercator, int z, int x, int y)
    {
        if (Engine() is not { } map) { failure = "MACE map not found"; return null; }
        if (Scheme != (mercator ? "m" : "g")) { failure = "map projection changed"; return null; }
        if (y >= 1 << z || x >= (mercator ? 1 : 2) << z) { failure = "tile out of range"; return null; }

        double north, south, west, span;
        if (mercator)
        {
            // MACE centers a snapshot on the area's middle latitude. Center on the
            // tile's Mercator midpoint and let the longitude span set the scale.
            span = 360.0 / (1 << z);
            west = x * span - 180;
            double Lat(double row) => Math.Atan(Math.Sinh(Math.PI * (1 - 2 * row / (1 << z)))) * 180 / Math.PI;
            var middle = Lat(y + 0.5);
            var half = Math.Min(Lat(y) - middle, middle - Lat(y + 1)) * 0.9;
            north = middle + half;
            south = middle - half;
        }
        else
        {
            span = 180.0 / (1 << z);
            west = x * span - 180;
            north = 90 - y * span;
            south = north - span;
        }
        var area = new GeographicRect(new Geographic(north, west, 0), new Geographic(south, west + span, 0));

        using var timeout = new CancellationTokenSource(20000);
        await slots.WaitAsync(timeout.Token);
        try
        {
            using var result = await map.RenderSnapshotAsync(area, Size, Size, Options, null, timeout.Token);
            // Encode off the UI thread. WebP keeps transparency in a small message.
            var image = result.Image;
            var encoded = await Task.Run<(byte[], string)?>(() =>
            {
                using var webp = image.Encode(SKEncodedImageFormat.Webp, 85);
                if (webp != null) return (webp.ToArray(), "webp");
                using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                return png == null ? null : (png.ToArray(), "png");
            });
            if (encoded == null) failure = "tile could not be encoded";
            return encoded;
        }
        finally { slots.Release(); }
    }
}
