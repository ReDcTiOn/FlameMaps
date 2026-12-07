using System.Text.Json.Serialization;
using FlameMaps.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);
builder.AddFlameMapsEnv();

builder.Services.Configure<FlameMapsOptions>(builder.Configuration.GetSection("FlameMaps"));
builder.Services.PostConfigure<FlameMapsOptions>(o =>
{
    // The panel's game server downloads levels from the public site unless another address is given.
    if (string.IsNullOrWhiteSpace(o.LevelBaseUrl)) o.LevelBaseUrl = builder.Configuration["Auth:PublicBaseUrl"] ?? "";
});
builder.Services.AddHttpClient("pterodactyl", c => c.Timeout = TimeSpan.FromSeconds(60));
builder.Services.AddHttpClient("pterodactyl-files", c => c.Timeout = TimeSpan.FromMinutes(15));
builder.Services.AddSingleton<IGameServer>(sp =>
{
    var o = sp.GetRequiredService<IOptions<FlameMapsOptions>>().Value;
    return o.UsePterodactyl
        ? new PterodactylGameServer(o, sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<ILogger<PterodactylGameServer>>())
        : new LocalGameServer(o, sp.GetRequiredService<MapStore>(), sp.GetRequiredService<ILogger<LocalGameServer>>());
});
// Sign-in cookies stay valid across container rebuilds: keys live in the data folder.
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Configuration["FlameMaps:DataDir"] ?? new FlameMapsOptions().DataDir, "keys")))
    .SetApplicationName("FlameMaps");
// Behind Cloudflare / a reverse proxy: the real scheme (https) and client address come in X-Forwarded-* headers.
var behindProxy = string.Equals(Environment.GetEnvironmentVariable("BEHIND_PROXY"), "true", StringComparison.OrdinalIgnoreCase);
if (behindProxy)
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.KnownNetworks.Clear();
        o.KnownProxies.Clear();
    });
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
builder.AddSteamAdminAuth();
builder.Services.AddSingleton<MapStore>();
builder.Services.AddSingleton<PresetStore>();
builder.Services.AddSingleton<CustomMonumentStore>();
builder.Services.AddSingleton<GenerationQueue>();
builder.Services.AddHostedService<GenerationWorker>();

var app = builder.Build();
var opt = app.Services.GetRequiredService<IOptions<FlameMapsOptions>>().Value;
var store = app.Services.GetRequiredService<MapStore>();
var queue = app.Services.GetRequiredService<GenerationQueue>();
var presets = app.Services.GetRequiredService<PresetStore>();
var customMonuments = app.Services.GetRequiredService<CustomMonumentStore>();
var game = app.Services.GetRequiredService<IGameServer>();

if (behindProxy) app.UseForwardedHeaders();
if (opt.UsePterodactyl)
{
    if (!opt.Pterodactyl.Configured)
        app.Logger.LogError("GENERATOR=pterodactyl, but PTERODACTYL_URL / PTERODACTYL_API_KEY / PTERODACTYL_SERVER_ID are not all set in .env");
    if (string.IsNullOrWhiteSpace(opt.LevelBaseUrl))
        app.Logger.LogError("SITE_URL (or LEVEL_BASE_URL) is not set: the game server cannot download edited and uploaded maps");
}

// The UI is a few small files: always revalidate so an update shows up on the next page load.
var uiFiles = new StaticFileOptions { OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache" };
app.UseDefaultFiles();
app.UseStaticFiles(uiFiles);

app.UseAuthentication();
app.UseAuthorization();

// Mutating API calls must come from our own page (custom header), on top of the SameSite=Lax session cookie.
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path;
    if (path.StartsWithSegments("/api") && !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)
        && ctx.Request.Headers["X-FlameMaps"] != "1")
    {
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    await next();
});

// Admin-only raw files: /files/{size-seed}/... (logs, .map, everything). Players get files through /p/{publicId}/... only.
var types = new FileExtensionContentTypeProvider();
types.Mappings[".map"] = "application/octet-stream";
types.Mappings[".dat"] = "application/octet-stream";
types.Mappings[".log"] = "text/plain; charset=utf-8";
Directory.CreateDirectory(opt.MapsDir);
app.Use(async (ctx, next) =>
{
    var p = ctx.Request.Path;
    if (p.StartsWithSegments("/files"))
    {
        var v = p.Value ?? "";
        if (v.EndsWith("/job.json", StringComparison.OrdinalIgnoreCase) || v.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || !await SteamAuth.IsAdminAsync(ctx))
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
    }
    await next();
});
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(opt.MapsDir),
    RequestPath = "/files",
    ContentTypeProvider = types,
    OnPrepareResponse = ctx =>
    {
        var name = ctx.File.Name;
        if (name.EndsWith(".map") || name.EndsWith(".dat")) ctx.Context.Response.Headers.ContentDisposition = $"attachment; filename=\"{name}\"";
        ctx.Context.Response.Headers.CacheControl = name.EndsWith(".log") || name.EndsWith(".json") ? "private, no-cache" : "private, max-age=86400";
    },
});

