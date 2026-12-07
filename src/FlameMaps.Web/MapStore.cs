using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace FlameMaps.Web;

public sealed class FlameMapsOptions
{
    public string ServerDir { get; set; } = @"C:\RustMapGen\server";
    public string DataDir { get; set; } = @"C:\RustMapGen\data";
    public string PluginSource { get; set; } = @"..\..\plugin\FlameMapsExporter.cs";
    public string Identity { get; set; } = "flamemaps";
    public int ServerPort { get; set; } = 28115;
    public int QueryPort { get; set; } = 28116;
    public int RconPort { get; set; } = 28117;
    public double ImageScale { get; set; } = 1.0;
    public int TimeoutMinutes { get; set; } = 40;
    public bool KeepServerSave { get; set; }
    /// <summary>Languages to translate monument names into (game server language codes).</summary>
    public string[] Languages { get; set; } = { "ru" };
    /// <summary>How RustDedicated (same machine) reaches this service to download uploaded maps.</summary>
    public string InternalBaseUrl { get; set; } = "http://127.0.0.1:5080";
    public int MaxUploadMb { get; set; } = 1024;
    public string UploadsDir => Path.Combine(DataDir, "uploads");

    /// <summary>Where maps are generated: "local" (RustDedicated next to the service) or "pterodactyl" (a panel server).</summary>
    public string Generator { get; set; } = "local";
    public PterodactylOptions Pterodactyl { get; set; } = new();
    /// <summary>Address the panel's game server uses to download levels from this service (the public site address).</summary>
    public string LevelBaseUrl { get; set; } = "";
    public bool UsePterodactyl => string.Equals(Generator, "pterodactyl", StringComparison.OrdinalIgnoreCase);

    public string ServerExe => Path.Combine(ServerDir, "RustDedicated.exe");
    public string OxideDll => Path.Combine(ServerDir, "RustDedicated_Data", "Managed", "Oxide.Rust.dll");
    public string MapsDir => Path.Combine(DataDir, "maps");
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum JobStatus { Queued, Running, Done, Failed }

/// <summary>
/// Custom generation settings, all as percentages like RustMaps' sliders. Two layers:
///  * world config — applied by Rust's own generator (+world.configfile): biome shares, roads, rivers, power lines,
///    rails, underwater labs, disabled monuments. Everything generated stays consistent (textures, trees, monuments).
///  * post-processing of the generated .map by the plugin — what the world config cannot do: jungle share (the game
///    ignores PercentageBiomeJungle), forest area per biome, rock/cliff thinning, river sounds.
/// Defaults are the game's own values, i.e. "no change". Trees are not stored in a .map: every server grows them
/// from biome + ground texture + forest topology, so these edits act on any server that loads the map.
/// </summary>
public sealed class LightenSettings
{
    // ---- world config (Rust generator) ----
    /// <summary>Biome weights; Rust normalises the four to 100%. Game defaults 40/15/15/30.</summary>
    public int BiomeArid { get; set; } = 40;
    public int BiomeTemperate { get; set; } = 15;
    public int BiomeTundra { get; set; } = 15;
    public int BiomeArctic { get; set; } = 30;
    public bool MainRoads { get; set; } = true;
    public bool SideRoads { get; set; } = true;
    public bool Trails { get; set; } = true;
    public bool Rivers { get; set; } = true;
    public bool Powerlines { get; set; } = true;
    public bool AboveGroundRails { get; set; } = true;
    public bool BelowGroundRails { get; set; } = true;
    public bool UnderwaterLabs { get; set; } = true;
    /// <summary>
    /// Build the above-ground railway (ring + Trainyard on it) on maps smaller than 4250 too. Not a world-config key:
    /// the plugin lowers MinWorldSize of the generator's rail steps before generation (FLAMEMAPS_RAILS=1).
    /// </summary>
    public bool RailsOnSmallMaps { get; set; }
    /// <summary>Keys of <see cref="Monuments"/> the generator must not place.</summary>
    public List<string> DisabledMonuments { get; set; } = new();
    /// <summary>Keys of <see cref="Objects"/> (caves, ice lakes, roadside poles…) the generator must not place.</summary>
    public List<string> DisabledObjects { get; set; } = new();
    /// <summary>Ids of custom monuments (made in RustEdit) whose prefabs are added around every matching monument.</summary>
    public List<string> CustomMonuments { get; set; } = new();
    /// <summary>How each chosen custom monument is used on this map: a variant replaces the original or not; an object's
    /// place, margin from the edge and height. Missing = the defaults.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, CustomOption>? CustomOptions { get; set; }
    /// <summary>Own PrefabBlacklist entries: any part of a prefab path, e.g. "electrical_box_".</summary>
    public List<string> ExtraBlacklist { get; set; } = new();
    /// <summary>PrefabWhitelist: when set, the generator places ONLY prefabs matching these (the blacklist is then not sent).</summary>
    public List<string> PrefabWhitelist { get; set; } = new();
    /// <summary>
    /// Terrain tier weights (game defaults 30/30/40), normalised to 100%. Tier 0 is where players spawn and the
    /// small monuments go, tier 2 the big ones; too little tier 0 leaves a map without spawn points.
    /// </summary>
    public int Tier0 { get; set; } = 30;
    public int Tier1 { get; set; } = 30;
    public int Tier2 { get; set; } = 40;

