using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace FlameMaps.Web;

/// <summary>What one run of the game server should do.</summary>
public sealed class RunSpec
{
    /// <summary>Procedural map (seed + size), or null when <see cref="LevelUrl"/> is set.</summary>
    public int Seed { get; init; }
    public int Size { get; init; }
    /// <summary>Load a ready .map from this address instead of generating.</summary>
    public string? LevelUrl { get; init; }
    /// <summary>Extra console arguments, e.g. +world.configfile.</summary>
    public List<string> ExtraArgs { get; } = new();
    /// <summary>Settings for the FlameMapsExporter plugin (FLAMEMAPS_* names).</summary>
    public Dictionary<string, string> Job { get; } = new();
    /// <summary>Local file that receives the server's console output.</summary>
    public string LogPath { get; init; } = "";
}

public enum RunVerdict { Continue, Stop, Kill }

/// <summary>The worker's side of a run: it reads every console line and decides each second what to do.</summary>
public interface IRunObserver
{
    void OnLine(string line);
    Task<RunVerdict> TickAsync();
}

public sealed record GameServerStatus(string? Problem, long RamUsed, long RamTotal);

/// <summary>
/// The RustDedicated that generates maps: on this machine (<see cref="LocalGameServer"/>) or a server on a
/// Pterodactyl panel (<see cref="PterodactylGameServer"/>). Paths given to it are relative to the server folder.
/// </summary>
public interface IGameServer
{
    /// <summary>Server identity (folder server/{identity}).</summary>
    string Identity { get; }
    /// <summary>The plugin shuts the server down by itself after the export (local) or the service stops it (panel).</summary>
    bool PluginQuits { get; }
    /// <summary>Where the plugin writes its files, as the plugin sees the path.</summary>
    string OutDir(string jobId);
    /// <summary>How the game server downloads a level file served by this service.</summary>
    string LevelUrl(string token);
    /// <summary>Why the game server could not download levels from this service (uploaded and edited maps); null if it can.</summary>
    string? LevelUrlProblem { get; }

    Task<GameServerStatus> StatusAsync(CancellationToken ct);
    Task InstallPluginAsync(string sourcePath, CancellationToken ct);
    Task WriteTextAsync(string relPath, string content, CancellationToken ct);
    Task DeleteAsync(string relPath, CancellationToken ct);
    /// <summary>Empty the plugin's output folder before a run.</summary>
    Task ClearOutAsync(string jobId, CancellationToken ct);
    /// <summary>Copy the plugin's output into the job folder; <paramref name="only"/> limits it to these names.</summary>
    Task FetchOutAsync(string jobId, string localDir, IReadOnlyCollection<string>? only, CancellationToken ct);
    /// <summary>The proceduralmap.{size}.{seed}.*.map the server saved; copied to <paramref name="localPath"/>. False if none.</summary>
    Task<bool> FetchGeneratedMapAsync(int size, int seed, string localPath, CancellationToken ct);
    /// <summary>
    /// The cargo ship's ocean path the server computed for this map ({map}_oceanpatrol_N.dat next to the save),
    /// copied into <paramref name="localDir"/> under its own name. Null if there is none.
    /// </summary>
    Task<string?> FetchCargoPathAsync(string localDir, CancellationToken ct);
    /// <summary>Remove the world save (else the next run of the same seed would load it) and downloaded levels.</summary>
    Task CleanupSaveAsync(string? levelToken, CancellationToken ct);
    /// <summary>One start of the server until it stops. Returns a short note on how it ended.</summary>
    Task<string> RunAsync(RunSpec spec, IRunObserver observer, CancellationToken ct);
}

/// <summary>RustDedicated installed on the same machine as the service (Windows development setup).</summary>
public sealed class LocalGameServer : IGameServer
{
    private readonly FlameMapsOptions _opt;
    private readonly MapStore _store;
    private readonly ILogger<LocalGameServer> _log;

    public LocalGameServer(FlameMapsOptions opt, MapStore store, ILogger<LocalGameServer> log) { _opt = opt; _store = store; _log = log; }

