using System.Collections;
using SkiaSharp;
using System.Reflection;
using System.Text.Json;
using BSI.MACE;
using BSI.MACE.PlugInNS;
using BSI.MapEngine.Controls.TiledMapControl;
using BSI.MapEngine.Controls.TiledMapControl.Interaction;
using BSI.SimulationLibrary.Formulas;

namespace MaceGlobe;

// Version-specific MACE 2026 adapter. Callbacks stay on the host for one menu session.
internal sealed class NativeMenu : IDisposable
{
    private readonly Dictionary<string, Action> actions = new();

    // UI thread only. Lets our own contributors skip menus being copied into the globe menu.
    public static bool Reading { get; private set; }

    // MACE owns the source images. Retain only our converted copies until Closed.
    private readonly Dictionary<object, SKBitmap> icons = new();

    private SKBitmap? Icon(object row)
    {
        try
        {
            var source = row.GetType().GetProperty("IconBitmap")?.GetValue(row)
                ?? row.GetType().GetProperty("SwatchArgb")?.GetValue(row);
            if (source == null) return null;
            if (icons.TryGetValue(source, out var cached)) return cached;
            SKBitmap? bitmap;
            switch (source)
            {
                case Avalonia.Media.Imaging.Bitmap image:
                    using (var png = new MemoryStream())
                    {
                        image.Save(png, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                        bitmap = SKBitmap.Decode(png.ToArray());
                    }
                    break;
                case SKBitmap sk: bitmap = sk.Copy(); break;
                case SKImage picture: bitmap = SKBitmap.FromImage(picture); break;
                case uint argb:
                    bitmap = new SKBitmap(16, 16);
                    bitmap.Erase(new SKColor(argb));
                    break;
                default: return null;
            }
            if (bitmap != null) icons.Add(source, bitmap);
            return bitmap;
        }
        catch { return null; } // An unavailable icon must not hide the menu.
    }

    public void Dispose()
    {
        actions.Clear();
        foreach (var bitmap in icons.Values) bitmap.Dispose();
        icons.Clear();
    }

    public bool TryTake(string id, out Action? action) => actions.Remove(id, out action);

    public List<MapMenuItem> Read(TiledMapControl? viewer, HashSet<IPhysicalEntity> selected, string? request)
    {
        if (viewer == null) return [];
        Reading = true;
        try
        {
            var app = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "MACE");
            object? Build(string type, string method, params object?[] args) =>
                app.GetType("RW_ACE.MapOverlay.MapMenu." + type)?
                    .GetMethod(method, BindingFlags.Public | BindingFlags.Static)?.Invoke(null, args);
            var platform = selected.Count > 0;
            Geographic geo = default;
            Avalonia.Point point = default;
            if (request != null)
            {
                using var doc = JsonDocument.Parse(request);
                var values = doc.RootElement.GetProperty("contextMenu");
                if (values.GetArrayLength() != 5) return [];
                platform = values[0].GetBoolean();
                var lat = values[1].GetDouble();
                var lon = values[2].GetDouble();
                var x = values[3].GetDouble();
                var y = values[4].GetDouble();
                if (!(Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180 && x >= 0 && x <= 65536 && y >= 0 && y <= 65536)) return [];
                geo = new Geographic(lat, lon, 0);
                point = new(x, y);
            }
            else if (!platform) return [];
            else
            {
                var p = selected.First().Position;
                geo = new Geographic(p.Latitude_degrees, p.Longitude_degrees, 0);
            }
            object? rows;
            if (!platform)
                rows = Build("MapBackground.MaceMapContextMenuFactory", "BuildMapMenu", geo, viewer, (Action)(() => {}), null);
            else if (selected.Count > 1)
                rows = Build("ToolMenus.MultiEntityGizmoMenu", "Build", viewer);
            else if (selected.Count == 1)
                rows = Build("EntityMenu.EntityMenuFactory", "BuildPlatformMenu", selected.First(), viewer,
                    new MapInteractionEventArgs { Geographic = geo, ViewPoint = point });
            else return [];
            int count = 0;
            return Copy(rows as IEnumerable, 0, ref count);
        }
        catch { return []; } // Host version or map context unavailable.
        finally { Reading = false; }
    }

    private List<MapMenuItem> Copy(IEnumerable? rows, int depth, ref int count, bool parentEnabled = true)
    {
        List<MapMenuItem> result = [];
        if (rows == null || depth >= 10) return result;
        foreach (var row in rows)
        {
            if (++count > 800) break;
            if (row == null) continue;
            object? Get(string key) => row.GetType().GetProperty(key)?.GetValue(row);
            if (Get("IsVisible") is false) continue;
            if (Get("IsSeparator") is true) { result.Add(MapMenuItem.Separator()); continue; }
            if (Get("Header") is not string label || string.IsNullOrWhiteSpace(label)) continue;
            var id = "native." + count;
            var enabled = parentEnabled && Get("IsEnabled") is true;
            var children = Copy(Get("Items") as IEnumerable, depth + 1, ref count, enabled);
            if (children.Count == 0 && Get("LazyItems") is Delegate load)
            {
                try { children = Copy(load.DynamicInvoke() as IEnumerable, depth + 1, ref count, enabled); }
                catch { /* A contextual submenu may no longer be available. */ }
            }
            if (enabled && children.Count == 0 && Get("Action") is Action callback)
                actions.Add(id, callback);
            result.Add(new MapMenuItem {
                Id = id, Label = label, Icon = Icon(row), IsChecked = Get("IsChecked") as bool?,
                IsEnabled = enabled && (children.Count > 0 || actions.ContainsKey(id)), Children = children,
                ToolTip = Get("ToolTip") as string
            });
        }
        return result;
    }
}
