using BSI.MapEngine.Controls.TiledMapControl.Overlay;
using BSI.MapEngine.Controls.TiledMapControl.Shapes.Geometry;
using Nts = NetTopologySuite.Geometries;
using Avalonia.VisualTree;
using BSI.MapEngine.Controls.TiledMapControl;
using BSI.MapEngine.Controls.TiledMapControl.Shapes;
using BSI.SimulationLibrary.Formulas;
using SkiaSharp;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace MaceGlobe;

// Reads what the MACE 2D map currently draws: every visible overlay layer in the
// main map's shared shape store, with its icons, text and line styling. Layer
// visibility, icon size and text size therefore follow the MACE layer manager.
// Read-only. The snapshot lives only until it is handed to the page.
internal sealed class OverlayReader(Func<TiledMapControl?> find)
{
    internal GlobeDrag? Drag { get; set; }
    private const int MaxShapes = 4000, MaxPoints = 1500, MaxImages = 400, MaxImageSide = 256;
    private readonly ConditionalWeakTable<SKImage, string> keys = new();
    private readonly HashSet<string> sent = [];
    // Extra frames have their own budget so they cannot displace static icons.
    private const int MaxExtraFrames = 200;
    private int extraFrames;
    private TiledMapControl? map;
    private long looked = -5000;
    private int nextKey;
    private readonly HashSet<string> rasterKeys = [];
    private readonly HashSet<string> visibleRasters = [];
    private string? last;

    public void Clear()
    {
        Drag?.Clear();
        map = null;
        looked = -5000;
        last = null;
        sent.Clear(); extraFrames = 0; rasterKeys.Clear();
    }

    // The page was reloaded and holds no images or shapes.
    public void Restart() { Drag?.Clear(); last = null; sent.Clear(); extraFrames = 0; rasterKeys.Clear(); }

    internal MapShapeStore? Store()
    {
        var now = Environment.TickCount64;
        if (map != null && !map.IsAttachedToVisualTree()) { map = null; looked = -5000; }
        if (now - looked >= (map == null ? 2000 : 30000))
        {
            looked = now;
            try { map = find(); } catch { map = null; }
        }
        try { return map?.SharedShapeStore is { IsDisposed: false } store ? store : null; }
        catch { return null; }
    }

    private static string Css(SKColor c) => $"#{c.Red:x2}{c.Green:x2}{c.Blue:x2}{c.Alpha:x2}";

    private static bool Valid(Geographic p) => p.Latitude is >= -90 and <= 90 && p.Longitude is >= -180 and <= 180;

    private static double? ExplicitHeight(Geographic p) => p.Altitude == 0 ? null
        : OverlayHeights.ToEllipsoid(p.Latitude, p.Longitude, p.Altitude);

    private static void Position(Utf8JsonWriter w, Geographic at, OverlayHeights heights, bool ground)
    {
        w.WriteStartArray("p");
        w.WriteNumberValue(at.Latitude);
        w.WriteNumberValue(at.Longitude);
        var height = ground ? null : heights.Match(at.Latitude, at.Longitude) ?? ExplicitHeight(at)
            ?? heights.Ground(at.Latitude, at.Longitude);
        if (height.HasValue) w.WriteNumberValue(height.Value);
        w.WriteEndArray();
    }

    private static double? DrawingHeight(MapShape shape, Geographic p, OverlayHeights heights)
    {
        var feet = shape.LowerAltitudeFeet;
        var datum = shape.LowerAltitudeDatum;
        if (feet == 0 || datum == MapAltitudeDatum.GroundLevel)
        {
            feet = shape.UpperAltitudeFeet;
            datum = shape.UpperAltitudeDatum;
        }
        if (!double.IsFinite(feet) || feet == 0 || Math.Abs(feet) > 500000) return null;
        return datum switch
        {
            MapAltitudeDatum.Msl => OverlayHeights.ToEllipsoid(p.Latitude, p.Longitude, feet * .3048),
            MapAltitudeDatum.Agl => heights.Ground(p.Latitude, p.Longitude) + feet * .3048,
            _ => null
        };
    }