    // ---- post-processing (plugin) ----
    public int SmallCliffsPct { get; set; }
    public int RockFormationsPct { get; set; }
    public int HillCliffsPct { get; set; }
    public int JungleMaxPct { get; set; } = 100;
    /// <summary>The remaining jungle (one solid region) is grown around the Ziggurat; else around the biggest jungle's heart.</summary>
    public bool JungleKeepMonuments { get; set; } = true;
    /// <summary>Forest area kept per biome, % of what the generator made.</summary>
    public int ForestTemperatePct { get; set; } = 100;
    public int ForestTundraPct { get; set; } = 100;
    public int ForestArcticPct { get; set; } = 100;
    public int ForestJunglePct { get; set; } = 100;
    public int ForestAridPct { get; set; } = 100;
    /// <summary>River ambience emitters only (the rivers stay) — what the MagicRust MAIN map does.</summary>
    public bool RemoveRiverSounds { get; set; }

    // ---- generation-time settings (plugin, FLAMEMAPS_GEN): null / false = as the game does it ----
    // Kept out of the JSON while unset, so settings made before them keep their key (and their map id).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RingRoadOnSmallMaps { get; set; }
    /// <summary>"on" / "off" / null: lakes, oases, canyons, mountain monuments (the game: from 4000 / 4000 / 4500 / 5000).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Lakes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Oases { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Canyons { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? MountainMonuments { get; set; }
    /// <summary>false: no transmission towers (the road poles are an object of their own).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? LargePowerlines { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? RiverCount { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? RiverWidthPct { get; set; }
    /// <summary>Compass side ("n", "ne" … "nw") of the snow (desert opposite) and of tier 2 (tier 0 opposite).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ArcticSide { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Tier2Side { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? MountainsPct { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? HillsPct { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? LandSizePct { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RemoveSmallIslands { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ShallowShore { get; set; }
    /// <summary>Monuments may stand outside their usual biomes/tiers when there is no room otherwise.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RelaxMonuments { get; set; }
    /// <summary>Per monument (key of <see cref="Monuments"/>): want it, how many, where, how far from others.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, MonumentRuleSetting>? MonumentRules { get; set; }