app.MapSteamAuth();

/* ---------------- Public: what a player with a link can see ---------------- */

// Who is looking at the page. Says nothing about how to log in.
app.MapGet("/api/me", async (HttpContext ctx) => new { admin = await SteamAuth.IsAdminAsync(ctx) });

// One finished map by its public id — only what the viewer needs, never logs or file names.
app.MapGet("/api/public/{publicId}", (string publicId) =>
{
    var j = store.GetByPublicId(publicId);
    if (j == null || j.Status != JobStatus.Done) return Results.NotFound();
    return Results.Ok(new
    {
        id = j.PublicId,
        publicId = j.PublicId,
        kind = j.Kind,
        lightened = j.Lighten != null,
        name = j.Name,
        seed = j.Seed,
        size = j.Size,
        status = j.Status,
        startedAt = j.StartedAt,
        finishedAt = j.FinishedAt,
        hasThumb = j.HasThumb,
        summary = j.Summary,
    });
});

// Files a viewer may load for that map.
var publicFiles = new HashSet<string>(StringComparer.Ordinal) { "map.jpg", "thumb.jpg", "map.json", "heat.json", "paths.json" };
app.MapGet("/p/{publicId}/{file}", (HttpContext ctx, string publicId, string file) =>
{
    var j = store.GetByPublicId(publicId);
    if (j == null || j.Status != JobStatus.Done || !publicFiles.Contains(file)) return Results.NotFound();
    var path = Path.Combine(store.Folder(j.Id), file);
    if (!File.Exists(path)) return Results.NotFound();
    ctx.Response.Headers.CacheControl = file.EndsWith(".json") ? "no-cache" : "public, max-age=86400";
    types.TryGetContentType(file, out var contentType);
    return Results.File(path, contentType ?? "application/octet-stream", enableRangeProcessing: true);
});

// English monument name -> translated name, merged from every generated map. Lets a map whose export lacked
// a translation (or was made by an older plugin) still show game names in the site language.
app.MapGet("/api/names/{lang}", (string lang) =>
{
    var dict = new SortedDictionary<string, string>(StringComparer.Ordinal);
    foreach (var job in store.All.Where(j => j.Status == JobStatus.Done))
    {
        var path = Path.Combine(store.Folder(job.Id), "map.json");
        if (!File.Exists(path)) continue;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("monuments", out var mons)) continue;
            foreach (var m in mons.EnumerateArray())
            {
                if (!m.TryGetProperty("names", out var names) || names.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                if (!names.TryGetProperty(lang, out var tr)) continue;
                var en = m.TryGetProperty("name", out var n) ? n.GetString() : null;
                var text = tr.GetString();
                if (!string.IsNullOrWhiteSpace(en) && !string.IsNullOrWhiteSpace(text)) dict[en!] = text!;
            }
        }
        catch (System.Text.Json.JsonException) { }
    }
    return dict;
});

// Uploaded and edited maps reach the game server through server.levelurl, only with the job's secret token
// (24 random characters), so an unreleased map never leaks through this URL. A local RustDedicated is on the same
// machine: then only loopback may fetch. A panel server is elsewhere: the token alone guards it.
app.MapGet("/internal/level/{token}.map", (HttpContext ctx, string token) =>
{
    var ip = ctx.Connection.RemoteIpAddress;
    if (!opt.UsePterodactyl && (ip == null || !System.Net.IPAddress.IsLoopback(ip))) return Results.NotFound();
    if (token.Length < 20) return Results.NotFound();
    var j = store.GetByLevelToken(token);
    if (j?.MapFile == null) return Results.NotFound();
    var path = Path.Combine(store.Folder(j.Id), j.MapFile);
    if (!File.Exists(path)) return Results.NotFound();
    // The same link also goes into game servers' server.levelurl, and every player downloads the map from it. A token
    // always means the same file (a regenerated map gets a new one), so Cloudflare may keep it for good.
    ctx.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
    return Results.File(path, "application/octet-stream", enableRangeProcessing: true);
}).ExcludeFromDescription();

