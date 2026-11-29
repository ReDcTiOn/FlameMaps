namespace FlameMaps.Web;

/// <summary>
/// Secrets and per-install settings come from a .env file (or real environment variables, which win) with plain
/// names, e.g. PTERODACTYL_API_KEY, instead of the nested ASP.NET keys. Docker Compose passes the same file.
/// </summary>
public static class EnvConfig
{
    private static readonly (string Env, string Key, bool List)[] Map =
    {
        ("SITE_URL", "Auth:PublicBaseUrl", false),
        ("ADMIN_LOGIN_PATH", "Auth:LoginPath", false),
        ("ADMIN_STEAM_IDS", "Auth:Admins", true),
        ("SESSION_DAYS", "Auth:SessionDays", false),
        ("DATA_DIR", "FlameMaps:DataDir", false),
        ("GENERATOR", "FlameMaps:Generator", false),
        ("LEVEL_BASE_URL", "FlameMaps:LevelBaseUrl", false),
        ("GENERATION_TIMEOUT_MINUTES", "FlameMaps:TimeoutMinutes", false),
        ("MAP_LANGUAGES", "FlameMaps:Languages", true),
        ("MAX_UPLOAD_MB", "FlameMaps:MaxUploadMb", false),
        ("RUST_SERVER_DIR", "FlameMaps:ServerDir", false),
        ("PTERODACTYL_URL", "FlameMaps:Pterodactyl:PanelUrl", false),
        ("PTERODACTYL_API_KEY", "FlameMaps:Pterodactyl:ApiKey", false),
        ("PTERODACTYL_SERVER_ID", "FlameMaps:Pterodactyl:ServerId", false),
        ("PTERODACTYL_IDENTITY", "FlameMaps:Pterodactyl:Identity", false),
        ("PTERODACTYL_EXTRA_ARGS", "FlameMaps:Pterodactyl:ExtraArgs", false),
        ("PTERODACTYL_VAR_SEED", "FlameMaps:Pterodactyl:SeedVariable", false),
        ("PTERODACTYL_VAR_SIZE", "FlameMaps:Pterodactyl:SizeVariable", false),
        ("PTERODACTYL_VAR_LEVEL", "FlameMaps:Pterodactyl:LevelVariable", false),
        ("PTERODACTYL_VAR_MAP_URL", "FlameMaps:Pterodactyl:MapUrlVariable", false),
        ("PTERODACTYL_VAR_ARGS", "FlameMaps:Pterodactyl:ArgsVariable", false),
        ("PTERODACTYL_START_TIMEOUT_MINUTES", "FlameMaps:Pterodactyl:StartTimeoutMinutes", false),
    };

    public static void AddFlameMapsEnv(this WebApplicationBuilder builder)
    {
        LoadDotEnv(builder.Environment.ContentRootPath);
        var values = new Dictionary<string, string?>();
        foreach (var (env, key, list) in Map)
        {
            var v = Environment.GetEnvironmentVariable(env)?.Trim();
            if (string.IsNullOrEmpty(v)) continue;
            if (!list) { values[key] = v; continue; }
            var items = v.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (int i = 0; i < items.Length; i++) values[$"{key}:{i}"] = items[i];
        }
        builder.Configuration.AddInMemoryCollection(values);
    }

    /// <summary>KEY=value lines; # comments; optional quotes. Never overrides a variable that is already set.</summary>
    private static void LoadDotEnv(string contentRoot)
    {
        var dirs = new List<string> { Directory.GetCurrentDirectory() };
        for (var d = new DirectoryInfo(contentRoot); d != null && dirs.Count < 5; d = d.Parent) dirs.Add(d.FullName);
        var file = dirs.Select(d => Path.Combine(d, ".env")).FirstOrDefault(File.Exists);
        if (file == null) return;
        foreach (var raw in File.ReadAllLines(file))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("export ")) line = line[7..].TrimStart();
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (value.Length >= 2 && (value[0] == '"' && value[^1] == '"' || value[0] == '\'' && value[^1] == '\'')) value = value[1..^1];
            if (Environment.GetEnvironmentVariable(key) == null) Environment.SetEnvironmentVariable(key, value);
        }
    }
}
