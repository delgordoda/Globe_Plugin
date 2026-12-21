using Avalonia.Threading;
using BSI.MACE;
using BSI.MACE.GIS;
using System.Diagnostics;
using System.Text.Json;

namespace MaceGlobe;

// Keep host GIS calls on the dispatcher. Yield between short batches.
internal sealed class TerrainReader(Func<IMission> mission, Action<string> send)
{
    private const int Width = 17;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Queue<Tile> jobs = new();

    private sealed class Tile(int id, int x, int y, int level)
    {
        public readonly int Id = id;
        public readonly double Span = 180.0 / (1 << level);
        public readonly int X = x, Y = y;
        public readonly float[] Heights = new float[Width * Width];
        public int Index, Missing;
    }

    public void Clear()
    {
        timer.Stop();
        timer.Tick -= Sample;
        jobs.Clear();
    }

    public void Request(string json)
    {
        if (json.Length > 128 || jobs.Count >= 8) return;
        int[]? a;
        try { a = JsonSerializer.Deserialize<int[]>(json); }
        catch (JsonException) { return; }
        if (a is not [> 0, >= 0, >= 0, >= 7 and <= 18] ||
            a[1] >= (2 << a[3]) || a[2] >= (1 << a[3])) return;
        jobs.Enqueue(new Tile(a[0], a[1], a[2], a[3]));
        if (timer.IsEnabled) return;
        timer.Tick += Sample;
        timer.Start();
    }

    private void Sample(object? sender, EventArgs args)
    {
        try
        {
            var source = mission();
            var start = Stopwatch.GetTimestamp();
            do
            {
                var t = jobs.Peek();
                var i = t.Index++;
                var lat = 90 - (t.Y + (i / Width) / (Width - 1.0)) * t.Span;
                var lon = -180 + (t.X + (i % Width) / (Width - 1.0)) * t.Span;
                try
                {
                    var point = new GeoPoint(lat, lon);
                    var data = source.GetLocationData(point, false, false);
                    var height = data.isValid ? data.ElevationMSL_m + point.GeoidHeightInMeters : double.NaN;
                    if (height is >= -12000 and <= 12000) t.Heights[i] = (float)height;
                    else t.Missing++;
                }
                catch { t.Missing++; }
                if (t.Index != t.Heights.Length) continue;
                jobs.Dequeue();
                send(JsonSerializer.Serialize(new { tile = t.Id, heights = t.Heights, missing = t.Missing }));
                if (jobs.Count == 0) { Clear(); return; }
            } while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < 2);
        }
        catch { Clear(); }
    }
}
