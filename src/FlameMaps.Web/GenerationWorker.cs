using System.Globalization;
using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace FlameMaps.Web;

public sealed class GenerationQueue
{
    private readonly Channel<string> _channel = Channel.CreateUnbounded<string>();
    public void Enqueue(string id) => _channel.Writer.TryWrite(id);
    public IAsyncEnumerable<string> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
    public string? CurrentId { get; set; }
}

/// <summary>
/// Runs one generation at a time on the game server (<see cref="IGameServer"/>: local RustDedicated or a server on
/// a Pterodactyl panel): the server generates the procedural map for the job's seed and size, the FlameMapsExporter
/// plugin writes map.jpg + map.json and the rest, the worker brings those files into the job folder.
/// </summary>
public sealed class GenerationWorker : BackgroundService
{
    // A run that loads a ready .map (an uploaded map, or the check of an edited one) has no generation: ~75 s —
    // load 0→32%, spawn and start-up 32→88%, then the export.
    private static readonly (string Marker, int Progress, string Stage)[] LoadStages =
    {
        ("Loading Scene", 3, "Загрузка сцены"),
        ("Loading Oxide Core", 5, "Загрузка Oxide"),
        ("Downloading", 12, "Сервер скачивает карту"),
        ("Loading World", 20, "Загрузка мира из файла"),
        ("] Train Track Collation", 32, "Сохранение мира"),
        ("] Finalizing World", 48, "Спавн объектов"),
        ("No navmesh loaded from save", 54, "Построение навмеша"),
        ("entity links", 60, "Инициализация сущностей"),
        ("Preparing Occlusion Grid", 65, "Сетка окклюзии"),
        ("Server startup complete", 88, "Сервер запущен"),
        ("[FlameMaps] stage: render", 92, "Рендер изображения карты"),
        ("[FlameMaps] stage: monuments", 95, "Сбор монументов"),
        ("[FlameMaps] stage: biomes", 96, "Подсчёт биомов"),
        ("[FlameMaps] stage: prefabs", 97, "Подсчёт объектов"),
        ("[FlameMaps] stage: paths", 98, "Дороги, реки, тепловые карты"),
        ("[FlameMaps] stage: done", 99, "Экспорт готов, сервер выключается"),
    };

    // Log markers and the progress reached when they appear; progress only moves forward.
    // World generation prints "[12.3s] Step Name" when a step FINISHES, so the stage text names the next step.
    private static readonly (string Marker, int Progress, string Stage)[] Stages =
    {
        ("Loading Scene", 3, "Загрузка сцены"),
        ("Loading Oxide Core", 4, "Загрузка Oxide"),
        // Measured on a 3500 map (293 s): start-up 17%, generation steps 17→80% (erosion alone 20%), then save,
        // spawn and export. "Processing World" is not a step: it prints the total of all steps when they end.
        ("Generating procedural map", 15, "Генерация: применение настроек"),
        ("Loading custom world config", 16, "Генерация: карта высот"),
        ("] Height Map", 17, "Генерация: эрозия рельефа (самый долгий шаг)"),
        ("] Terrain Erosion", 38, "Генерация: реки и монументы"),
        ("] Main Monuments", 43, "Генерация: тоннели и мелкие монументы"),
        ("] Ice Lakes", 52, "Генерация: дороги"),
        ("] Road Terrain", 58, "Генерация: ЛЭП, пещеры, подводные лабы"),
        ("] Underwater Labs", 63, "Генерация: скалы и камни"),
        ("] Coastal Rocks", 72, "Генерация: ледники, меш"),
        ("] Procedural Objects", 77, "Генерация: железная дорога"),
        ("] Train Track Collation", 79, "Сохранение мира"),
        ("] Saving World", 82, "Маршруты патрулей"),
        ("] Finalizing World", 87, "Спавн объектов"),
        ("No navmesh loaded from save", 89, "Построение навмеша"),
        ("entity links", 91, "Инициализация сущностей"),
        ("Preparing Occlusion Grid", 92, "Сетка окклюзии"),
        ("Server startup complete", 93, "Сервер запущен"),
        ("[FlameMaps] stage: render", 94, "Рендер изображения карты"),
        ("[FlameMaps] stage: monuments", 96, "Сбор монументов"),
        ("[FlameMaps] stage: biomes", 97, "Подсчёт биомов"),
        ("[FlameMaps] stage: prefabs", 98, "Подсчёт объектов"),
        ("[FlameMaps] stage: paths", 98, "Дороги, реки, тепловые карты"),
        ("[FlameMaps] stage: done", 99, "Экспорт готов, сервер выключается"),
        ("[FlameMaps] stage: mod-prefabs", 93, "Облегчение: скалы и камни"),
        ("[FlameMaps] stage: mod-forests", 94, "Облегчение: сокращение лесов"),
        ("[FlameMaps] stage: mod-monuments", 96, "Свои монументы"),
        ("[FlameMaps] stage: mod-biomes", 95, "Облегчение: перекраска биомов"),
        ("[FlameMaps] stage: mod-rivers", 97, "Облегчение: засыпка рек"),
        ("[FlameMaps] stage: mod-save", 98, "Сохранение облегчённой карты"),
        ("[FlameMaps] stage: mod-saved", 99, "Облегчённая карта сохранена"),
    };