    private static bool Points(Utf8JsonWriter w, Geographic[] points, bool close, OverlayHeights heights, MapShape shape, bool ground, bool evaluation = false, int liveOrbit = -1, bool route = false, bool orbitName = false)
    {
        // Match route vertices before deciding whether an all-zero drawing is ground-only.
        var matched = !close && points.Any(p => heights.Match(p.Latitude, p.Longitude, true).HasValue);
        var elevated = points.Any(p => double.IsFinite(p.Altitude) && p.Altitude != 0);
        var orbit = liveOrbit >= 0 ? heights.Msl(liveOrbit) : heights.OrbitPath(points);
        var step = Math.Max(1, (points.Length + MaxPoints - 1) / MaxPoints);
        w.WriteStartArray("pts");
        void Vertex(Geographic p)
        {
            w.WriteNumberValue(p.Latitude);
            w.WriteNumberValue(p.Longitude);
            var height = matched ? heights.Match(p.Latitude, p.Longitude, true) ?? ExplicitHeight(p)
                : elevated ? OverlayHeights.ToEllipsoid(p.Latitude, p.Longitude, p.Altitude) : null;
            if (orbit.HasValue) height = OverlayHeights.ToEllipsoid(p.Latitude, p.Longitude, orbit.Value);
            height ??= DrawingHeight(shape, p, heights);
            if (evaluation) height = heights.LegHeight(p.Latitude, p.Longitude) ?? height;
            if (ground) height = null;
            if (height.HasValue) w.WriteNumberValue(height.Value);
            else w.WriteNullValue();
        }
        void Each(Action<Geographic> write)
        {
            for (var i = 0; i < points.Length; i += step) write(points[i]);
            if ((points.Length - 1) % step != 0) write(points[^1]);
            if (close && (points[0].Latitude != points[^1].Latitude || points[0].Longitude != points[^1].Longitude))
                write(points[0]);
        }
        Each(Vertex);
        w.WriteEndArray();
        var onRoute = matched && points.Any(p => heights.IsWaypoint(p.Latitude, p.Longitude));
        // Route legs hold MACE's intended height above ground between waypoints.
        // The page applies it to the loaded terrain so legs cannot cut through hills.
        if (!ground && !close && !orbit.HasValue && liveOrbit < 0 && !orbitName && (route || evaluation || onRoute))
        {
            var agl = new List<double?>();
            Each(p => agl.Add(heights.LegAgl(p.Latitude, p.Longitude)));
            // Send the array even when every value is unknown so the page can still
            // test height above the loaded surface for these route legs.
            w.WriteStartArray("agl");
            foreach (var a in agl)
                if (a is double value) w.WriteNumberValue(value);
                else w.WriteNullValue();
            w.WriteEndArray();
        }
        return orbit.HasValue || onRoute;
    }

    private static void Stroke(Utf8JsonWriter w, StrokeStyle? stroke, bool solid = false, bool orbit = false)
    {
        if (stroke is not { Enabled: true }) return;
        w.WriteString("c", Css(stroke.Color));
        // The page draws orbit lines with a contrasting halo around the MACE color.
        if (orbit) w.WriteBoolean("hl", true);
        w.WriteNumber("w", Math.Clamp(stroke.Width, 0.5f, 20f));
        // MACE retains dash intervals even when the active pattern is solid.
        if (!solid && stroke.Pattern != StrokePatternStyle.Solid)
            w.WriteString("d", stroke.Pattern.ToString());
    }

    private static void Fill(Utf8JsonWriter w, FillStyle? fill)
    {
        if (fill is { Enabled: true } && fill.Color.Alpha > 0) w.WriteString("f", Css(fill.Color));
    }

    private string? ImageKey(SKImage image, Utf8JsonWriter images, ref int added, bool extra = false)
    {
        if (keys.TryGetValue(image, out var key) && sent.Contains(key)) return key;
        if (added >= 24 || (extra ? extraFrames >= MaxExtraFrames : sent.Count - extraFrames >= MaxImages) ||
            image.Width is < 1 or > 1024 || image.Height is < 1 or > 1024) return null;
        key ??= "i" + (++nextKey);
        keys.AddOrUpdate(image, key);
        SKData? data;
        if (image.Width > MaxImageSide || image.Height > MaxImageSide)
        {
            var scale = (float)MaxImageSide / Math.Max(image.Width, image.Height);
            using var small = SKImage.Create(new SKImageInfo((int)(image.Width * scale), (int)(image.Height * scale)));
            if (small == null || !image.ScalePixels(small.PeekPixels(), new SKSamplingOptions(SKFilterMode.Linear))) return null;
            data = small.Encode(SKEncodedImageFormat.Png, 100);
        }
        else data = image.Encode(SKEncodedImageFormat.Png, 100);
        if (data == null) return null;
        using (data) images.WriteString(key, Convert.ToBase64String(data.AsSpan()));
        sent.Add(key);
        if (extra) extraFrames++;
        added++;
        return key;
    }

