using System.Text.Json;

namespace FlameMaps.Web;

/// <summary>
/// Pure helpers for custom monuments (no DI, so tools/MapTool can run them too):
///  * prefab id ↔ path of monuments, learned from our own generated maps (a .map stores only the StringPool id;
///    map.json lists the monuments with their prefab path and position, so the two are matched by position);
///  * templates: a generated map stripped down to one monument, to edit in RustEdit;
///  * reading an edited template: the one original monument is the anchor, every other prefab is an addition.
/// </summary>
public static class MonumentKit
{
    /// <summary>Monument prefab id → prefab path, from every finished map that has both its .map and map.json.</summary>
    public static Dictionary<uint, string> LearnPrefabIds(string mapsDir, Action<string>? log = null)
    {
        var ids = new Dictionary<uint, string>();
        foreach (var dir in Directory.EnumerateDirectories(mapsDir))
        {
            var metaPath = Path.Combine(dir, "map.json");
            var mapPath = Directory.EnumerateFiles(dir, "*.map").FirstOrDefault();
            if (!File.Exists(metaPath) || mapPath == null) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
                if (!doc.RootElement.TryGetProperty("monuments", out var mons)) continue;
                var known = mons.EnumerateArray()
                    .Select(m => (path: m.GetProperty("prefab").GetString() ?? "", x: m.GetProperty("x").GetSingle(), z: m.GetProperty("z").GetSingle()))
                    .Where(m => m.path.StartsWith("assets/", StringComparison.Ordinal)).ToList();
                var map = MapFile.Read(mapPath);
                foreach (var p in map.Prefabs)
                {
                    if (!string.Equals(p.Category, "Monument", StringComparison.OrdinalIgnoreCase) || ids.ContainsKey(p.Id)) continue;
                    var hit = known.FirstOrDefault(m => Math.Abs(m.x - p.Position.X) < 0.6f && Math.Abs(m.z - p.Position.Z) < 0.6f);
                    if (hit.path != null && hit.path.Length > 0) ids[p.Id] = hit.path;
                }
            }
            catch (Exception e) when (e is IOException or JsonException or InvalidDataException or KeyNotFoundException)
            {
                log?.Invoke($"{Path.GetFileName(dir)}: {e.Message}");
            }
        }
        return ids;
    }

    /// <summary>
    /// Template for a monument: the smallest of our maps that has it, with only that one monument left
    /// (other prefabs and all paths removed; the terrain stays, flattened by the monument as generated).
    /// </summary>
    public static MapFile? BuildTemplate(string mapsDir, IReadOnlyDictionary<uint, string> ids, string[] fragments)
    {
        var wanted = ids.Where(kv => fragments.Any(f => kv.Value.Contains(f, StringComparison.OrdinalIgnoreCase))).Select(kv => kv.Key).ToHashSet();
        if (wanted.Count == 0) return null;
        var candidates = Directory.EnumerateDirectories(mapsDir)
            .Select(d => Directory.EnumerateFiles(d, "*.map").FirstOrDefault())
            .Where(f => f != null)
            .Select(f => new FileInfo(f!))
            .OrderBy(f => f.Length);
        foreach (var file in candidates)
        {
            MapFile map;
            try { map = MapFile.Read(file.FullName); } catch (Exception e) when (e is IOException or InvalidDataException) { continue; }
            var anchor = map.Prefabs.FirstOrDefault(p => wanted.Contains(p.Id) && string.Equals(p.Category, "Monument", StringComparison.OrdinalIgnoreCase));
            if (anchor == null) continue;
            map.Prefabs.Clear();
            map.Prefabs.Add(anchor);
            map.Paths.Clear();
            map.Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return map;
        }
        return null;
    }

    public sealed class Extracted
    {
        public uint AnchorId { get; set; }
        public string AnchorPath { get; set; } = "";
        public MapFile.MapPrefab Anchor { get; set; } = new();
        public List<MapFile.MapPrefab> Items { get; set; } = new();
        public int DroppedFar { get; set; }
        public float Radius { get; set; }
    }

    /// <summary>
    /// A standalone object (arena, event zone…) built on an empty RustEdit map: every prefab on the map, around the
    /// centre of their bounding box. Heights stay absolute (as built). Throws when the file looks like a whole map.
    /// </summary>
    public static Extracted ExtractStandalone(MapFile map, IReadOnlyDictionary<uint, string> monumentIds, float maxRadius = 600f, int maxItems = 6000)
    {
        var items = map.Prefabs.ToList();
        if (items.Count == 0)
            throw new InvalidDataException("На карте нет ни одного объекта. Постройте объект в RustEdit и сохраните карту.");
        if (items.Count > maxItems || items.Any(p => monumentIds.ContainsKey(p.Id)))
            throw new InvalidDataException("Похоже на целую карту (монументы, тысячи скал). Свой объект стройте на новой пустой карте в RustEdit.");
        float minX = items.Min(p => p.Position.X), maxX = items.Max(p => p.Position.X);
        float minZ = items.Min(p => p.Position.Z), maxZ = items.Max(p => p.Position.Z);
        float cx = (minX + maxX) / 2, cz = (minZ + maxZ) / 2;
        var result = new Extracted
        {
            AnchorId = 0,
            AnchorPath = "",
            Anchor = new MapFile.MapPrefab { Category = "", Position = new(cx, 0, cz), Rotation = new(0, 0, 0), Scale = new(1, 1, 1) },
        };
        foreach (var p in items)
        {
            float dx = p.Position.X - cx, dz = p.Position.Z - cz, d = MathF.Sqrt(dx * dx + dz * dz);
            if (d > maxRadius) { result.DroppedFar++; continue; }
            result.Items.Add(p);
            result.Radius = Math.Max(result.Radius, d);
        }
        if (result.Items.Count == 0) throw new InvalidDataException("Все объекты разбросаны дальше 600 м друг от друга — соберите их в одном месте.");
        return result;
    }

    /// <summary>
    /// The edited template: exactly one known monument (the anchor); every other prefab within <paramref name="maxRadius"/>
    /// metres of it is an addition. Throws with a message for the admin when the file does not fit.
    /// </summary>
    public static Extracted Extract(MapFile map, IReadOnlyDictionary<uint, string> ids, float maxRadius = 600f)
    {
        var anchors = map.Prefabs.Where(p => ids.ContainsKey(p.Id)).ToList();
        if (anchors.Count == 0)
            throw new InvalidDataException("На карте нет оригинального монумента. Возьмите шаблон и не удаляйте с него сам монумент.");
        if (anchors.Count > 1)
        {
            var names = anchors.Select(a => Path.GetFileNameWithoutExtension(ids[a.Id])).Distinct().Take(5);
            throw new InvalidDataException($"На карте {anchors.Count} монументов ({string.Join(", ", names)}). Оставьте один — тот, вокруг которого строили.");
        }
        var anchor = anchors[0];
        var result = new Extracted { AnchorId = anchor.Id, AnchorPath = ids[anchor.Id], Anchor = anchor };
        foreach (var p in map.Prefabs)
        {
            if (ReferenceEquals(p, anchor)) continue;
            float dx = p.Position.X - anchor.Position.X, dz = p.Position.Z - anchor.Position.Z;
            float d = MathF.Sqrt(dx * dx + dz * dz);
            if (d > maxRadius) { result.DroppedFar++; continue; }
            result.Items.Add(p);
            result.Radius = Math.Max(result.Radius, d);
        }
        if (result.Items.Count == 0)
            throw new InvalidDataException("Кроме монумента на карте ничего нет — добавьте свои объекты в RustEdit и сохраните карту.");
        return result;
    }
}
