using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace FlameMaps.Web;

public sealed class PterodactylOptions
{
    /// <summary>Panel address, e.g. https://panel.example.com.</summary>
    public string PanelUrl { get; set; } = "";
    /// <summary>Client API key (Account → API Credentials, starts with ptlc_).</summary>
    public string ApiKey { get; set; } = "";
    /// <summary>Server identifier: the 8 characters in the panel URL /server/xxxxxxxx.</summary>
    public string ServerId { get; set; } = "";
    /// <summary>+server.identity in the egg's start-up command (the Rust egg uses "rust").</summary>
    public string Identity { get; set; } = "rust";
    // Start-up variables of the Rust egg the service sets before every run (they must be editable by the user).
    public string SeedVariable { get; set; } = "WORLD_SEED";
    public string SizeVariable { get; set; } = "WORLD_SIZE";
    public string LevelVariable { get; set; } = "LEVEL";
    public string MapUrlVariable { get; set; } = "MAP_URL";
    public string ArgsVariable { get; set; } = "ADDITIONAL_ARGS";
    /// <summary>Extra start-up arguments added to every run.</summary>
    public string ExtraArgs { get; set; } = "";
    /// <summary>How long the server may take to come up (update, Oxide) before the run counts as failed.</summary>
    public int StartTimeoutMinutes { get; set; } = 15;

    public bool Configured => !string.IsNullOrWhiteSpace(PanelUrl) && !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(ServerId);
}

public sealed class PterodactylException : Exception
{
    public PterodactylException(string message) : base(message) { }
}

/// <summary>Client API of a Pterodactyl v1 panel for one server: power, start-up variables, files, console.</summary>
public sealed class PterodactylClient
{
    private readonly PterodactylOptions _o;
    private readonly HttpClient _api;
    private readonly HttpClient _plain; // signed Wings download links carry their own token

    public PterodactylClient(PterodactylOptions o, IHttpClientFactory http)
    {
        _o = o;
        _api = http.CreateClient("pterodactyl");
        // Not configured yet: the site still starts (the status bar says what is missing), every panel call fails.
        if (o.Configured && Uri.TryCreate(o.PanelUrl.Trim().TrimEnd('/') + $"/api/client/servers/{o.ServerId.Trim()}/", UriKind.Absolute, out var baseUri))
            _api.BaseAddress = baseUri;
        _api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", o.ApiKey);
        _api.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _plain = http.CreateClient("pterodactyl-files");
    }

