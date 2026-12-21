using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using BSI.SimulationLibrary.Formulas;
using System.Reflection;
using System.Text.Json;

namespace MaceGlobe;

internal sealed class CursorReadout
{
    // MACE's own status bar read-out. Feeding it a position reproduces the native
    // location, elevation and bearing fields exactly, including units and colors.
    private Action<Geographic, Point, bool>? native;

    public void Bind(TopLevel root)
    {
        // MACE 2026 offers no plug-in interface for the status bar, so this reaches
        // the main window's read-out provider by name. Any mismatch leaves the
        // read-out off.
        try
        {
            var model = root.DataContext;
            if (model?.GetType().Name != "MaceMainWindowViewModel")
                model = root.GetVisualDescendants().OfType<Control>()
                    .FirstOrDefault(c => c.GetType().Name == "MaceMainWindowView")?.DataContext;
            var bars = model?.GetType().GetProperty("StatusBars")?.GetValue(model);
            var provider = bars?.GetType()
                .GetField("_mapReadout", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(bars);
            native = provider?.GetType()
                .GetMethod("OnDragPositionChanged", [typeof(Geographic), typeof(Point), typeof(bool)])?
                .CreateDelegate<Action<Geographic, Point, bool>>(provider);
        }
        catch { native = null; }
    }

    public void Receive(string message)
    {
        if (native == null || message.Length > 160) return;
        try
        {
            using var json = JsonDocument.Parse(message);
            // Like the native map, keep the last read-out when the pointer leaves.
            if (!json.RootElement.TryGetProperty("cursor", out var point) ||
                point.ValueKind != JsonValueKind.Array || point.GetArrayLength() != 2 ||
                !point[0].TryGetDouble(out var lat) || !point[1].TryGetDouble(out var lon) ||
                lat is not (>= -90 and <= 90) || lon is not (>= -180 and <= 180)) return;
            native(new Geographic(lat, lon, 0), default, false);
        }
        catch { /* The read-out is optional. */ }
    }
}