    // ---- more post-processing ----
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool BuildOnRoads { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool JungleBeachSpawns { get; set; }
    /// <summary>Stored resolution divisor: heights / splat-biome-topology-alpha (2 or 4; null = full).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? HeightDiv { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? SplatDiv { get; set; }
    /// <summary>.map file name: {size} {seed} {key} {date}; null = size_seed_light_key.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? MapName { get; set; }

    /// <summary>For the plugin's post-processing: rocks cleared around monuments (from <see cref="MonumentRules"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<object>? MonumentClear => MonumentRules?.Where(kv => kv.Value.ClearRocks > 0 && Monuments.ContainsKey(kv.Key))
        .Select(kv => (object)new { key = kv.Key, prefabs = Monuments[kv.Key].Prefabs, radius = kv.Value.ClearRocks }).ToList() is { Count: > 0 } l ? l : null;

    // ---- legacy (maps made before the world config existed) ----
    public int ForestCutPct { get; set; }
    public int TemperateMaxPct { get; set; } = 100;
    public bool RemoveRivers { get; set; }
    public bool RemovePowerlines { get; set; }

    /// <summary>Monuments that can be switched off: key → (Russian name, prefab path fragments for PrefabBlacklist).</summary>
    public static readonly IReadOnlyDictionary<string, (string Ru, string[] Prefabs)> Monuments = new Dictionary<string, (string, string[])>
    {
        ["launch_site"] = ("Космодром", new[] { "monument/xlarge/launch_site" }),
        ["airfield"] = ("Аэродром", new[] { "monument/large/airfield" }),
        ["military_tunnel"] = ("Военный туннель", new[] { "monument/large/military_tunnel" }),
        ["powerplant"] = ("Электростанция", new[] { "monument/large/powerplant" }),
        ["water_treatment"] = ("Очистные сооружения", new[] { "monument/large/water_treatment_plant" }),
        ["trainyard"] = ("Железнодорожное депо", new[] { "monument/large/trainyard" }),
        ["excavator"] = ("Гигантский экскаватор", new[] { "monument/large/excavator" }),
        ["arctic_base"] = ("Арктическая база", new[] { "monument/arctic_bases/" }),
        ["missile_silo"] = ("Ракетная шахта", new[] { "nuclear_missile_silo" }),
        ["military_base"] = ("Заброшенная военная база", new[] { "monument/military_bases/" }),
        ["apartments"] = ("Жилой комплекс", new[] { "apartments_complex" }),
        ["junkyard"] = ("Свалка", new[] { "monument/medium/junkyard" }),
        ["sewer"] = ("Канализационный отвод", new[] { "monument/medium/radtown_small" }),
        ["radtown"] = ("Радиационный город", new[] { "monument/roadside/radtown_" }),
        ["dome"] = ("Сфера", new[] { "monument/small/sphere_tank" }),
        ["satellite"] = ("Спутниковая тарелка", new[] { "monument/small/satellite_dish" }),
        ["ranch"] = ("Ранчо", new[] { "monument/small/stables_a" }),
        ["barn"] = ("Большой амбар", new[] { "monument/small/stables_b" }),
        ["quarries"] = ("Карьеры", new[] { "monument/small/mining_quarry" }),
        ["harbor"] = ("Порт", new[] { "monument/harbor/harbor_" }),
        ["ferry"] = ("Паромный терминал", new[] { "monument/harbor/ferry_terminal" }),
        ["fishing"] = ("Рыбацкие деревни", new[] { "monument/fishing_village/" }),
        ["lighthouse"] = ("Маяк", new[] { "monument/lighthouse/" }),
        ["oilrig_small"] = ("Нефтяная вышка", new[] { "monument/offshore/oilrig_2" }),
        ["oilrig_large"] = ("Большая нефтяная вышка", new[] { "monument/offshore/oilrig_1" }),
        // The lab's entrance is a monument of the "Underwater Labs" step; GenerateDungeonBase then builds the modules.
        ["underwater_lab"] = ("Подводная лаборатория", new[] { "monument/underwater_lab/" }),
        ["ziggurat"] = ("Зиккурат", new[] { "jungle_ziggurat" }),
        ["gas_station"] = ("Заправка", new[] { "monument/roadside/gas_station" }),
        ["supermarket"] = ("Супермаркет", new[] { "monument/roadside/supermarket" }),
        ["warehouse"] = ("Склад", new[] { "monument/roadside/warehouse" }),
        ["swamp_cabins"] = ("Заброшенные хижины", new[] { "monument/swamp/swamp_c" }),
        ["outpost"] = ("Аванпост", new[] { "monument/medium/compound" }),
        ["bandit"] = ("Лагерь бандитов", new[] { "monument/medium/bandit_town" }),
    };

    /// <summary>Other things the generator can be told not to place: key → (Russian name, hint, prefab path fragments).</summary>
    public static readonly IReadOnlyDictionary<string, (string Ru, string Hint, string[] Prefabs)> Objects = new Dictionary<string, (string, string, string[])>
    {
        ["caves"] = ("Пещеры", "все пещеры острова", new[] { "monument/cave/" }),
        ["ice_lakes"] = ("Ледяные озёра", "в снежном биоме", new[] { "monument/ice_lakes/" }),
        ["swamps"] = ("Болота", "кроме заброшенных хижин", new[] { "monument/swamp/swamp_a", "monument/swamp/swamp_b" }),
        ["jungle_ruins"] = ("Руины в джунглях", "Зиккурат не трогается", new[] { "monument/jungle_ruins/jungle_ruins_" }),
        ["tiny_monuments"] = ("Мелкие постройки", "колодцы, вышки и прочее «tiny»", new[] { "monument/tiny/" }),
        ["oasis_lakes"] = ("Оазисы, озёра, болота джунглей", "уникальные природные места", new[] { "unique_environment/" }),
        ["icebergs"] = ("Айсберги", "в море", new[] { "decor/iceberg" }),
        ["ice_sheets"] = ("Ледяные пласты", "лёд у берегов снежного биома", new[] { "ice_sheets", "shore_ice" }),
        ["roadside_poles"] = ("Столбы вдоль дорог", "маленькие опоры; к ЛЭП не относятся", new[] { "powerline-pole-climbable" }),
        ["substations"] = ("Трансформаторные подстанции", "будки у ЛЭП", new[] { "power substations/" }),
        ["bus_stops"] = ("Остановки", "у дорог", new[] { "decor/busstop" }),
        ["road_vehicles"] = ("Брошенные машины", "у дорог, в том числе в снегу", new[] { "v3_road_vehicles" }),
        ["electrical_boxes"] = ("Электрощитки", "у дорог", new[] { "electrical_box_" }),
        ["coastal_rocks"] = ("Прибрежные камни", "камни и скалы у воды", new[] { "coastal_rocks", "cliff_coastal" }),
        ["river_rocks"] = ("Камни у рек", "каменные формации по берегам", new[] { "rock_formations_river" }),
        ["large_rock_formations"] = ("Большие каменные формации", "крупные скалы на равнинах", new[] { "rock_formations_large" }),
    };

    // A prefab path fragment typed by the admin: lower case, letters/digits/_-./ and spaces, 3–80 chars.
    private static readonly System.Text.RegularExpressions.Regex PrefabFragment = new(@"^[a-z0-9_\-./ ]{3,80}$");
    private static List<string> CleanFragments(IEnumerable<string>? src) => (src ?? Array.Empty<string>())
        .Select(s => (s ?? "").Trim().ToLowerInvariant().Replace('\\', '/'))
        .Where(s => PrefabFragment.IsMatch(s)).Distinct().OrderBy(s => s, StringComparer.Ordinal).Take(40).ToList();

    public LightenSettings Normalized()
    {
        var n = new LightenSettings
        {
            BiomeArid = Math.Clamp(BiomeArid, 0, 100),
            BiomeTemperate = Math.Clamp(BiomeTemperate, 0, 100),
            BiomeTundra = Math.Clamp(BiomeTundra, 0, 100),
            BiomeArctic = Math.Clamp(BiomeArctic, 0, 100),
            MainRoads = MainRoads, SideRoads = SideRoads, Trails = Trails, Rivers = Rivers && !RemoveRivers,
            Powerlines = Powerlines && !RemovePowerlines, AboveGroundRails = AboveGroundRails,
            BelowGroundRails = BelowGroundRails, UnderwaterLabs = UnderwaterLabs,
            RailsOnSmallMaps = RailsOnSmallMaps && AboveGroundRails,
            DisabledMonuments = (DisabledMonuments ?? new()).Where(Monuments.ContainsKey).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList(),
            DisabledObjects = (DisabledObjects ?? new()).Where(Objects.ContainsKey).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList(),
            CustomMonuments = (CustomMonuments ?? new()).Where(id => id.Length is > 0 and < 40 && id.All(char.IsLetterOrDigit))
                .Distinct().OrderBy(k => k, StringComparer.Ordinal).Take(20).ToList(),
            ExtraBlacklist = CleanFragments(ExtraBlacklist),
            PrefabWhitelist = CleanFragments(PrefabWhitelist),
            // Tier 0 holds the spawn points: never below 10%.
            Tier0 = Math.Clamp(Tier0, 10, 100),
            Tier1 = Math.Clamp(Tier1, 0, 100),
            Tier2 = Math.Clamp(Tier2, 0, 100),
            SmallCliffsPct = Math.Clamp(SmallCliffsPct, 0, 100),
            RockFormationsPct = Math.Clamp(RockFormationsPct, 0, 100),
            HillCliffsPct = Math.Clamp(HillCliffsPct, 0, 100),
            JungleMaxPct = Math.Clamp(JungleMaxPct, 0, 100),
            JungleKeepMonuments = JungleKeepMonuments,
            ForestTemperatePct = Math.Clamp(ForestTemperatePct, 0, 100),
            ForestTundraPct = Math.Clamp(ForestTundraPct, 0, 100),
            ForestArcticPct = Math.Clamp(ForestArcticPct, 0, 100),
            ForestJunglePct = Math.Clamp(ForestJunglePct, 0, 100),
            ForestAridPct = Math.Clamp(ForestAridPct, 0, 100),
            RemoveRiverSounds = RemoveRiverSounds,
            ForestCutPct = Math.Clamp(ForestCutPct, 0, 90),
            TemperateMaxPct = Math.Clamp(TemperateMaxPct, 0, 100),
            // Rivers and power lines are switched off at generation now; the old bed-filling stays for legacy jobs only.
            RemoveRivers = false,
            RemovePowerlines = false,
            RingRoadOnSmallMaps = RingRoadOnSmallMaps && MainRoads,
            Lakes = OnOff(Lakes), Oases = OnOff(Oases), Canyons = OnOff(Canyons), MountainMonuments = OnOff(MountainMonuments),
            LargePowerlines = Powerlines && LargePowerlines == false ? false : null,
            RiverCount = Rivers && RiverCount is >= 0 and <= 8 ? RiverCount : null,
            RiverWidthPct = Rivers ? Pct(RiverWidthPct, 50, 300) : null,
            ArcticSide = Side(ArcticSide), Tier2Side = Side(Tier2Side),
            MountainsPct = Pct(MountainsPct, 0, 250), HillsPct = Pct(HillsPct, 0, 250), LandSizePct = Pct(LandSizePct, 50, 100),
            RemoveSmallIslands = RemoveSmallIslands, ShallowShore = ShallowShore, RelaxMonuments = RelaxMonuments,
            BuildOnRoads = BuildOnRoads, JungleBeachSpawns = JungleBeachSpawns,
            HeightDiv = HeightDiv is 2 or 4 ? HeightDiv : null, SplatDiv = SplatDiv is 2 or 4 ? SplatDiv : null,
            MapName = CleanMapName(MapName),
        };
        // Rules for monuments that exist and are not switched off; a rule with nothing set is dropped.
        var rules = new Dictionary<string, MonumentRuleSetting>();
        foreach (var (k, r) in MonumentRules ?? new())
        {
            if (!Monuments.ContainsKey(k) || n.DisabledMonuments.Contains(k) || r == null) continue;
            var c = r.Normalized(RuleCapable(k));
            if (!c.IsEmpty) rules[k] = c;
        }
        n.MonumentRules = rules.Count > 0 ? rules : null;
        // Options only for the custom monuments in use, and only those that differ from the defaults.
        var opts = new Dictionary<string, CustomOption>();
        foreach (var (id, o) in CustomOptions ?? new())
        {
            if (o == null || !n.CustomMonuments.Contains(id)) continue;
            var c = o.Normalized();
            if (!c.IsDefault) opts[id] = c;
        }
        n.CustomOptions = opts.Count > 0 ? opts : null;
        // All four biome weights at zero would leave Rust nothing to normalise.
        if (n.BiomeArid + n.BiomeTemperate + n.BiomeTundra + n.BiomeArctic == 0) { n.BiomeArid = 40; n.BiomeTemperate = 15; n.BiomeTundra = 15; n.BiomeArctic = 30; }
        // Whitelist mode ignores the blacklist: keep the choice explicit so the map id (settings key) says what was used.
        if (n.PrefabWhitelist.Count > 0) { n.DisabledMonuments = new(); n.DisabledObjects = new(); n.ExtraBlacklist = new(); }
        return n;
    }

    private static string? OnOff(string? v) => v is "on" or "off" ? v : null;
    private static int? Pct(int? v, int min, int max) => v is int x && x != 100 ? Math.Clamp(x, min, max) : null;
    private static readonly string[] Sides = { "n", "ne", "e", "se", "s", "sw", "w", "nw" };
    private static string? Side(string? v) => v != null && Sides.Contains(v) ? v : null;
    private static int SideAngle(string? v) => v == null ? -1 : Array.IndexOf(Sides, v) * 45;
    private static string? CleanMapName(string? v)
    {
        var s = System.Text.RegularExpressions.Regex.Replace((v ?? "").Trim(), @"[^\w\-.{} ]", "_");
        if (s.EndsWith(".map", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        return s.Length is >= 1 and <= 80 ? s : null;
    }

    /// <summary>Monuments this run can place itself (main, coastal and base groups); roadside ones and oil rigs only on/off.</summary>
    public static bool RuleCapable(string key) => key is not ("gas_station" or "supermarket" or "warehouse" or "radtown" or "oilrig_small" or "oilrig_large");

    /// <summary>Settings the plugin applies while the world is generated.</summary>
    [JsonIgnore]
    public bool HasGenSettings => RingRoadOnSmallMaps || Lakes != null || Oases != null || Canyons != null || MountainMonuments != null
        || LargePowerlines == false || RiverCount != null || RiverWidthPct != null || ArcticSide != null || Tier2Side != null
        || MountainsPct != null || HillsPct != null || LandSizePct != null || RemoveSmallIslands || ShallowShore
        || (MonumentRules?.Values.Any(r => r.IsGenTime) ?? false);

    /// <summary>FLAMEMAPS_GEN for the plugin (its GenSettings).</summary>
    public string ToGenJson()
    {
        var rules = (MonumentRules ?? new()).Where(kv => kv.Value.IsGenTime && Monuments.ContainsKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        // A monument another one keeps a distance from is placed by the plugin too (before the dependent one), so the
        // rule always sees it; otherwise the game might put it there later.
        foreach (var other in rules.Values.SelectMany(r => r.Distances ?? new()).Select(d => d.Other).Distinct().ToList())
            if (!rules.ContainsKey(other) && RuleCapable(other) && !DisabledMonuments.Contains(other)) rules[other] = new MonumentRuleSetting();
        var mons = rules.Select(kv => new
        {
            // No Russian names here: the variable goes through the process environment (ANSI on Windows); the site names by key.
            key = kv.Key, prefabs = Monuments[kv.Key].Prefabs, prefer = kv.Value.Prefer, count = kv.Value.Count,
            biomes = kv.Value.Biomes ?? new(), tiers = kv.Value.Tiers ?? new(), center = kv.Value.Center, flatten = kv.Value.Flatten,
            managed = true,
            distances = (kv.Value.Distances ?? new()).Where(d => Monuments.ContainsKey(d.Other) && RuleCapable(d.Other))
                .Select(d => new { other = d.Other, prefabs = Monuments[d.Other].Prefabs, min = d.Min }).ToList(),
        }).ToList();
        return JsonSerializer.Serialize(new
        {
            ringRoad = RingRoadOnSmallMaps, lakes = Lakes ?? "auto", oases = Oases ?? "auto", canyons = Canyons ?? "auto",
            mountains = MountainMonuments ?? "auto", largePowerlines = LargePowerlines != false,
            riverCount = RiverCount ?? -1, riverWidthPct = RiverWidthPct ?? 100,
            biomeAngle = SideAngle(ArcticSide), tierAngle = SideAngle(Tier2Side),
            mountainsPct = MountainsPct ?? 100, hillsPct = HillsPct ?? 100, landSizePct = LandSizePct ?? 100,
            removeSmallIslands = RemoveSmallIslands, shallowShore = ShallowShore, relaxMonuments = RelaxMonuments, monuments = mons,
        });
    }

    /// <summary>The .map name from <see cref="MapName"/> ({size} {seed} {key} {date}) or the default.</summary>
    public string MapFileName(int size, int seed) => MapName == null
        ? $"{size}_{seed}_light_{Key()}.map"
        : MapName.Replace("{size}", size.ToString()).Replace("{seed}", seed.ToString()).Replace("{key}", Key())
            .Replace("{date}", DateTime.UtcNow.ToString("yyyy-MM-dd")).Replace("{", "").Replace("}", "") + ".map";

    /// <summary>Anything for Rust's generator to do differently from a plain seed.</summary>
    [JsonIgnore]
    public bool HasWorldConfig => BiomeArid != 40 || BiomeTemperate != 15 || BiomeTundra != 15 || BiomeArctic != 30
        || !MainRoads || !SideRoads || !Trails || !Rivers || !Powerlines || !AboveGroundRails || !BelowGroundRails
        || !UnderwaterLabs || DisabledMonuments.Count > 0 || DisabledObjects.Count > 0 || ExtraBlacklist.Count > 0
        || PrefabWhitelist.Count > 0 || Tier0 != 30 || Tier1 != 30 || Tier2 != 40;

    /// <summary>Anything for the plugin to edit in the generated .map.</summary>
    [JsonIgnore]
    public bool HasPostProcess => SmallCliffsPct > 0 || RockFormationsPct > 0 || HillCliffsPct > 0 || JungleMaxPct < 100
        || ForestTemperatePct < 100 || ForestTundraPct < 100 || ForestArcticPct < 100 || ForestJunglePct < 100 || ForestAridPct < 100
        || RemoveRiverSounds || ForestCutPct > 0 || TemperateMaxPct < 100 || RemoveRivers || RemovePowerlines
        || CustomMonuments.Count > 0 || BuildOnRoads || JungleBeachSpawns || HeightDiv > 1 || SplatDiv > 1 || MonumentClear != null;

    [JsonIgnore]
    public bool IsNoop => !HasWorldConfig && !RailsOnSmallMaps && !HasPostProcess && !HasGenSettings && MapName == null;

    /// <summary>The file for +world.configfile (only the keys that differ are needed, but all are explicit).</summary>
    public string ToWorldConfigJson()
    {
        double tiers = Math.Max(1, Tier0 + Tier1 + Tier2);
        var cfg = new Dictionary<string, object>
        {
            ["PercentageTier0"] = Math.Round(Tier0 / tiers, 4),
            ["PercentageTier1"] = Math.Round(Tier1 / tiers, 4),
            ["PercentageTier2"] = Math.Round(Tier2 / tiers, 4),
            ["PercentageBiomeArid"] = BiomeArid / 100.0,
            ["PercentageBiomeTemperate"] = BiomeTemperate / 100.0,
            ["PercentageBiomeTundra"] = BiomeTundra / 100.0,
            ["PercentageBiomeArctic"] = BiomeArctic / 100.0,
            ["MainRoads"] = MainRoads,
            ["SideRoads"] = SideRoads,
            ["Trails"] = Trails,
            ["Rivers"] = Rivers,
            ["Powerlines"] = Powerlines,
            ["AboveGroundRails"] = AboveGroundRails,
            ["BelowGroundRails"] = BelowGroundRails,
            // "Нет" on the monuments tab uses the game's own switch too (no entrances, no modules).
            ["UnderwaterLabs"] = UnderwaterLabs && !DisabledMonuments.Contains("underwater_lab"),
        };
        // The game takes either list, not both (a whitelist already blocks everything not on it).
        if (PrefabWhitelist.Count > 0) cfg["PrefabWhitelist"] = PrefabWhitelist;
        else cfg["PrefabBlacklist"] = PrefabBlacklist();
        return JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Everything switched off: chosen monuments, chosen objects and the admin's own fragments.</summary>
    public List<string> PrefabBlacklist() => DisabledMonuments.SelectMany(k => Monuments[k].Prefabs)
        .Concat(DisabledObjects.SelectMany(k => Objects[k].Prefabs))
        .Concat(ExtraBlacklist).Distinct().ToList();

    private static readonly JsonSerializerOptions Camel = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Settings as the plugin reads them (camelCase fields).</summary>
    public string ToPluginJson() => JsonSerializer.Serialize(this, Camel);

    /// <summary>Short stable id of the settings: same seed + size + settings = same map, so it is generated once.</summary>
    public string Key() => Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(ToPluginJson())))[..6].ToLowerInvariant();
}

/// <summary>What one monument should do (RustMaps-style "monument settings").</summary>
public sealed class MonumentRuleSetting
{
    /// <summary>"Want it": placed before the game's own monuments, with relaxed rules if there is no room.</summary>
    public bool Prefer { get; set; }
    /// <summary>How many on the map (1–15); 0 = like the game (one of each variant).</summary>
    public int Count { get; set; }
    public List<string>? Biomes { get; set; }
    public List<int>? Tiers { get; set; }
    public List<DistanceSetting>? Distances { get; set; }
    /// <summary>As close to the middle of the map as it fits.</summary>
    public bool Center { get; set; }
    /// <summary>Metres of smoothed ground around it.</summary>
    public int Flatten { get; set; }
    /// <summary>Metres around it without rocks and cliffs (post-processing).</summary>
    public int ClearRocks { get; set; }

    private static readonly string[] BiomeNames = { "arid", "temperate", "tundra", "arctic", "jungle" };

    [JsonIgnore] public bool IsGenTime => Prefer || Count > 0 || Biomes is { Count: > 0 } || Tiers is { Count: > 0 } || Distances is { Count: > 0 } || Center || Flatten > 0;
    [JsonIgnore] public bool IsEmpty => !IsGenTime && ClearRocks == 0;

    public MonumentRuleSetting Normalized(bool capable)
    {
        var biomes = (Biomes ?? new()).Where(BiomeNames.Contains).Distinct().OrderBy(b => Array.IndexOf(BiomeNames, b)).ToList();
        var tiers = (Tiers ?? new()).Where(t => t is >= 0 and <= 2).Distinct().OrderBy(t => t).ToList();
        var dist = (Distances ?? new()).Where(d => d != null && LightenSettings.Monuments.ContainsKey(d.Other) && d.Min > 0)
            .GroupBy(d => d.Other).Select(g => new DistanceSetting { Other = g.Key, Min = Math.Clamp(g.Max(d => d.Min), 50, 3000) })
            .OrderBy(d => d.Other, StringComparer.Ordinal).Take(10).ToList();
        return new MonumentRuleSetting
        {
            // Roadside monuments and oil rigs are placed by steps of their own: only the rock clearing applies to them.
            Prefer = capable && Prefer,
            Count = capable ? Math.Clamp(Count, 0, 15) : 0,
            Biomes = capable && biomes.Count is > 0 and < 5 ? biomes : null,
            Tiers = capable && tiers.Count is > 0 and < 3 ? tiers : null,
            Distances = capable && dist.Count > 0 ? dist : null,
            Center = capable && Center,
            Flatten = capable ? Math.Clamp(Flatten, 0, 200) : 0,
            ClearRocks = Math.Clamp(ClearRocks, 0, 400),
        };
    }
}

/// <summary>How one custom monument is used on a map (generation setting).</summary>
public sealed class CustomOption
{
    /// <summary>Variant: the original monument goes, only the template's prefabs stay.</summary>
    public bool ReplaceOriginal { get; set; }
    /// <summary>Object: "ne", "n" … "nw", "center"; null = "ne".</summary>
    public string? Placement { get; set; }
    /// <summary>Object: metres from the map edge; null = 100.</summary>
    public int? EdgeMargin { get; set; }
    /// <summary>Object: "template" (as built), "surface" (on ground/water), "island" (on a raised island); null = template.</summary>
    public string? HeightMode { get; set; }

    [JsonIgnore] public bool IsDefault => !ReplaceOriginal && Placement == null && EdgeMargin == null && HeightMode == null;

    public CustomOption Normalized() => new()
    {
        ReplaceOriginal = ReplaceOriginal,
        Placement = Placement is "nw" or "n" or "w" or "center" or "e" or "sw" or "s" or "se" ? Placement : null,
        EdgeMargin = EdgeMargin is int m && m != 100 ? Math.Clamp(m, 0, 1000) : null,
        HeightMode = HeightMode is "surface" or "island" ? HeightMode : null,
    };
}

public sealed class DistanceSetting
{
    public string Other { get; set; } = "";
    public int Min { get; set; }
}

/// <summary>Procedural = generated here from seed+size; Custom = a ready .map uploaded by an admin.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MapKind { Procedural, Custom }

public sealed class MapJob
{
    public string Id { get; set; } = "";
    /// <summary>Random, unguessable id for the public link /m/{PublicId}; the size-seed id stays admin-only.</summary>
    public string? PublicId { get; set; }
    public MapKind Kind { get; set; }
    /// <summary>Set for a procedural map generated with lightening (two server runs, the result is a custom .map).</summary>
    public LightenSettings? Lighten { get; set; }
    /// <summary>Display name of an uploaded map (procedural maps are titled by their seed).</summary>
    public string? Name { get; set; }
    public string? SourceSha256 { get; set; }
    /// <summary>Secret for the loopback-only URL RustDedicated downloads an uploaded map from (server.levelurl).</summary>
    public string? LevelToken { get; set; }
    public int Seed { get; set; }
    public int Size { get; set; }
    public JobStatus Status { get; set; }
    public string? Stage { get; set; }
    public int Progress { get; set; }
    public string? LastLog { get; set; }
    public string? Error { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? MapFile { get; set; }
    public long? MapFileBytes { get; set; }
    /// <summary>Cargo ship path cache for the server ({map}_oceanpatrol_1.dat), if the run produced one.</summary>
    public string? CargoFile { get; set; }
    public bool HasThumb { get; set; }
    /// <summary>Grows each time the running server writes a new preview.jpg (the map picture, long before the run ends).</summary>
    public int PreviewVersion { get; set; }
    /// <summary>What the current preview shows: relief, monuments, roads, generated, edited, terrain.</summary>
    public string? PreviewNote { get; set; }
    public MapSummary? Summary { get; set; }

    public static string MakeId(int size, int seed) => $"{size}-{seed}";

    public static string NewPublicId()
    {
        const string alphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        return string.Create(12, 0, (span, _) =>
        {
            for (int i = 0; i < span.Length; i++) span[i] = alphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(alphabet.Length)];
        });
    }
}

/// <summary>Headline numbers of a generated map, kept in job.json so the gallery needs no map.json per card.</summary>
public sealed class MapSummary
{
    private static readonly System.Text.RegularExpressions.Regex HeavyPrefab = new("rock|cliff|formation");

    public int Monuments { get; set; }
    public int Trees { get; set; }
    public int Bushes { get; set; }
    public int Entities { get; set; }
    public double LandShare { get; set; }
    public double LandKm2 { get; set; }
    /// <summary>Trees + bushes + rock/cliff prefabs per km² of land: lower means a lighter map for clients.</summary>
    public int Density { get; set; }
    public Dictionary<string, double> Biomes { get; set; } = new();
    /// <summary>English names of the map's named monuments (distinct), for "must have" filters.</summary>
    public List<string> MonumentNames { get; set; } = new();
    public int Safezones { get; set; }
    public int Caves { get; set; }
    public int Rivers { get; set; }
    public double RailsKm { get; set; }

    public static MapSummary? FromFile(string mapJsonPath)
    {
        if (!File.Exists(mapJsonPath)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(mapJsonPath));
            var root = doc.RootElement;
            var s = new MapSummary();
            int size = root.GetProperty("size").GetInt32();

            if (root.TryGetProperty("monuments", out var mons))
            {
                var named = mons.EnumerateArray().Where(m =>
                    m.TryGetProperty("showOnMap", out var show) && show.GetBoolean() &&
                    m.TryGetProperty("name", out var n) && !string.IsNullOrWhiteSpace(n.GetString())).ToList();
                s.Monuments = named.Count;
                s.MonumentNames = named.Select(m => m.GetProperty("name").GetString()!).Distinct().OrderBy(x => x).ToList();
                s.Safezones = named.Count(m => System.Text.RegularExpressions.Regex.IsMatch(m.GetProperty("prefab").GetString() ?? "", "compound|bandit_town"));
            }
            if (root.TryGetProperty("world", out var world))
            {
                if (world.TryGetProperty("caves", out var c)) s.Caves = c.GetInt32();
                if (world.TryGetProperty("rivers", out var r)) s.Rivers = r.GetInt32();
                if (world.TryGetProperty("railsKm", out var rk)) s.RailsKm = rk.GetDouble();
            }

            if (root.TryGetProperty("biomes", out var biomes))
            {
                s.LandShare = biomes.GetProperty("landShare").GetDouble();
                foreach (var b in biomes.GetProperty("shares").EnumerateObject()) s.Biomes[b.Name] = b.Value.GetDouble();
            }
            s.LandKm2 = Math.Round(size * (double)size * s.LandShare / 1e6, 2);

            if (root.TryGetProperty("entities", out var ents))
            {
                s.Entities = ents.GetProperty("total").GetInt32();
                var types = ents.GetProperty("types");
                if (types.TryGetProperty("TreeEntity", out var t)) s.Trees = t.GetInt32();
                if (types.TryGetProperty("BushEntity", out var b)) s.Bushes = b.GetInt32();
            }

            int rocks = 0;
            if (root.TryGetProperty("prefabs", out var prefabs) && prefabs.TryGetProperty("groups", out var groups))
                rocks = groups.EnumerateObject().Where(g => HeavyPrefab.IsMatch(g.Name)).Sum(g => g.Value.GetInt32());
            s.Density = s.LandKm2 > 0 ? (int)Math.Round((rocks + s.Trees + s.Bushes) / s.LandKm2) : 0;
            return s;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary>A named set of generator settings saved by the admin (DataDir/presets.json).</summary>
public sealed class GenPreset
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public LightenSettings Settings { get; set; } = new();
    public DateTime SavedAt { get; set; }
}

public sealed class PresetStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;
    private readonly object _lock = new();
    private List<GenPreset> _items = new();

    public PresetStore(IOptions<FlameMapsOptions> opt, ILogger<PresetStore> log)
    {
        Directory.CreateDirectory(opt.Value.DataDir);
        _path = Path.Combine(opt.Value.DataDir, "presets.json");
        try { if (File.Exists(_path)) _items = JsonSerializer.Deserialize<List<GenPreset>>(File.ReadAllText(_path), Json) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException) { log.LogWarning(e, "Could not read {Path}", _path); }
    }

    public IReadOnlyList<GenPreset> All { get { lock (_lock) return _items.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); } }

    /// <summary>Saves under the name; an existing preset with the same name is replaced.</summary>
    public GenPreset Save(string name, LightenSettings settings)
    {
        lock (_lock)
        {
            var p = _items.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (p == null) { p = new GenPreset { Id = "u" + MapJob.NewPublicId() }; _items.Add(p); }
            p.Name = name;
            p.Settings = settings;
            p.SavedAt = DateTime.UtcNow;
            Write();
            return p;
        }
    }

    public bool Remove(string id)
    {
        lock (_lock)
        {
            if (_items.RemoveAll(p => p.Id == id) == 0) return false;
            Write();
            return true;
        }
    }

    private void Write()
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_items, Json));
        File.Move(tmp, _path, true);
    }
}