    // Returns the message for the page, or null when nothing changed or the map is unavailable.
    public string? Read(OverlayHeights heights, bool three)
    {
        visibleRasters.Clear();
        if (Store() is not { } store) { rasterKeys.Clear(); return Unchanged("{\"overlay\":{\"s\":[]}}"); }
        using var shapesBuffer = new MemoryStream();
        using var imagesBuffer = new MemoryStream();
        var moves = new List<GlobeDrag.Chip>();
        var added = 0;
        using (var w = new Utf8JsonWriter(shapesBuffer))
        using (var images = new Utf8JsonWriter(imagesBuffer))
        {
            images.WriteStartObject();
            w.WriteStartArray();
            var count = 0;
            var local = (map as IOverlayViewer)?.LocalStore;
            foreach (var layer in store.Layers.Where(l => l.IsVisible && l.Name == "loiter-handles"))
                foreach (var handle in layer.Shapes)
                    if (handle is MapScreenCircleShape center) heights.AddCenter(handle.Tag, center.Center);
            foreach (var source in new[] { local, store }.Distinct())
            {
                if (source is not { IsDisposed: false }) continue;
                foreach (var layer in source.Layers.OrderBy(l => l.ZOrder))
                {
                    if (!layer.IsVisible || (three && layer.Name == BeamReader.Layer)) continue;
                    foreach (var shape in layer.Shapes)
                    {
                        if (count >= MaxShapes) break;
                        try
                        {
                            if (!shape.IsVisible) continue;
                            var editor = shape is MapCorridorShape or MapOrbitShape or MapRectangleShape or MapEllipseShape
                                or MapArcShape or MapMultiPolylineShape or MapMultiPointShape or MapSectorShape;
                            var standard = shape is MapPolygonShape or MapPolylineShape or MapCircleShape;
                            if (source != store && !editor && !standard) continue;
                            if (source == store) Drag?.CollectChip(shape, heights, moves);
                            if (shape.IsViewportAnchored || !shape.HasSaneGeometry) continue;
                            if ((editor || (standard && (source != store || shape.LowerAltitude != 0 || shape.UpperAltitude != 0)))
                                && !CoverageRaster.IsGround(layer.Name, shape.Name))
                            {
                                var written = Drawing(w, shape, heights, MaxShapes - count);
                                if (written > 0) { count += written; continue; }
                            }
                            if (Write(w, images, shape, layer.Name, heights, ref added)) count++;
                        }
                        catch { /* Skip a shape that changes or is disposed mid-read. */ }
                    }
                }
            }
            w.WriteEndArray();
            images.WriteEndObject();
        }
        rasterKeys.IntersectWith(visibleRasters);
        var shapes = Encoding.UTF8.GetString(shapesBuffer.GetBuffer(), 0, (int)shapesBuffer.Length);
        var dragTargets = JsonSerializer.Serialize(moves);
        var message = added == 0
            ? $"{{\"overlay\":{{\"moves\":{dragTargets},\"s\":{shapes}}}}}"
            : $"{{\"overlay\":{{\"images\":{Encoding.UTF8.GetString(imagesBuffer.GetBuffer(), 0, (int)imagesBuffer.Length)},\"moves\":{dragTargets},\"s\":{shapes}}}}}";
        return added > 0 ? (last = message) : Unchanged(message);
    }

    private readonly MapShapeGeometryContext geometry = new();