// Where game servers and players can download a level from this site: the public address, only with a panel generator
// (with a local RustDedicated the level link answers on this machine only).
string? PublicLevelBase()
{
    if (!opt.UsePterodactyl) return null;
    foreach (var c in new[] { app.Configuration["Auth:PublicBaseUrl"], opt.LevelBaseUrl })
        if (Uri.TryCreate(c?.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && !u.IsLoopback)
            return c!.Trim().TrimEnd('/');
    return null;
}

// Shared map links: /m/{publicId} serves the same page, which switches into read-only viewer mode.
app.MapFallbackToFile("m/{publicId}", "index.html", uiFiles);

/* ---------------- Admin: catalogue, generation, management ---------------- */

var api = app.MapGroup("/api").RequireAuthorization(SteamAuth.Policy);

api.MapGet("/status", async (CancellationToken ct) =>
{
    var s = await game.StatusAsync(ct);
    return new
    {
        generator = opt.UsePterodactyl ? "pterodactyl" : "local",
        problem = s.Problem,
        current = queue.CurrentId,
        queued = store.All.Count(j => j.Status == JobStatus.Queued),
        serverRamBytes = s.RamUsed,
        totalRamBytes = s.RamTotal,
        levelBase = PublicLevelBase(),
    };
});

api.MapGet("/maps", () => store.All.OrderByDescending(j => j.CreatedAt));

api.MapGet("/maps/{id}", (string id) => store.Get(id) is { } j ? Results.Ok(j) : Results.NotFound());

// Monuments the generator can be told not to place (world config PrefabBlacklist).
api.MapGet("/gen/monuments", () => LightenSettings.Monuments.Select(kv => new { key = kv.Key, ru = kv.Value.Ru, rules = LightenSettings.RuleCapable(kv.Key), prefab = kv.Value.Prefabs[0] }));
api.MapGet("/gen/objects", () => LightenSettings.Objects.Select(kv => new { key = kv.Key, ru = kv.Value.Ru, hint = kv.Value.Hint }));

// Custom monuments: a RustEdit template around one original monument → the added prefabs, placed at every such
// monument when a map is generated with it selected (plugin, post-processing).
api.MapGet("/custom-monuments", () => customMonuments.All.Select(m => new
{
    m.Id, m.Name, m.AnchorKey, m.AnchorRu, m.AnchorPath, m.ItemCount, m.Radius, m.DroppedFar, m.CreatedAt, m.ReplaceOriginal,
    m.Standalone, m.Placement, m.EdgeMargin, m.HeightMode,
}));
api.MapPatch("/custom-monuments/{id}", (string id, CustomMonumentPatch req) =>
    customMonuments.SetOptions(id, req.ReplaceOriginal, req.Placement, req.EdgeMargin, req.HeightMode, req.Name) is { } m
        ? Results.Ok(new { m.Id, m.Name, m.ReplaceOriginal, m.Placement, m.EdgeMargin, m.HeightMode }) : Results.NotFound());
api.MapGet("/custom-monuments/templates", async () =>
{
    var keys = await customMonuments.TemplateKeysAsync();
    return keys.Select(k => new { key = k, ru = LightenSettings.Monuments[k].Ru }).OrderBy(x => x.ru);
});
api.MapGet("/custom-monuments/template/{key}", async (string key) =>
{
    var path = await customMonuments.TemplateAsync(key);
    return path == null
        ? Results.NotFound(new { error = "Нет готовой карты с этим монументом — сгенерируйте любую карту, где он есть." })
        : Results.File(path, "application/octet-stream", $"template-{key}.map");
});
api.MapDelete("/custom-monuments/{id}", (string id) => customMonuments.Remove(id) ? Results.NoContent() : Results.NotFound());
api.MapPost("/custom-monuments/upload", async (HttpContext ctx, string? name, string? kind) =>
{
    var limit = (long)opt.MaxUploadMb * 1024 * 1024;
    var sizeFeature = ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
    if (sizeFeature is { IsReadOnly: false }) sizeFeature.MaxRequestBodySize = limit;
    if (ctx.Request.ContentLength is long len && len > limit)
        return Results.BadRequest(new { error = $"Файл больше {opt.MaxUploadMb} МБ." });
    Directory.CreateDirectory(opt.UploadsDir);
    var tmp = Path.Combine(opt.UploadsDir, $"monument-{Guid.NewGuid():N}.part");
    try
    {
        await using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            await ctx.Request.Body.CopyToAsync(fs, ctx.RequestAborted);
        var cm = await customMonuments.AddAsync(tmp, name ?? "", standalone: kind == "object");
        return Results.Created($"/api/custom-monuments/{cm.Id}", new { cm.Id, cm.Name, cm.AnchorKey, cm.AnchorRu, cm.AnchorPath, cm.ItemCount, cm.Radius, cm.DroppedFar, cm.CreatedAt, cm.Standalone });
    }
    catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
    {
        return Results.BadRequest(new { error = e is EndOfStreamException ? "Файл оборван — это не целая карта Rust." : e.Message });
    }
    catch (Exception e) when (e is IOException or OperationCanceledException or BadHttpRequestException)
    {
        return Results.BadRequest(new { error = "Загрузка прервалась или файл слишком большой." });
    }
    finally { File.Delete(tmp); }
});

// The admin's own presets of generator settings (the built-in ones live in the page).
api.MapGet("/gen/presets", () => presets.All);
api.MapPost("/gen/presets", (SavePresetRequest req) =>
{
    var name = (req.Name ?? "").Trim();
    if (name.Length is < 1 or > 40) return Results.BadRequest(new { error = "Название пресета: от 1 до 40 символов." });
    if (req.Settings == null) return Results.BadRequest(new { error = "Нет настроек." });
    if (presets.All.Count >= 50 && !presets.All.Any(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        return Results.BadRequest(new { error = "Слишком много пресетов (до 50). Удалите лишние." });
    return Results.Ok(presets.Save(name, req.Settings.Normalized()));
});
api.MapDelete("/gen/presets/{id}", (string id) => presets.Remove(id) ? Results.NoContent() : Results.NotFound());

api.MapPost("/maps", (CreateMapRequest req) =>
{
    var size = req.Size ?? 4000;
    if (size < 1000 || size > 6000) return Results.BadRequest(new { error = "Размер карты должен быть от 1000 до 6000." });
    var seed = req.Seed ?? Random.Shared.Next(1, int.MaxValue);
    if (seed < 0) return Results.BadRequest(new { error = "Сид должен быть от 0 до 2147483647." });

    var lighten = req.Lighten?.Normalized();
    // From 4250 up the game builds the railway by itself: the option changes nothing there.
    if (lighten != null && size >= 4250) lighten.RailsOnSmallMaps = false;
    // Only custom monuments that still exist.
    if (lighten != null) lighten.CustomMonuments = lighten.CustomMonuments.Where(id => customMonuments.Get(id) != null).ToList();
    if (lighten is { IsNoop: true }) lighten = null;
    var id = MapJob.MakeId(size, seed) + (lighten != null ? "-l" + lighten.Key() : "");
    var existing = store.Get(id);
    if (existing != null) return Results.Ok(existing);

    var job = new MapJob { Id = id, Seed = seed, Size = size, Lighten = lighten, Status = JobStatus.Queued, Stage = "В очереди", CreatedAt = DateTime.UtcNow };
    store.TryAdd(job);
    queue.Enqueue(id);
    return Results.Created($"/api/maps/{id}", job);
});

// Upload a ready .map (RustMaps, RustEdit, another generator). The body is the raw file, streamed to disk.
// It then goes through the same pipeline as a generated map: RustDedicated loads it via server.levelurl and the
// plugin exports the image, monuments, trees and overlays. The same file uploaded twice returns the existing map.
api.MapPost("/maps/upload", async (HttpContext ctx, string? file, string? name) =>
{
    var original = Path.GetFileName(file ?? "");
    if (!original.EndsWith(".map", StringComparison.OrdinalIgnoreCase))
        return Results.BadRequest(new { error = "Нужен файл карты с расширением .map." });

    var limit = (long)opt.MaxUploadMb * 1024 * 1024;
    var sizeFeature = ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
    if (sizeFeature is { IsReadOnly: false }) sizeFeature.MaxRequestBodySize = limit;
    if (ctx.Request.ContentLength is long len && len > limit)
        return Results.BadRequest(new { error = $"Файл больше {opt.MaxUploadMb} МБ." });

    Directory.CreateDirectory(opt.UploadsDir);
    var tmp = Path.Combine(opt.UploadsDir, $"{Guid.NewGuid():N}.part");
    string sha;
    long bytes;
    var header = new byte[4];
    try
    {
        await using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
        using (var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256))
        {
            var buf = new byte[1 << 16];
            int n, got = 0;
            while ((n = await ctx.Request.Body.ReadAsync(buf, ctx.RequestAborted)) > 0)
            {
                if (got < 4) { var c = Math.Min(4 - got, n); Array.Copy(buf, 0, header, got, c); got += c; }
                hash.AppendData(buf, 0, n);
                await fs.WriteAsync(buf.AsMemory(0, n), ctx.RequestAborted);
            }
            bytes = fs.Length;
            sha = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }
    }
    catch (Exception e) when (e is IOException or OperationCanceledException or BadHttpRequestException)
    {
        File.Delete(tmp);
        return Results.BadRequest(new { error = "Загрузка прервалась или файл слишком большой." });
    }

    // A Rust .map starts with its format version (a small little-endian uint), then LZ4-compressed world data.
    var version = BitConverter.ToUInt32(header, 0);
    if (bytes < 1024 || version == 0 || version > 1000)
    {
        File.Delete(tmp);
        return Results.BadRequest(new { error = "Это не похоже на карту Rust (.map)." });
    }

    var existing = store.GetBySha256(sha);
    if (existing != null) { File.Delete(tmp); return Results.Ok(existing); }

    var safeFile = System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(original), @"[^\w\-. ]", "_").Trim();
    if (safeFile.Length == 0) safeFile = "custom";
    if (safeFile.Length > 60) safeFile = safeFile[..60];
    var title = (name ?? "").Trim();
    if (title.Length == 0) title = Path.GetFileNameWithoutExtension(original);
    if (title.Length > 60) title = title[..60];

    var job = new MapJob
    {
        Id = "custom-" + sha[..12],
        Kind = MapKind.Custom,
        Name = title,
        SourceSha256 = sha,
        LevelToken = MapJob.NewPublicId() + MapJob.NewPublicId(),
        MapFile = safeFile + ".map",
        MapFileBytes = bytes,
        Status = JobStatus.Queued,
        Stage = "В очереди",
        CreatedAt = DateTime.UtcNow,
    };
    var dir = store.Folder(job.Id);
    Directory.CreateDirectory(dir);
    File.Move(tmp, Path.Combine(dir, job.MapFile), true);
    store.TryAdd(job);
    queue.Enqueue(job.Id);
    return Results.Created($"/api/maps/{job.Id}", job);
});

// Last lines of a job's server log, cleaned for display (no ANSI colours, stack frames or the echoed duplicates).
api.MapGet("/maps/{id}/log", (string id, int? lines) =>
{
    if (store.Get(id) == null) return Results.NotFound();
    var path = Path.Combine(store.Folder(id), "server.log");
    if (!File.Exists(path)) return Results.Ok(Array.Empty<string>());
    string text;
    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
    using (var reader = new StreamReader(fs))
        text = reader.ReadToEnd();
    var ansi = new System.Text.RegularExpressions.Regex(@"\x1B\[[0-9;]*m");
    var result = new List<string>();
    foreach (var raw in text.Split('\n'))
    {
        var line = ansi.Replace(raw, "").TrimEnd('\r').TrimEnd();
        if (line.Length == 0 || line.TrimStart().StartsWith("at ", StringComparison.Ordinal) || line.StartsWith("[CrashSessionMarker]")) continue;
        if (line.StartsWith("Command Line:")) line = "Command Line: RustDedicated.exe …";
        if (result.Count > 0 && result[^1] == line) continue;
        result.Add(line.Length > 220 ? line[..220] + "…" : line);
    }
    var take = Math.Clamp(lines ?? 40, 1, 400);
    return Results.Ok(result.Skip(Math.Max(0, result.Count - take)));
});

api.MapPost("/maps/{id}/retry", (string id) =>
{
    var job = store.Get(id);
    if (job == null) return Results.NotFound();
    if (job.Status is JobStatus.Running or JobStatus.Queued) return Results.Conflict(new { error = "Задача уже в работе." });
    job.Status = JobStatus.Queued; job.Stage = "В очереди"; job.Progress = 0; job.Error = null; job.LastLog = null;
    store.Save(job);
    queue.Enqueue(id);
    return Results.Ok(job);
});

api.MapDelete("/maps/{id}", (string id) =>
{
    var job = store.Get(id);
    if (job == null) return Results.NotFound();
    if (job.Status == JobStatus.Running) return Results.Conflict(new { error = "Нельзя удалить карту во время генерации." });
    store.Remove(id);
    return Results.NoContent();
});

app.Run();

record CreateMapRequest(int? Seed, int? Size, LightenSettings? Lighten);
record SavePresetRequest(string? Name, LightenSettings? Settings);
record CustomMonumentPatch(bool? ReplaceOriginal, string? Placement, int? EdgeMargin, string? HeightMode, string? Name);
