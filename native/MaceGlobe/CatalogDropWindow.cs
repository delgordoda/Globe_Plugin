using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Runtime.InteropServices;

namespace MaceGlobe;

// During catalog drags, give OLE an Avalonia drop target above the browser HWND.
internal sealed class CatalogDropWindow(TopLevel root, Control view, EventHandler<DragEventArgs> drag) : IDisposable
{
    private Window? window;
    private readonly DispatcherTimer release = new() { Interval = TimeSpan.FromMilliseconds(75) };
    private int releasedTicks;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    public void Show()
    {
        if (window != null || root is not Window owner || !view.IsEffectivelyVisible ||
            view.Bounds.Width < 1 || view.Bounds.Height < 1) return;
        var target = new Window
        {
            WindowDecorations = WindowDecorations.None, ShowInTaskbar = false, ShowActivated = false,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Width = view.Bounds.Width, Height = view.Bounds.Height, Position = view.PointToScreen(default),
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            Background = new SolidColorBrush(Color.FromArgb(2, 0, 0, 0))
        };
        DragDrop.SetAllowDrop(target, true);
        target.AddHandler(DragDrop.DragOverEvent, drag, RoutingStrategies.Bubble, false);
        target.AddHandler(DragDrop.DropEvent, drag, RoutingStrategies.Bubble, false);
        window = target;
        releasedTicks = 0;
        release.Tick += CheckRelease;
        release.Start();
        try { target.Show(owner); }
        catch { Dispose(); }
    }

    public Point Position(DragEventArgs args, object? sender) =>
        window != null && sender == window
            ? view.PointToClient(window.PointToScreen(args.GetPosition(window)))
            : args.GetPosition(view);

    private void CheckRelease(object? sender, EventArgs e)
    {
        if (GetAsyncKeyState(1) < 0) releasedTicks = 0;
        else if (++releasedTicks >= 2) Dispose();
    }

    public void Dispose()
    {
        release.Stop();
        release.Tick -= CheckRelease;
        var old = window;
        window = null;
        old?.Close();
    }
}
