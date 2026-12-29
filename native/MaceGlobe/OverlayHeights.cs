using BSI.MACE;
using BSI.MACE.GIS;

namespace MaceGlobe;

// Lifetime is one overlay snapshot. The map store can omit Z even on aircraft routes.
internal sealed class OverlayHeights(IMission mission)
{
    private readonly Dictionary<(long, long), double> platforms = new();
    private readonly Dictionary<(long, long), double> waypoints = new();
    private readonly Dictionary<(long, long), double?> ground = new();
    private readonly Dictionary<(long, long), string> platformIds = new();
    private readonly Dictionary<(long, long), IPhysicalEntity?> ringOwners = new();

    public bool IsLandPlatform(BSI.SimulationLibrary.Formulas.Geographic point)
    {
        try
        {
            return ringOwners.GetValueOrDefault(MissionReader.Key(point.Latitude, point.Longitude))?.Domain
                == BSI.SignalGenerator.DomainFlags.Land;
        }
        catch { return false; }
    }

    // MACE emits all range circles with the same name. Only force dots for
    // unambiguous gun ranges, including platforms carrying both guns and missiles.
    public bool IsGunRing(double lat, double lon, double radius)
    {
        if (!ringOwners.TryGetValue(MissionReader.Key(lat, lon), out var owner) || owner == null) return false;
        try
        {
            bool gun = false;
            foreach (var weapon in owner.Weapons)
            {
                var range = weapon.MaximumEngagementRange_m;
                if (!(range > 0 && Math.Abs(range - radius) <= Math.Max(1, radius * .001))) continue;
                // Installed MACE 2026 kernel category helper is outside IWeaponModel.
                var category = weapon.GetType().GetMethod("IsEquipmentCategoryGun", Type.EmptyTypes);
                if (category?.Invoke(weapon, null) is not true) return false;
                gun = true;
            }
            return gun;
        }
        catch { return false; }
    }

    private readonly Dictionary<object, string> entityIds = new(ReferenceEqualityComparer.Instance);
    public string? PlatformForTag(object? tag) => tag == null ? null : entityIds.GetValueOrDefault(tag);
    public string? PlatformId(double lat, double lon) => platformIds.GetValueOrDefault(MissionReader.Key(lat, lon));

    public static double? ToEllipsoid(double lat, double lon, double msl)
    {
        if (!double.IsFinite(msl)) return null;
        try
        {
            var value = msl + new GeoPoint(lat, lon).GeoidHeightInMeters;
            return double.IsFinite(value) ? value : null;
        }
        catch { return null; }
    }

    private readonly List<(double lat, double lon, double radius, double msl)> orbits = [];
    private readonly Dictionary<object, int> handleOwners = new(ReferenceEqualityComparer.Instance);
    private const System.Reflection.BindingFlags TagFlags = System.Reflection.BindingFlags.Instance |
        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

    // The screen shapes share a native platform reference. Resolve it at the
    // center, before the offset controls are read, regardless of drawing order.
    public int HandleOrbit(object? tag)
    {
        if (tag?.GetType().FullName != "RW_ACE.MapOverlay.Sources.Loiter.LoiterHandleTag") return -1;
        var owner = tag.GetType().GetProperty("Platform", TagFlags)?.GetValue(tag);
        return owner == null ? -1 : handleOwners.GetValueOrDefault(owner, -1);
    }

    public void AddCenter(object? tag, BSI.SimulationLibrary.Formulas.Geographic center)
    {
        if (tag?.GetType().FullName != "RW_ACE.MapOverlay.Sources.Loiter.LoiterHandleTag") return;
        if (tag.GetType().GetProperty("Role", TagFlags)?.GetValue(tag)?.ToString() != "HandleCenter" ||
            tag.GetType().GetProperty("Platform", TagFlags)?.GetValue(tag) is not { } owner) return;
        bool Matches((double lat, double lon, double radius, double msl) o) =>
            Distance(center.Latitude, center.Longitude, o.lat, o.lon) < 2;
        var index = orbits.FindIndex(Matches);
        if (index >= 0 && orbits.FindLastIndex(Matches) == index) handleOwners[owner] = index;
    }

