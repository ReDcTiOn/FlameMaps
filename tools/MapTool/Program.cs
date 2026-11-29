// MapTool: dump a Rust .map read by the service's MapFile, optionally write it back and re-read (round trip).
// Usage: dotnet run -- <file.map> [roundtrip-out.map]
using System.Diagnostics;
using FlameMaps.Web;

if (args[0] == "ids")
{
    // dotnet run -- ids <mapsDir> [fragment out.map]: learn monument ids, optionally build a template.
    var t = Stopwatch.StartNew();
    var ids = MonumentKit.LearnPrefabIds(args[1], Console.WriteLine);
    Console.WriteLine($"{ids.Count} monument ids in {t.ElapsedMilliseconds} ms");
    foreach (var kv in ids.OrderBy(k => k.Value)) Console.WriteLine($"  {kv.Key,11}  {kv.Value}");
    if (args.Length > 3)
    {
        var tpl = MonumentKit.BuildTemplate(args[1], ids, new[] { args[2] });
        if (tpl == null) { Console.WriteLine("no map has " + args[2]); return; }
        tpl.Write(args[3]);
        Console.WriteLine($"template: size {tpl.Size}, prefabs {tpl.Prefabs.Count}, {new FileInfo(args[3]).Length} bytes");
        var back = MapFile.Read(args[3]);
        var ex = MonumentKit.Extract(back, ids);
        Console.WriteLine("extract (should fail: nothing added) — unexpected");
    }
    return;
}
if (args[0] == "near")
{
    // dotnet run -- near <file.map> <prefabId> <x> <z>: prefabs of that id within 150 m of a point, with distance and height
    var m1 = MapFile.Read(args[1]);
    uint pid = uint.Parse(args[2]);
    float cx = float.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture), cz = float.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture);
    var near = m1.Prefabs.Where(p => p.Id == pid).Select(p => (p, d: MathF.Sqrt((p.Position.X - cx) * (p.Position.X - cx) + (p.Position.Z - cz) * (p.Position.Z - cz)))).Where(t => t.d < 150).OrderBy(t => t.d).ToList();
    Console.WriteLine($"{near.Count} within 150 m; distances {string.Join(", ", near.Select(t => t.d.ToString("F1")).Distinct())}; heights {near.Min(t => t.p.Position.Y):F1}..{near.Max(t => t.p.Position.Y):F1}");
    return;
}
if (args[0] == "counts")
{
    // dotnet run -- counts <file.map>: prefab ids by count (to find an id by a known count from map.json)
    var m0 = MapFile.Read(args[1]);
    foreach (var g in m0.Prefabs.GroupBy(p => (p.Id, p.Category)).OrderByDescending(g => g.Count()).Take(40))
        Console.WriteLine($"  {g.Key.Id,11} {g.Key.Category,-12} {g.Count()}");
    return;
}
if (args[0] == "extract")
{
    // dotnet run -- extract <mapsDir> <edited.map> <out.json> <name>: what the service stores for an uploaded monument
    var ids = MonumentKit.LearnPrefabIds(args[1]);
    var ex = MonumentKit.Extract(MapFile.Read(args[2]), ids);
    float[] V(MapFile.Vec3 v) => new[] { v.X, v.Y, v.Z };
    var json = System.Text.Json.JsonSerializer.Serialize(new
    {
        Id = "test" + Environment.TickCount64 % 100000, Name = args[4], AnchorId = ex.AnchorId, AnchorPath = ex.AnchorPath, AnchorKey = "outpost", AnchorRu = "Аванпост",
        Anchor = new { Pos = V(ex.Anchor.Position), Rot = V(ex.Anchor.Rotation), Scale = V(ex.Anchor.Scale) },
        Items = ex.Items.Select(p => new { Id = p.Id, Category = p.Category, Pos = V(p.Position), Rot = V(p.Rotation), Scale = V(p.Scale) }),
        ItemCount = ex.Items.Count, Radius = ex.Radius, DroppedFar = ex.DroppedFar, CreatedAt = DateTime.UtcNow,
    });
    File.WriteAllText(args[3], json);
    Console.WriteLine($"anchor {ex.AnchorPath}, {ex.Items.Count} items, radius {ex.Radius:F1}");
    return;
}
if (args[0] == "fake-edit")
{
    // dotnet run -- fake-edit <template.map> <out.map> <prefabId> <count> <radius>: what an edit in RustEdit would add:
    // a ring of one prefab around the template's only monument, on the monument's height.
    var t = MapFile.Read(args[1]);
    var a = t.Prefabs.Single();
    uint id = uint.Parse(args[3]); int n = int.Parse(args[4]); float r = float.Parse(args[5], System.Globalization.CultureInfo.InvariantCulture);
    for (int i = 0; i < n; i++)
    {
        double ang = 2 * Math.PI * i / n;
        t.Prefabs.Add(new MapFile.MapPrefab
        {
            Category = "Decor", Id = id,
            Position = new MapFile.Vec3(a.Position.X + (float)(Math.Cos(ang) * r), a.Position.Y + 2f, a.Position.Z + (float)(Math.Sin(ang) * r)),
            Rotation = new MapFile.Vec3(0, (float)(i * 360.0 / n), 0),
        });
    }
    t.Write(args[2]);
    Console.WriteLine($"anchor {a.Id} at ({a.Position.X:F1}, {a.Position.Y:F1}, {a.Position.Z:F1}) rot {a.Rotation.Y:F1}; added {n} × {id} at r={r}");
    return;
}
if (args[0] == "fake-object")
{
    // dotnet run -- fake-object <base.map> <custom-monument.json> <out.map> <x> <z> <y>: what a standalone object built on an
    // empty RustEdit map looks like — the base map with no prefabs, plus the custom monument's items around (x, y, z).
    var t = MapFile.Read(args[1]);
    t.Prefabs.Clear();
    t.Paths.Clear();
    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(args[2]));
    var root = doc.RootElement;
    var anchor = root.GetProperty("Anchor").GetProperty("Pos");
    float ax = anchor[0].GetSingle(), ay = anchor[1].GetSingle(), az = anchor[2].GetSingle();
    var inv = System.Globalization.CultureInfo.InvariantCulture;
    float x = float.Parse(args[4], inv), z = float.Parse(args[5], inv), y = float.Parse(args[6], inv);
    foreach (var it in root.GetProperty("Items").EnumerateArray())
    {
        var p = it.GetProperty("Pos"); var r = it.GetProperty("Rot"); var s = it.GetProperty("Scale");
        t.Prefabs.Add(new MapFile.MapPrefab
        {
            Category = it.GetProperty("Category").GetString() ?? "Decor", Id = it.GetProperty("Id").GetUInt32(),
            Position = new MapFile.Vec3(x + p[0].GetSingle() - ax, y + p[1].GetSingle() - ay, z + p[2].GetSingle() - az),
            Rotation = new MapFile.Vec3(r[0].GetSingle(), r[1].GetSingle(), r[2].GetSingle()),
            Scale = new MapFile.Vec3(s[0].GetSingle(), s[1].GetSingle(), s[2].GetSingle()),
        });
    }
    t.Write(args[3]);
    Console.WriteLine($"{t.Prefabs.Count} prefabs around ({x}, {y}, {z}); heights {t.Prefabs.Min(q => q.Position.Y):F1}..{t.Prefabs.Max(q => q.Position.Y):F1}");
    return;
}
if (args[0] == "make-arena")
{
    // dotnet run -- make-arena <base.map> <out.map>: a test arena on an otherwise empty map, built from the game's
    // map-maker prefabs (modding/admin: indestructible cliffs and rocks) plus wrecked cars as cover. Base at y = 0.
    const uint CliffMed = 3695298025, RockBig = 3993923542, RockMed = 2774275652, RockSmall = 2998578701, Clutter = 3408002736;
    uint[] cars = { 2300745015, 3899602347, 1677134398, 3293125979 };
    var t = MapFile.Read(args[1]);
    t.Prefabs.Clear();
    t.Paths.Clear();
    float c = t.Size / 2f;   // map coordinates run from -size/2 to size/2: the arena stands at the centre of the map
    void Add(uint id, double ang, float r, float yaw, float y = 0f) => t.Prefabs.Add(new MapFile.MapPrefab
    {
        Category = "Decor", Id = id,
        Position = new MapFile.Vec3((float)(Math.Sin(ang) * r), y, (float)(Math.Cos(ang) * r)),
        Rotation = new MapFile.Vec3(0, yaw, 0), Scale = new MapFile.Vec3(1, 1, 1),
    });
    double Deg(double d) => d * Math.PI / 180;
    // Wall: 14 cliffs on a 74 m ring facing the middle; two gaps (north and south) are the entrances.
    for (int i = 0; i < 16; i++)
    {
        if (i == 0 || i == 8) continue;
        double a = 360.0 * i / 16;
        Add(CliffMed, Deg(a), 74f, (float)((a + 180) % 360));
    }
    Add(RockBig, 0, 0, 30);                                                              // the centre
    for (int i = 0; i < 4; i++) Add(RockMed, Deg(45 + 90 * i), 32f, (float)(90 * i + 20));  // four big covers
    for (int i = 0; i < 8; i++) Add(RockSmall, Deg(22.5 + 45 * i), 20f, (float)(45 * i));   // ring of low rocks
    for (int i = 0; i < 4; i++) Add(cars[i], Deg(90 * i), 46f, (float)(90 * i + 90));        // wrecks across the lanes
    for (int i = 0; i < 10; i++) Add(Clutter, Deg(36 * i + 10), 56f, (float)(36 * i));       // pebbles near the wall
    t.Write(args[2]);
    Console.WriteLine($"arena: {t.Prefabs.Count} prefabs, map size {t.Size}, {new FileInfo(args[2]).Length} bytes");
    return;
}
if (args[0] == "extract-object")
{
    // dotnet run -- extract-object <object.map> <out.json> <id> <name>: what the service stores for an uploaded standalone object
    var m = MapFile.Read(args[1]);
    var ex = MonumentKit.ExtractStandalone(m, new Dictionary<uint, string>());
    var a = ex.Anchor.Position;
    var json = System.Text.Json.JsonSerializer.Serialize(new
    {
        Id = args[3], Name = args[4], AnchorId = 0, AnchorPath = "", AnchorKey = (string?)null, AnchorRu = "свой объект",
        Anchor = new { Pos = new[] { a.X, a.Y, a.Z }, Rot = new[] { 0f, 0f, 0f }, Scale = new[] { 1f, 1f, 1f } },
        Items = ex.Items.Select(p => new { p.Id, p.Category, Pos = new[] { p.Position.X, p.Position.Y, p.Position.Z }, Rot = new[] { p.Rotation.X, p.Rotation.Y, p.Rotation.Z }, Scale = new[] { p.Scale.X, p.Scale.Y, p.Scale.Z } }),
        ItemCount = ex.Items.Count, Radius = MathF.Round(ex.Radius, 1), ex.DroppedFar, CreatedAt = DateTime.UtcNow,
        ReplaceOriginal = false, Standalone = true, Placement = "ne", EdgeMargin = 100, HeightMode = "template",
    });
    File.WriteAllText(args[2], json);
    Console.WriteLine($"centre ({a.X:F1}, {a.Z:F1}), {ex.Items.Count} items, radius {ex.Radius:F1}");
    return;
}
var path = args[0];
var sw = Stopwatch.StartNew();
var map = MapFile.Read(path);
Console.WriteLine($"read {sw.ElapsedMilliseconds} ms: version {map.Version}, size {map.Size}, maps {map.Maps.Count}, prefabs {map.Prefabs.Count}, paths {map.Paths.Count}");
foreach (var m in map.Maps) Console.WriteLine($"  map '{m.Name}' {m.Data.Length} bytes");
foreach (var p in map.Prefabs.Take(3)) Console.WriteLine($"  prefab {p.Id} '{p.Category}' pos ({p.Position.X:F1}, {p.Position.Y:F1}, {p.Position.Z:F1}) rot ({p.Rotation.X:F1}, {p.Rotation.Y:F1}, {p.Rotation.Z:F1}) scale ({p.Scale.X:F2}, {p.Scale.Y:F2}, {p.Scale.Z:F2})");
var cats = map.Prefabs.GroupBy(p => p.Category).OrderByDescending(g => g.Count()).Take(8);
Console.WriteLine("  categories: " + string.Join(", ", cats.Select(g => $"'{g.Key}'={g.Count()}")));
var outside = map.Prefabs.Count(p => Math.Abs(p.Position.X) > map.Size / 2f + 600 || Math.Abs(p.Position.Z) > map.Size / 2f + 600);
Console.WriteLine($"  prefabs outside the world bounds: {outside}");

if (args.Length > 1)
{
    sw.Restart();
    map.Write(args[1]);
    var back = MapFile.Read(args[1]);
    bool same = back.Size == map.Size && back.Maps.Count == map.Maps.Count && back.Prefabs.Count == map.Prefabs.Count && back.Paths.Count == map.Paths.Count
        && back.Maps.Zip(map.Maps).All(t => t.First.Name == t.Second.Name && t.First.Data.AsSpan().SequenceEqual(t.Second.Data))
        && back.Prefabs.Zip(map.Prefabs).All(t => t.First.Id == t.Second.Id && t.First.Position == t.Second.Position && t.First.Rotation == t.Second.Rotation && t.First.Scale == t.Second.Scale && t.First.Category == t.Second.Category)
        && back.Paths.Zip(map.Paths).All(t => t.First.AsSpan().SequenceEqual(t.Second));
    Console.WriteLine($"round trip {sw.ElapsedMilliseconds} ms: {(same ? "identical" : "DIFFERENT")}, {new FileInfo(args[1]).Length} bytes");
}