    private async Task<JsonNode?> SendAsync(HttpMethod method, string path, HttpContent? body, CancellationToken ct)
    {
        if (_api.BaseAddress == null)
            throw new PterodactylException("Панель не настроена: проверьте PTERODACTYL_URL, PTERODACTYL_API_KEY и PTERODACTYL_SERVER_ID в .env.");
        using var req = new HttpRequestMessage(method, path) { Content = body };
        HttpResponseMessage resp;
        try { resp = await _api.SendAsync(req, ct); }
        catch (HttpRequestException e) { throw new PterodactylException($"Панель Pterodactyl недоступна: {e.Message}"); }
        using (resp)
        {
            var text = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                string detail = text;
                try { detail = JsonNode.Parse(text)?["errors"]?[0]?["detail"]?.GetValue<string>() ?? text; } catch (JsonException) { }
                if (detail.Length > 300) detail = detail[..300];
                throw new PterodactylException((int)resp.StatusCode switch
                {
                    401 or 403 => $"Панель отказала в доступе ({(int)resp.StatusCode}): проверьте API-ключ и доступ к серверу. {detail}",
                    404 => $"Панель не нашла {path} (404): проверьте ID сервера. {detail}",
                    429 => "Панель ограничила частоту запросов (429), попробуйте позже.",
                    _ => $"Панель ответила {(int)resp.StatusCode} на {path}: {detail}",
                });
            }
            return text.Length == 0 ? null : JsonNode.Parse(text);
        }
    }

    private static StringContent Json(object o) => new(JsonSerializer.Serialize(o), Encoding.UTF8, "application/json");
    private static string Q(string s) => Uri.EscapeDataString(s);

    public async Task<JsonNode> ServerAsync(CancellationToken ct) => (await SendAsync(HttpMethod.Get, "", null, ct))!["attributes"]!;

    /// <summary>offline / starting / running / stopping, plus memory in use.</summary>
    public async Task<(string State, long Memory)> ResourcesAsync(CancellationToken ct)
    {
        var a = (await SendAsync(HttpMethod.Get, "resources", null, ct))!["attributes"]!;
        var state = a["current_state"]?.GetValue<string>() ?? "offline";
        // Panel v2 answers "stopped" when Wings reported no state: the same as offline here.
        if (state == "stopped") state = "offline";
        return (state, a["resources"]?["memory_bytes"]?.GetValue<long>() ?? 0);
    }

    public Task PowerAsync(string signal, CancellationToken ct) => SendAsync(HttpMethod.Post, "power", Json(new { signal }), ct);

    public async Task<Dictionary<string, (string Value, bool Editable)>> VariablesAsync(CancellationToken ct)
    {
        var res = new Dictionary<string, (string, bool)>();
        var data = (await SendAsync(HttpMethod.Get, "startup", null, ct))!["data"]!.AsArray();
        foreach (var v in data)
        {
            var a = v!["attributes"]!;
            res[a["env_variable"]!.GetValue<string>()] = (a["server_value"]?.GetValue<string>() ?? "", a["is_editable"]?.GetValue<bool>() ?? false);
        }
        return res;
    }

    public async Task SetVariableAsync(string key, string value, CancellationToken ct)
    {
        try { await SendAsync(HttpMethod.Put, "startup/variable", Json(new { key, value }), ct); }
        catch (PterodactylException e)
        {
            var shown = value.Length > 100 ? value[..100] + "…" : value;
            throw new PterodactylException($"Переменная {key} = «{shown}»: {e.Message}");
        }
    }

    public sealed record FileEntry(string Name, bool IsFile, long Size);

    /// <summary>Files in a folder; empty if the folder does not exist.</summary>
    public async Task<List<FileEntry>> ListAsync(string dir, CancellationToken ct)
    {
        try
        {
            var data = (await SendAsync(HttpMethod.Get, "files/list?directory=" + Q(dir), null, ct))!["data"]!.AsArray();
            return data.Select(d => d!["attributes"]!).Select(a => new FileEntry(
                a["name"]!.GetValue<string>(), a["is_file"]?.GetValue<bool>() ?? true, a["size"]?.GetValue<long>() ?? 0)).ToList();
        }
        catch (PterodactylException e) when (e.Message.Contains("(404)") || e.Message.Contains("ответила 500")) { return new(); }
    }

    public async Task<string> ReadTextAsync(string file, CancellationToken ct)
    {
        if (_api.BaseAddress == null) throw new PterodactylException("Панель не настроена.");
        using var req = new HttpRequestMessage(HttpMethod.Get, "files/contents?file=" + Q(file));
        using var resp = await _api.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) throw new PterodactylException($"Не удалось прочитать {file} ({(int)resp.StatusCode}).");
        return await resp.Content.ReadAsStringAsync(ct);
    }

    public Task WriteTextAsync(string file, string content, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, "files/write?file=" + Q(file), new StringContent(content, new UTF8Encoding(false), "text/plain"), ct);

    public Task DeleteAsync(string root, IEnumerable<string> files, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, "files/delete", Json(new { root, files = files.ToArray() }), ct);

    /// <summary>Download a file through a signed Wings link into <paramref name="localPath"/> (written via a temp file).</summary>
    public async Task DownloadAsync(string file, string localPath, CancellationToken ct)
    {
        var url = (await SendAsync(HttpMethod.Get, "files/download?file=" + Q(file), null, ct))!["attributes"]!["url"]!.GetValue<string>();
        var tmp = localPath + ".tmp";
        using (var resp = await _plain.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            if (!resp.IsSuccessStatusCode) throw new PterodactylException($"Не удалось скачать {file} с сервера ({(int)resp.StatusCode}).");
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);
            await src.CopyToAsync(dst, ct);
        }
        File.Move(tmp, localPath, true);
    }

    public async Task<(string Token, string Socket)> WebsocketAsync(CancellationToken ct)
    {
        var d = (await SendAsync(HttpMethod.Get, "websocket", null, ct))!["data"]!;
        return (d["token"]!.GetValue<string>(), d["socket"]!.GetValue<string>());
    }

    public string Origin => new Uri(_o.PanelUrl).GetLeftPart(UriPartial.Authority);
}

