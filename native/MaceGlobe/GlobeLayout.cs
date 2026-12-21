using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BSI.MapEngine.Controls.TiledMapControl;

namespace MaceGlobe;

// Leave the first column empty for pointer input to the original map below.
// Keep WebView2 in the same visual tree across layout changes.
internal sealed class GlobeLayout : Grid, IDisposable
{
    private const int DividerWidth = 5;
    private readonly TiledMapControl map;
    private Thickness? original;
    private readonly GlobeSurface globe;
    private readonly GridSplitter divider = new()
    {
        ResizeDirection = GridResizeDirection.Columns,
        ResizeBehavior = GridResizeBehavior.PreviousAndNext,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        Background = Brushes.Black, Focusable = true
    };

    public GlobeLayout(TiledMapControl map, GlobeSurface globe, bool split)
    {
        this.map = map;
        this.globe = globe;
        ColumnDefinitions = new ColumnDefinitions($"*,{DividerWidth},*");
        SetColumn(divider, 1);
        AutomationProperties.SetName(divider, "Resize MACE and globe views");
        ToolTip.SetTip(divider, "Drag or use Left and Right to resize the maps");
        Children.Add(divider);
        var highlight = new Border
        {
            Background = Brushes.White, Opacity = 0.35, Width = 1,
            HorizontalAlignment = HorizontalAlignment.Center,
            IsHitTestVisible = false, IsVisible = false
        };
        SetColumn(highlight, 1);
        divider.PointerEntered += (_, _) => highlight.IsVisible = divider.IsVisible;
        divider.PointerExited += (_, _) => highlight.IsVisible = false;
        Children.Add(highlight);
        Children.Add(globe);
        SizeChanged += (_, _) => SetMinimum();
        globe.SizeChanged += ResizeMap;
        SetSplit(split);
    }

    private void SetMinimum()
    {
        var minimum = Math.Clamp((Bounds.Width - DividerWidth) / 3, 0, 180);
        ColumnDefinitions[0].MinWidth = ColumnDefinitions[2].MinWidth = minimum;
    }

    public void SetSplit(bool split)
    {
        divider.IsVisible = split;
        SetColumn(globe, split ? 2 : 0);
        SetColumnSpan(globe, split ? 1 : 3);
        if (!split) Restore();
    }

    private void ResizeMap(object? sender, SizeChangedEventArgs e)
    {
        if (!divider.IsVisible) return;
        var margin = original ??= map.Margin;
        map.SetCurrentValue(MarginProperty, new Thickness(margin.Left, margin.Top,
            margin.Right + e.NewSize.Width + ColumnDefinitions[1].ActualWidth, margin.Bottom));
    }

    private void Restore()
    {
        if (original is not { } margin) return;
        map.SetCurrentValue(MarginProperty, margin);
        original = null;
    }

    public void Dispose()
    {
        globe.SizeChanged -= ResizeMap;
        Restore();
    }
}
