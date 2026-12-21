using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace MaceGlobe;

// Native WebView2 sits above the Avalonia scene. Clip both the scene's
// adorner and its child window, in their respective coordinate systems.
internal sealed class GlobeClip
{
    private nint applied;
    private PixelRect[] previous = [];
    private PixelRect lastView;
    private PixelRect lastSurface;

    private static PixelRect Bounds(Visual visual)
    {
        var start = visual.PointToScreen(default);
        var end = visual.PointToScreen(new Point(visual.Bounds.Width, visual.Bounds.Height));
        return new PixelRect(start, new PixelSize(Math.Max(0, end.X-start.X), Math.Max(0, end.Y-start.Y)));
    }

    public void Update(GlobeLayout layout, GlobeSurface surface, TopLevel root, IEnumerable<Visual> overlays)
    {
        var holes = overlays.Where(v => v.IsEffectivelyVisible && TopLevel.GetTopLevel(v) != null)
            .Select(Bounds).Where(r => r.Width > 0 && r.Height > 0).ToArray();
        if (holes.Length == 0)
        {
            if (previous.Length != 0) { layout.Clip = null; Reset(); }
            return;
        }

        var frame = Bounds(layout);
        var view = Bounds(surface.Browser);
        if (applied != 0 && frame == lastSurface && view == lastView && previous.SequenceEqual(holes)) return;
        var scale = root.RenderScaling;
        Geometry geometry = new RectangleGeometry(new Rect(layout.Bounds.Size));
        foreach (var h in holes)
        {
            var rect = new Rect((h.X-frame.X)/scale, (h.Y-frame.Y)/scale, h.Width/scale, h.Height/scale);
            geometry = new CombinedGeometry(GeometryCombineMode.Exclude, geometry, new RectangleGeometry(rect));
        }
        layout.Clip = geometry;
        previous = holes;
        lastView = view;
        lastSurface = frame;

        var main = root.TryGetPlatformHandle()?.Handle ?? 0;
        var child = surface.Browser.TryGetPlatformHandle()?.Handle ?? 0;
        if (child == 0 || !IsChild(main, child)) return;
        while (GetParent(child) != main && IsChild(main, GetParent(child))) child = GetParent(child);
        if (!GetWindowRect(child, out var bounds) || Math.Abs(bounds.Left-view.X)>3 ||
            Math.Abs(bounds.Top-view.Y)>3 || Math.Abs(bounds.Right-view.Right)>3 ||
            Math.Abs(bounds.Bottom-view.Bottom)>3) return;
        var region = CreateRectRgn(0, 0, bounds.Right-bounds.Left, bounds.Bottom-bounds.Top);
        if (region == 0) return;
        try
        {
            foreach (var h in holes)
            {
                var cut = CreateRectRgn(h.X-bounds.Left, h.Y-bounds.Top, h.Right-bounds.Left, h.Bottom-bounds.Top);
                if (cut == 0) return;
                try { if (CombineRgn(region, region, cut, 4) == 0) return; }
                finally { DeleteObject(cut); }
            }
            if (SetWindowRgn(child, region, true) == 0) return;
            region = 0; // Windows owns it after a successful call.
            applied = child;
        }
        finally { if (region != 0) DeleteObject(region); }
    }

    public void Reset()
    {
        if (applied != 0) SetWindowRgn(applied, 0, true);
        applied = 0;
        previous = [];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] private static extern bool IsChild(nint parent, nint child);
    [DllImport("user32")] private static extern nint GetParent(nint child);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Box box);
    [DllImport("user32")] private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    [DllImport("gdi32")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32")] private static extern int CombineRgn(nint dest, nint source, nint cut, int mode);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint region);
}
