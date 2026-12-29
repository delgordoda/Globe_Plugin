using BSI.MACE;
using BSI.SimulationLibrary.Formulas;

namespace MaceGlobe;

// Reads the mission clock and the sun and moon state MACE derives from it, read-only and through
// documented members: IMissionSettings.Ionosphere.MissionTimeUtc, Calculations.CalcSubsolarPoint and
// IWeather.GetMoonCyclePercentage. The result is sent to the page and never stored.
internal static class SkyReader
{
    // MACE keeps mission time in UTC but may label it Local. Relabel, do not convert.
    public static DateTime MissionUtc(IMission mission) =>
        DateTime.SpecifyKind(mission.MissionSettings.Ionosphere.MissionTimeUtc, DateTimeKind.Utc);

    public static long? MissionTime(IMission mission)
    {
        try { return new DateTimeOffset(MissionUtc(mission)).ToUnixTimeMilliseconds(); }
        catch { return null; }
    }

    public static object? Read(IMission mission)
    {
        try
        {
            var settings = mission.MissionSettings;
            var utc = MissionUtc(mission);
            var sun = Calculations.CalcSubsolarPoint(utc);
            if (!double.IsFinite(sun.Latitude) || !double.IsFinite(sun.Longitude) ||
                sun.Latitude is < -90 or > 90 || sun.Longitude is < -180 or > 180) return null;
            double? moon = null;
            try
            {
                var cycle = settings.Weather.GetMoonCyclePercentage(utc) / 100;
                if (double.IsFinite(cycle)) moon = cycle - Math.Floor(cycle);
            }
            catch { /* The moon phase is optional. */ }
            return new { t = new DateTimeOffset(utc).ToUnixTimeMilliseconds(), sun = new[] { sun.Latitude, sun.Longitude }, moon };
        }
        catch { return null; }
    }
}
