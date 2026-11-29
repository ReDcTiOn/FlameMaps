using System.Text.Json;
using Microsoft.Extensions.Options;

namespace FlameMaps.Web;

/// <summary>A monument variant made in RustEdit: the prefabs placed around one original monument.</summary>
public sealed class CustomMonument
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public uint AnchorId { get; set; }
    public string AnchorPath { get; set; } = "";
    /// <summary>Key of <see cref="LightenSettings.Monuments"/> the anchor belongs to (null for others, e.g. caves).</summary>
    public string? AnchorKey { get; set; }
    public string AnchorRu { get; set; } = "";
    public Transform Anchor { get; set; } = new();
    public List<Item> Items { get; set; } = new();
    public int ItemCount { get; set; }
    public float Radius { get; set; }
    public int DroppedFar { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>
    /// The original monument is removed and only the template's prefabs stay: for a template whose monument was broken
    /// into parts (and edited) in RustEdit, with the original kept only as the anchor.
    /// </summary>
    public bool ReplaceOriginal { get; set; }

    /// <summary>
    /// A standalone object (arena, event zone…), not tied to a game monument: placed once per map at
    /// <see cref="Placement"/> ("ne", "n", … "nw", "center"), <see cref="EdgeMargin"/> metres from the map edge.
    /// </summary>
    public bool Standalone { get; set; }
    public string Placement { get; set; } = "ne";
    public int EdgeMargin { get; set; } = 100;
    /// <summary>"template": heights as built in RustEdit; "surface": the lowest part on the ground or the water; "island": on a flat island raised under it.</summary>
    public string HeightMode { get; set; } = "template";

    public static readonly string[] Placements = { "nw", "n", "ne", "w", "center", "e", "sw", "s", "se" };

    public sealed class Transform
    {
        public float[] Pos { get; set; } = new float[3];
        public float[] Rot { get; set; } = new float[3];
        public float[] Scale { get; set; } = { 1, 1, 1 };
    }

    public sealed class Item
    {
        public uint Id { get; set; }
        public string Category { get; set; } = "";
        public float[] Pos { get; set; } = new float[3];
        public float[] Rot { get; set; } = new float[3];
        public float[] Scale { get; set; } = { 1, 1, 1 };
    }

    public static Transform Of(MapFile.MapPrefab p) => new()
    {
        Pos = new[] { p.Position.X, p.Position.Y, p.Position.Z },
        Rot = new[] { p.Rotation.X, p.Rotation.Y, p.Rotation.Z },
        Scale = new[] { p.Scale.X, p.Scale.Y, p.Scale.Z },
    };
}