    private static readonly System.Text.RegularExpressions.Regex StepLine =
        new(@"^\[\d+[.,]\d+s\] (.+)$", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex PreviewLine =
        new(@"\[FlameMaps\] stage: preview \(([\w-]+)", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex AnsiCodes =
        new(@"\x1B\[[0-9;]*[A-Za-z]", System.Text.RegularExpressions.RegexOptions.Compiled);

    private const string WorldConfigFile = "flamemaps-world.json";
    private const string CustomFile = "flamemaps/custom-monuments.json";

    private readonly GenerationQueue _queue;
    private readonly MapStore _store;
    private readonly FlameMapsOptions _opt;
    private readonly IHostEnvironment _env;
    private readonly ILogger<GenerationWorker> _log;
    private readonly CustomMonumentStore _customs;
    private readonly IGameServer _game;

    public GenerationWorker(GenerationQueue queue, MapStore store, IOptions<FlameMapsOptions> opt, IHostEnvironment env,
        ILogger<GenerationWorker> log, CustomMonumentStore customs, IGameServer game)
    {
        _queue = queue; _store = store; _opt = opt.Value; _env = env; _log = log; _customs = customs; _game = game;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        foreach (var job in _store.All.Where(j => j.Status is JobStatus.Queued or JobStatus.Running).OrderBy(j => j.CreatedAt))
        {
            // A job cut off by a restart of the service starts over.
            if (job.Status == JobStatus.Running) { job.Status = JobStatus.Queued; job.Stage = "В очереди"; job.Progress = 0; _store.Save(job); }
            _queue.Enqueue(job.Id);
        }

        await foreach (var id in _queue.ReadAllAsync(ct))
        {
            var job = _store.Get(id);
            if (job == null || job.Status != JobStatus.Queued) continue;
            _queue.CurrentId = id;
            try { await RunJob(job, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                job.Status = JobStatus.Queued;
                job.Stage = "В очереди (сервис остановлен)";
                job.Progress = 0;
                _store.Save(job);
                return;
            }
            catch (Exception e)
            {
                _log.LogError(e, "Job {Id} crashed", id);
                Fail(job, e is PterodactylException or InvalidOperationException ? e.Message : "Ошибка: " + e.Message);
            }
            finally { _queue.CurrentId = null; }
        }
    }

    private async Task RunJob(MapJob job, CancellationToken ct)
    {
        var outDir = _store.Folder(job.Id);
        Directory.CreateDirectory(outDir);
        foreach (var f in new[] { "map.jpg", "thumb.jpg", "preview.jpg", "map.json", "heat.json", "paths.json", "biomes.json", "lighten.json", "worldconfig.json", "custom-monuments.json", "error.txt", "status.txt", "gen-report.json", "server.log", "server-pass1.log" })
            File.Delete(Path.Combine(outDir, f));
        job.Summary = null;
        job.HasThumb = false;
        job.PreviewVersion = 0;
        job.PreviewNote = null;
        job.Status = JobStatus.Running;
        job.StartedAt = DateTime.UtcNow;
        job.FinishedAt = null;
        job.Error = null;
        job.Progress = 1;
        job.Stage = "Подготовка игрового сервера";
        _store.Save(job);

        // Uploaded maps and maps with edits are loaded by the game server from this site: check that it can, before
        // minutes of generation are spent on a pass 1 whose result pass 2 could not fetch.
        if ((job.Kind == MapKind.Custom || job.Lighten is { HasPostProcess: true }) && _game.LevelUrlProblem is { } lp)
            throw new InvalidOperationException(lp + ". Нужен для загруженных карт и карт с правками (второй проход).");

        var plugin = Path.GetFullPath(Path.Combine(_env.ContentRootPath, _opt.PluginSource));
        if (!File.Exists(plugin)) throw new InvalidOperationException("Не найден исходник плагина: " + plugin);
        await _game.InstallPluginAsync(plugin, ct);
        // A cached proceduralmap of the same seed would be loaded instead of generating: start clean.
        await _game.CleanupSaveAsync(job.LevelToken, ct);
        job.Stage = "Запуск RustDedicated";
        _store.Save(job);

        if (job.Kind == MapKind.Procedural && job.Lighten != null)
        {
            var s = job.Lighten;
            var lightName = s.MapFileName(job.Size, job.Seed);
            var gen = new Dictionary<string, string>();
            var genArgs = new List<string>();
            // Railway on maps under 4250: the plugin unlocks the generator's rail steps before generation starts.
            if (s.RailsOnSmallMaps && job.Size < 4250) gen["FLAMEMAPS_RAILS"] = "1";
            // Relief, rivers, biome/tier sides, monument rules…: applied by the plugin between generation steps.
            if (s.HasGenSettings) gen["FLAMEMAPS_GEN"] = s.ToGenJson();
            // Rust's own generator settings (biomes, roads, rivers, monuments…) go in through +world.configfile.
            if (s.HasWorldConfig)
            {
                var json = s.ToWorldConfigJson();
                await _game.WriteTextAsync($"server/{_game.Identity}/{WorldConfigFile}", json, ct);
                File.WriteAllText(Path.Combine(outDir, "worldconfig.json"), json);
                genArgs.AddRange(new[] { "+world.configfile", WorldConfigFile });
            }

            // The old level link may sit in game servers' server.levelurl (and in Cloudflare's cache): it stops working
            // now, and the new map gets a link of its own once its file exists, so one link never serves two files.
            if (job.LevelToken != null || job.MapFile != null)
            {
                job.LevelToken = null;
                job.MapFile = null;
                job.MapFileBytes = null;
                _store.Save(job);
            }

            if (!s.HasPostProcess)
            {
                // Generator settings only: the generated world is final, export it in the same run.
                var single = await RunServerAsync(job, Procedural(job, gen, genArgs, outDir), outDir, 0, 100, "", "[FlameMaps] stage: done", ct);
                await Finish(job, outDir, single, ownMapFile: false, mapName: lightName, ct);
                await _game.CleanupSaveAsync(null, ct);
                return;
            }

            // Pass 1: generate the seed, let the plugin edit the world and save it as a new .map.
            var lightPath = Path.Combine(outDir, lightName);
            File.Delete(lightPath);
            var pass1Spec = Procedural(job, gen, genArgs, outDir);
            pass1Spec.Job["FLAMEMAPS_MOD"] = s.ToPluginJson();
            pass1Spec.Job["FLAMEMAPS_MODOUT"] = _game.OutDir(job.Id).TrimEnd('/', '\\') + "/" + lightName;
            // Custom monuments: too big for a variable, so the plugin reads them from a file next to the server.
            var customs = s.CustomMonuments.Select(_customs.Get).Where(c => c != null).Select(c => c!).ToList();
            // How each is used on this map comes from the generation settings (defaults where none is set).
            foreach (var c in customs)
            {
                var o = s.CustomOptions?.GetValueOrDefault(c.Id) ?? new CustomOption();
                c.ReplaceOriginal = !c.Standalone && o.ReplaceOriginal;
                c.Placement = o.Placement ?? "ne";
                c.EdgeMargin = o.EdgeMargin ?? 100;
                c.HeightMode = o.HeightMode ?? "template";
            }
            if (customs.Count > 0)
            {
                var cm = System.Text.Json.JsonSerializer.Serialize(customs,
                    new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
                File.WriteAllText(Path.Combine(outDir, "custom-monuments.json"), cm);
                await _game.WriteTextAsync(CustomFile, cm, ct);
                pass1Spec.Job["FLAMEMAPS_CUSTOM"] = CustomFile;
            }
            // Measured: generation + editing is ~3/4 of the whole job, the check of the edited map ~1/4.
            var pass1 = await RunServerAsync(job, pass1Spec, outDir, 0, 75, "", "[FlameMaps] stage: mod-saved", ct);
            await _game.CleanupSaveAsync(null, ct);
            if (customs.Count > 0) await _game.DeleteAsync(CustomFile, ct);
            if (!File.Exists(lightPath))
            {
                // The pass-1 log stays server.log: the job page's "Лог" button and the live log show it.
                Fail(job, pass1.Fatal ?? ReadError(outDir) ?? "Облегчённая карта не сохранилась. Подробности — кнопка «Лог».");
                return;
            }
            File.Move(Path.Combine(outDir, "server.log"), Path.Combine(outDir, "server-pass1.log"), true);
            job.MapFile = lightName;
            job.MapFileBytes = new FileInfo(lightPath).Length;
            job.LevelToken = MapJob.NewPublicId() + MapJob.NewPublicId();
            _store.Save(job);

            // Pass 2: load the edited .map like an uploaded one; trees regrow from the edited biomes, then export.
            var pass2 = await RunServerAsync(job, Level(job, outDir), outDir, 75, 100, "Проверка: ", "[FlameMaps] stage: done", ct);
            await Finish(job, outDir, pass2, ownMapFile: true, ct: ct);
            await _game.CleanupSaveAsync(job.LevelToken, ct);
            return;
        }

        var spec = job.Kind == MapKind.Custom ? Level(job, outDir) : Procedural(job, new(), new(), outDir);
        var run = await RunServerAsync(job, spec, outDir, 0, 100, "", "[FlameMaps] stage: done", ct);
        await Finish(job, outDir, run, ownMapFile: job.Kind == MapKind.Custom, ct: ct);
        await _game.CleanupSaveAsync(job.Kind == MapKind.Custom ? job.LevelToken : null, ct);
    }

    private RunSpec Procedural(MapJob job, Dictionary<string, string> env, List<string> args, string outDir)
    {
        var spec = new RunSpec { Seed = job.Seed, Size = job.Size, LogPath = Path.Combine(outDir, "server.log") };
        spec.ExtraArgs.AddRange(args);
        foreach (var kv in env) spec.Job[kv.Key] = kv.Value;
        return spec;
    }

    // Uploaded and lightened maps: the server downloads the file from this service (secret token in the URL).
    private RunSpec Level(MapJob job, string outDir) =>
        new() { LevelUrl = _game.LevelUrl(job.LevelToken!), LogPath = Path.Combine(outDir, "server.log") };

    private static string? ReadError(string outDir)
    {
        var p = Path.Combine(outDir, "error.txt");
        return File.Exists(p) ? File.ReadAllText(p).Split('\n')[0].Trim() : null;
    }

    private sealed record ServerRun(string? Fatal, string Ended);

    /// <summary>One run of the game server; progress markers are mapped into [lo, hi] of the job's overall progress.</summary>
    private async Task<ServerRun> RunServerAsync(MapJob job, RunSpec spec, string outDir, int lo, int hi, string stagePrefix, string doneMarker, CancellationToken ct)
    {
        spec.Job["FLAMEMAPS_OUT"] = _game.OutDir(job.Id);
        spec.Job["FLAMEMAPS_SCALE"] = _opt.ImageScale.ToString(CultureInfo.InvariantCulture);
        spec.Job["FLAMEMAPS_QUIT"] = _game.PluginQuits ? "1" : "0";
        spec.Job["FLAMEMAPS_LANGS"] = string.Join(",", _opt.Languages);
        await _game.ClearOutAsync(job.Id, ct);

        var watch = new RunWatch(this, job, outDir, spec.LevelUrl != null ? LoadStages : Stages, lo, hi, stagePrefix, doneMarker, ct);
        _log.LogInformation("Job {Id}: starting the game server ({Kind}, seed {Seed}, size {Size}, pass {Lo}-{Hi}%)", job.Id, job.Kind, job.Seed, job.Size, lo, hi);
        var ended = await _game.RunAsync(spec, watch, ct);
        // Everything the plugin wrote (map picture, stats, the edited .map) into the job folder.
        job.Stage = stagePrefix + "Скачивание результатов";
        _store.Save(job);
        await _game.FetchOutAsync(job.Id, outDir, null, ct);
        _store.Save(job);
        return new ServerRun(watch.Fatal, ended);
    }

    /// <summary>Follows one run: progress from the console, the in-progress pictures, when to stop.</summary>
    private sealed class RunWatch : IRunObserver
    {
        private readonly GenerationWorker _w;
        private readonly MapJob _job;
        private readonly string _outDir, _prefix, _done;
        private readonly (string, int, string)[] _stages;
        private readonly int _lo, _hi;
        private readonly CancellationToken _ct;
        private readonly DateTime _deadline;
        private string? _prev, _previewNote;
        private DateTime? _exportDoneAt;
        private DateTime _lastSave = DateTime.MinValue;

        public string? Fatal { get; private set; }

        public RunWatch(GenerationWorker w, MapJob job, string outDir, (string, int, string)[] stages, int lo, int hi, string prefix, string done, CancellationToken ct)
        {
            _w = w; _job = job; _outDir = outDir; _stages = stages; _lo = lo; _hi = hi; _prefix = prefix; _done = done; _ct = ct;
            _deadline = DateTime.UtcNow.AddMinutes(w._opt.TimeoutMinutes);
        }

        public void OnLine(string raw)
        {
            var line = AnsiCodes.Replace(raw, "").TrimEnd();
            // The server echoes most lines twice (plain + coloured): one is enough.
            if (line.Length == 0 || line == _prev) return;
            _prev = line;
            Fatal ??= DetectFatal(line);
            ApplyLine(_job, line, _stages, _lo, _hi, _prefix);
            if (PreviewLine.Match(line) is { Success: true } pv) _previewNote = pv.Groups[1].Value;
            if (line.Contains(_done) || line.Contains("[FlameMaps] export failed")) _exportDoneAt ??= DateTime.UtcNow;
        }

        public async Task<RunVerdict> TickAsync()
        {
            if (_previewNote != null)
            {
                var note = _previewNote;
                _previewNote = null;
                try
                {
                    await _w._game.FetchOutAsync(_job.Id, _outDir, new[] { "preview.jpg" }, _ct);
                    _job.PreviewVersion++;
                    _job.PreviewNote = note;
                    _lastSave = DateTime.MinValue;
                }
                catch (Exception e) when (e is PterodactylException or IOException or HttpRequestException)
                {
                    _w._log.LogWarning("Job {Id}: preview not fetched: {Error}", _job.Id, e.Message);
                }
            }
            if (DateTime.UtcNow - _lastSave > TimeSpan.FromSeconds(2)) { _w._store.Save(_job); _lastSave = DateTime.UtcNow; }
            if (Fatal != null) return RunVerdict.Kill;
            if (_exportDoneAt != null) return RunVerdict.Stop;
            if (DateTime.UtcNow > _deadline) { Fatal = $"Таймаут {_w._opt.TimeoutMinutes} мин."; return RunVerdict.Kill; }
            return RunVerdict.Continue;
        }
    }

    private async Task Finish(MapJob job, string outDir, ServerRun run, bool ownMapFile, string? mapName = null, CancellationToken ct = default)
    {
        var metaPath = Path.Combine(outDir, "map.json");
        if (File.Exists(metaPath) && File.Exists(Path.Combine(outDir, "map.jpg")))
        {
            if (job.Kind == MapKind.Custom) ReadWorldFromMeta(job, metaPath);
            else if (!ownMapFile)
            {
                // RustDedicated caches the generated world as proceduralmap.{size}.{seed}.{protocol}.map: the file a
                // server loads through server.levelurl. With a world config it is not the plain seed: own name.
                var name = mapName ?? $"proceduralmap.{job.Size}.{job.Seed}.map";
                job.Stage = "Скачивание файла карты";
                _store.Save(job);
                if (await _game.FetchGeneratedMapAsync(job.Size, job.Seed, Path.Combine(outDir, name), ct))
                {
                    job.MapFile = name;
                    job.MapFileBytes = new FileInfo(Path.Combine(outDir, name)).Length;
                    // Generator settings make it a map of its own (not reproducible from the seed): it goes to game
                    // servers through server.levelurl, so it gets a level link like an edited map.
                    if (job.Lighten != null) job.LevelToken ??= MapJob.NewPublicId() + MapJob.NewPublicId();
                }
                else _log.LogWarning("Job {Id}: .map file not found on the game server", job.Id);
            }
            await FetchCargoPath(job, outDir, ct);
            job.Summary = MapSummary.FromFile(metaPath);
            job.HasThumb = File.Exists(Path.Combine(outDir, "thumb.jpg"));
            File.Delete(Path.Combine(outDir, "preview.jpg")); // the real map picture replaces it
            File.Delete(Path.Combine(outDir, "status.txt"));
            job.PreviewVersion = 0;
            job.PreviewNote = null;
            job.Status = JobStatus.Done;
            job.Progress = 100;
            job.Stage = "Готово";
            job.FinishedAt = DateTime.UtcNow;
            _store.Save(job);
            _log.LogInformation("Job {Id}: done in {Min:F1} min", job.Id, (job.FinishedAt - job.StartedAt)!.Value.TotalMinutes);
        }
        else
        {
            Fail(job, run.Fatal ?? ReadError(outDir) ?? $"Сервер завершился ({run.Ended}) без экспорта. Подробности в server.log.");
        }
    }

    // The cargo ship's path: a server computes it on first start (a minute or more on big maps) and caches it as
    // {map name}_oceanpatrol_1.dat in its identity folder. Ours already did, so it is offered next to the .map.
    // A plain seed keeps the game's own name; a file map is named after the .map it goes with.
    private async Task FetchCargoPath(MapJob job, string outDir, CancellationToken ct)
    {
        try
        {
            var name = await _game.FetchCargoPathAsync(outDir, ct);
            if (name == null) { job.CargoFile = null; return; }
            var final = name;
            if (job.MapFile != null && !job.MapFile.StartsWith("proceduralmap.", StringComparison.Ordinal))
            {
                var suffix = name[name.IndexOf("_oceanpatrol_", StringComparison.Ordinal)..];
                final = Path.GetFileNameWithoutExtension(job.MapFile) + suffix;
                File.Move(Path.Combine(outDir, name), Path.Combine(outDir, final), true);
            }
            job.CargoFile = final;
        }
        catch (Exception e) when (e is IOException or PterodactylException or HttpRequestException)
        {
            _log.LogWarning("Job {Id}: cargo path not fetched: {Error}", job.Id, e.Message);
        }
    }

    // An uploaded map only reveals its size (and seed, if any) once the server has loaded it.
    private static void ReadWorldFromMeta(MapJob job, string metaPath)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(metaPath));
            if (doc.RootElement.TryGetProperty("size", out var s)) job.Size = s.GetInt32();
            if (doc.RootElement.TryGetProperty("seed", out var sd) && sd.TryGetInt64(out var seed)) job.Seed = (int)Math.Clamp(seed, 0, int.MaxValue);
        }
        catch (System.Text.Json.JsonException) { }
    }

    private void Fail(MapJob job, string reason)
    {
        job.Status = JobStatus.Failed;
        job.Error = reason;
        job.Stage = "Ошибка";
        job.FinishedAt = DateTime.UtcNow;
        _store.Save(job);
        _log.LogWarning("Job {Id} failed: {Reason}", job.Id, reason);
    }

    // lo/hi: this run's slice of the job's overall progress (a lightened map is two runs: 0-75 and 75-100).
    private static void ApplyLine(MapJob job, string trimmed, (string Marker, int Progress, string Stage)[] stages, int lo = 0, int hi = 100, string stagePrefix = "")
    {
        trimmed = trimmed.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith("at ", StringComparison.Ordinal)) return;
        job.LastLog = trimmed.Length > 300 ? trimmed[..300] : trimmed;
        var step = StepLine.Match(trimmed);
        if (step.Success && job.Progress < lo + (hi - lo) * 3 / 4)
            job.LastLog = "Готово: " + step.Groups[1].Value;
        foreach (var (marker, progress, stage) in stages)
        {
            int mapped = lo + progress * (hi - lo) / 100;
            if (mapped > job.Progress && trimmed.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                job.Progress = mapped;
                job.Stage = stagePrefix + stage;
            }
        }
    }

    private static string? DetectFatal(string line)
    {
        if (line.Contains("FlameMapsExporter", StringComparison.OrdinalIgnoreCase) &&
            (line.Contains("Error while compiling", StringComparison.OrdinalIgnoreCase) ||
             line.Contains("Failed to compile", StringComparison.OrdinalIgnoreCase) ||
             line.Contains("Unable to load", StringComparison.OrdinalIgnoreCase)))
            return "Плагин экспорта не скомпилировался: " + line.Trim();
        return null;
    }
}