    public string Identity => _opt.Identity;
    public bool PluginQuits => true;
    public string OutDir(string jobId) => _store.Folder(jobId);
    public string LevelUrl(string token) => $"{_opt.InternalBaseUrl.TrimEnd('/')}/internal/level/{token}.map";
    public string? LevelUrlProblem => null;

    private string Full(string rel) => Path.Combine(_opt.ServerDir, rel.Replace('/', Path.DirectorySeparatorChar));

    public Task<GameServerStatus> StatusAsync(CancellationToken ct)
    {
        string? problem = !File.Exists(_opt.ServerExe) ? "Нет RustDedicated" : !File.Exists(_opt.OxideDll) ? "Нет Oxide" : null;
        long ram = 0;
        foreach (var p in Process.GetProcessesByName("RustDedicated"))
            using (p) { try { ram += p.WorkingSet64; } catch (InvalidOperationException) { } }
        return Task.FromResult(new GameServerStatus(problem, ram, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes));
    }

    public Task InstallPluginAsync(string sourcePath, CancellationToken ct)
    {
        var dst = Full("oxide/plugins/FlameMapsExporter.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
        if (!File.Exists(dst) || File.ReadAllText(dst) != File.ReadAllText(sourcePath)) File.Copy(sourcePath, dst, true);
        return Task.CompletedTask;
    }

    public async Task WriteTextAsync(string relPath, string content, CancellationToken ct)
    {
        var p = Full(relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        await File.WriteAllTextAsync(p, content, ct);
    }

    public Task DeleteAsync(string relPath, CancellationToken ct)
    {
        var p = Full(relPath);
        if (File.Exists(p)) File.Delete(p);
        else if (Directory.Exists(p)) Directory.Delete(p, true);
        return Task.CompletedTask;
    }

    // The plugin writes straight into the job folder; the worker clears the old files itself.
    public Task ClearOutAsync(string jobId, CancellationToken ct) => Task.CompletedTask;
    public Task FetchOutAsync(string jobId, string localDir, IReadOnlyCollection<string>? only, CancellationToken ct) => Task.CompletedTask;

    public Task<bool> FetchGeneratedMapAsync(int size, int seed, string localPath, CancellationToken ct)
    {
        var pattern = $"proceduralmap.{size}.{seed}.*.map";
        var roots = new[] { Path.Combine(_opt.ServerDir, "server", Identity), Path.Combine(_opt.ServerDir, "server"), _opt.ServerDir };
        var found = roots.Where(Directory.Exists)
            .SelectMany(r => Directory.EnumerateFiles(r, pattern, SearchOption.TopDirectoryOnly))
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault();
        if (found == null) return Task.FromResult(false);
        found.CopyTo(localPath, true);
        return Task.FromResult(true);
    }

    public Task<string?> FetchCargoPathAsync(string localDir, CancellationToken ct)
    {
        var dir = Path.Combine(_opt.ServerDir, "server", Identity);
        var f = Directory.Exists(dir)
            ? new DirectoryInfo(dir).EnumerateFiles("*_oceanpatrol_*.dat").OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault()
            : null;
        if (f == null) return Task.FromResult<string?>(null);
        f.CopyTo(Path.Combine(localDir, f.Name), true);
        return Task.FromResult<string?>(f.Name);
    }

    public Task CleanupSaveAsync(string? levelToken, CancellationToken ct)
    {
        if (!_opt.KeepServerSave)
        {
            var dir = Path.Combine(_opt.ServerDir, "server", Identity);
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            catch (Exception e) { _log.LogWarning(e, "Could not clean {Dir}", dir); }
        }
        // RustDedicated keeps a copy of a levelurl map next to its saves; the original stays in our data folder.
        if (!string.IsNullOrEmpty(levelToken))
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(_opt.ServerDir, $"{levelToken}*.map", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }))
                    File.Delete(f);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log.LogWarning(e, "Could not clean downloaded level"); }
        }
        return Task.CompletedTask;
    }

    public async Task<string> RunAsync(RunSpec spec, IRunObserver observer, CancellationToken ct)
    {
        if (!File.Exists(_opt.ServerExe)) throw new InvalidOperationException($"Не найден {_opt.ServerExe}. Установите RustDedicated.");
        if (!File.Exists(_opt.OxideDll)) throw new InvalidOperationException("Oxide не установлен в папку сервера.");
        File.Delete(spec.LogPath);
        var psi = new ProcessStartInfo(_opt.ServerExe)
        {
            WorkingDirectory = _opt.ServerDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        var world = spec.LevelUrl != null
            ? new[] { "+server.levelurl", spec.LevelUrl }
            : new[] { "+server.level", "Procedural Map", "+server.seed", spec.Seed.ToString(CultureInfo.InvariantCulture), "+server.worldsize", spec.Size.ToString(CultureInfo.InvariantCulture) };
        foreach (var a in new[] { "-batchmode", "-nographics", "-logfile", spec.LogPath, "+server.identity", Identity }.Concat(world).Concat(spec.ExtraArgs).Concat(new[]
        {
            "+server.port", _opt.ServerPort.ToString(CultureInfo.InvariantCulture),
            "+server.queryport", _opt.QueryPort.ToString(CultureInfo.InvariantCulture),
            "+rcon.port", _opt.RconPort.ToString(CultureInfo.InvariantCulture),
            "+rcon.password", Guid.NewGuid().ToString("N"),
            "+server.maxplayers", "1",
            "+server.hostname", "FlameMaps generator",
            "+server.description", "Map generation only",
            "+server.saveinterval", "100000",
        }).Concat(GameArgs.NoUpload)) psi.ArgumentList.Add(a);
        foreach (var kv in spec.Job) psi.Environment[kv.Key] = kv.Value;

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Не удалось запустить RustDedicated");
        // Drain pipes so the process never blocks on a full buffer; the log file is the source of truth.
        proc.OutputDataReceived += (_, _) => { };
        proc.ErrorDataReceived += (_, _) => { };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        long pos = 0;
        var pending = new StringBuilder();
        DateTime? stopAt = null;
        try
        {
            while (!proc.HasExited)
            {
                await Task.Delay(1000, ct);
                foreach (var line in ReadNewLines(spec.LogPath, ref pos, pending)) observer.OnLine(line);
                var v = await observer.TickAsync();
                if (v == RunVerdict.Kill) { Kill(proc); break; }
                // The plugin quits the server itself after the export; give it time, then force it.
                if (v == RunVerdict.Stop) stopAt ??= DateTime.UtcNow;
                if (stopAt != null && DateTime.UtcNow - stopAt > TimeSpan.FromSeconds(90)) { Kill(proc); break; }
            }
        }
        catch (OperationCanceledException) { Kill(proc); throw; }

        await proc.WaitForExitAsync(CancellationToken.None);
        foreach (var line in ReadNewLines(spec.LogPath, ref pos, pending)) observer.OnLine(line);
        try { return "код " + proc.ExitCode.ToString(CultureInfo.InvariantCulture); } catch { return "код ?"; }
    }

    private static void Kill(Process p) { try { if (!p.HasExited) p.Kill(true); } catch { } }

    private static IEnumerable<string> ReadNewLines(string path, ref long pos, StringBuilder pending)
    {
        var lines = new List<string>();
        if (!File.Exists(path)) return lines;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (fs.Length < pos) pos = 0;
        fs.Seek(pos, SeekOrigin.Begin);
        using var reader = new StreamReader(fs, Encoding.UTF8);
        pending.Append(reader.ReadToEnd());
        pos = fs.Length;
        var text = pending.ToString();
        var lastNl = text.LastIndexOf('\n');
        if (lastNl < 0) return lines;
        lines.AddRange(text[..lastNl].Split('\n').Select(l => l.TrimEnd('\r')));
        pending.Clear().Append(text[(lastNl + 1)..]);
        return lines;
    }
}

public static class GameArgs
{
    // Without these the server tries to upload the map to Facepunch's cache and stalls on retries.
    public static readonly string[] NoUpload = { "+server.autoUploadMap", "false", "+server.autoUploadMapImages", "false" };
}