/// <summary>
/// The server console over the Wings websocket: lines and power state as they happen. Re-authenticates when
/// the token is about to expire; <see cref="IsOpen"/> turns false when the connection drops (the caller reconnects).
/// </summary>
public sealed class PterodactylConsole : IAsyncDisposable
{
    private readonly PterodactylClient _client;
    private readonly ClientWebSocket _ws = new();
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
    private readonly CancellationTokenSource _cts = new();
    private readonly TaskCompletionSource _authed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _reader;

    public string? State { get; private set; }
    public bool IsOpen => _ws.State == WebSocketState.Open && _reader is { IsCompleted: false };
    public ChannelReader<string> Lines => _lines.Reader;

    private PterodactylConsole(PterodactylClient client) { _client = client; }

    public static async Task<PterodactylConsole> ConnectAsync(PterodactylClient client, CancellationToken ct)
    {
        var c = new PterodactylConsole(client);
        var (token, socket) = await client.WebsocketAsync(ct);
        // Wings only accepts connections that come "from" the panel.
        c._ws.Options.SetRequestHeader("Origin", client.Origin);
        try { await c._ws.ConnectAsync(new Uri(socket), ct); }
        catch (WebSocketException e) { throw new PterodactylException($"Не удалось подключиться к консоли сервера ({socket}): {e.Message}"); }
        c._reader = Task.Run(() => c.ReadLoop(c._cts.Token));
        try
        {
            await c.SendAsync("auth", token, ct);
            var done = await Task.WhenAny(c._authed.Task, Task.Delay(TimeSpan.FromSeconds(20), ct));
            if (done != c._authed.Task) throw new PterodactylException("Консоль сервера не приняла авторизацию (websocket).");
            await c._authed.Task; // a "jwt error" from Wings ends up here
            return c;
        }
        catch
        {
            await c.DisposeAsync();
            throw;
        }
    }

