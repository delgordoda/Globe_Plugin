using BSI.MACE;

namespace MaceGlobe;

// Reads the route MACE flies for one selected space platform, read-only and through documented members:
// IPhysicalEntity.Waypoints, NextWaypoint, IsLoopRoute and Speed_mps, and IWaypoint.Index, Position,
// IntendedAltitudeMSL_m, IntendedSpeed_mps and TimeOfArrival. The result is sent to the page and never stored.
internal static class RouteReader
{
    private const int Limit = 500;

    // Satellites imported by the MACE Satellite Ephemeris (SGP4) plug-in keep their NORAD element set in the
    // entity descriptors TLE1 and TLE2, as its user's manual documents. Read through the documented
    // IPhysicalEntity.Descriptors, and only well-formed 69-character lines are passed on.
    public static string[]? Tle(IPhysicalEntity entity)
    {
        try
        {
            var descriptors = entity.Descriptors;
            if (descriptors is null || !descriptors.TryGetValue("TLE1", out var one) || !descriptors.TryGetValue("TLE2", out var two))
                return null;
            one = one?.Trim() ?? "";
            two = two?.Trim() ?? "";
            return Line(one, '1') && Line(two, '2') && one[2..7] == two[2..7] ? [one, two] : null;
        }
        catch { return null; }
    }

    private static bool Line(string line, char number) =>
        line.Length == 69 && line[0] == number && line[1] == ' ' &&
        line.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '.' or '+' or '-');

    public static object? Read(IPhysicalEntity entity, double? platformMsl)
    {
        try
        {
            var points = new List<object?[]>();
            foreach (var waypoint in entity.Waypoints)
            {
                if (points.Count == Limit) return null;
                // Skip a waypoint MACE cannot place, and use the platform altitude where no intended altitude is set.
                var p = waypoint.Position;
                if (p is null) continue;
                double lat = p.Latitude_degrees, lon = p.Longitude_degrees;
                if (lat is not (>= -90 and <= 90) || lon is not (>= -180 and <= 180)) continue;
                double msl = double.NaN;
                try { msl = waypoint.IntendedAltitudeMSL_m; }
                catch { /* Use the platform altitude. */ }
                if (!double.IsFinite(msl) && platformMsl is double current) msl = current;
                if (!double.IsFinite(msl) || OverlayHeights.ToEllipsoid(lat, lon, msl) is not double height) continue;
                var index = points.Count + 1;
                try { index = waypoint.Index; }
                catch { /* Keep list order. */ }
                double? speed = null;
                try { if (waypoint.IntendedSpeed_mps is var s and > 0 && double.IsFinite(s)) speed = s; }
                catch { /* Use the platform speed. */ }
                points.Add([lat, lon, msl, height, Arrival(waypoint), speed, index]);
            }
            if (points.Count < 2) return null;
            int next = 0;
            try { next = entity.NextWaypoint?.Index ?? 0; }
            catch { /* Start from the first waypoint. */ }
            double? platformSpeed = null;
            try { if (entity.Speed_mps is var s and > 0 && double.IsFinite(s)) platformSpeed = s; }
            catch { /* Waypoint speeds only. */ }
            var loop = false;
            try { loop = entity.IsLoopRoute; }
            catch { /* Treat as a single pass. */ }
            return new { next, loop, speed = platformSpeed, w = points };
        }
        catch { return null; }
    }

    // Mission time is UTC by MACE's documented contract, so the arrival time is relabelled, not converted.
    private static long? Arrival(IWaypoint waypoint)
    {
        try
        {
            var time = waypoint.TimeOfArrival;
            if (time.Year < 1900 || time.Year > 9000) return null;
            return new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        }
        catch { return null; }
    }
}