/// <summary>Jobs live in DataDir/maps/{id}/job.json next to their output files.</summary>
public sealed class MapStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly ConcurrentDictionary<string, MapJob> _jobs = new();
    private readonly FlameMapsOptions _opt;
    private readonly object _ioLock = new();

    public MapStore(IOptions<FlameMapsOptions> opt, ILogger<MapStore> log)
    {
        _opt = opt.Value;
        Directory.CreateDirectory(_opt.MapsDir);
        foreach (var file in Directory.EnumerateFiles(_opt.MapsDir, "job.json", SearchOption.AllDirectories))
        {
            try
            {
                var job = JsonSerializer.Deserialize<MapJob>(File.ReadAllText(file), Json);
                if (job == null || string.IsNullOrEmpty(job.Id)) continue;
                // A job that was running when the service stopped never finished: run it again.
                if (job.Status == JobStatus.Running) { job.Status = JobStatus.Queued; job.Stage = "В очереди (перезапуск)"; job.Progress = 0; }
                if (string.IsNullOrEmpty(job.PublicId))
                {
                    job.PublicId = MapJob.NewPublicId();
                    File.WriteAllText(file, JsonSerializer.Serialize(job, Json));
                }
                // Maps with generator settings made in one pass before they got level links: give them one now.
                if (job.Status == JobStatus.Done && job.Lighten != null && job.MapFile != null && job.LevelToken == null)
                {
                    job.LevelToken = MapJob.NewPublicId() + MapJob.NewPublicId();
                    File.WriteAllText(file, JsonSerializer.Serialize(job, Json));
                }
                if (job.Status == JobStatus.Done && job.Summary == null)
                {
                    var dir = Path.GetDirectoryName(file)!;
                    job.Summary = MapSummary.FromFile(Path.Combine(dir, "map.json"));
                    job.HasThumb = File.Exists(Path.Combine(dir, "thumb.jpg"));
                    if (job.Summary != null) File.WriteAllText(file, JsonSerializer.Serialize(job, Json));
                }
                _jobs[job.Id] = job;
            }
            catch (Exception e) { log.LogWarning(e, "Skipping broken job file {File}", file); }
        }
    }

    public IEnumerable<MapJob> All => _jobs.Values;
    public MapJob? Get(string id) => _jobs.TryGetValue(id, out var j) ? j : null;
    public string Folder(string id) => Path.Combine(_opt.MapsDir, id);

    public MapJob? GetBySha256(string sha) => _jobs.Values.FirstOrDefault(j => j.SourceSha256 == sha);
    public MapJob? GetByLevelToken(string token) =>
        string.IsNullOrEmpty(token) ? null : _jobs.Values.FirstOrDefault(j => j.LevelToken == token);

    public MapJob? GetByPublicId(string publicId) =>
        string.IsNullOrEmpty(publicId) ? null : _jobs.Values.FirstOrDefault(j => j.PublicId == publicId);

    public bool TryAdd(MapJob job)
    {
        job.PublicId ??= MapJob.NewPublicId();
        if (!_jobs.TryAdd(job.Id, job)) return false;
        Save(job);
        return true;
    }

    public void Save(MapJob job)
    {
        lock (_ioLock)
        {
            var dir = Folder(job.Id);
            Directory.CreateDirectory(dir);
            var tmp = Path.Combine(dir, "job.json.tmp");
            File.WriteAllText(tmp, JsonSerializer.Serialize(job, Json));
            File.Move(tmp, Path.Combine(dir, "job.json"), true);
        }
    }

    public bool Remove(string id)
    {
        if (!_jobs.TryRemove(id, out _)) return false;
        lock (_ioLock)
        {
            var dir = Folder(id);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        return true;
    }
}