/// <summary>
/// Custom monuments (DataDir/custom-monuments/{id}.json), the learned monument prefab ids (DataDir/prefab-ids.json)
/// and the RustEdit templates (DataDir/templates/{key}.map).
/// </summary>
public sealed class CustomMonumentStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private readonly FlameMapsOptions _opt;
    private readonly ILogger<CustomMonumentStore> _log;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _learn = new(1, 1);
    private Dictionary<uint, string>? _ids;

    public CustomMonumentStore(IOptions<FlameMapsOptions> opt, ILogger<CustomMonumentStore> log)
    {
        _opt = opt.Value; _log = log;
        Directory.CreateDirectory(Dir);
    }

    private string Dir => Path.Combine(_opt.DataDir, "custom-monuments");
    private string IdsPath => Path.Combine(_opt.DataDir, "prefab-ids.json");
    private string TemplatesDir => Path.Combine(_opt.DataDir, "templates");

    public IReadOnlyList<CustomMonument> All
    {
        get
        {
            lock (_lock)
                return Directory.EnumerateFiles(Dir, "*.json").Select(Load).Where(m => m != null).Select(m => m!)
                    .OrderBy(m => m.AnchorRu).ThenBy(m => m.Name).ToList();
        }
    }

    public CustomMonument? Get(string id) => !IsSafeId(id) ? null : Load(Path.Combine(Dir, id + ".json"));

    private static bool IsSafeId(string id) => id.Length is > 0 and < 40 && id.All(char.IsLetterOrDigit);

    private CustomMonument? Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<CustomMonument>(File.ReadAllText(path), Json) : null; }
        catch (Exception e) when (e is JsonException or IOException) { _log.LogWarning(e, "Broken custom monument {Path}", path); return null; }
    }

    /// <summary>Changes the options of one custom monument; null leaves an option as it is.</summary>
    public CustomMonument? SetOptions(string id, bool? replaceOriginal, string? placement, int? edgeMargin, string? heightMode, string? name)
    {
        lock (_lock)
        {
            var m = Get(id);
            if (m == null) return null;
            if (replaceOriginal is bool r && !m.Standalone) m.ReplaceOriginal = r;
            if (placement != null && CustomMonument.Placements.Contains(placement)) m.Placement = placement;
            if (edgeMargin is int e) m.EdgeMargin = Math.Clamp(e, 0, 1000);
            if (heightMode is "template" or "surface" or "island") m.HeightMode = heightMode;
            if (!string.IsNullOrWhiteSpace(name)) m.Name = name.Trim()[..Math.Min(60, name.Trim().Length)];
            File.WriteAllText(Path.Combine(Dir, id + ".json"), JsonSerializer.Serialize(m, Json));
            return m;
        }
    }

    public bool Remove(string id)
    {
        if (!IsSafeId(id)) return false;
        var p = Path.Combine(Dir, id + ".json");
        lock (_lock) { if (!File.Exists(p)) return false; File.Delete(p); return true; }
    }

    /// <summary>Monument prefab id → path, learned once from our maps; relearned when asked (new maps may know more).</summary>
    public async Task<Dictionary<uint, string>> IdsAsync(bool relearn = false)
    {
        if (_ids != null && !relearn) return _ids;
        await _learn.WaitAsync();
        try
        {
            if (_ids != null && !relearn) return _ids;
            if (!relearn && File.Exists(IdsPath))
            {
                try { _ids = JsonSerializer.Deserialize<Dictionary<uint, string>>(File.ReadAllText(IdsPath)); } catch (JsonException) { }
                if (_ids != null) return _ids;
            }
            var learned = await Task.Run(() => MonumentKit.LearnPrefabIds(_opt.MapsDir, m => _log.LogInformation("prefab ids: {Msg}", m)));
            if (_ids != null) foreach (var kv in _ids) learned.TryAdd(kv.Key, kv.Value);
            _ids = learned;
            File.WriteAllText(IdsPath, JsonSerializer.Serialize(_ids));
            _log.LogInformation("Learned {N} monument prefab ids", _ids.Count);
            return _ids;
        }
        finally { _learn.Release(); }
    }

    /// <summary>Monument keys a template can be made for (one of our maps has that monument).</summary>
    public async Task<List<string>> TemplateKeysAsync()
    {
        var ids = await IdsAsync();
        return LightenSettings.Monuments
            .Where(kv => ids.Values.Any(p => kv.Value.Prefabs.Any(f => p.Contains(f, StringComparison.OrdinalIgnoreCase))))
            .Select(kv => kv.Key).ToList();
    }

    /// <summary>Path of the RustEdit template for a monument key, built (and cached) on first request.</summary>
    public async Task<string?> TemplateAsync(string key)
    {
        if (!LightenSettings.Monuments.TryGetValue(key, out var mon)) return null;
        Directory.CreateDirectory(TemplatesDir);
        var path = Path.Combine(TemplatesDir, key + ".map");
        if (File.Exists(path)) return path;
        var ids = await IdsAsync();
        var map = await Task.Run(() => MonumentKit.BuildTemplate(_opt.MapsDir, ids, mon.Prefabs));
        if (map == null) return null;
        var tmp = path + ".tmp";
        await Task.Run(() => map.Write(tmp));
        File.Move(tmp, path, true);
        return path;
    }

    /// <summary>Reads an edited template and stores the additions around its monument.</summary>
    public async Task<CustomMonument> AddAsync(string mapPath, string name, bool standalone = false)
    {
        var map = await Task.Run(() => MapFile.Read(mapPath));
        var ids = await IdsAsync();
        if (standalone)
        {
            var so = MonumentKit.ExtractStandalone(map, ids);
            var obj = new CustomMonument
            {
                Id = MapJob.NewPublicId(),
                Name = string.IsNullOrWhiteSpace(name) ? "Свой объект" : name.Trim()[..Math.Min(60, name.Trim().Length)],
                Standalone = true,
                AnchorRu = "свой объект",
                Anchor = CustomMonument.Of(so.Anchor),
                Items = so.Items.Select(p => { var t = CustomMonument.Of(p); return new CustomMonument.Item { Id = p.Id, Category = p.Category, Pos = t.Pos, Rot = t.Rot, Scale = t.Scale }; }).ToList(),
                ItemCount = so.Items.Count,
                Radius = MathF.Round(so.Radius, 1),
                DroppedFar = so.DroppedFar,
                CreatedAt = DateTime.UtcNow,
            };
            lock (_lock) File.WriteAllText(Path.Combine(Dir, obj.Id + ".json"), JsonSerializer.Serialize(obj, Json));
            return obj;
        }
        MonumentKit.Extracted ex;
        try { ex = MonumentKit.Extract(map, ids); }
        catch (InvalidDataException) when (!map.Prefabs.Any(p => ids.ContainsKey(p.Id)))
        {
            // Maybe a monument none of our maps had when the ids were learned: learn again, then retry.
            ids = await IdsAsync(relearn: true);
            ex = MonumentKit.Extract(map, ids);
        }
        var key = LightenSettings.Monuments.FirstOrDefault(kv => kv.Value.Prefabs.Any(f => ex.AnchorPath.Contains(f, StringComparison.OrdinalIgnoreCase))).Key;
        var cm = new CustomMonument
        {
            Id = MapJob.NewPublicId(),
            Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(ex.AnchorPath) : name.Trim()[..Math.Min(60, name.Trim().Length)],
            AnchorId = ex.AnchorId,
            AnchorPath = ex.AnchorPath,
            AnchorKey = key,
            AnchorRu = key != null ? LightenSettings.Monuments[key].Ru : Path.GetFileNameWithoutExtension(ex.AnchorPath),
            Anchor = CustomMonument.Of(ex.Anchor),
            Items = ex.Items.Select(p => { var t = CustomMonument.Of(p); return new CustomMonument.Item { Id = p.Id, Category = p.Category, Pos = t.Pos, Rot = t.Rot, Scale = t.Scale }; }).ToList(),
            ItemCount = ex.Items.Count,
            Radius = MathF.Round(ex.Radius, 1),
            DroppedFar = ex.DroppedFar,
            CreatedAt = DateTime.UtcNow,
        };
        lock (_lock) File.WriteAllText(Path.Combine(Dir, cm.Id + ".json"), JsonSerializer.Serialize(cm, Json));
        return cm;
    }
}
