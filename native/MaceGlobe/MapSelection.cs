using BSI.MACE;
using BSI.MACE.PlugInNS;
using BSI.SimulationLibrary;
using System.Text.Json;

namespace MaceGlobe;

// Operator UI selection only. Never invoke the command manager or change entities.
internal static class MapSelection
{
    public static HashSet<IPhysicalEntity> Current(IMission mission)
    {
        try
        {
            var map = mission.Map;
            var result = new HashSet<IPhysicalEntity>(map.SelectedEntities);
            if (result.Count == 0 && map.SelectedEntity is { } single) result.Add(single);
            return result;
        }
        catch { return []; }
    }

    public static void Clear(IMACEPlugInHost host) => Receive(host, "{\"selection\":[]}");

    public static void Receive(IMACEPlugInHost host, string json)
    {
        if (json.Length > 65536) return;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 2 });
            var list = doc.RootElement.GetProperty("selection");
            if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > 500) return;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in list.EnumerateArray())
                if (value.GetString() is not { Length: > 0 and <= 100 } id || !ids.Add(id)) return;
            var mission = host.Mission;
            if (mission.State is IMission.StateEnum.Loading or IMission.StateEnum.Reset) return;
            var entities = new SyncList<IPhysicalEntity>();
            foreach (var pair in mission.PhysicalEntities)
            {
                if (ids.Count == 0) break;
                if (ids.Remove(pair.Key.ToString())) entities.Add(pair.Value);
            }
            if (ids.Count != 0) return;
            var map = mission.Map;
            map.SelectedEntity = entities.Count == 1 ? entities[0] : null;
            map.UpdateSelectedEntities(entities);
        }
        catch { /* Ignore malformed requests and disappearing map windows. */ }
    }
}