    // Only for MACE's live loiter layer. Figure eights have two lobes about
    // the center, while racetracks have an arc about the first endpoint.
    public int LiveOrbit(BSI.SimulationLibrary.Formulas.Geographic[] points)
    {
        var best = -1;
        var bestHits = 0;
        var bestError = double.PositiveInfinity;
        for (var i = 0; i < orbits.Count; i++)
        {
            var o = orbits[i];
            double south = 1e9, north = -1e9, west = 1e9, east = -1e9;
            var hits = 0;
            var count = 0;
            var step = Math.Max(1, points.Length / 128);
            for (var j = 0; j < points.Length; j += step)
            {
                var p = points[j];
                var x = Math.IEEERemainder(p.Longitude - o.lon, 360);
                west = Math.Min(west, x);
                east = Math.Max(east, x);
                south = Math.Min(south, p.Latitude);
                north = Math.Max(north, p.Latitude);
                if (Math.Abs(Distance(p.Latitude, p.Longitude, o.lat, o.lon) - o.radius) < Math.Max(5, o.radius * .02)) hits++;
                count++;
            }
            var error = Distance((south + north) / 2, o.lon + (west + east) / 2, o.lat, o.lon);
            // Concentric rings share a center. Prefer a matching arc over
            // the center-only fallback used for figure eights.
            var arcHits = hits * 5 >= count ? hits : 0;
            if (arcHits == 0 && error >= Math.Max(50, o.radius * .25)) continue;
            if (arcHits > bestHits || (arcHits == bestHits && error < bestError))
                (best, bestHits, bestError) = (i, arcHits, error);
        }
        return best;
    }

    public double Msl(int index) => orbits[index].msl;
    public double Radius(int index) => orbits[index].radius;

    private readonly List<(double lat, double lon, double msl)> planned = [];

    private static double Distance(double lat, double lon, double y, double x)
    {
        const double rad = Math.PI / 180;
        var a = Math.Pow(Math.Sin((lat-y)*rad/2), 2) +
            Math.Cos(lat*rad)*Math.Cos(y*rad)*Math.Pow(Math.Sin((lon-x)*rad/2), 2);
        return 12742017.6 * Math.Asin(Math.Sqrt(Math.Clamp(a, 0, 1)));
    }

    public double? Orbit(double lat, double lon, double radius)
    {
        foreach (var o in orbits)
            if (Math.Abs(o.radius-radius) <= Math.Max(5, radius*.02) &&
                Distance(lat, lon, o.lat, o.lon) < Math.Max(5, radius*.01)) return o.msl;
        return null;
    }

    public double? OrbitPath(BSI.SimulationLibrary.Formulas.Geographic[] points)
    {
        if (points.Length < 5) return null;
        foreach (var o in orbits)
        {
            var hits = 0;
            for (var i = 0; i < 9; i++)
            {
                var p = points[i*(points.Length-1)/8];
                if (Math.Abs(Distance(p.Latitude,p.Longitude,o.lat,o.lon)-o.radius) <= Math.Max(5,o.radius*.02)) hits++;
            }
            if (hits >= 7) return o.msl;
        }
        // A planned ring can be a sampled path with no vertex at its waypoint.
        // Only search closed loops and require a constant radius about that waypoint.
        if (points.Length < 9 || planned.Count == 0) return null;
        var first = points[0];
        double Range(int i, double y, double x) =>
            Distance(points[i].Latitude, points[i].Longitude, y, x);
        var diameter = Range(points.Length / 2, first.Latitude, first.Longitude);
        if (diameter < 10 || Range(points.Length - 1, first.Latitude, first.Longitude) > diameter * .2)
            return null;
        foreach (var center in planned)
        {
            var radius = Range(0, center.lat, center.lon);
            if (Math.Abs(radius * 2 - diameter) > diameter * .05) continue;
            var circular = true;
            for (var i = 1; i <= 12; i++)
                if (Math.Abs(Range(i * (points.Length - 1) / 12, center.lat, center.lon) - radius) > radius * .02)
                {
                    circular = false;
                    break;
                }
            if (circular) return center.msl;
        }
        return null;
    }