    private Task SendAsync(string evt, string? arg, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(new { @event = evt, args = new[] { arg } });
        return _ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, ct);
    }

    private async Task ReadLoop(CancellationToken ct)
    {
        var buf = new byte[1 << 16];
        var msg = new MemoryStream();
        try
        {
            while (!ct.IsCancellationRequested && _ws.State == WebSocketState.Open)
            {
                var r = await _ws.ReceiveAsync(buf, ct);
                if (r.MessageType == WebSocketMessageType.Close) break;
                msg.Write(buf, 0, r.Count);
                if (!r.EndOfMessage) continue;
                var text = Encoding.UTF8.GetString(msg.GetBuffer(), 0, (int)msg.Length);
                msg.SetLength(0);
                await Handle(text, ct);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException) { }
    }

    private async Task Handle(string text, CancellationToken ct)
    {
        JsonNode? n;
        try { n = JsonNode.Parse(text); } catch (JsonException) { return; }
        var evt = n?["event"]?.GetValue<string>();
        var arg = n?["args"]?.AsArray().FirstOrDefault()?.ToString();
        switch (evt)
        {
            case "auth success": _authed.TrySetResult(); break;
            // Wings refused the token (expired, wrong server, no console permission).
            case "jwt error": _authed.TrySetException(new PterodactylException("Консоль сервера отклонила токен: " + arg)); break;
            case "daemon error": if (arg != null) _lines.Writer.TryWrite("[Wings] " + arg); break;
            case "status": State = arg; break;
            case "console output":
            case "daemon message":
                if (arg != null) foreach (var l in arg.Split('\n')) _lines.Writer.TryWrite(l.TrimEnd('\r'));
                break;
            case "token expiring":
            case "token expired":
                try { var (token, _) = await _client.WebsocketAsync(ct); await SendAsync("auth", token, ct); }
                catch (Exception e) when (e is PterodactylException or WebSocketException) { }
                break;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { if (_ws.State == WebSocketState.Open) await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { }
        if (_reader != null) try { await _reader; } catch { }
        _ws.Dispose();
        _cts.Dispose();
    }
}

/// <summary>
/// RustDedicated on a Pterodactyl panel (Rust egg with Oxide). Per run the service writes the plugin and its job
/// file through the file manager, sets seed / size / map URL / extra arguments as start-up variables, starts the
/// server, follows the console, stops it after the export and downloads what the plugin wrote.
/// </summary>
public sealed class PterodactylGameServer : IGameServer
{
    private const string Out = "flamemaps/out";
    private const string JobFile = "flamemaps/job.json";

    private readonly PterodactylOptions _o;
    private readonly FlameMapsOptions _opt;
    private readonly PterodactylClient _c;
    private readonly ILogger<PterodactylGameServer> _log;
    private GameServerStatus? _status;
    private DateTime _statusAt;
    private DateTime _checkedAt;
    private string? _setupProblem;
    private long _ramLimit;
    private readonly SemaphoreSlim _statusLock = new(1, 1);

    public PterodactylGameServer(FlameMapsOptions opt, IHttpClientFactory http, ILogger<PterodactylGameServer> log)
    {
        _opt = opt;
        _o = opt.Pterodactyl;
        _log = log;
        _c = new PterodactylClient(_o, http);
    }

    public string Identity => _o.Identity;
    public bool PluginQuits => false;
    public string OutDir(string jobId) => Out;
    public string LevelUrl(string token) => $"{_opt.LevelBaseUrl.TrimEnd('/')}/internal/level/{token}.map";

    // The panel's server downloads edited and uploaded maps from this site, so it needs a full public address
    // (the egg's MAP_URL only takes a URL: "nullable|url").
    public string? LevelUrlProblem =>
        !Uri.TryCreate(_opt.LevelBaseUrl.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")
            ? "Не задан адрес сайта (SITE_URL или LEVEL_BASE_URL в .env): сервер на панели не сможет скачать карту"
            : u.IsLoopback ? "LEVEL_BASE_URL указывает на этот компьютер (localhost): сервер на панели его не видит"
            : null;

    private static string Abs(string rel) => "/" + rel.TrimStart('/');

    public async Task<GameServerStatus> StatusAsync(CancellationToken ct)
    {
        await _statusLock.WaitAsync(ct);
        try
        {
            if (_status != null && DateTime.UtcNow - _statusAt < TimeSpan.FromSeconds(5)) return _status;
            try
            {
                // Set-up check (variables editable, Oxide present) once a minute; state every few seconds.
                if (DateTime.UtcNow - _checkedAt > TimeSpan.FromSeconds(60) || _setupProblem != null && DateTime.UtcNow - _checkedAt > TimeSpan.FromSeconds(15))
                {
                    _setupProblem = await CheckSetupAsync(ct);
                    _checkedAt = DateTime.UtcNow;
                }
                var (_, mem) = await _c.ResourcesAsync(ct);
                _status = new GameServerStatus(_setupProblem ?? LevelUrlProblem, mem, _ramLimit);
            }
            catch (PterodactylException e)
            {
                _log.LogWarning("Pterodactyl status: {Error}", e.Message);
                _status = new GameServerStatus("Панель недоступна", 0, 0);
            }
            _statusAt = DateTime.UtcNow;
            return _status;
        }
        finally { _statusLock.Release(); }
    }

    private async Task<string?> CheckSetupAsync(CancellationToken ct)
    {
        var server = await _c.ServerAsync(ct);
        _ramLimit = (server["limits"]?["memory"]?.GetValue<long>() ?? 0) * 1024 * 1024;
        var vars = await _c.VariablesAsync(ct);
        foreach (var name in new[] { _o.SeedVariable, _o.SizeVariable, _o.MapUrlVariable, _o.ArgsVariable })
        {
            if (!vars.TryGetValue(name, out var v)) return $"В егге нет переменной {name}";
            if (!v.Editable) return $"Переменная {name} не редактируется";
        }
        var managed = await _c.ListAsync("/RustDedicated_Data/Managed", ct);
        if (managed.Count == 0) return "Нет RustDedicated на сервере";
        if (!managed.Any(f => f.Name == "Oxide.Rust.dll")) return "Нет Oxide на сервере";
        return null;
    }

    public async Task InstallPluginAsync(string sourcePath, CancellationToken ct)
    {
        var problem = await CheckSetupAsync(ct);
        if (problem != null) throw new PterodactylException("Сервер на панели не готов: " + problem + ".");
        await _c.WriteTextAsync("/oxide/plugins/FlameMapsExporter.cs", await File.ReadAllTextAsync(sourcePath, ct), ct);
    }

    public Task WriteTextAsync(string relPath, string content, CancellationToken ct) => _c.WriteTextAsync(Abs(relPath), content, ct);

    public async Task DeleteAsync(string relPath, CancellationToken ct)
    {
        var abs = Abs(relPath);
        var dir = abs[..(abs.LastIndexOf('/') + 1)];
        var name = abs[(abs.LastIndexOf('/') + 1)..];
        var list = await _c.ListAsync(dir, ct);
        if (list.Any(f => f.Name == name)) await _c.DeleteAsync(dir, new[] { name }, ct);
    }

    public Task ClearOutAsync(string jobId, CancellationToken ct) => DeleteAsync(Out, ct);

    public async Task FetchOutAsync(string jobId, string localDir, IReadOnlyCollection<string>? only, CancellationToken ct)
    {
        Directory.CreateDirectory(localDir);
        foreach (var f in await _c.ListAsync(Abs(Out), ct))
        {
            if (!f.IsFile || only != null && !only.Contains(f.Name)) continue;
            if (f.Name.Contains('/') || f.Name.Contains('\\') || f.Name.StartsWith('.')) continue;
            await _c.DownloadAsync($"{Abs(Out)}/{f.Name}", Path.Combine(localDir, f.Name), ct);
        }
    }

    public async Task<bool> FetchGeneratedMapAsync(int size, int seed, string localPath, CancellationToken ct)
    {
        var dir = $"/server/{Identity}";
        var prefix = $"proceduralmap.{size}.{seed}.";
        var found = (await _c.ListAsync(dir, ct)).Where(f => f.IsFile && f.Name.StartsWith(prefix) && f.Name.EndsWith(".map")).FirstOrDefault();
        if (found == null) return false;
        await _c.DownloadAsync($"{dir}/{found.Name}", localPath, ct);
        return true;
    }

    public async Task<string?> FetchCargoPathAsync(string localDir, CancellationToken ct)
    {
        var dir = $"/server/{Identity}";
        var f = (await _c.ListAsync(dir, ct)).FirstOrDefault(x => x.IsFile && x.Name.Contains("_oceanpatrol_") && x.Name.EndsWith(".dat"));
        if (f == null) return null;
        await _c.DownloadAsync($"{dir}/{f.Name}", Path.Combine(localDir, f.Name), ct);
        return f.Name;
    }

    public async Task CleanupSaveAsync(string? levelToken, CancellationToken ct)
    {
        var dir = $"/server/{Identity}";
        // Only what a run leaves behind: the world (map, saves) and a downloaded level; cfg and the rest stay.
        var names = (await _c.ListAsync(dir, ct)).Where(f => f.IsFile).Select(f => f.Name).Where(n =>
            !_opt.KeepServerSave && (n.StartsWith("proceduralmap.") || n == "flamemaps-world.json")
            || !string.IsNullOrEmpty(levelToken) && n.StartsWith(levelToken)).ToList();
        if (names.Count > 0) await _c.DeleteAsync(dir, names, ct);
    }

    public async Task<string> RunAsync(RunSpec spec, IRunObserver observer, CancellationToken ct)
    {
        File.Delete(spec.LogPath);
        await using var log = new StreamWriter(new FileStream(spec.LogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false)) { AutoFlush = true };
        void Note(string s) { log.WriteLine("[FlameMaps service] " + s); _log.LogInformation("Pterodactyl: {Note}", s); }

        PterodactylConsole? console = null;
        // Power state. The console's "status" events are live; the panel's /resources answer is cached for ~20 s, so it is
        // only a fallback while the console is down, and an "offline" from it counts only once it has lasted past the cache.
        string? apiState = null;
        DateTime apiAt = DateTime.MinValue;
        DateTime? apiOfflineSince = null;
        async Task<(string State, bool Sure)> StateAsync()
        {
            if (console is { IsOpen: true, State: { } live }) { apiOfflineSince = null; return (live, true); }
            if (apiState == null || DateTime.UtcNow - apiAt > TimeSpan.FromSeconds(5))
            {
                apiState = (await _c.ResourcesAsync(ct)).State;
                apiAt = DateTime.UtcNow;
            }
            if (apiState != "offline") { apiOfflineSince = null; return (apiState, false); }
            apiOfflineSince ??= DateTime.UtcNow;
            return ("offline", DateTime.UtcNow - apiOfflineSince > TimeSpan.FromSeconds(25));
        }
        // Panel v2 hands out at most 5 console tokens a minute per server, shared with anyone who has the console open
        // in a browser: reconnect at most every 15 s and live on the API in between.
        DateTime lastConnect = DateTime.MinValue;
        async Task ConnectConsoleAsync()
        {
            if (DateTime.UtcNow - lastConnect < TimeSpan.FromSeconds(15)) return;
            if (lastConnect != DateTime.MinValue) Note("консоль отключилась, переподключаюсь");
            lastConnect = DateTime.UtcNow;
            if (console != null) { await console.DisposeAsync(); console = null; }
            try
            {
                console = await PterodactylConsole.ConnectAsync(_c, ct);
                // Wings answers the authentication with the current state.
                for (int i = 0; i < 50 && console.State == null; i++) await Task.Delay(100, ct);
            }
            catch (PterodactylException e) { Note(e.Message); console = null; }
        }
        void Drain() { if (console != null) while (console.Lines.TryRead(out var line)) { log.WriteLine(line); observer.OnLine(line); } }

        try
        {
            await ConnectConsoleAsync();

            // A previous run that was cut off may still be up.
            var (state, _) = await StateAsync();
            if (state != "offline")
            {
                Note($"сервер в состоянии {state}, выключаю перед запуском");
                await _c.PowerAsync("kill", ct);
                var killedAt = DateTime.UtcNow;
                while (true)
                {
                    await Task.Delay(1000, ct);
                    if (console is not { IsOpen: true }) await ConnectConsoleAsync();
                    // Output of the killed run is not this job's.
                    while (console != null && console.Lines.TryRead(out _)) { }
                    var (st, sure) = await StateAsync();
                    if (st == "offline" && sure) break;
                    if (DateTime.UtcNow - killedAt > TimeSpan.FromSeconds(90))
                        throw new PterodactylException($"Сервер на панели не выключается (состояние {st}). Выключите его в панели и повторите.");
                }
            }

            var args = string.Join(' ', spec.ExtraArgs.Concat(GameArgs.NoUpload).Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
            if (!string.IsNullOrWhiteSpace(_o.ExtraArgs)) args = _o.ExtraArgs.Trim() + " " + args;
            await _c.SetVariableAsync(_o.LevelVariable, "Procedural Map", ct);
            await _c.SetVariableAsync(_o.MapUrlVariable, spec.LevelUrl ?? "", ct);
            if (spec.LevelUrl == null)
            {
                await _c.SetVariableAsync(_o.SeedVariable, spec.Seed.ToString(System.Globalization.CultureInfo.InvariantCulture), ct);
                await _c.SetVariableAsync(_o.SizeVariable, spec.Size.ToString(System.Globalization.CultureInfo.InvariantCulture), ct);
            }
            await _c.SetVariableAsync(_o.ArgsVariable, args, ct);
            await _c.WriteTextAsync(Abs(JobFile), JsonSerializer.Serialize(spec.Job), ct);
            Note(spec.LevelUrl != null ? "запуск: карта по ссылке" : $"запуск: сид {spec.Seed}, размер {spec.Size}; {args}");

            bool started = false, statusSeen = false;
            var startAt = DateTime.UtcNow;
            DateTime? stopAt = null, killAt = null;
            var lastFileCheck = DateTime.UtcNow;
            string? lastState = null;
            await _c.PowerAsync("start", ct);
            while (true)
            {
                await Task.Delay(1000, ct);
                if (console is not { IsOpen: true }) await ConnectConsoleAsync();
                Drain();

                var (st, sure) = await StateAsync();
                if (st != lastState) { Note("состояние: " + st + (sure ? "" : " (по API панели)")); lastState = st; }
                if (st is "starting" or "running" or "stopping") started = true;
                if (started && st == "offline" && sure) break;
                if (!started && DateTime.UtcNow - startAt > TimeSpan.FromMinutes(2))
                    throw new PterodactylException("Сервер на панели не запустился за 2 минуты. Проверьте консоль сервера в панели.");
                if (started && st == "starting" && DateTime.UtcNow - startAt > TimeSpan.FromMinutes(_o.StartTimeoutMinutes + _opt.TimeoutMinutes))
                    throw new PterodactylException("Сервер слишком долго запускается.");

                // The plugin's last word also lands in a file, in case the console missed it.
                if (!statusSeen && started && DateTime.UtcNow - lastFileCheck > TimeSpan.FromSeconds(15))
                {
                    lastFileCheck = DateTime.UtcNow;
                    if ((await _c.ListAsync(Abs(Out), ct)).Any(f => f.Name == "status.txt"))
                    {
                        statusSeen = true;
                        var s = (await _c.ReadTextAsync($"{Abs(Out)}/status.txt", ct)).Trim();
                        observer.OnLine(s == "failed" ? "[FlameMaps] export failed (status.txt)" : "[FlameMaps] stage: " + s);
                    }
                }

                var v = await observer.TickAsync();
                if (v == RunVerdict.Kill && killAt == null) { Note("принудительная остановка"); await _c.PowerAsync("kill", ct); killAt = DateTime.UtcNow; }
                if (v == RunVerdict.Stop && stopAt == null) { Note("экспорт готов, выключаю сервер"); await _c.PowerAsync("stop", ct); stopAt = DateTime.UtcNow; }
                if (stopAt != null && killAt == null && DateTime.UtcNow - stopAt > TimeSpan.FromSeconds(90)) { await _c.PowerAsync("kill", ct); killAt = DateTime.UtcNow; }
                if (killAt != null && DateTime.UtcNow - killAt > TimeSpan.FromSeconds(60)) break;
            }
            Drain();
            return "сервер на панели выключен";
        }
        catch (OperationCanceledException)
        {
            try { await _c.PowerAsync("kill", CancellationToken.None); } catch (PterodactylException) { }
            throw;
        }
        finally
        {
            if (console != null) await console.DisposeAsync();
            try { await _c.DeleteAsync("/flamemaps", new[] { "job.json" }, CancellationToken.None); }
            catch (PterodactylException e) { _log.LogWarning("Could not remove the job file: {Error}", e.Message); }
        }
    }
}