    private int Drawing(Utf8JsonWriter w, MapShape shape, OverlayHeights heights, int budget)
    {
        (StrokeStyle? stroke, FillStyle? fill) = shape switch
        {
            MapCorridorShape s => (s.StrokeStyle, s.FillStyle),
            MapOrbitShape s => (s.StrokeStyle, s.FillStyle),
            MapRectangleShape s => (s.StrokeStyle, s.FillStyle),
            MapEllipseShape s => (s.StrokeStyle, s.FillStyle),
            MapSectorShape s => (s.StrokeStyle, s.FillStyle),
            MapPolygonShape s => (s.StrokeStyle, s.FillStyle),
            MapCircleShape s => (s.StrokeStyle, s.FillStyle),
            MapMultiPointShape s => (s.StrokeStyle, s.FillStyle),
            MapArcShape s => (s.StrokeStyle, null),
            MapMultiPolylineShape s => (s.StrokeStyle, null),
            MapPolylineShape s => (s.StrokeStyle, null),
            _ => (null, null)
        };
        var count = 0;
        var band = shape.LowerAltitude != 0 || shape.UpperAltitude != 0;
        double? Limit(Geographic p, double meters, MapAltitudeDatum datum)
        {
            if (!double.IsFinite(meters) || Math.Abs(meters) > 152400) return null;
            return datum switch
            {
                MapAltitudeDatum.GroundLevel => heights.Ground(p.Latitude, p.Longitude),
                MapAltitudeDatum.Agl => heights.Ground(p.Latitude, p.Longitude) + meters,
                MapAltitudeDatum.Msl or MapAltitudeDatum.FlightLevel =>
                    OverlayHeights.ToEllipsoid(p.Latitude, p.Longitude, meters),
                _ => null
            };
        }

        // Buffering a centerline can discard its Z. Recover it along the nearest segment.
        var axis = shape switch
        {
            MapCorridorShape c => c.Points.Take(MaxPoints).ToArray(),
            MapOrbitShape o => new[] { o.Point1, o.Point2 },
            _ => []
        };
        var useAxis = !band && axis.Length >= 2 && axis.Any(p => p.Altitude != 0);
        double AxisHeight(Geographic p)
        {
            var scale = Math.Cos(p.Latitude * Math.PI / 180);
            double best = double.PositiveInfinity, z = 0;
            for (int i = 1; i < axis.Length; i++)
            {
                var a = axis[i - 1];
                var b = axis[i];
                var x = Math.IEEERemainder(p.Longitude - a.Longitude, 360) * scale;
                var y = p.Latitude - a.Latitude;
                var dx = Math.IEEERemainder(b.Longitude - a.Longitude, 360) * scale;
                var dy = b.Latitude - a.Latitude;
                var t = Math.Clamp((x * dx + y * dy) / Math.Max(1e-24, dx * dx + dy * dy), 0, 1);
                x -= t * dx;
                y -= t * dy;
                if (x * x + y * y >= best) continue;
                best = x * x + y * y;
                z = a.Altitude + t * (b.Altitude - a.Altitude);
            }
            return z;
        }

        void Part(Geographic[] points, string type, StrokeStyle? edge, Nts.Polygon? polygon = null)
        {
            if (count >= budget || points.Length < (type == "p" ? 4 : type == "l" ? 2 : 1)
                || points.Any(p => !Valid(p))) return;
            var elevated = points.Any(p => double.IsFinite(p.Altitude) && p.Altitude != 0);
            var step = Math.Max(1, (points.Length + MaxPoints - 2) / (MaxPoints - 1));
            var samples = points.Where((_, i) => i % step == 0 || i == points.Length - 1).ToArray();
            var low = samples.Select(p => band ? Limit(p, shape.LowerAltitude, shape.LowerAltitudeDatum)
                : useAxis && polygon != null ? OverlayHeights.ToEllipsoid(p.Latitude, p.Longitude, AxisHeight(p))
                : elevated ? OverlayHeights.ToEllipsoid(p.Latitude, p.Longitude, p.Altitude) : null).ToArray();
            var high = samples.Select(p => band ? Limit(p, shape.UpperAltitude, shape.UpperAltitudeDatum) : null).ToArray();
            var top = high.All(z => z.HasValue);
            var bottom = low.All(z => z.HasValue);
            void Path(string name, double?[] values)
            {
                w.WriteStartArray(name);
                for (int i = 0; i < samples.Length; i++)
                {
                    w.WriteNumberValue(samples[i].Latitude);
                    w.WriteNumberValue(samples[i].Longitude);
                    if (values[i] is double z) w.WriteNumberValue(z);
                    else w.WriteNullValue();
                }
                w.WriteEndArray();
            }
            var holes = polygon?.InteriorRings.Select(r => r.Coordinates.Select(geometry.ToGeographic).ToArray()).ToArray();
            w.WriteStartObject();
            w.WriteString("id", $"{shape.Id}:drawing:{count++}");
            w.WriteString("t", type);
            Path("pts", top ? high : bottom ? low : new double?[samples.Length]);
            if (top && bottom && !low.SequenceEqual(high)) Path("base", low);
            if (holes is { Length: > 0 })
            {
                void Rings(string key, bool upper)
                {
                    w.WriteStartArray(key);
                    foreach (var ring in holes)
                    {
                        w.WriteStartArray();
                        foreach (var p in ring.Take(MaxPoints))
                        {
                            w.WriteNumberValue(p.Latitude);
                            w.WriteNumberValue(p.Longitude);
                            var z = upper ? Limit(p, shape.UpperAltitude, shape.UpperAltitudeDatum)
                                : bottom && band ? Limit(p, shape.LowerAltitude, shape.LowerAltitudeDatum) : null;
                            w.WriteNumberValue(z ?? 0);
                        }
                        w.WriteEndArray();
                    }
                    w.WriteEndArray();
                }
                Rings("holes", top);
                if (top && bottom) Rings("baseHoles", false);
            }
            // Undocumented MACE dependency, accepted by the operator: the orbit glow relies on the map engine's
            // MapOrbitShape type and StrokeStyle, which the BSI API documentation does not cover. A MACE update may break it.
            Stroke(w, edge, orbit: shape is MapOrbitShape && edge == stroke);
            if (type != "l") Fill(w, fill);
            if (shape is MapMultiPointShape markers) w.WriteNumber("size", markers.PointSize);
            w.WriteEndObject();
            if (holes != null)
                foreach (var ring in holes) Part(ring, "l", edge);
        }

        void Visit(Nts.Geometry g)
        {
            if (g.IsEmpty || count >= budget) return;
            if (g is Nts.GeometryCollection parts)
            {
                foreach (var child in parts.Geometries) Visit(child);
                return;
            }
            var polygon = g as Nts.Polygon;
            var coords = polygon?.ExteriorRing.Coordinates ?? g.Coordinates;
            Part(coords.Select(c => geometry.ToGeographic(c)).ToArray(),
                polygon != null ? "p" : g is Nts.Point ? "dot" : "l", stroke, polygon);
        }
        if (MapShapeGeometryConverter.Convert(shape, geometry) is { } result) Visit(result);
        if (shape is MapCorridorShape { ShowCenterline: true } corridor)
            Part(corridor.Points.ToArray(), "l", corridor.CenterlineStroke);
        return count;
    }