    public void Add(string id, IPhysicalEntity entity, double lat, double lon, double? height)
    {
        try
        {
            var controller = entity.Controller;
            if ((entity.IsLoitering || controller.IsLoitering) && controller.LoiterCenter is { } center &&
                controller.LoiterRadius_m is > 0 and < 20000000 && double.IsFinite(entity.AltitudeMSL_m))
                orbits.Add((center.Latitude_degrees, center.Longitude_degrees,
                    controller.LoiterRadius_m, entity.AltitudeMSL_m));
        }
        catch { /* Some entities do not expose a flight controller. */ }
        var ownerKey = MissionReader.Key(lat, lon);
        if (!ringOwners.TryAdd(ownerKey, entity)) ringOwners[ownerKey] = null;
        entityIds[entity] = id;
        platformIds.TryAdd(ownerKey, id);
        if (height.HasValue) platforms[MissionReader.Key(lat, lon)] = height.Value;
        // Documented API: IPhysicalEntity.Domain, IPhysicalEntity.Waypoints and IWaypoint.Position.
        var space = false;
        try { space = (entity.Domain & BSI.SignalGenerator.DomainFlags.Space) != 0; }
        catch { /* Treat an entity without a readable domain as not in space. */ }
        try
        {
            Node? previous = height.HasValue ? new Node(lat, lon, height.Value, null) : null;
            foreach (var waypoint in entity.Waypoints)
            {
                if (waypoints.Count >= 4000 || legs.Count >= 4000) break;
                try
                {
                    var point = waypoint.Position;
                    var y = point.Latitude_degrees;
                    var x = point.Longitude_degrees;
                    if (y is not (>= -90 and <= 90) || x is not (>= -180 and <= 180)) continue;
                    // MACE resolves AGL against the active GIS provider, including ARMOR.
                    var msl = waypoint.IntendedAltitudeMSL_m;
                    if (ToEllipsoid(y, x, msl) is not double z) { previous = null; continue; }
                    double? agl = null;
                    try { if (double.IsFinite(waypoint.IntendedAltitudeAGL_m)) agl = waypoint.IntendedAltitudeAGL_m; }
                    catch { /* Leave the leg on its MSL profile. */ }
                    var next = new Node(y,x,z,agl);
                    if (previous is Node start) legs.Add((start,next));
                    previous = next;
                    var key = MissionReader.Key(y, x);
                    if (space) spaceWaypoints.Add(key);
                    if (waypoints.TryAdd(key, z))
                    {
                        planned.Add((y, x, msl));
                        waypointAgl[key] = agl;
                    }
                }
                catch { /* A single removed waypoint must not discard the rest of the route. */ }
            }
        }
        catch { /* The host may replace the route during enumeration. */ }
    }

    private readonly record struct Node(double Lat, double Lon, double Z, double? Agl);
    private readonly List<(Node start, Node end)> legs = [];
    private readonly Dictionary<(long, long), double?> waypointAgl = new();

    public double? LegHeight(double lat, double lon)
    {
        if (waypoints.TryGetValue(MissionReader.Key(lat, lon), out var plannedZ)) return plannedZ;
        return OnLeg(lat, lon) is (Node a, Node b, double t) ? a.Z + (b.Z - a.Z) * t : null;
    }

    // MACE intended height above ground, interpolated along the matching route leg.
    public double? LegAgl(double lat, double lon)
    {
        if (waypointAgl.TryGetValue(MissionReader.Key(lat, lon), out var planned)) return planned;
        return OnLeg(lat, lon) is (Node a, Node b, double t) && a.Agl is double start && b.Agl is double end
            ? start + (end - start) * t : null;
    }

    private (Node a, Node b, double t)? OnLeg(double lat, double lon)
    {
        (Node, Node, double)? result = null;
        double best = 25;
        foreach (var (a,b) in legs)
        {
            if (lat < Math.Min(a.Lat,b.Lat)-.1 || lat > Math.Max(a.Lat,b.Lat)+.1) continue;
            var span = Distance(a.Lat,a.Lon,b.Lat,b.Lon);
            if (span < .1) continue;
            var left = Distance(a.Lat,a.Lon,lat,lon);
            if (left > span+5) continue;
            var right = Distance(b.Lat,b.Lon,lat,lon);
            var error = Math.Max(0, left + right - span) * span;
            if (error >= best) continue;
            best = error;
            result = (a, b, left/(left+right));
        }
        return result;
    }

    public bool IsWaypoint(double lat, double lon) => waypoints.ContainsKey(MissionReader.Key(lat, lon));

    // Waypoints of space platforms, from the documented entity API, held for this read only.
    private readonly HashSet<(long, long)> spaceWaypoints = new();

    // A mirrored line passing through at least two space-platform waypoints is treated as a satellite orbit.
    public bool IsSpacePath(BSI.SimulationLibrary.Formulas.Geographic[] points)
    {
        if (spaceWaypoints.Count == 0) return false;
        var hits = 0;
        foreach (var p in points)
            if (spaceWaypoints.Contains(MissionReader.Key(p.Latitude, p.Longitude)) && ++hits >= 2) return true;
        return false;
    }

    public double? Match(double lat, double lon, bool route = false)
    {
        var key = MissionReader.Key(lat, lon);
        if (route && waypoints.TryGetValue(key, out var planned)) return planned;
        if (platforms.TryGetValue(key, out var live)) return live;
        return waypoints.TryGetValue(key, out planned) ? planned : null;
    }

    public double? Ground(double lat, double lon)
    {
        var key = MissionReader.Key(lat, lon);
        if (ground.TryGetValue(key, out var height)) return height;
        if (ground.Count >= 256) return null;
        try
        {
            var data = mission.GetLocationData(new GeoPoint(lat, lon), false, false);
            if (data.isValid) height = ToEllipsoid(lat, lon, data.ElevationMSL_m);
        }
        catch { /* Leave without Z for Cesium terrain clamping. */ }
        return ground[key] = height;
    }
}
