using BSI.MACE;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaceGlobe;

internal static class MissionReader
{
    private record Marker(string id, string name, double lat, double lon, double? msl, double? height, string sidc,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? route = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? orbit = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? tle = null);

    private static string Symbol(IPhysicalEntity entity)
    {
        var affiliation = entity.TeamAffiliation switch
        {
            TeamEnum.Blue => "F", TeamEnum.Red => "H", TeamEnum.Neutral => "N", _ => "U"
        };
        var domain = entity.Domain switch
        {
            BSI.SignalGenerator.DomainFlags.Air => "A", BSI.SignalGenerator.DomainFlags.Land => "G", BSI.SignalGenerator.DomainFlags.Space => "P",
            BSI.SignalGenerator.DomainFlags.Surface => "S", BSI.SignalGenerator.DomainFlags.SubSurface => "U", _ => "Z"
        };
        var fallback = "S" + affiliation + domain + "P-----------";
        try
        {
            if (entity.CotType is not { Length: > 0 and <= 80 } type) return fallback;
            var code = CoT.Generate2525CSidc(type)?.ToUpperInvariant();
            if (code is not { Length: 15 } || !code.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '*')) return fallback;
            return code[..1] + (affiliation == "U" ? code[1].ToString() : affiliation) + code[2..];
        }
        catch { return fallback; }
    }

    private static bool IsSpace(IPhysicalEntity entity)
    {
        // DomainFlags is a flags enum, so a space platform may carry other domains too.
        try { return (entity.Domain & BSI.SignalGenerator.DomainFlags.Space) != 0; }
        catch { return false; }
    }

    // Positions are matched to map symbols to the nearest millionth of a degree.
    public static (long, long) Key(double lat, double lon) => ((long)Math.Round(lat * 1e6), (long)Math.Round(lon * 1e6));

    public static (string Json, OverlayHeights Heights) Read(IMission mission, int sequence, bool readOverlays, bool primary, bool readSky, bool readOrbits)
    {
        var heights = new OverlayHeights(mission);
        const int limit = 500;
        var markers = new List<Marker>();
        var selected = new List<string>();
        object? sky = null;
        long? t = null;
        var reset = mission.State is IMission.StateEnum.Reset or IMission.StateEnum.Loading;
        if (!reset)
        {
            if (readSky) sky = SkyReader.Read(mission);
            if (readOrbits) t = SkyReader.MissionTime(mission);
            var selection = MapSelection.Current(mission);
            foreach (var pair in mission.PhysicalEntities)
            {
                if (markers.Count == limit) break;
                var point = pair.Value.Position;
                if (point is null) continue;
                var lat = point.Latitude_degrees;
                var lon = point.Longitude_degrees;
                if (lat is not (>= -90 and <= 90) || lon is not (>= -180 and <= 180)) continue;
                var name = pair.Value.Name ?? "";
                double? msl = pair.Value.AltitudeMSL_m;
                if (!double.IsFinite(msl.Value)) msl = null;
                var height = msl.HasValue ? OverlayHeights.ToEllipsoid(lat, lon, msl.Value) : null;
                var entity = pair.Value;
                var chosen = selection.Contains(entity);
                if (chosen) selected.Add(pair.Key.ToString());
                if (readOverlays) heights.Add(pair.Key.ToString(), entity, lat, lon, height);
                // The route is sent only for selected space platforms, and only while the orbit tool is on.
                // A short reason code tells the toolbox why a selected platform has no look-ahead.
                // SGP4 satellites carry their element set; other space platforms may fly a waypoint route.
                object? route = null;
                string? orbit = null;
                string[]? tle = null;
                if (t.HasValue && chosen)
                {
                    if (!IsSpace(entity)) orbit = "notspace";
                    else if ((tle = RouteReader.Tle(entity)) is null)
                    {
                        if (!height.HasValue) orbit = "noaltitude";
                        else if ((route = RouteReader.Read(entity, msl)) is null) orbit = "noroute";
                    }
                }
                markers.Add(new(pair.Key.ToString(), name[..Math.Min(name.Length, 48)], lat, lon, msl, height, Symbol(entity), route, orbit, tle));
            }
        }
        return (JsonSerializer.Serialize(new { sequence, markers, selected, reset, primary, sky, t }), heights);
    }
}