    private static readonly System.Reflection.FieldInfo? Frames = typeof(AnimatedSpriteMapShape)
        .GetField("_images", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    // Borrow the decoded images only for this read. Never load paths or dispose host images.
    // A partially transmitted sequence stays on frame zero until all its keys are ready.
    private string[]? Animation(SKImage[] frames, string first, Utf8JsonWriter images, ref int added)
    {
        if (frames.Length < 2 || frames.Length > MaxExtraFrames + 1) return null;
        var sequence = new string[frames.Length];
        sequence[0] = first;
        try
        {
            for (var i = 1; i < frames.Length; i++)
            {
                if (frames[i] == null || ImageKey(frames[i], images, ref added, extra: true) is not { } key)
                    return null;
                sequence[i] = key;
            }
            return sequence;
        }
        catch { return null; } // MACE replaced or released a frame during the read.
    }

    private string? Unchanged(string message)
    {
        if (message == last) return null;
        return last = message;
    }

    private static bool IsAggregateConnection(string? name) =>
        name?.Contains("aggregate-connections", StringComparison.OrdinalIgnoreCase) == true ||
        name?.Contains("AggregateConnections", StringComparison.OrdinalIgnoreCase) == true ||
        name?.Contains("Aggregate Connections", StringComparison.OrdinalIgnoreCase) == true;

    private bool Write(Utf8JsonWriter w, Utf8JsonWriter images, MapShape shape, string? layerName,
        OverlayHeights heights, ref int added)
    {
        static bool OrbitName(string? name) =>
            name?.Contains("orbit", StringComparison.OrdinalIgnoreCase) == true ||
            name?.Contains("loiter", StringComparison.OrdinalIgnoreCase) == true;
        var evaluation = layerName == "waypoints-legs" ||
            (layerName + " " + shape.Name).Contains("route eval", StringComparison.OrdinalIgnoreCase);
        var ground = !evaluation && CoverageRaster.IsGround(layerName, shape.Name);
        var namedOrbit = OrbitName(layerName) || OrbitName(shape.Name);

        // A shape that fails part-way must not leave a half-written object behind.
        if (CoverageRaster.Read(shape, layerName) is { } raster)
        {
            var image = raster.Image;
            if (!(raster.North > raster.South && raster.North <= 90 && raster.South >= -90 &&
                double.IsFinite(raster.West) && double.IsFinite(raster.East) && float.IsFinite(raster.Opacity))) return false;
            var key = keys.GetValue(image, _ => "i" + (++nextKey));
            var rasterKey = "r" + key[1..];
            if (!rasterKeys.Contains(rasterKey))
            {
                if (added >= 24 || image.Width > 8192 || image.Height > 8192) return false;
                using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                if (png == null) return false;
                images.WriteBase64String(rasterKey, png.AsSpan());
                rasterKeys.Add(rasterKey);
                added++;
            }
            visibleRasters.Add(rasterKey);
            JsonSerializer.Serialize(w, new { t = "r", id = shape.Id, k = rasterKey, w = image.Width, h = image.Height,
                bounds = new[] { raster.West, raster.South, raster.East, raster.North },
                o = Math.Clamp(raster.Opacity, 0, 1) });
            return true;
        }
        switch (shape)
        {
            case MapScreenShape handle when Drag != null:
            {
                if (Drag.LoiterToken(handle, out var role) is not { } token) return false;
                var (at, offset) = handle switch {
                    MapScreenCircleShape c => (c.Center, default(SKPoint)),
                    MapScreenRectangleShape r => (r.Center, r.PixelOffset),
                    MapScreenCustomPathShape p => (p.Location, p.PixelOffset),
                    _ => throw new InvalidOperationException()
                };
                if (!Valid(at)) return false;
                w.WriteStartObject();
                w.WriteString("t", "handle");
                w.WriteString("id", handle.Id);
                w.WriteString("move", token);
                w.WriteString("role", role);
                w.WriteBoolean("click", role == "HandleShape");
                w.WriteBoolean("round", handle is MapScreenCircleShape);
                var owner = heights.HandleOrbit(handle.Tag);
                w.WriteNumber("orbit", owner);
                if (owner >= 0 && OverlayHeights.ToEllipsoid(at.Latitude, at.Longitude, heights.Msl(owner)) is { } z)
                {
                    w.WriteNumber("radius", heights.Radius(owner));
                    w.WriteStartArray("p");
                    w.WriteNumberValue(at.Latitude);
                    w.WriteNumberValue(at.Longitude);
                    w.WriteNumberValue(z);
                    w.WriteEndArray();
                }
                else Position(w, at, heights, ground);
                w.WriteNumber("x", offset.X);
                w.WriteNumber("y", offset.Y);
                w.WriteEndObject();
                return true;
            }
            case MapImageShape image:
            {
                if (image.SharedImage is not { } picture || image.Width <= 0 || image.Height <= 0 ||
                    ImageKey(picture, images, ref added) is not { } key) return false;
                var at = image.Location;
                var offset = image.PixelOffset;
                w.WriteStartObject();
                w.WriteString("t", "i");
                Drag?.Describe(w, shape);
                w.WriteString("id", shape.Id);
                Position(w, at, heights, ground);
                if ((heights.PlatformForTag(shape.Tag) ?? heights.PlatformId(at.Latitude, at.Longitude)) is { } id) w.WriteString("platform", id);
                w.WriteString("k", key);
                w.WriteNumber("w", Math.Min(image.Width, 512));
                w.WriteNumber("h", Math.Min(image.Height, 512));
                if (image.Rotation != 0) w.WriteNumber("r", image.Rotation);
                if (image.Opacity < 1) w.WriteNumber("o", Math.Clamp(image.Opacity, 0, 1));
                if (offset.X != 0) w.WriteNumber("x", offset.X);
                if (offset.Y != 0) w.WriteNumber("y", offset.Y);
                w.WriteEndObject();
                return true;
            }
            case AnimatedSpriteMapShape sprite:
            {
                if (Frames?.GetValue(sprite) is not SKImage[] { Length: > 0 } frames ||
                    frames[0] is not { } picture || sprite.Width <= 0 || sprite.Height <= 0 ||
                    ImageKey(picture, images, ref added) is not { } key) return false;
                var period = sprite.FramePeriodSeconds;
                var sequence = sprite.IsPowered && sprite.IsAnimating && double.IsFinite(period) && period > 0
                    ? Animation(frames, key, images, ref added) : null;
                w.WriteStartObject();
                w.WriteString("t", "i");
                Drag?.Describe(w, shape);
                w.WriteString("id", shape.Id);
                Position(w, sprite.Location, heights, ground);
                if ((heights.PlatformForTag(shape.Tag) ?? heights.PlatformId(sprite.Location.Latitude, sprite.Location.Longitude)) is { } id) w.WriteString("platform", id);
                w.WriteString("k", key);
                if (sequence != null)
                {
                    w.WriteNumber("period", period);
                    w.WriteStartArray("frames");
                    foreach (var frame in sequence) w.WriteStringValue(frame);
                    w.WriteEndArray();
                }
                w.WriteNumber("w", Math.Min(sprite.Width, 512));
                w.WriteNumber("h", Math.Min(sprite.Height, 512));
                if (sprite.Rotation != 0) w.WriteNumber("r", sprite.Rotation);
                w.WriteEndObject();
                return true;
            }
            case MapTextShape text:
            {
                if (text.Text is not { Length: > 0 } value || text.TextStyle is not { } style) return false;
                var at = text.Location;
                var offset = text.PixelOffset;
                w.WriteStartObject();
                w.WriteString("t", "t");
                w.WriteString("id", shape.Id);
                Position(w, at, heights, ground);
                w.WriteString("s", value.Length > 400 ? value[..400] : value);
                w.WriteNumber("z", Math.Clamp(style.FontSize, 6f, 72f));
                w.WriteString("c", Css(style.Color));
                if ((int)style.FontWeight >= 600 && heights.PlatformForTag(shape.Tag) == null &&
                    heights.PlatformId(at.Latitude, at.Longitude) == null) w.WriteBoolean("bold", true);
                if (style.OutlineColor is { Alpha: > 0 } outline)
                {
                    w.WriteString("oc", Css(outline));
                    w.WriteNumber("ow", Math.Clamp(style.OutlineWidth, 1f, 8f));
                }
                if (style.BackgroundColor is { Alpha: > 0 } background) w.WriteString("b", Css(background));
                w.WriteNumber("a", (int)text.AnchorMode);
                w.WriteNumber("al", (int)style.TextAlign);
                if (offset.X != 0) w.WriteNumber("x", offset.X);
                if (offset.Y != 0) w.WriteNumber("y", offset.Y);
                w.WriteEndObject();
                return true;
            }
            case MapPolylineShape connection when IsAggregateConnection(layerName) || IsAggregateConnection(connection.Name)
                || (connection.StrokeStyle is { Pattern: not StrokePatternStyle.Solid } style &&
                    style.Color == SKColors.BlanchedAlmond && connection.Points.Count == 2 &&
                    !connection.Interactable):
            {
                // The visible aggregate overlay owns these links, independently of radio networks.
                var points = connection.Points.ToArray();
                if (points.Length < 2 || points.Length > MaxPoints || points.Any(p => !Valid(p)) ||
                    connection.StrokeStyle is not { Enabled: true } stroke) return false;
                w.WriteStartObject();
                w.WriteString("t", "aggregate");
                w.WriteString("id", connection.Id);
                w.WriteStartArray("pts");
                foreach (var point in points)
                {
                    w.WriteNumberValue(point.Longitude);
                    w.WriteNumberValue(point.Latitude);
                }
                w.WriteEndArray();
                Stroke(w, stroke, solid: true);
                w.WriteEndObject();
                return true;
            }
            case MapPolygonShape polygon:
            {
                var points = polygon.Points.ToArray();
                if (points.Length < 3 || points.Any(p => !Valid(p))) return false;
                w.WriteStartObject();
                w.WriteString("t", "p");
                w.WriteString("id", shape.Id);
                var orbitPath = Points(w, points, true, heights, polygon, ground);
                Stroke(w, polygon.StrokeStyle, orbitPath || namedOrbit, orbitPath || namedOrbit);
                Fill(w, polygon.FillStyle);
                w.WriteEndObject();
                return true;
            }
            case MapPolylineShape line:
            {
                var points = line.Points.ToArray();
                if (points.Length < 2 || points.Any(p => !Valid(p)) || line.StrokeStyle is not { Enabled: true }) return false;
                w.WriteStartObject();
                w.WriteString("t", "l");
                w.WriteString("id", shape.Id);
                // MACE draws the network stroke and its halo as separate polylines.
                static bool SamTdl(string? name) => name is "network-samtdl" or "network-samtdl-halo";
                var groundConnection = SamTdl(layerName) || SamTdl(line.Name);
                var dataLink = layerName is "network-link16" or "network-sadl"
                    or "network-iadstdl" or "network-adversarytdl" or "network-individual";
                // Null heights select Cesium's terrain-following polyline, including over ridges.
                var drapeLink = groundConnection || (dataLink && heights.IsLandPlatform(points[0]) && heights.IsLandPlatform(points[^1]));
                var liveOrbit = layerName == "loiter-ring" ? heights.LiveOrbit(points) : -1;
                if (layerName == "loiter-ring") w.WriteNumber("orbit", liveOrbit);
                static bool RouteName(string? name) =>
                    name?.Contains("waypoint", StringComparison.OrdinalIgnoreCase) == true ||
                    name?.Contains("route", StringComparison.OrdinalIgnoreCase) == true;
                var routeLine = RouteName(layerName) || RouteName(line.Name);
                // Satellite orbits are recognized by matching space-platform waypoints from the documented
                // entity API. Undocumented MACE dependency, accepted by the operator: the line itself, its StrokeStyle
                // and the "loiter-ring" layer name come from the map engine's shared shape store, which the BSI API
                // documentation does not cover. A MACE update may break orbit highlighting.
                var spaceOrbit = !evaluation && !ground && heights.IsSpacePath(points);
                var solid = Points(w, points, false, heights, line, ground || drapeLink, evaluation, liveOrbit, routeLine, namedOrbit || spaceOrbit);
                if (evaluation) w.WriteBoolean("evaluation", true);
                var orbitLine = !evaluation && (liveOrbit >= 0 || namedOrbit || spaceOrbit || layerName == "loiter-ring" ||
                    (!ground && !drapeLink && heights.OrbitPath(points).HasValue));
                Stroke(w, line.StrokeStyle, groundConnection || dataLink || evaluation || solid || namedOrbit || RouteName(layerName) || RouteName(line.Name),
                    orbitLine);
                w.WriteEndObject();
                return true;
            }
            case MapSectorShape sector when ground:
            {
                if (!Valid(sector.Center) || sector.Radius is not (> 0 and < 2e7) ||
                    !float.IsFinite(sector.StartAngle) || !float.IsFinite(sector.SweepAngle) ||
                    !double.IsFinite(sector.InnerRadius)) return false;
                w.WriteStartObject();
                w.WriteString("t", "c");
                w.WriteString("id", shape.Id);
                w.WriteStartArray("p");
                w.WriteNumberValue(sector.Center.Latitude);
                w.WriteNumberValue(sector.Center.Longitude);
                w.WriteEndArray();
                w.WriteNumber("m", sector.Radius);
                w.WriteNumber("inner", sector.InnerRadius);
                w.WriteNumber("start", sector.StartAngle);
                w.WriteNumber("sweep", sector.SweepAngle);
                Stroke(w, sector.StrokeStyle);
                Fill(w, sector.FillStyle);
                w.WriteEndObject();
                return true;
            }
            case MapCircleShape circle:
            {
                var center = circle.Center;
                if (!Valid(center) || circle.Radius is not (> 0 and < 2e7)) return false;
                w.WriteStartObject();
                w.WriteString("t", "c");
                w.WriteString("id", shape.Id);
                w.WriteStartArray("p");
                w.WriteNumberValue(center.Latitude);
                w.WriteNumberValue(center.Longitude);
                var rangeRing = layerName == "range-rings" || circle.Name == "range-rings";
                var orbit = rangeRing ? null : heights.Orbit(center.Latitude, center.Longitude, circle.Radius);
                var z = orbit.HasValue ? OverlayHeights.ToEllipsoid(center.Latitude, center.Longitude, orbit.Value)
                    : heights.Match(center.Latitude, center.Longitude) ?? ExplicitHeight(center)
                        ?? DrawingHeight(circle, center, heights);
                if (!rangeRing && !ground && z.HasValue) w.WriteNumberValue(z.Value);
                w.WriteEndArray();
                w.WriteNumber("m", circle.Radius);
                Stroke(w, circle.StrokeStyle, rangeRing || orbit.HasValue || namedOrbit || heights.IsWaypoint(center.Latitude, center.Longitude),
                    !rangeRing && (orbit.HasValue || namedOrbit));
                if (rangeRing)
                {
                    w.WriteBoolean("rangeRing", true);
                    if (heights.IsGunRing(center.Latitude, center.Longitude, circle.Radius))
                        w.WriteBoolean("gun", true);
                }
                Fill(w, circle.FillStyle);
                w.WriteEndObject();
                return true;
            }
            default:
                return false;
        }
    }
}
