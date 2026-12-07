using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

// Reference: 0Harmony

namespace Oxide.Plugins
{
    [Info("FlameMapsExporter", "FlameMaps", "1.0.0")]
    [Description("Exports the generated map image, monuments and stats for the FlameMaps service, then shuts the server down.")]
    public class FlameMapsExporter : RustPlugin
    {
        // The FlameMaps backend starts RustDedicated with these environment variables.
        // Without FLAMEMAPS_OUT the plugin does nothing, so it is safe on a normal server.
        private const string EnvOut = "FLAMEMAPS_OUT";
        private const string EnvScale = "FLAMEMAPS_SCALE";
        private const string EnvQuit = "FLAMEMAPS_QUIT";
        private const string EnvLangs = "FLAMEMAPS_LANGS";
        // Map lightening ("custom map generator"): JSON settings + where to save the edited .map.
        private const string EnvMod = "FLAMEMAPS_MOD";
        private const string EnvModOut = "FLAMEMAPS_MODOUT";

        // "1": let the generator build the above-ground railway on maps smaller than 4250.
        private const string EnvRails = "FLAMEMAPS_RAILS";

        private bool _translationsInitialized;

        // Where the settings come from: environment variables when the service starts RustDedicated itself, or
        // flamemaps/job.json in the server folder when it runs on a game panel (Pterodactyl), where the service
        // cannot set the process environment. The file wins; it exists only while the service runs a job.
        private const string JobFile = "flamemaps/job.json";
        private static Dictionary<string, string> _job;

        internal static string Cfg(string name)
        {
            if (_job == null)
            {
                _job = new Dictionary<string, string>();
                try
                {
                    if (File.Exists(JobFile))
                        _job = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(JobFile)) ?? _job;
                }
                catch (Exception e) { Debug.LogWarning("[FlameMaps] bad " + JobFile + ": " + e.Message); }
            }
            string v;
            return _job.TryGetValue(name, out v) ? v : Environment.GetEnvironmentVariable(name);
        }

        private GenTweaks Gen;
        private static FlameMapsExporter _self;
        private HarmonyLib.Harmony _harmony;
        private const string HarmonyId = "flamemaps.generator";

        private void Init()
        {
            _job = null;
            _self = this;
            var gen = Cfg("FLAMEMAPS_GEN");
            if (!string.IsNullOrEmpty(gen))
            {
                try { Gen = new GenTweaks(this, JsonConvert.DeserializeObject<GenSettings>(gen)); }
                catch (Exception e) { PrintError("[FlameMaps] generator settings not applied: " + e); }
            }
            if (!string.IsNullOrEmpty(Cfg(EnvOut)))
            {
                try { PatchGenerator(); }
                catch (Exception e) { PrintError("[FlameMaps] generator hooks failed: " + e); }
            }
            TweakGenerator("Init");
            // Generation prints "[12.3s] Step Name" when a step finishes: the cue for the in-progress map pictures.
            if (!string.IsNullOrEmpty(Cfg(EnvOut))) Application.logMessageReceived += OnLogLine;
        }
        private void Unload()
        {
            Application.logMessageReceived -= OnLogLine;
            if (_harmony != null) _harmony.UnpatchAll(HarmonyId);
            _self = null;
        }

        // Generator settings act between generation steps. The game logs a step only when it took over 0.3 s, so the
        // hooks sit on the steps themselves (Harmony): before/after the height map, after the river layout and after
        // each monument group.
        private void PatchGenerator()
        {
            _harmony = new HarmonyLib.Harmony(HarmonyId);
            var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            Func<string, HarmonyLib.HarmonyMethod> hm = n => new HarmonyLib.HarmonyMethod(typeof(FlameMapsExporter).GetMethod(n, flags));
            _harmony.Patch(typeof(GenerateHeight).GetMethod("Process"), hm("BeforeHeight"), hm("AfterHeight"));
            _harmony.Patch(typeof(GenerateSplat).GetMethod("Process"), null, hm("AfterSplat"));
            _harmony.Patch(typeof(GenerateRiverLayout).GetMethod("Process"), null, hm("AfterRivers"));
            _harmony.Patch(typeof(PlaceMonuments).GetMethod("Process"), null, hm("AfterMonuments"));
            _harmony.Patch(typeof(CollateTrainTracks).GetMethod("Process"), null, hm("AfterCollate"));
        }

        private static void BeforeHeight() { if (_self?.Gen != null) _self.Gen.OnStep("before:Height Map"); }
        private static void AfterHeight() { if (_self?.Gen != null) _self.Gen.OnStep("Height Map"); }
        private static void AfterSplat() { if (_self?.Gen != null) _self.Gen.OnStep("Splat Map"); }
        private static void AfterRivers() { if (_self?.Gen != null) _self.Gen.OnStep("River Layout"); }
        private static void AfterMonuments(PlaceMonuments __instance) { if (_self?.Gen != null && __instance != null) _self.Gen.OnStep(__instance.Description); }
        private void OnTerrainCreate() { TweakGenerator("OnTerrainCreate"); }

        private static readonly System.Text.RegularExpressions.Regex StepLine =
            new System.Text.RegularExpressions.Regex(@"^\[\d+[.,]\d+s\] (.+)$");
        private bool _previewBusy, _generatedShown, _sawGeneration;

        private void OnLogLine(string message, string stackTrace, LogType type)
        {
            if (_previewBusy || type != LogType.Log || string.IsNullOrEmpty(message) || message[0] != '[') return;
            var m = StepLine.Match(message);
            if (!m.Success) return;
            var step = m.Groups[1].Value;
            switch (step)
            {
                case "Loading Monument Prefabs": if (Cfg("FLAMEMAPS_INSPECT") == "1") InspectGenerator(); break;
                case "Terrain Erosion": _sawGeneration = true; PreviewStage("relief"); break; // island shape and biomes
                case "Main Monuments": PreviewStage("monuments"); break;
                case "Road Terrain": PreviewStage("roads"); break;
            }
        }

        // The last generation step (Train Track Collation). It also runs when a map is loaded from a file (no generation
        // before it): that one is the finished terrain, not a freshly generated world. Hooked on the step itself: it
        // often takes under 0.3 s, and then the game does not log it.
        private static void AfterCollate()
        {
            var me = _self;
            if (me == null || me._generatedShown) return;
            me._generatedShown = true;
            if (!me._sawGeneration) me.RenderPreview("terrain");
            else me.PreviewStage("generated");
            if (me.Gen != null) me.Gen.WriteReport(Cfg(EnvOut));
        }

        // The rail ring is a generator step with a MinWorldSize field (4250 in the game's assets); the branches and
        // sidings follow the ring. The plugin is loaded before generation starts, so lowering the field here is enough —
        // no Harmony patch needed. (The Trainyard is not gated by rails: the game places it from 4000 up by itself.)
        // Measured on 3500 · 12345: 0 → 11.9 km of track.
        // Research aid (FLAMEMAPS_INSPECT=1): every generation step in run order with its public fields, and the monuments
        // each placement step can spawn, into generator.json next to the other output.
        private void InspectGenerator()
        {
            var outDir = Cfg(EnvOut);
            if (string.IsNullOrEmpty(outDir)) return;
            try
            {
                var setup = UnityEngine.Object.FindObjectOfType<WorldSetup>();
                var comps = setup != null ? setup.GetComponentsInChildren<ProceduralComponent>(true) : new ProceduralComponent[0];
                var list = new List<object>();
                for (int i = 0; i < comps.Length; i++)
                {
                    var c = comps[i];
                    var fields = new Dictionary<string, object>();
                    foreach (var f in c.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                    {
                        if (f.DeclaringType == typeof(MonoBehaviour) || f.DeclaringType == typeof(Component) || f.DeclaringType == typeof(UnityEngine.Object)) continue;
                        object v;
                        try { v = f.GetValue(c); } catch { continue; }
                        fields[f.Name] = Describe(v, 0);
                    }
                    var entry = new Dictionary<string, object>
                    {
                        ["index"] = i, ["type"] = c.GetType().Name, ["description"] = c.Description, ["active"] = c.gameObject.activeInHierarchy,
                        ["object"] = c.gameObject.name, ["fields"] = fields,
                    };
                    var pm = c as PlaceMonuments;
                    if (pm != null)
                    {
                        var mons = new List<object>();
                        var folders = string.IsNullOrWhiteSpace(pm.ResourceFolder) ? new string[0]
                            : pm.ResourceFolder.Split(',').Select(f => "assets/bundled/prefabs/autospawn/" + f + "/").ToArray();
                        foreach (var folder in folders)
                            foreach (var p in Prefab.Load<MonumentInfo>(folder, null, null, true, false)) mons.Add(DescribeMonument(p));
                        foreach (var r in pm.Monuments ?? new GameObjectRef[0])
                            if (r != null && r.isValid) mons.Add(DescribeMonument(Prefab.Load<MonumentInfo>(r.resourceID)));
                        entry["monuments"] = mons;
                    }
                    list.Add(entry);
                }
                var info = new Dictionary<string, object>
                {
                    ["lootAxisAngle"] = TerrainMeta.LootAxisAngle, ["biomeAxisAngle"] = TerrainMeta.BiomeAxisAngle, ["components"] = list,
                };
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, "generator.json"), JsonConvert.SerializeObject(info, Formatting.Indented));
                Puts("[FlameMaps] inspect: " + comps.Length + " generator steps written");
            }
            catch (Exception e) { PrintWarning("[FlameMaps] inspect failed: " + e); }
        }

        // Research aid (FLAMEMAPS_PREFABQUERY="token1|token2;token3"): prefab paths of the game manifest matching any group
        // (all tokens of a group), with StringPool id, whether it is an entity, and the size of its colliders.
        private void QueryPrefabs(string query, string outDir)
        {
            try
            {
                var groups = query.ToLowerInvariant().Split(';').Select(g => g.Split('|').Where(t => t.Length > 0).ToArray()).Where(g => g.Length > 0).ToArray();
                var list = new List<object>();
                foreach (var path in StringPool.toNumber.Keys.ToList())
                {
                    var lp = (path ?? "").ToLowerInvariant();
                    if (!lp.EndsWith(".prefab") || !groups.Any(g => g.All(lp.Contains))) continue;
                    var go = GameManager.server.FindPrefab(path);
                    if (go == null) continue;
                    // An inactive prefab reports empty collider bounds: compute them from the collider shapes instead.
                    var b = new Bounds(Vector3.zero, Vector3.zero);
                    bool any = false;
                    var toRoot = go.transform.worldToLocalMatrix;
                    foreach (var c in go.GetComponentsInChildren<Collider>(true))
                    {
                        Bounds local;
                        var box = c as BoxCollider; var mesh = c as MeshCollider; var sph = c as SphereCollider; var cap = c as CapsuleCollider;
                        if (box != null) local = new Bounds(box.center, box.size);
                        else if (mesh != null && mesh.sharedMesh != null) local = mesh.sharedMesh.bounds;
                        else if (sph != null) local = new Bounds(sph.center, Vector3.one * sph.radius * 2f);
                        else if (cap != null) local = new Bounds(cap.center, new Vector3(cap.radius * 2f, cap.height, cap.radius * 2f));
                        else continue;
                        var m = toRoot * c.transform.localToWorldMatrix;
                        for (int k = 0; k < 8; k++)
                        {
                            var corner = local.center + Vector3.Scale(local.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                            var w = m.MultiplyPoint3x4(corner);
                            if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                        }
                    }
                    list.Add(new Dictionary<string, object>
                    {
                        ["path"] = path, ["id"] = StringPool.Get(path), ["entity"] = go.GetComponent<BaseEntity>() != null,
                        ["size"] = any ? b.size.ToString("F2") : null, ["center"] = any ? b.center.ToString("F2") : null,
                    });
                    if (list.Count >= 40000) break;
                }
                File.WriteAllText(Path.Combine(outDir, "prefabs.json"), JsonConvert.SerializeObject(list, Formatting.Indented));
                Puts("[FlameMaps] prefab query: " + list.Count + " prefabs");
            }
            catch (Exception e) { PrintWarning("[FlameMaps] prefab query failed: " + e); }
        }

        private static object DescribeMonument(Prefab<MonumentInfo> p)
        {
            if (p == null) return null;
            var m = p.Component;
            return new Dictionary<string, object>
            {
                ["path"] = p.Name, ["id"] = p.ID, ["name"] = m != null && m.displayPhrase != null ? m.displayPhrase.english : null,
                ["tier"] = m != null ? m.Tier.ToString() : null, ["minWorldSize"] = m != null ? m.MinWorldSize : 0,
                ["type"] = m != null ? m.Type.ToString() : null, ["bounds"] = m != null ? m.Bounds.size.ToString() : null,
                ["priority"] = p.Parameters != null ? p.Parameters.Priority.ToString() : null, ["safe"] = m != null && m.IsSafeZone,
            };
        }

        private static object Describe(object v, int depth)
        {
            if (v == null) return null;
            if (v is string || v is bool || v is int || v is float || v is uint || v is long || v is double) return v;
            if (v is Enum) return v.ToString();
            if (v is GameObjectRef) return ((GameObjectRef)v).resourcePath;
            if (v is UnityEngine.Object) return ((UnityEngine.Object)v).name + " (" + v.GetType().Name + ")";
            if (v is AnimationCurve)
                return string.Join(" ", ((AnimationCurve)v).keys.Select(k => k.time + ":" + k.value));
            if (depth > 2) return v.ToString();
            if (v is System.Collections.IEnumerable)
            {
                var l = new List<object>();
                foreach (var x in (System.Collections.IEnumerable)v) { if (l.Count >= 60) break; l.Add(Describe(x, depth + 1)); }
                return l;
            }
            var t = v.GetType();
            if (t.IsPrimitive || v is Vector3 || v is Vector2) return v.ToString();
            var d = new Dictionary<string, object>();
            foreach (var f in t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                try { d[f.Name] = Describe(f.GetValue(v), depth + 1); } catch { }
            }
            return d;
        }

        private void TweakGenerator(string when)
        {
            if (Cfg(EnvRails) != "1") return;
            try
            {
                int n = 0;
                var asm = typeof(TerrainMeta).Assembly;
                foreach (var name in new[] { "GenerateRailRing", "PlaceMonumentsRailside" })
                {
                    var t = asm.GetType(name);
                    var f = t?.GetField("MinWorldSize", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    if (f == null) { PrintWarning("[FlameMaps] rails: " + name + ".MinWorldSize not found"); continue; }
                    foreach (var o in Resources.FindObjectsOfTypeAll(t)) { f.SetValue(o, 0); n++; }
                }
                if (n > 0) Puts("[FlameMaps] rails on small maps: " + n + " generator steps unlocked (" + when + ")");
            }
            catch (Exception e) { PrintWarning("[FlameMaps] rails tweak failed: " + e.Message); }
        }

        // The map renderer shades by distance to the shore, a field the game computes only after generation. Mid-way it is
        // empty and the whole island comes out washed blue, so compute it from the current height map first.
        private bool _shoreFailed;
        private void RefreshShore()
        {
            if (_shoreFailed) return;
            try
            {
                var tt = TerrainTexturing.Instance;
                if (tt == null) return;
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
                var gen = typeof(TerrainTexturing).GetMethod("GenerateShoreVector", flags, null, Type.EmptyTypes, null);
                if (gen == null) { _shoreFailed = true; return; }
                try { gen.Invoke(tt, null); }
                catch
                {
                    // Not allocated yet: initialise once, the way the game's own post-setup does, then generate.
                    var init = typeof(TerrainTexturing).GetMethod("InitializeShoreVector", flags, null, Type.EmptyTypes, null);
                    if (init == null) { _shoreFailed = true; return; }
                    init.Invoke(tt, null);
                    gen.Invoke(tt, null);
                }
            }
            catch (Exception e)
            {
                _shoreFailed = true;
                PrintWarning("[FlameMaps] shore refresh failed: " + (e.InnerException ?? e).Message);
            }
        }

        // Every picture during generation already shows the biome / forest settings. The edits run on the live terrain
        // maps, the picture is taken, then the maps are put back byte for byte — the following generation steps,
        // saving and the real edit later in this run see the untouched world. The biome repaint is computed once and
        // replayed (BiomeCache). False: no such settings, the caller renders the plain picture.
        private readonly MapLightener.BiomeCache _previewCache = new MapLightener.BiomeCache();

        private bool PreviewWithSettings(string when)
        {
            if (_previewBusy) return true;
            var modJson = Cfg(EnvMod);
            if (string.IsNullOrEmpty(modJson)) return false;
            LightenSettings s;
            try { s = JsonConvert.DeserializeObject<LightenSettings>(modJson); } catch { return false; }
            if (s == null) return false;
            bool biomes = s.jungleMaxPct < 100 || s.temperateMaxPct < 100;
            bool forests = new[] { s.forestTemperatePct, s.forestTundraPct, s.forestArcticPct, s.forestJunglePct, s.forestAridPct }.Any(v => v < 100) || s.forestCutPct > 0;
            if (!biomes && !forests) return false;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var splat = TerrainMeta.SplatMap.ToByteArray();
            var biome = TerrainMeta.BiomeMap.ToByteArray();
            var topo = TerrainMeta.TopologyMap.ToByteArray();
            try
            {
                new MapLightener(this, s) { Cache = _previewCache }.PreviewEdits(biomes);
                long editMs = sw.ElapsedMilliseconds;
                RenderPreview(when + "-s");
                Puts("[FlameMaps] settings preview (" + when + "): edits " + editMs + " ms, total " + sw.ElapsedMilliseconds + " ms");
                return true;
            }
            catch (Exception e)
            {
                PrintWarning("[FlameMaps] settings preview failed: " + e.Message);
                return false;
            }
            finally
            {
                TerrainMeta.SplatMap.FromByteArray(splat);
                TerrainMeta.BiomeMap.FromByteArray(biome);
                TerrainMeta.TopologyMap.FromByteArray(topo);
            }
        }

        private void PreviewStage(string when) { if (!PreviewWithSettings(when)) RenderPreview(when); }

        // The terrain is final here, long before the server finishes starting (prefab spawn, navmesh, entities).
        // A map loaded from a file (uploaded, or the second pass of an edited one) has no generation steps: one picture here.
        private void OnTerrainInitialized() { if (!_generatedShown) RenderPreview("terrain"); }

        private void RenderPreview(string when)
        {
            var outDir = Cfg(EnvOut);
            if (string.IsNullOrEmpty(outDir) || _previewBusy) return;
            _previewBusy = true;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                RefreshShore();
                float scale = Mathf.Clamp(1400f / Mathf.Max(1000f, World.Size), 0.2f, 0.6f);
                int w, h; Color bg;
                byte[] img = MapImageRenderer.Render(out w, out h, out bg, scale, true, false, (int)(330 * scale));
                if (img == null || img.Length == 0) return;
                Directory.CreateDirectory(outDir);
                var tmp = Path.Combine(outDir, "preview.tmp");
                File.WriteAllBytes(tmp, img);
                var dst = Path.Combine(outDir, "preview.jpg");
                if (File.Exists(dst)) File.Delete(dst);
                File.Move(tmp, dst);
                if (Cfg("FLAMEMAPS_PREVIEW_KEEP") == "1") File.Copy(dst, Path.Combine(outDir, "preview-" + when + ".jpg"), true);
                Puts("[FlameMaps] stage: preview (" + when + ", " + w + "x" + h + ", " + sw.ElapsedMilliseconds + " ms)");
            }
            catch (Exception e) { PrintWarning("[FlameMaps] preview failed (" + when + "): " + e.Message); }
            finally { _previewBusy = false; }
        }

        private void OnServerInitialized()
        {
            var outDir = Cfg(EnvOut);
            if (string.IsNullOrEmpty(outDir))
            {
                Puts("FLAMEMAPS_OUT is not set, exporter is idle.");
                return;
            }

            var quit = Cfg(EnvQuit) != "0";
            var pq = Cfg("FLAMEMAPS_PREFABQUERY");
            if (!string.IsNullOrEmpty(pq))
            {
                Directory.CreateDirectory(outDir);
                QueryPrefabs(pq, outDir);
                if (quit) ConsoleSystem.Run(ConsoleSystem.Option.Server, "quit");
                return;
            }
            Directory.CreateDirectory(outDir);
            var modJson = Cfg(EnvMod);
            var modOut = Cfg(EnvModOut);

            timer.Once(1f, () =>
            {
                try
                {
                    if (!string.IsNullOrEmpty(modJson) && !string.IsNullOrEmpty(modOut))
                    {
                        // Pass 1 of a lightened map: edit the freshly generated world and save it as a new .map.
                        // The backend then loads that file in a second run, which exports the preview and stats.
                        new MapLightener(this, JsonConvert.DeserializeObject<LightenSettings>(modJson)).Run(modOut, outDir);
                        RenderPreview("edited"); // the live terrain maps now carry the edits
                        Puts("[FlameMaps] stage: mod-saved");
                        File.WriteAllText(Path.Combine(outDir, "status.txt"), "mod-saved");
                    }
                    else
                    {
                        Export(outDir);
                        Puts("[FlameMaps] stage: done");
                        File.WriteAllText(Path.Combine(outDir, "status.txt"), "done");
                    }
                }
                catch (Exception e)
                {
                    PrintError("[FlameMaps] export failed: " + e);
                    File.WriteAllText(Path.Combine(outDir, "error.txt"), e.ToString());
                    File.WriteAllText(Path.Combine(outDir, "status.txt"), "failed");
                }
                finally
                {
                    if (quit)
                    {
                        Puts("[FlameMaps] stage: quit");
                        ConsoleSystem.Run(ConsoleSystem.Option.Server, "quit");
                    }
                }
            });
        }

        private void Export(string outDir)
        {
            float scale;
            if (!float.TryParse(Cfg(EnvScale), NumberStyles.Float, CultureInfo.InvariantCulture, out scale))
                scale = 1f;
            scale = Mathf.Clamp(scale, 0.1f, 4f);

            int size = (int)World.Size;

            Puts("[FlameMaps] stage: render");
            int imageWidth, imageHeight;
            Color background;
            byte[] image = MapImageRenderer.Render(out imageWidth, out imageHeight, out background, scale, true);
            if (image == null || image.Length == 0)
                throw new Exception("MapImageRenderer returned an empty image");
            File.WriteAllBytes(Path.Combine(outDir, "map.jpg"), image);

            // Small preview for the gallery: ~0.12 px per metre with a proportionally thin ocean margin.
            try
            {
                int tw, th;
                Color tbg;
                byte[] thumb = MapImageRenderer.Render(out tw, out th, out tbg, 0.12f, true, false, 40);
                if (thumb != null && thumb.Length > 0)
                    File.WriteAllBytes(Path.Combine(outDir, "thumb.jpg"), thumb);
            }
            catch (Exception e) { PrintWarning("[FlameMaps] thumbnail failed: " + e.Message); }

            int mapRes = (int)(size * scale);
            int margin = (imageWidth - mapRes) / 2;

            Puts("[FlameMaps] stage: monuments");
            var languages = (Cfg(EnvLangs) ?? "ru")
                .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var monuments = new List<Dictionary<string, object>>();
            foreach (var m in TerrainMeta.Path.Monuments)
            {
                if (m == null) continue;
                var p = m.transform.position;
                string display = null, token = null;
                try
                {
                    if (m.displayPhrase != null)
                    {
                        display = m.displayPhrase.english;
                        token = m.displayPhrase.token;
                    }
                }
                catch { }
                monuments.Add(new Dictionary<string, object>
                {
                    ["prefab"] = m.name,
                    ["name"] = display ?? "",
                    ["token"] = token ?? "",
                    ["names"] = TranslateAll(token, display, languages),
                    ["type"] = m.Type.ToString(),
                    ["tier"] = m.Tier.ToString(),
                    ["showOnMap"] = m.shouldDisplayOnMap,
                    ["biome"] = ((TerrainBiome.Enum)TerrainMeta.BiomeMap.GetBiomeMaxType(p, -1)).ToString(),
                    ["x"] = Math.Round(p.x, 1),
                    ["y"] = Math.Round(p.y, 1),
                    ["z"] = Math.Round(p.z, 1),
                });
            }

            Puts("[FlameMaps] stage: biomes");
            var biomes = SampleBiomes(size, out int landSamples, out int totalSamples);
            File.WriteAllText(Path.Combine(outDir, "biomes.json"), JsonConvert.SerializeObject(BiomeGrid(size, 256)));

            Puts("[FlameMaps] stage: prefabs");
            var prefabs = CountPrefabs(out int prefabTotal);
            var heat = new HeatGrids(size, 96);
            var entities = CountEntities(heat, out int entityTotal);
            File.WriteAllText(Path.Combine(outDir, "heat.json"), JsonConvert.SerializeObject(heat.ToJson()));

            Puts("[FlameMaps] stage: paths");
            var path = TerrainMeta.Path;
            var paths = new Dictionary<string, object>
            {
                ["roads"] = ExportPaths(path.Roads, 3),
                ["rails"] = ExportPaths(path.Rails, 3),
                ["rivers"] = ExportPaths(path.Rivers, 3),
                ["powerlines"] = ExportPaths(path.Powerlines, 1),
                // The cargo ship's ocean loop (computed by the server at start, cached as *_oceanpatrol_*.dat).
                ["cargo"] = ExportLoop(path.OceanPatrolFar),
            };
            try { paths["cargoHarbors"] = ExportHarborPaths(path.OceanPatrolFar); }
            catch (Exception e) { PrintWarning("[FlameMaps] harbour paths: " + e.Message); }
            File.WriteAllText(Path.Combine(outDir, "paths.json"), JsonConvert.SerializeObject(paths));
            var world = new Dictionary<string, object>
            {
                ["rivers"] = path.Rivers?.Count ?? 0,
                ["lakes"] = path.LakeObjs?.Count ?? 0,
                ["caves"] = monuments.Count(m => ((string)m["prefab"] ?? "").IndexOf("/cave", StringComparison.OrdinalIgnoreCase) >= 0),
                ["roadsKm"] = LengthKm(path.Roads),
                ["railsKm"] = LengthKm(path.Rails),
                ["riversKm"] = LengthKm(path.Rivers),
                ["powerlinesKm"] = LengthKm(path.Powerlines),
            };

            var meta = new Dictionary<string, object>
            {
                ["seed"] = World.Seed,
                ["size"] = size,
                ["levelName"] = World.Name,
                ["protocol"] = SafeProtocol(),
                ["generatedAt"] = DateTime.UtcNow.ToString("o"),
                ["image"] = new Dictionary<string, object>
                {
                    ["file"] = "map.jpg",
                    ["width"] = imageWidth,
                    ["height"] = imageHeight,
                    ["scale"] = scale,
                    ["mapRes"] = mapRes,
                    ["margin"] = margin,
                    ["background"] = "#" + ColorUtility.ToHtmlStringRGB(background),
                },
                ["monuments"] = monuments,
                ["biomes"] = new Dictionary<string, object>
                {
                    ["landShare"] = totalSamples > 0 ? Math.Round((double)landSamples / totalSamples, 4) : 0,
                    ["shares"] = biomes,
                },
                ["prefabs"] = new Dictionary<string, object>
                {
                    ["total"] = prefabTotal,
                    ["groups"] = prefabs,
                },
                ["entities"] = new Dictionary<string, object>
                {
                    ["total"] = entityTotal,
                    ["types"] = entities,
                    ["byBiome"] = VegetationByBiome(),
                },
                ["world"] = world,
            };

            File.WriteAllText(Path.Combine(outDir, "map.json"), JsonConvert.SerializeObject(meta, Formatting.Indented));
        }

        // Trees and bushes by the biome they stand in: the server spawns them per biome, so this is what the
        // generator's sliders act on. {"trees": {"Jungle": 9517, ...}, "bushes": {...}}
        private static Dictionary<string, Dictionary<string, int>> VegetationByBiome()
        {
            var trees = new Dictionary<string, int>();
            var bushes = new Dictionary<string, int>();
            var groups = new Dictionary<string, int>(); // tree prefab folder, e.g. v3_temp_forest_pine
            foreach (var e in BaseNetworkable.serverEntities)
            {
                Dictionary<string, int> d = e is TreeEntity ? trees : e is BushEntity ? bushes : null;
                if (d == null) continue;
                var name = ((TerrainBiome.Enum)TerrainMeta.BiomeMap.GetBiomeMaxType(e.transform.position)).ToString();
                int c;
                d.TryGetValue(name, out c);
                d[name] = c + 1;
                if (d != trees) continue;
                var parts = (e.PrefabName ?? "").Split('/');
                var g = parts.Length >= 2 ? parts[parts.Length - 2] : "?";
                groups.TryGetValue(g, out c);
                groups[g] = c + 1;
            }
            return new Dictionary<string, Dictionary<string, int>> { ["trees"] = trees, ["bushes"] = bushes, ["treeGroups"] = groups };
        }

        // Dominant biome per cell, rows from north to south: a=arid t=temperate u=tundra c=arctic j=jungle .=water.
        private static Dictionary<string, object> BiomeGrid(int size, int n)
        {
            var rows = new List<string>(n);
            float half = size / 2f, step = size / (float)n;
            var sb = new System.Text.StringBuilder(n);
            for (int r = 0; r < n; r++)
            {
                sb.Length = 0;
                for (int c = 0; c < n; c++)
                {
                    var pos = new Vector3(-half + (c + 0.5f) * step, 0f, half - (r + 0.5f) * step);
                    if (TerrainMeta.HeightMap.GetHeight(pos) <= 0f) { sb.Append('.'); continue; }
                    int b = TerrainMeta.BiomeMap.GetBiomeMaxType(pos);
                    sb.Append(b == 1 ? 'a' : b == 2 ? 't' : b == 4 ? 'u' : b == 8 ? 'c' : b == 16 ? 'j' : '?');
                }
                rows.Add(sb.ToString());
            }
            return new Dictionary<string, object> { ["size"] = n, ["rows"] = rows };
        }

        // Share of land (above sea level) covered by each biome, sampled on a 200x200 grid.
        private Dictionary<string, double> SampleBiomes(int size, out int land, out int total)
        {
            const int steps = 200;
            var counts = new Dictionary<string, int>();
            land = 0;
            total = 0;
            float half = size / 2f;
            float step = size / (float)steps;

            for (int ix = 0; ix < steps; ix++)
            for (int iz = 0; iz < steps; iz++)
            {
                var pos = new Vector3(-half + (ix + 0.5f) * step, 0f, -half + (iz + 0.5f) * step);
                total++;
                if (TerrainMeta.HeightMap.GetHeight(pos) <= 0f) continue;
                land++;
                int type = TerrainMeta.BiomeMap.GetBiomeMaxType(pos);
                string name = ((TerrainBiome.Enum)type).ToString();
                int c;
                counts.TryGetValue(name, out c);
                counts[name] = c + 1;
            }

            int landCount = land;
            return counts
                .OrderByDescending(kv => kv.Value)
                .ToDictionary(kv => kv.Key, kv => landCount > 0 ? Math.Round((double)kv.Value / landCount, 4) : 0);
        }

        // Prefab counts grouped by path, e.g. "autospawn/resource/v3_temp_forest". Trees, bushes and rocks
        // are what weighs on client FPS, so this is the number to watch when making a lighter map.
        private Dictionary<string, int> CountPrefabs(out int total)
        {
            total = 0;
            var counts = new Dictionary<string, int>();
            var list = World.Serialization?.world?.prefabs;
            if (list == null) return counts;

            foreach (var pd in list)
            {
                total++;
                string path = StringPool.Get(pd.id) ?? "";
                string group = GroupOf(path, pd.category);
                int c;
                counts.TryGetValue(group, out c);
                counts[group] = c + 1;
            }

            return counts.OrderByDescending(kv => kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        /* ======================================================================
           Map lightening — what MagicRust-style maps do by hand in RustEdit:
           thin decorative rocks, shrink forests, repaint jungle/forest biomes,
           fill river beds, drop power lines. Trees are not in the .map: the server
           grows them from biome/splat/topology, so those maps are what we edit.
           ====================================================================== */
        // =====================================================================================================
        // Generator settings applied while the world is generated (FLAMEMAPS_GEN). Each acts in the gap between
        // two generation steps, so everything after it (biomes, splat, roads, trees…) follows the change.
        // =====================================================================================================
        public class GenSettings
        {
            public bool ringRoad;                          // ring road on maps under 4000
            public string lakes = "auto", oases = "auto", canyons = "auto", mountains = "auto"; // auto | on | off
            public bool roadPoles = true, largePowerlines = true, carWrecks = true;
            public int riverCount = -1;                    // -1 = the game's 2–3
            public int riverWidthPct = 100;
            public int biomeAngle = -1, tierAngle = -1;    // degrees, -1 = from the seed
            public int mountainsPct = 100, hillsPct = 100, landSizePct = 100;
            public bool removeSmallIslands, shallowShore;
            public bool relaxMonuments;
            public List<MonumentRule> monuments = new List<MonumentRule>();
        }

        public class MonumentRule
        {
            public string key, name;
            public string[] prefabs = new string[0];       // prefab path fragments
            public bool prefer;
            public int count;                              // 0 = one of each prefab, like the game
            public string[] biomes = new string[0];        // arid temperate tundra arctic jungle; empty = any
            public int[] tiers = new int[0];               // 0 1 2; empty = the monument's own
            public List<DistanceRule> distances = new List<DistanceRule>();
            public bool center;
            public int flatten;                            // metres of smoothed ground around it
            public bool managed;                           // placed by this run (another monument keeps a distance to it)
        }

        public class DistanceRule { public string other; public string[] prefabs = new string[0]; public int min; }

        private class GenTweaks
        {
            private const int MAINLAND = 536870912, OCEAN = 128, OCEANSIDE = 256, MONUMENT = 1024, ROAD = 2048, RIVER = 16384,
                LAKE = 65536, OFFSHORE = 262144, RAIL = 524288, BUILDING = 2097152;
            private static readonly int[] TierBits = { 67108864, 134217728, 268435456 };

            private readonly FlameMapsExporter _p;
            private readonly GenSettings _g;
            private readonly Dictionary<string, object> _report = new Dictionary<string, object>();
            private readonly List<object> _monReport = new List<object>();
            private bool _prepared;

            public GenTweaks(FlameMapsExporter p, GenSettings g) { _p = p; _g = g ?? new GenSettings(); }

            public void OnStep(string step)
            {
                try
                {
                    switch (step)
                    {
                        case "before:Height Map": Prepare(); break;
                        case "Height Map": if (_prepared) EditHeights(); break;
                        case "River Layout": if (_prepared) Rivers(); break;
                        // Before the game's main monuments, while there is room. Monuments a distance rule refers to are placed
                        // by this run too (first), so every rule sees the monument it keeps away from.
                        case "Arctic Bases": if (_prepared) PlaceMonuments(); break;
                        case "Splat Map": if (Cfg("FLAMEMAPS_AXISDEBUG") == "1") LogAxes(); break;
                    }
                }
                catch (Exception e) { _p.PrintError("[FlameMaps] generator setting failed at " + step + ": " + e); _report["error:" + step] = e.Message; }
            }

            private static ProceduralComponent[] Steps()
            {
                var setup = UnityEngine.Object.FindObjectOfType<WorldSetup>();
                return setup != null ? setup.GetComponentsInChildren<ProceduralComponent>(true) : new ProceduralComponent[0];
            }

            private static void Skip(ProceduralComponent c) { c.Mode = ProceduralComponent.Realm.Client; }

            // Steps on/off, size gates, biome and tier directions, and the monuments this run places itself.
            private void Prepare()
            {
                if (World.Cached) return;   // a map loaded from a file: nothing is generated
                _prepared = true;
                var changed = new List<string>();
                foreach (var c in Steps())
                {
                    var pm = c as PlaceMonuments;
                    string mode = null;
                    switch (c.Description)
                    {
                        case "Lakes": mode = _g.lakes; break;
                        case "Oasis": mode = _g.oases; break;
                        case "Canyons": mode = _g.canyons; break;
                        case "Mountains": mode = _g.mountains; break;
                        case "Telephone Poles": if (!_g.roadPoles) { Skip(c); changed.Add("-road poles"); } break;
                        case "Power Line Layout": if (!_g.largePowerlines) { Skip(c); changed.Add("-large powerlines"); } break;
                        case "Roadside Wrecks": if (!_g.carWrecks) { Skip(c); changed.Add("-car wrecks"); } break;
                    }
                    if (pm != null && mode == "on") { pm.MinWorldSize = 0; changed.Add("+" + c.Description); }
                    if (pm != null && mode == "off") { Skip(c); changed.Add("-" + c.Description); }
                    if (c is GenerateRoadRing && _g.ringRoad) { ((GenerateRoadRing)c).MinWorldSize = 0; changed.Add("+ring road"); }
                }
                // "+Mountains" etc. also need the monuments' own size gate lifted (each prefab has one too).
                foreach (var name in new[] { "Lakes", "Oasis", "Canyons", "Mountains" })
                {
                    var mode = name == "Lakes" ? _g.lakes : name == "Oasis" ? _g.oases : name == "Canyons" ? _g.canyons : _g.mountains;
                    if (mode != "on") continue;
                    foreach (var pm in Steps().OfType<PlaceMonuments>().Where(s => s.Description == name))
                        foreach (var p in LoadGroup(pm)) if (p.Component != null) p.Component.MinWorldSize = 0;
                }
                _report["steps"] = changed;

                // Where biomes and tiers lie: the generator reads these two angles (degrees) from TerrainMeta.
                var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                if (_g.tierAngle >= 0)
                {
                    typeof(TerrainMeta).GetProperty("LootAxisAngle", flags).SetValue(null, (float)_g.tierAngle, null);
                    _report["tierAngle"] = _g.tierAngle;
                }
                if (_g.biomeAngle >= 0)
                {
                    typeof(TerrainMeta).GetProperty("BiomeAxisAngle", flags).SetValue(null, (float)_g.biomeAngle, null);
                    _report["biomeAngle"] = _g.biomeAngle;
                }

                // Monuments this run places itself are kept away from the game's own placement (world config blacklist:
                // it applies when a step loads its folder; this class loads prefabs by id, which ignores it).
                foreach (var r in _g.monuments.Where(Managed))
                    foreach (var f in r.prefabs) if (!World.Config.PrefabBlacklist.Contains(f)) World.Config.PrefabBlacklist.Add(f);
                _p.Puts("[FlameMaps] generator settings: " + string.Join(", ", changed) + "; managed monuments " + _g.monuments.Count(Managed));
            }

            // Research: compass direction (0 = north/+z, 90 = east/+x) of the centre of mass of each biome and tier.
            private void LogAxes()
            {
                var sums = new Dictionary<string, Vector3>();
                Action<string, float, float> add = (k, x, z) => { Vector3 v; sums.TryGetValue(k, out v); sums[k] = v + new Vector3(x, 1f, z); };
                for (int z = 0; z < 128; z++) for (int x = 0; x < 128; x++)
                {
                    float nx = (x + 0.5f) / 128f, nz = (z + 0.5f) / 128f, cx = nx - 0.5f, cz = nz - 0.5f;
                    if (TerrainMeta.HeightMap.GetHeight(nx, nz) <= 0f) continue;
                    int b = TerrainMeta.BiomeMap.GetBiomeMaxType(nx, nz);
                    add("biome" + b, cx, cz);
                    int t = TerrainMeta.TopologyMap.GetTopology(nx, nz);
                    for (int i = 0; i < 3; i++) if ((t & TierBits[i]) != 0) add("tier" + i, cx, cz);
                }
                var parts = sums.OrderBy(kv => kv.Key).Select(kv =>
                {
                    float ax = kv.Value.x / kv.Value.y, az = kv.Value.z / kv.Value.y;
                    float deg = (Mathf.Atan2(ax, az) * Mathf.Rad2Deg + 360f) % 360f;
                    return kv.Key + "@" + Mathf.RoundToInt(deg) + "(" + Mathf.RoundToInt(Mathf.Sqrt(ax * ax + az * az) * 100) + ")";
                });
                _p.Puts("[FlameMaps] axes loot=" + TerrainMeta.LootAxisAngle + " biome=" + TerrainMeta.BiomeAxisAngle + ": " + string.Join(" ", parts.ToArray()));
            }

            private static bool Managed(MonumentRule r) =>
                r.managed || r.prefer || r.count > 0 || r.biomes.Length > 0 || r.tiers.Length > 0 || r.distances.Count > 0 || r.center || r.flatten > 0;

            // ---------------------------------------------------------------- relief
            // Right after the height map: biomes, tiers, splat and topology are computed from it next, so they follow.
            private void EditHeights()
            {
                bool land = _g.landSizePct < 100, relief = _g.mountainsPct != 100 || _g.hillsPct != 100;
                if (!land && !relief && !_g.removeSmallIslands && !_g.shallowShore) return;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var hm = TerrainMeta.HeightMap;
                int res = hm.res;
                var h = new float[res * res];
                for (int z = 0; z < res; z++) for (int x = 0; x < res; x++) h[z * res + x] = hm.GetHeight(x, z);
                float mPerPx = TerrainMeta.Size.x / (res - 1);
                var info = new Dictionary<string, object>();

                if (land)
                {
                    // Shrink the island toward the middle: each pixel samples the original further out; beyond it, open sea.
                    float s = Mathf.Clamp(_g.landSizePct, 40, 100) / 100f, c = (res - 1) / 2f;
                    float sea = 0f; int n = 0;
                    for (int i = 0; i < res; i++) { sea += h[i] + h[(res - 1) * res + i] + h[i * res] + h[i * res + res - 1]; n += 4; }
                    sea = Mathf.Min(sea / n, -20f);
                    var src = (float[])h.Clone();
                    for (int z = 0; z < res; z++) for (int x = 0; x < res; x++)
                    {
                        float sx = c + (x - c) / s, sz = c + (z - c) / s;
                        h[z * res + x] = sx < 0 || sz < 0 || sx > res - 1 || sz > res - 1 ? sea : Sample(src, res, sx, sz);
                    }
                    info["landSize"] = _g.landSizePct;
                }

                // Coarse grid (~8 m) for the smooth base, island areas and the distance to the shore.
                int step = Mathf.Max(1, Mathf.RoundToInt(8f / mPerPx));
                int cr = (res - 1) / step + 1;
                var coarse = new float[cr * cr];
                for (int z = 0; z < cr; z++) for (int x = 0; x < cr; x++) coarse[z * cr + x] = h[Mathf.Min(res - 1, z * step) * res + Mathf.Min(res - 1, x * step)];

                if (relief)
                {
                    // Height = smooth base (the big shapes: mountains) + detail (the hills on it). Mountains scale the base
                    // above 40 m, hills scale the detail; the coast stays where it is (land never sinks under the sea).
                    var baseMap = Blur(coarse, cr, Mathf.Max(2, Mathf.RoundToInt(160f / (step * mPerPx))));
                    float mf = Mathf.Clamp(_g.mountainsPct, 0, 250) / 100f, hf = Mathf.Clamp(_g.hillsPct, 0, 250) / 100f;
                    const float M0 = 40f;
                    for (int z = 0; z < res; z++) for (int x = 0; x < res; x++)
                    {
                        int i = z * res + x;
                        float v = h[i];
                        if (v <= 0f) continue;
                        float b = Sample(baseMap, cr, (float)x / step, (float)z / step);
                        float bm = b > M0 ? M0 + (b - M0) * mf : b;
                        float nv = bm + (v - b) * hf;
                        // Fade in over the first metres above the sea so beaches keep their shape.
                        float t = Mathf.Clamp01(v / 6f);
                        nv = Mathf.Lerp(v, nv, t);
                        h[i] = Mathf.Max(nv, Mathf.Min(v, 1.5f));
                    }
                    info["mountains"] = _g.mountainsPct; info["hills"] = _g.hillsPct;
                    for (int z = 0; z < cr; z++) for (int x = 0; x < cr; x++) coarse[z * cr + x] = h[Mathf.Min(res - 1, z * step) * res + Mathf.Min(res - 1, x * step)];
                }

                if (_g.removeSmallIslands)
                {
                    // Land pieces under 8% of the main island sink: no scattered islets around the map.
                    var label = new int[cr * cr];
                    var areas = new List<int> { 0 };
                    var q = new Queue<int>();
                    for (int i = 0; i < label.Length; i++)
                    {
                        if (label[i] != 0 || coarse[i] <= 0f) continue;
                        int id = areas.Count, area = 0;
                        label[i] = id; q.Enqueue(i);
                        while (q.Count > 0)
                        {
                            int k = q.Dequeue(); area++;
                            int x = k % cr, z = k / cr;
                            for (int d = 0; d < 4; d++)
                            {
                                int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                                if (nx < 0 || nz < 0 || nx >= cr || nz >= cr) continue;
                                int nk = nz * cr + nx;
                                if (label[nk] != 0 || coarse[nk] <= 0f) continue;
                                label[nk] = id; q.Enqueue(nk);
                            }
                        }
                        areas.Add(area);
                    }
                    int max = areas.Max();
                    var sink = areas.Select(a => a > 0 && a < max * 0.08f).ToArray();
                    int removed = sink.Count(b => b);
                    if (removed > 0)
                    {
                        // A fine land pixel stays only when a kept island lies in its coarse neighbourhood: the edges of a
                        // sunk islet (between coarse cells) go too, no thin rings of beach are left in the sea.
                        for (int z = 0; z < res; z++) for (int x = 0; x < res; x++)
                        {
                            int i = z * res + x;
                            if (h[i] <= 0f) continue;
                            int cx = x / step, cz = z / step;
                            bool keep = false;
                            for (int dz = -1; dz <= 2 && !keep; dz++) for (int dx = -1; dx <= 2 && !keep; dx++)
                            {
                                int qx = cx + dx, qz = cz + dz;
                                if (qx < 0 || qz < 0 || qx >= cr || qz >= cr) continue;
                                int l = label[qz * cr + qx];
                                if (l > 0 && !sink[l]) keep = true;
                            }
                            if (!keep) h[i] = -25f;   // open-sea depth: no shallow ring where the islet was
                        }
                        for (int i = 0; i < coarse.Length; i++) if (label[i] > 0 && sink[label[i]]) coarse[i] = -25f;
                    }
                    info["islandsRemoved"] = removed;
                }

                if (_g.shallowShore)
                {
                    // A shallow shelf around the island: the sea floor rises to 1.5–12 m deep within ~250 m of the shore.
                    var dist = ShoreDistance(coarse, cr, step * mPerPx);
                    const float D = 250f;
                    for (int z = 0; z < res; z++) for (int x = 0; x < res; x++)
                    {
                        int i = z * res + x;
                        if (h[i] >= 0f) continue;
                        float d = Sample(dist, cr, (float)x / step, (float)z / step);
                        if (d >= D) continue;
                        float target = -1.5f - 10.5f * (d / D);
                        float w = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(D * 0.6f, D, d));
                        h[i] = Mathf.Lerp(h[i], Mathf.Max(h[i], target), w);
                    }
                    info["shallowShore"] = true;
                }

                for (int z = 0; z < res; z++) for (int x = 0; x < res; x++) SetWorldHeight(hm, x, z, h[z * res + x]);
                info["ms"] = sw.ElapsedMilliseconds;
                _report["relief"] = info;
                _p.Puts("[FlameMaps] relief edited in " + sw.ElapsedMilliseconds + " ms");
            }

            // TerrainHeightMap.SetHeight(x, z, h) takes the 0..1 fraction of the terrain height range, not metres.
            private static void SetWorldHeight(TerrainHeightMap hm, int x, int z, float metres) =>
                hm.SetHeight(x, z, Mathf.Clamp01((metres - TerrainMeta.Position.y) / TerrainMeta.Size.y));

            private static float Sample(float[] a, int res, float x, float z)
            {
                x = Mathf.Clamp(x, 0, res - 1); z = Mathf.Clamp(z, 0, res - 1);
                int x0 = (int)x, z0 = (int)z, x1 = Mathf.Min(res - 1, x0 + 1), z1 = Mathf.Min(res - 1, z0 + 1);
                float fx = x - x0, fz = z - z0;
                return Mathf.Lerp(Mathf.Lerp(a[z0 * res + x0], a[z0 * res + x1], fx), Mathf.Lerp(a[z1 * res + x0], a[z1 * res + x1], fx), fz);
            }

            // Separable box blur, three passes ≈ gaussian.
            private static float[] Blur(float[] src, int res, int r)
            {
                var a = (float[])src.Clone();
                var b = new float[a.Length];
                for (int pass = 0; pass < 3; pass++)
                {
                    for (int z = 0; z < res; z++)
                    {
                        float sum = 0; int n = 0;
                        for (int x = -r; x <= r; x++) if (x >= 0 && x < res) { sum += a[z * res + x]; n++; }
                        for (int x = 0; x < res; x++)
                        {
                            b[z * res + x] = sum / n;
                            int o = x - r, i = x + r + 1;
                            if (o >= 0) { sum -= a[z * res + o]; n--; }
                            if (i < res) { sum += a[z * res + i]; n++; }
                        }
                    }
                    for (int x = 0; x < res; x++)
                    {
                        float sum = 0; int n = 0;
                        for (int z = -r; z <= r; z++) if (z >= 0 && z < res) { sum += b[z * res + x]; n++; }
                        for (int z = 0; z < res; z++)
                        {
                            a[z * res + x] = sum / n;
                            int o = z - r, i = z + r + 1;
                            if (o >= 0) { sum -= b[o * res + x]; n--; }
                            if (i < res) { sum += b[i * res + x]; n++; }
                        }
                    }
                }
                return a;
            }

            // Metres from every pixel to the nearest land (chamfer distance).
            private static float[] ShoreDistance(float[] h, int res, float cell)
            {
                var d = new float[res * res];
                for (int i = 0; i < d.Length; i++) d[i] = h[i] > 0f ? 0f : 1e9f;
                const float dg = 1.41421f;
                for (int z = 0; z < res; z++) for (int x = 0; x < res; x++)
                {
                    int i = z * res + x; float v = d[i];
                    if (x > 0) v = Mathf.Min(v, d[i - 1] + 1);
                    if (z > 0) { v = Mathf.Min(v, d[i - res] + 1); if (x > 0) v = Mathf.Min(v, d[i - res - 1] + dg); if (x < res - 1) v = Mathf.Min(v, d[i - res + 1] + dg); }
                    d[i] = v;
                }
                for (int z = res - 1; z >= 0; z--) for (int x = res - 1; x >= 0; x--)
                {
                    int i = z * res + x; float v = d[i];
                    if (x < res - 1) v = Mathf.Min(v, d[i + 1] + 1);
                    if (z < res - 1) { v = Mathf.Min(v, d[i + res] + 1); if (x < res - 1) v = Mathf.Min(v, d[i + res + 1] + dg); if (x > 0) v = Mathf.Min(v, d[i + res - 1] + dg); }
                    d[i] = v;
                }
                for (int i = 0; i < d.Length; i++) d[i] *= cell;
                return d;
            }

            // ---------------------------------------------------------------- rivers
            // The game picks 2 (maps up to 4000) or 3 of the river candidates it traces from the hills and makes them 8 m
            // wide. With a count of its own the layout is traced again (the same algorithm) and that many are kept.
            private void Rivers()
            {
                if (_g.riverCount < 0 && _g.riverWidthPct == 100) return;
                if (!World.Config.Rivers) return;
                var rivers = TerrainMeta.Path.Rivers;
                int before = rivers.Count;
                if (_g.riverCount >= 0)
                {
                    rivers.Clear();
                    if (_g.riverCount > 0) rivers.AddRange(TraceRivers(_g.riverCount));
                }
                float w = Mathf.Clamp(_g.riverWidthPct, 50, 300) / 100f;
                foreach (var r in rivers) { r.Width = 8f * w; r.InnerFade = 16f * w; }
                _report["rivers"] = new Dictionary<string, object> { ["game"] = before, ["now"] = rivers.Count, ["widthPct"] = _g.riverWidthPct };
            }

            private static readonly Quaternion Rot90 = Quaternion.Euler(0f, 90f, 0f);

            // GenerateRiverLayout.Process of the game with the number of rivers as a parameter.
            private static List<PathList> TraceRivers(int count)
            {
                var list = new List<PathList>();
                var heightMap = TerrainMeta.HeightMap;
                var topologyMap = TerrainMeta.TopologyMap;
                var biomeMap = TerrainMeta.BiomeMap;
                var pts = new List<Vector3>();
                var corners = new[] { new Vector3(-1f, 0f, -1f), new Vector3(-1f, 0f, 1f), new Vector3(1f, 0f, -1f), new Vector3(1f, 0f, 1f) };
                for (float zz = TerrainMeta.Center.z + 250f; zz < TerrainMeta.Max.z - 750f; zz += 5f)
                for (float xx = TerrainMeta.Center.x + 250f; xx < TerrainMeta.Max.x - 750f; xx += 5f)
                foreach (var corner in corners)
                {
                    var p = new Vector3(corner.x * xx, 0f, corner.z * zz);
                    float startH = p.y = heightMap.GetHeight(p);
                    if (p.y <= 15f) continue;
                    var normal = heightMap.GetNormal(p);
                    if (normal.y <= 0.01f || normal.y >= 0.99f) continue;
                    bool near = false;
                    foreach (var item in list)
                    {
                        foreach (var q in item.Path.Points) if ((p - q).SqrMagnitude2D() < 270400f) { near = true; break; }
                        if (near) break;
                    }
                    if (near) continue;
                    var dir = normal.XZ2D().normalized;
                    float angle = Vector3.Angle(Vector3.up, normal);
                    pts.Add(p);
                    int wet = 0;
                    for (int k = 0; k < 5000; k++)
                    {
                        int len = k * 4;
                        var v4 = dir.Rotate(Mathf.Sin(len * (Mathf.PI / 180f) * 0.5f) * Mathf.InverseLerp(30f, 10f, angle) * 60f);
                        p.x += v4.x * 4f; p.z += v4.y * 4f;
                        bool loop = false;
                        for (int l = 0; l < pts.Count - 10; l++)
                        {
                            var cp = new Line(pts[l], pts[l + 1]).ClosestPoint(p);
                            if ((p - cp).SqrMagnitude2D() < 16900f) { loop = true; break; }
                        }
                        if (loop) break;
                        float height = heightMap.GetHeight(p);
                        if (height > startH + 32f) break;
                        float hmin = Mathf.Min(height, startH);
                        float t = Mathf.Lerp(0.15f, 0.95f, Mathf.InverseLerp(10f, 0f, hmin));
                        p.y = Mathf.Lerp(p.y, hmin, t);
                        float radius = PathList.GetRadius(len, 0f, 4f, 0.75f, true);
                        float radius2 = PathList.GetRadius(len, len, 4f, 0.75f, true);
                        int maxWet = Mathf.RoundToInt(radius2 / 4f);
                        var fwd = new Vector3(v4.x, 0f, v4.y);
                        var a1 = fwd * (radius * 1.5f); var a2 = fwd * (radius2 + 1f + 64f);
                        var side = Rot90 * fwd;
                        var b1 = side * (radius * 1.5f); var b2 = side * (radius2 + 1f + 64f);
                        bool blocked = topologyMap.HasTopology(p, radius + 1f + 64f, 3742724);
                        int all = topologyMap.GetTopology(p) & topologyMap.GetTopology(p - a1) & topologyMap.GetTopology(p + a1) & topologyMap.GetTopology(p + a2)
                            & topologyMap.GetTopology(p - b1) & topologyMap.GetTopology(p - b2) & topologyMap.GetTopology(p + b1) & topologyMap.GetTopology(p + b2);
                        int topo = topologyMap.GetTopology(p);
                        if (blocked) break;
                        if ((all & 128) != 0)
                        {
                            pts.Add(p);
                            if (pts.Count >= 62)
                            {
                                var pl = new PathList("River " + list.Count, pts.ToArray());
                                pl.Spline = true; pl.Width = 8f; pl.InnerPadding = 1f; pl.OuterPadding = 1f; pl.InnerFade = 16f; pl.OuterFade = 64f;
                                pl.RandomScale = 0.75f; pl.MeshOffset = -0.5f; pl.TerrainOffset = -1.5f; pl.Topology = 16384; pl.Splat = 128;
                                pl.Start = true; pl.End = true;
                                list.Add(pl);
                            }
                            break;
                        }
                        if ((topo & 128) != 0 || p.y < 0f) { if (wet++ >= maxWet) break; }
                        else if (wet > 0) break;
                        if (k % 4 == 0) pts.Add(p);
                        normal = heightMap.GetNormal(p);
                        angle = Vector3.Angle(Vector3.up, normal);
                        dir = Vector2.Lerp(dir, normal.XZ2D().normalized, 0.025f).normalized;
                        startH = hmin;
                    }
                    pts.Clear();
                }
                list.Sort((a, b) => b.Path.Points.Length.CompareTo(a.Path.Points.Length));
                int cells = (int)(World.Size / 16);
                var used = new bool[cells, cells];
                int kept = 0;
                for (int m = 0; m < list.Count; m++)
                {
                    var pl = list[m];
                    bool jungle = biomeMap.GetBiomeMaxType(pl.Path.GetEndPoint()) == 16;
                    if (kept >= count && !jungle) { list.RemoveAt(m--); continue; }
                    bool clash = false;
                    for (int n = 0; n < m && !clash; n++)
                        foreach (var a in pl.Path.Points)
                        {
                            foreach (var b in list[n].Path.Points) if ((a - b).sqrMagnitude < 270400f) { clash = true; break; }
                            if (clash) break;
                        }
                    if (!clash)
                        foreach (var a in pl.Path.Points)
                        {
                            int cx = Mathf.Clamp((int)(TerrainMeta.NormalizeX(a.x) * cells), 0, cells - 1), cz = Mathf.Clamp((int)(TerrainMeta.NormalizeZ(a.z) * cells), 0, cells - 1);
                            if (used[cz, cx]) { clash = true; break; }
                        }
                    if (clash) { list.RemoveAt(m--); continue; }
                    int px = -1, pz = -1;
                    foreach (var a in pl.Path.Points)
                    {
                        int cx = Mathf.Clamp((int)(TerrainMeta.NormalizeX(a.x) * cells), 0, cells - 1), cz = Mathf.Clamp((int)(TerrainMeta.NormalizeZ(a.z) * cells), 0, cells - 1);
                        if (px != -1) used[cz, px] = true;
                        if (pz != -1) used[pz, cx] = true;
                        used[cz, cx] = true;
                        px = cx; pz = cz;
                    }
                    if (!jungle) kept++;
                }
                for (int i = 0; i < list.Count; i++) list[i].Name = "River " + (TerrainMeta.Path.Rivers.Count + i);
                foreach (var pl in list)
                {
                    pl.Path.Smoothen(4, new Vector3(1f, 0f, 1f));
                    pl.Path.Smoothen(8, new Vector3(0f, 1f, 0f));
                    pl.Path.Resample(7.5f);
                    pl.Path.RecalculateTangents();
                }
                return list;
            }

            // ---------------------------------------------------------------- monuments
            private static IEnumerable<Prefab<MonumentInfo>> LoadGroup(PlaceMonuments pm)
            {
                if (string.IsNullOrWhiteSpace(pm.ResourceFolder)) yield break;
                foreach (var f in pm.ResourceFolder.Split(','))
                    foreach (var p in Prefab.Load<MonumentInfo>("assets/bundled/prefabs/autospawn/" + f + "/", null, null, false, false))
                        yield return p;
            }

            private static bool Matches(string path, string[] fragments)
            {
                path = (path ?? "").ToLowerInvariant();
                foreach (var f in fragments)
                {
                    if (string.IsNullOrEmpty(f)) continue;
                    if (path.Contains(f)) return true;
                    // A spawned monument is named after its prefab file only: compare the last part too.
                    var last = f.TrimEnd('/');
                    last = last.Substring(last.LastIndexOf('/') + 1);
                    if (last.Length >= 5 && !f.EndsWith("/") && path.Contains(last)) return true;
                }
                return false;
            }

            private static readonly string[] CoastalGroups = { "Harbors", "Fishing Villages", "Lighthouses", "Underwater Labs" };

            private void PlaceMonuments()
            {
                var groups = Steps().OfType<PlaceMonuments>().Where(s => s.GetType() == typeof(PlaceMonuments)).ToList();
                foreach (var rule in _g.monuments.Where(Managed).OrderBy(r => r.distances.Count > 0 ? 1 : 0).ThenBy(r => r.center ? 0 : 1))
                {
                    var cands = new List<KeyValuePair<Prefab<MonumentInfo>, PlaceMonuments>>();
                    foreach (var grp in groups)
                        foreach (var p in LoadGroup(grp))
                            if (p.Component != null && Matches(p.Name, rule.prefabs) && cands.All(c => c.Key.ID != p.ID))
                                cands.Add(new KeyValuePair<Prefab<MonumentInfo>, PlaceMonuments>(p, grp));
                    var entry = new Dictionary<string, object> { ["key"] = rule.key, ["name"] = rule.name };
                    _monReport.Add(entry);
                    if (cands.Count == 0) { entry["placed"] = 0; entry["note"] = "prefab not found"; continue; }
                    _why = new Dictionary<string, int>();
                    int want = rule.count > 0 ? Mathf.Clamp(rule.count, 1, 15) : cands.Count;
                    uint seed = World.Seed + (uint)rule.key.GetHashCode();
                    int placed = 0, relaxed = 0;
                    for (int n = 0; n < want; n++)
                    {
                        var c = cands[n % cands.Count];
                        bool coastal = CoastalGroups.Contains(c.Value.Description);
                        int rungs = _g.relaxMonuments || rule.prefer ? (coastal ? 4 : 5) : 4;
                        for (int rung = 0; rung < rungs; rung++)
                        {
                            if (!TryPlace(rule, c.Key, c.Value, rung, coastal, ref seed)) continue;
                            placed++;
                            if (rung >= 4) relaxed++;
                            break;
                        }
                    }
                    entry["want"] = want; entry["placed"] = placed; entry["relaxed"] = relaxed;
                    if (placed < want) entry["rejected"] = _why;
                    _p.Puts("[FlameMaps] monument " + rule.key + ": " + placed + "/" + want + (relaxed > 0 ? " (" + relaxed + " with relaxed rules)" : "")
                        + (placed < want ? " rejected " + string.Join(" ", _why.Select(kv => kv.Key + "=" + kv.Value).ToArray()) : ""));
                }
            }

            private Dictionary<string, int> _why = new Dictionary<string, int>();
            private void Why(string reason) { int n; _why.TryGetValue(reason, out n); _why[reason] = n + 1; }

            // Rungs: 0–2 the monument's own tier with 3/2/1 corners and full/¾/½ spacing; 3 neighbouring tiers too;
            // 4 (relaxed) any tier and biome, only solid mainland away from water, roads and other monuments.
            private bool TryPlace(MonumentRule rule, Prefab<MonumentInfo> prefab, PlaceMonuments grp, int rung, bool coastal, ref uint seed)
            {
                var comp = prefab.Component;
                int[] corners = { 3, 3, 1, 3, 3 };
                float[] spacing = { 1f, 0.75f, 0.5f, 0.5f, 0.4f };
                bool relaxed = rung >= 4;
                var filter = relaxed
                    ? new SpawnFilter { TopologyAll = (TerrainTopology.Enum)MAINLAND, TopologyNot = (TerrainTopology.Enum)(OCEAN | OCEANSIDE | MONUMENT | ROAD | RIVER | LAKE | OFFSHORE | RAIL | BUILDING) }
                    : grp.Filter;
                float sameMin = Mathf.Max(50f, grp.MinDistanceSameType * spacing[rung]);
                float diffMin = Mathf.Max(coastal ? 50f : 100f, grp.MinDistanceDifferentType * spacing[rung]);
                var pos0 = TerrainMeta.Position; var size = TerrainMeta.Size;
                int attempts = relaxed ? 12000 : 6000;
                for (int i = 0; i < attempts; i++)
                {
                    float x, z;
                    if (rule.center)
                    {
                        // Near the middle first, wider with every attempt.
                        float r = size.x * (0.03f + 0.47f * i / attempts);
                        float a = SeedRandom.Range(ref seed, 0f, Mathf.PI * 2f), d = Mathf.Sqrt(SeedRandom.Value(ref seed)) * r;
                        x = TerrainMeta.Center.x + Mathf.Cos(a) * d; z = TerrainMeta.Center.z + Mathf.Sin(a) * d;
                    }
                    else { x = SeedRandom.Range(ref seed, pos0.x, pos0.x + size.x); z = SeedRandom.Range(ref seed, pos0.z, pos0.z + size.z); }
                    float nx = TerrainMeta.NormalizeX(x), nz = TerrainMeta.NormalizeZ(z);
                    float factor = filter.GetFactor(nx, nz);
                    if (factor * factor < SeedRandom.Value(ref seed)) { Why("filter"); continue; }
                    var pos = new Vector3(x, TerrainMeta.HeightMap.GetHeight(nx, nz), z);
                    var rot = prefab.Object.transform.localRotation;
                    var scale = prefab.Object.transform.localScale;
                    prefab.ApplyDecorComponents(ref pos, ref rot, ref scale);
                    var obb = new OBB(pos, scale, rot, comp.Bounds);
                    if (!BiomeOk(rule, obb)) { Why("biome"); continue; }
                    if (rule.tiers.Length > 0) { if (!TierOk(rule.tiers, obb, relaxed ? 1 : corners[rung])) { Why("tier"); continue; } }
                    else if (!relaxed && !comp.CheckTierPlacement(pos, rot, scale, corners[rung], rung >= 3)) { Why("tier"); continue; }
                    if (!DistanceOk(rule, prefab, obb, sameMin, diffMin)) continue;
                    if (!relaxed && !prefab.ApplyTerrainFilters(pos, rot, scale)) { Why("terrainFilter"); continue; }
                    if (!prefab.ApplyTerrainAnchors(ref pos, rot, scale, filter)) { Why("anchors"); continue; }
                    if (!comp.CheckWaterPlacement(pos)) { Why("water"); continue; }
                    var dungeon = comp.DungeonEntrance;
                    if (dungeon != null)
                    {
                        var at = pos + rot * Vector3.Scale(scale, dungeon.transform.position);
                        var snapped = dungeon.SnapPosition(at);
                        pos += snapped - at;
                        if (!dungeon.IsValidSpawnPosition(snapped)) { Why("dungeon"); continue; }
                        bool close = false;
                        foreach (var e in TerrainMeta.Path.DungeonGridEntrances)
                            if (Mathf.Sqrt(e.SqrDistance(snapped)) < dungeon.MinDistance) { close = true; break; }
                        if (close) { Why("dungeon"); continue; }
                    }
                    if (!relaxed && !prefab.ApplyTerrainChecks(pos, rot, scale, filter)) { Why("terrainCheck"); continue; }
                    if (!prefab.ApplyWaterChecks(pos, rot, scale) || !prefab.ApplyEnvironmentVolumeChecks(pos, rot, scale)
                        || prefab.CheckEnvironmentVolumes(pos, rot, scale, EnvironmentType.Underground | EnvironmentType.TrainTunnels)) { Why("volumes"); continue; }
                    if (!BoatReachable(prefab, pos, rot, scale)) { Why("boat"); continue; }
                    World.AddPrefab("Monument", prefab, pos, rot, scale);
                    if (rule.flatten > 0) Flatten(new OBB(pos, scale, rot, comp.Bounds), pos.y, rule.flatten);
                    return true;
                }
                return false;
            }

            private static readonly Dictionary<string, int> BiomeFlag = new Dictionary<string, int>
            { ["arid"] = 1, ["temperate"] = 2, ["tundra"] = 4, ["arctic"] = 8, ["jungle"] = 16 };

            // The middle and the four corners stand in an allowed biome.
            private static bool BiomeOk(MonumentRule rule, OBB obb)
            {
                if (rule.biomes.Length == 0) return true;
                int mask = rule.biomes.Sum(b => BiomeFlag.ContainsKey(b) ? BiomeFlag[b] : 0);
                foreach (var p in new[] { obb.position, obb.GetPoint(-1f, 0f, -1f), obb.GetPoint(-1f, 0f, 1f), obb.GetPoint(1f, 0f, -1f), obb.GetPoint(1f, 0f, 1f) })
                    if ((TerrainMeta.BiomeMap.GetBiomeMaxType(p) & mask) == 0) return false;
                return true;
            }

            private static bool TierOk(int[] tiers, OBB obb, int minCorners)
            {
                int mask = tiers.Where(t => t >= 0 && t < 3).Sum(t => TierBits[t]);
                int n = 0;
                foreach (var p in new[] { obb.GetPoint(-1f, 0f, -1f), obb.GetPoint(-1f, 0f, 1f), obb.GetPoint(1f, 0f, -1f), obb.GetPoint(1f, 0f, 1f) })
                    if ((TerrainMeta.TopologyMap.GetTopology(p) & mask) != 0) n++;
                return n >= minCorners;
            }

            private bool DistanceOk(MonumentRule rule, Prefab<MonumentInfo> prefab, OBB obb, float sameMin, float diffMin)
            {
                foreach (var m in TerrainMeta.Path.Monuments)
                {
                    if (m == null) continue;
                    float d = m.Distance(obb);
                    var name = m.name ?? "";
                    bool same = Matches(name, rule.prefabs);
                    if (d < (same ? sameMin : diffMin)) { Why("near:" + ShortName(name)); return false; }
                    foreach (var dr in rule.distances)
                        if (dr.min > 0 && Matches(name, dr.prefabs) && d < dr.min) { Why("rule:" + dr.other); return false; }
                }
                return true;
            }

            private static string ShortName(string n)
            {
                n = n.Replace(".prefab", "");
                return n.Substring(n.LastIndexOf('/') + 1);
            }

            private PathFinder _boatFinder;
            private List<PathFinder.Point> _boatTargets;

            // Harbours and the like must be reachable by boat from the open sea (as in the game's own placement).
            private bool BoatReachable(Prefab<MonumentInfo> prefab, Vector3 pos, Quaternion rot, Vector3 scale)
            {
                foreach (var c in prefab.Object.GetComponentsInChildren<TerrainPathConnect>(true))
                {
                    if (c.Type != InfrastructureType.Boat) continue;
                    if (_boatFinder == null)
                    {
                        var cost = TerrainPath.CreateBoatCostmap(4f);
                        int len = cost.GetLength(0);
                        _boatFinder = new PathFinder(cost);
                        _boatTargets = new List<PathFinder.Point>
                        {
                            new PathFinder.Point(0, 0), new PathFinder.Point(0, len / 2), new PathFinder.Point(0, len - 1), new PathFinder.Point(len / 2, 0),
                            new PathFinder.Point(len / 2, len - 1), new PathFinder.Point(len - 1, 0), new PathFinder.Point(len - 1, len / 2), new PathFinder.Point(len - 1, len - 1),
                        };
                    }
                    var pt = PathFinder.GetPoint(pos + rot * Vector3.Scale(scale, c.transform.localPosition), _boatFinder.GetResolution(0));
                    if (_boatFinder.FindPathUndirected(new List<PathFinder.Point> { pt }, _boatTargets, 100000) == null) return false;
                }
                return true;
            }

            // Ease the ground around the monument toward its base over `radius` metres: no cliffs at the edge.
            private static void Flatten(OBB obb, float baseY, int radius)
            {
                var hm = TerrainMeta.HeightMap;
                int res = hm.res;
                float ext = Mathf.Max(obb.extents.x, obb.extents.z) + radius;
                int x0 = Mathf.Clamp((int)(TerrainMeta.NormalizeX(obb.position.x - ext) * (res - 1)), 0, res - 1);
                int x1 = Mathf.Clamp((int)(TerrainMeta.NormalizeX(obb.position.x + ext) * (res - 1)) + 1, 0, res - 1);
                int z0 = Mathf.Clamp((int)(TerrainMeta.NormalizeZ(obb.position.z - ext) * (res - 1)), 0, res - 1);
                int z1 = Mathf.Clamp((int)(TerrainMeta.NormalizeZ(obb.position.z + ext) * (res - 1)) + 1, 0, res - 1);
                for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++)
                {
                    var wp = new Vector3(TerrainMeta.Position.x + x * TerrainMeta.Size.x / (res - 1), 0f, TerrainMeta.Position.z + z * TerrainMeta.Size.z / (res - 1));
                    wp.y = obb.position.y;
                    float d = obb.Distance(wp);
                    if (d <= 0f || d >= radius) continue;
                    float h = hm.GetHeight(x, z);
                    if (h < 0f) continue;
                    float w = 1f - Mathf.SmoothStep(0f, 1f, d / radius);
                    SetWorldHeight(hm, x, z, Mathf.Lerp(h, baseY, w));
                }
            }

            public void WriteReport(string outDir)
            {
                if (!_prepared || string.IsNullOrEmpty(outDir)) return;
                try
                {
                    if (_monReport.Count > 0) _report["monuments"] = _monReport;
                    Directory.CreateDirectory(outDir);
                    File.WriteAllText(Path.Combine(outDir, "gen-report.json"), JsonConvert.SerializeObject(_report, Formatting.Indented));
                }
                catch (Exception e) { _p.PrintWarning("[FlameMaps] gen report: " + e.Message); }
            }
        }

        public class LightenSettings
        {
            public int smallCliffsPct;      // hill_cliffs_small removed, %
            public int rockFormationsPct;   // *rock_formations_small removed, %
            public int hillCliffsPct;       // cliff_hills removed, %
            public int forestCutPct;        // (legacy) forest topology area removed in every biome, %
            public int jungleMaxPct = 100;  // jungle share of land at most, %
            public bool jungleKeepMonuments = true; // keep a jungle patch around the Ziggurat and jungle ruins
            public int temperateMaxPct = 100; // (legacy) temperate share of land at most, %
            // Forest area kept per biome, % (100 = as generated). Trees grow on FOREST/FORESTSIDE topology.
            public int forestTemperatePct = 100;
            public int forestTundraPct = 100;
            public int forestArcticPct = 100;
            public int forestJunglePct = 100;
            public int forestAridPct = 100;
            public bool removeRivers;       // (legacy) rivers are switched off at generation now (world config)
            public bool removePowerlines;   // (legacy) same
            public bool removeRiverSounds;  // river ambience emitters only; the rivers stay
            public bool buildOnRoads;       // no ROAD topology: the game's "too close to road" building check passes
            public bool jungleBeachSpawns;  // jungle beaches count as temperate: players without a bag spawn there too
            public List<ClearRule> monumentClear = new List<ClearRule>(); // rocks and cliffs removed around monuments
            public int heightDiv = 1, splatDiv = 1; // stored resolution of heights / splat-biome-topology-alpha: 1, 2, 4
        }

        public class ClearRule { public string key; public string[] prefabs = new string[0]; public int radius; }

        private sealed class MapLightener
        {
            private const int FIELD = 1, FOREST = 32, FORESTSIDE = 64, RIVER = 16384, RIVERSIDE = 32768;
            // Deciduous temperate forest is marked ALT, not FOREST (procmap_v3_temp_forest_deciduous: TopologyAny=Alt).
            private const int ALT = 33554432;
            private const int WOODS = FOREST | FORESTSIDE | ALT;
            private const int ARID = 1, TEMPERATE = 2, TUNDRA = 4, ARCTIC = 8, JUNGLE = 16;
            private readonly FlameMapsExporter _p;
            private readonly LightenSettings _s;
            private string _outDir;
            private readonly Dictionary<string, object> _report = new Dictionary<string, object>();

            public MapLightener(FlameMapsExporter p, LightenSettings s) { _p = p; _s = s ?? new LightenSettings(); }

            private static Dictionary<string, byte[]> LiveMaps() => new Dictionary<string, byte[]>
            {
                ["height"] = TerrainMeta.HeightMap.ToByteArray(),
                ["splat"] = TerrainMeta.SplatMap.ToByteArray(),
                ["biome"] = TerrainMeta.BiomeMap.ToByteArray(),
                ["topology"] = TerrainMeta.TopologyMap.ToByteArray(),
                ["water"] = TerrainMeta.WaterMap.ToByteArray(),
            };

            private static int Res(byte[] data, int bytesPerPixel) => (int)Math.Round(Math.Sqrt(data.Length / (double)bytesPerPixel));

            private static float Hash01(float x, float z, uint salt)
            {
                unchecked
                {
                    uint h = (uint)(int)(x * 7.31f) * 73856093u ^ (uint)(int)(z * 7.31f) * 19349663u ^ salt * 83492791u;
                    h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15;
                    return (h & 0xFFFFFF) / (float)0x1000000;
                }
            }

            // Only what changes the picture (biomes, forests), on the live maps; the caller restores them afterwards.
            public void PreviewEdits(bool biomes)
            {
                if (biomes) RepaintBiomes();
                CutForests();
            }

            public void Run(string outPath, string outDir)
            {
                _outDir = outDir;
                // The running server drops terrain maps from World.Serialization after startup, but it saved the freshly
                // generated world to disk ("Saving World"). Edit a copy loaded from that file.
                var src = Path.Combine(World.MapFolderName, World.MapFileName);
                if (!File.Exists(src)) throw new Exception("Generated map file not found: " + src);
                var ser = new WorldSerialization();
                ser.Load(src);
                if (ser.world?.maps == null || ser.world.maps.Count == 0) throw new Exception("Generated map file has no terrain maps: " + src);
                _report["source"] = Path.GetFileName(src);
                _report["settings"] = _s;

                // Which serialized maps are copies of the live terrain maps: edits are written back into exactly those.
                var before = LiveMaps();
                var matches = new Dictionary<string, List<ProtoBuf.MapData>>();
                foreach (var md in ser.world.maps)
                    foreach (var kv in before)
                        if (md?.data != null && md.data.Length == kv.Value.Length && md.data.SequenceEqual(kv.Value))
                        {
                            List<ProtoBuf.MapData> l;
                            if (!matches.TryGetValue(kv.Key, out l)) matches[kv.Key] = l = new List<ProtoBuf.MapData>();
                            l.Add(md);
                        }
                _report["serializedMaps"] = ser.world.maps.Select(m => $"{m.name}:{m.data?.Length ?? 0}").ToList();
                _report["matched"] = matches.ToDictionary(kv => kv.Key, kv => kv.Value.Select(m => m.name).ToList());
                foreach (var need in new[] { "height", "splat", "biome", "topology" })
                    if (!matches.ContainsKey(need)) throw new Exception($"Serialized map for '{need}' not found; refusing to write a broken .map");

                // What the freshly generated world has: trees/bushes per biome (already spawned) and biome shares.
                int land0, total0;
                _report["before"] = new Dictionary<string, object>
                {
                    ["vegetation"] = VegetationByBiome(),
                    ["biomes"] = _p.SampleBiomes((int)World.Size, out land0, out total0),
                };

                _p.Puts("[FlameMaps] stage: mod-prefabs");
                ThinPrefabs(ser);
                RemovePaths(ser);
                if (_s.jungleMaxPct < 100 || _s.temperateMaxPct < 100) { _p.Puts("[FlameMaps] stage: mod-biomes"); RepaintBiomes(); }
                _p.Puts("[FlameMaps] stage: mod-forests");
                CutForests();
                RemoveStrayVines(ser);
                if (_s.monumentClear.Count > 0) ClearAroundMonuments(ser);
                if (_s.buildOnRoads) BuildOnRoads();
                if (_s.jungleBeachSpawns) JungleBeaches();
                var customPath = Cfg("FLAMEMAPS_CUSTOM");
                if (!string.IsNullOrEmpty(customPath) && File.Exists(customPath))
                {
                    _p.Puts("[FlameMaps] stage: mod-monuments");
                    InsertCustomMonuments(ser, customPath);
                }
                if (_s.removeRivers) { _p.Puts("[FlameMaps] stage: mod-rivers"); FillRivers(); }

                int land1, total1;
                _report["after"] = new Dictionary<string, object> { ["biomes"] = _p.SampleBiomes((int)World.Size, out land1, out total1) };

                var after = LiveMaps();
                foreach (var kv in matches) foreach (var md in kv.Value) md.data = after[kv.Key];
                if (_s.heightDiv > 1 || _s.splatDiv > 1) Downsample(ser);

                _p.Puts("[FlameMaps] stage: mod-save");
                ser.Save(outPath);
                _report["file"] = Path.GetFileName(outPath);
                _report["bytes"] = new FileInfo(outPath).Length;
                File.WriteAllText(Path.Combine(outDir, "lighten.json"), JsonConvert.SerializeObject(_report, Formatting.Indented));
            }

            // Decorative rocks are plain prefabs in the .map: remove a deterministic share of each group.
            private void ThinPrefabs(WorldSerialization ser)
            {
                var stats = new Dictionary<string, int[]>();
                Func<string, KeyValuePair<string, int>> rule = path =>
                {
                    if (path.Contains("hill_cliffs_small")) return new KeyValuePair<string, int>("smallCliffs", _s.smallCliffsPct);
                    if (path.Contains("rock_formations_small")) return new KeyValuePair<string, int>("rockFormations", _s.rockFormationsPct);
                    if (path.Contains("cliff_hills")) return new KeyValuePair<string, int>("hillCliffs", _s.hillCliffsPct);
                    if (path.Contains("riversound")) return new KeyValuePair<string, int>("riverSound", _s.removeRivers || _s.removeRiverSounds ? 100 : 0);
                    if (path.Contains("powerline")) return new KeyValuePair<string, int>("powerlinePoles", _s.removePowerlines ? 100 : 0);
                    return new KeyValuePair<string, int>(null, 0);
                };
                ser.world.prefabs.RemoveAll(pd =>
                {
                    var path = (StringPool.Get(pd.id) ?? "").ToLowerInvariant();
                    var r = rule(path);
                    if (r.Key == null) return false;
                    int[] st;
                    if (!stats.TryGetValue(r.Key, out st)) stats[r.Key] = st = new int[2];
                    st[0]++;
                    bool remove = r.Value >= 100 || (r.Value > 0 && Hash01(pd.position.x, pd.position.z, pd.id) * 100f < r.Value);
                    if (remove) st[1]++;
                    return remove;
                });
                _report["prefabs"] = stats.ToDictionary(kv => kv.Key, kv => new Dictionary<string, int> { ["total"] = kv.Value[0], ["removed"] = kv.Value[1] });
            }

            // Rocks and cliffs (decor prefabs) within `radius` metres of the chosen monuments' bounds.
            private void ClearAroundMonuments(WorldSerialization ser)
            {
                var rx = new System.Text.RegularExpressions.Regex("rock|cliff|formation|boulder");
                var report = new Dictionary<string, int>();
                foreach (var rule in _s.monumentClear.Where(r => r.radius > 0))
                {
                    var mons = TerrainMeta.Path.Monuments.Where(m => m != null && GenTweaksMatch(m.name, rule.prefabs)).ToList();
                    int removed = 0;
                    if (mons.Count > 0)
                        removed = ser.world.prefabs.RemoveAll(pd =>
                        {
                            var path = (StringPool.Get(pd.id) ?? "").ToLowerInvariant();
                            if (!rx.IsMatch(path) || path.Contains("/monument/")) return false;
                            var pos = new Vector3(pd.position.x, pd.position.y, pd.position.z);
                            return mons.Any(m => m.Distance(pos) < rule.radius);
                        });
                    report[rule.key ?? "?"] = removed;
                }
                _report["clearedAroundMonuments"] = report;
            }

            private static bool GenTweaksMatch(string name, string[] fragments)
            {
                name = (name ?? "").ToLowerInvariant();
                foreach (var f in fragments ?? new string[0])
                {
                    if (string.IsNullOrEmpty(f)) continue;
                    if (name.Contains(f)) return true;
                    var last = f.TrimEnd('/');
                    last = last.Substring(last.LastIndexOf('/') + 1);
                    if (last.Length >= 5 && !f.EndsWith("/") && name.Contains(last)) return true;
                }
                return false;
            }

            // The game refuses building blocks on ROAD (and RAIL) topology. Without ROAD, roads are buildable.
            private void BuildOnRoads()
            {
                const int ROAD = 2048;
                var topo = TerrainMeta.TopologyMap;
                int rt = Res(topo.ToByteArray(), 4), n = 0;
                for (int z = 0; z < rt; z++) for (int x = 0; x < rt; x++)
                    if (topo.GetTopology(x, z, ROAD)) { topo.RemoveTopology(x, z, ROAD); n++; }
                _report["roadPixelsFreed"] = n;
            }

            // Players without a bed spawn on beaches of some biomes only; jungle is not one of them. Beach pixels whose
            // biome is jungle become temperate (sand looks the same; the palms there go with the jungle).
            private void JungleBeaches()
            {
                const int BEACH = 16;
                var biome = TerrainMeta.BiomeMap;
                int rb = Res(biome.ToByteArray(), 5), n = 0;
                for (int z = 0; z < rb; z++) for (int x = 0; x < rb; x++)
                {
                    if (biome.GetBiomeMaxType(x, z, -1) != JUNGLE) continue;
                    float nx = (x + 0.5f) / rb, nz = (z + 0.5f) / rb;
                    if ((TerrainMeta.TopologyMap.GetTopology(nx, nz) & BEACH) == 0) continue;
                    biome.SetBiome(x, z, TEMPERATE);
                    n++;
                }
                _report["jungleBeachPixels"] = n;
            }

            // Smaller .map: heights keep every 2nd/4th sample, the splat/biome/topology/alpha layers average (or, for
            // topology bits, merge) 2×2 / 4×4 blocks. The game takes each layer's resolution from its size.
            private void Downsample(WorldSerialization ser)
            {
                var report = new Dictionary<string, string>();
                foreach (var md in ser.world.maps)
                {
                    if (md?.data == null) continue;
                    int before = md.data.Length;
                    switch (md.name)
                    {
                        case "terrain": case "height": case "water":
                            if (_s.heightDiv > 1) md.data = ShrinkShorts(md.data, _s.heightDiv);
                            break;
                        case "splat": if (_s.splatDiv > 1) md.data = ShrinkChannels(md.data, 8, _s.splatDiv); break;
                        case "biome": if (_s.splatDiv > 1) md.data = ShrinkChannels(md.data, 5, _s.splatDiv); break;
                        case "alpha": if (_s.splatDiv > 1) md.data = ShrinkChannels(md.data, 1, _s.splatDiv); break;
                        case "topology": if (_s.splatDiv > 1) md.data = ShrinkTopology(md.data, _s.splatDiv); break;
                    }
                    if (md.data.Length != before) report[md.name] = before + " → " + md.data.Length;
                }
                _report["resolution"] = report;
            }

            // Heights: (2^n + 1)² shorts → ((res-1)/div + 1)².
            private static byte[] ShrinkShorts(byte[] data, int div)
            {
                int res = Res(data, 2), nr = (res - 1) / div + 1;
                var o = new byte[nr * nr * 2];
                for (int z = 0; z < nr; z++) for (int x = 0; x < nr; x++)
                {
                    int s = ((z * div) * res + x * div) * 2, d = (z * nr + x) * 2;
                    o[d] = data[s]; o[d + 1] = data[s + 1];
                }
                return o;
            }

            // Channel-major bytes ([channel][z][x]): each channel's div×div block averaged.
            private static byte[] ShrinkChannels(byte[] data, int channels, int div)
            {
                int res = Res(data, channels), nr = res / div;
                var o = new byte[channels * nr * nr];
                for (int c = 0; c < channels; c++)
                for (int z = 0; z < nr; z++) for (int x = 0; x < nr; x++)
                {
                    int sum = 0;
                    for (int dz = 0; dz < div; dz++) for (int dx = 0; dx < div; dx++)
                        sum += data[(c * res + z * div + dz) * res + x * div + dx];
                    o[(c * nr + z) * nr + x] = (byte)(sum / (div * div));
                }
                return o;
            }

            private static byte[] ShrinkTopology(byte[] data, int div)
            {
                int res = Res(data, 4), nr = res / div;
                var o = new byte[nr * nr * 4];
                for (int z = 0; z < nr; z++) for (int x = 0; x < nr; x++)
                {
                    int v = 0;
                    for (int dz = 0; dz < div; dz++) for (int dx = 0; dx < div; dx++)
                        v |= BitConverter.ToInt32(data, ((z * div + dz) * res + x * div + dx) * 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(v), 0, o, (z * nr + x) * 4, 4);
                }
                return o;
            }

            private void RemovePaths(WorldSerialization ser)
            {
                int rivers = 0, power = 0;
                ser.world.paths.RemoveAll(p =>
                {
                    var n = p?.name ?? "";
                    if (_s.removeRivers && n.StartsWith("River", StringComparison.OrdinalIgnoreCase)) { rivers++; return true; }
                    if (_s.removePowerlines && n.StartsWith("Powerline", StringComparison.OrdinalIgnoreCase)) { power++; return true; }
                    return false;
                });
                _report["pathsRemoved"] = new Dictionary<string, int> { ["rivers"] = rivers, ["powerlines"] = power };
            }

            private bool[] _forestCut; // topology-resolution mask of forest removed by CutForests
            private int _rt;

            // Shrink forests of each biome from their edges inward to the requested share of their area. Every tree
            // spawn rule of the server needs FOREST or FORESTSIDE topology (field trees aside), so the area kept is
            // close to the share of forest trees kept. Big forests keep their core, small groves go first.
            private void CutForests()
            {
                var keep = new Dictionary<int, int>
                {
                    [TEMPERATE] = _s.forestTemperatePct, [TUNDRA] = _s.forestTundraPct, [ARCTIC] = _s.forestArcticPct,
                    [JUNGLE] = _s.forestJunglePct, [ARID] = _s.forestAridPct,
                };
                foreach (var b in keep.Keys.ToList()) keep[b] = Mathf.Clamp(Math.Min(keep[b], 100 - _s.forestCutPct), 0, 100);
                if (keep.Values.All(v => v >= 100)) return;

                var topo = TerrainMeta.TopologyMap;
                int rt = Res(topo.ToByteArray(), 4);
                _rt = rt;
                var cls = new int[rt * rt]; // biome of a forest pixel, 0 = not forest
                var totals = new Dictionary<int, int>();
                float px = TerrainMeta.Size.x / rt, pz = TerrainMeta.Size.z / rt;
                for (int z = 0; z < rt; z++) for (int x = 0; x < rt; x++)
                {
                    if (!topo.GetTopology(x, z, WOODS)) continue;
                    var pos = new Vector3(TerrainMeta.Position.x + (x + 0.5f) * px, 0f, TerrainMeta.Position.z + (z + 0.5f) * pz);
                    int b = TerrainMeta.BiomeMap.GetBiomeMaxType(pos);
                    if (!keep.ContainsKey(b)) continue;
                    cls[z * rt + x] = b;
                    int c; totals.TryGetValue(b, out c); totals[b] = c + 1;
                }
                var doneBy = totals.Keys.ToDictionary(b => b, b => 0);

                // Clear whole patches, the way a mapper would: a smooth noise field (~350 m blobs plus some detail) is
                // thresholded at the share to remove, per biome. Peeling every edge instead (roads, rivers, glades all
                // count as edges) leaves ragged strips where the server spawns almost nothing — far below the asked share.
                float mPerPx = TerrainMeta.Size.x / rt;
                float f1 = mPerPx / 350f, f2 = mPerPx / 90f;
                float ox = (World.Seed % 911) * 1.37f, oz = (World.Seed % 613) * 2.11f;
                var nval = new float[rt * rt];
                var byBiome = totals.Keys.ToDictionary(b => b, b => new List<float>());
                for (int i = 0; i < cls.Length; i++)
                {
                    if (cls[i] == 0 || keep[cls[i]] >= 100) continue;
                    int x = i % rt, z = i / rt;
                    nval[i] = Mathf.PerlinNoise(ox + x * f1, oz + z * f1) * 0.8f + Mathf.PerlinNoise(oz + x * f2, ox + z * f2) * 0.2f;
                    byBiome[cls[i]].Add(nval[i]);
                }
                var threshold = new Dictionary<int, float>();
                foreach (var kv in byBiome)
                {
                    if (kv.Value.Count == 0) { threshold[kv.Key] = float.MinValue; continue; }
                    kv.Value.Sort();
                    int k = (int)(kv.Value.Count * (100 - keep[kv.Key]) / 100.0);
                    threshold[kv.Key] = k <= 0 ? float.MinValue : k >= kv.Value.Count ? float.MaxValue : kv.Value[k];
                }

                var cut = new bool[rt * rt];
                for (int i = 0; i < cls.Length; i++)
                {
                    int b = cls[i];
                    if (b == 0 || keep[b] >= 100 || nval[i] >= threshold[b]) continue;
                    cut[i] = true; doneBy[b]++;
                    int x = i % rt, z = i / rt;
                    // The clearing becomes field: sparse field trees, bushes and hemp, no bald patch.
                    topo.RemoveTopology(x, z, WOODS);
                    topo.AddTopology(x, z, FIELD);
                }
                // The generator's forests: core = FOREST (no FORESTSIDE), edge = FORESTSIDE without FOREST (ALT kept for
                // deciduous woods), field = FIELD without either; tree rules exclude each other's flags. Cutting from the
                // edge removes the edge, so turn a ~10 m strip of the remaining core along the clearing into edge again.
                // The wooded area stays exactly as asked.
                const int band = 5;
                var dist = new int[rt * rt];
                var front = new Queue<int>();
                for (int i = 0; i < cls.Length; i++)
                {
                    dist[i] = int.MaxValue;
                    if (cut[i]) { dist[i] = 0; front.Enqueue(i); }
                }
                int bandPx = 0;
                while (front.Count > 0)
                {
                    int i = front.Dequeue();
                    if (dist[i] >= band) continue;
                    int x = i % rt, z = i / rt;
                    foreach (int n in new[] { x > 0 ? i - 1 : -1, x < rt - 1 ? i + 1 : -1, z > 0 ? i - rt : -1, z < rt - 1 ? i + rt : -1 })
                    {
                        if (n < 0 || cls[n] == 0 || cut[n] || dist[n] != int.MaxValue) continue;
                        dist[n] = dist[i] + 1;
                        int nx = n % rt, nz = n / rt;
                        // Pine/spruce core: FOREST → FORESTSIDE. Deciduous core (ALT): add FORESTSIDE, ALT stays.
                        bool core = topo.GetTopology(nx, nz, FOREST), deciduous = topo.GetTopology(nx, nz, ALT);
                        if ((core || deciduous) && !topo.GetTopology(nx, nz, FORESTSIDE))
                        {
                            if (core) topo.RemoveTopology(nx, nz, FOREST);
                            topo.AddTopology(nx, nz, FORESTSIDE);
                            bandPx++;
                        }
                        front.Enqueue(n);
                    }
                }
                _forestCut = cut;
                // Forest-floor texture → grass where the forest is gone, so the ground matches.
                RetextureSplat((nx, nz) => cut[Math.Min(rt - 1, (int)(nz * rt)) * rt + Math.Min(rt - 1, (int)(nx * rt))] ? TEMPERATE : 0);
                var report = totals.ToDictionary(kv => ((TerrainBiome.Enum)kv.Key).ToString(),
                    kv => (object)new Dictionary<string, int> { ["pixels"] = kv.Value, ["cut"] = doneBy[kv.Key], ["keepPct"] = keep[kv.Key] });
                report["edgeBandPixels"] = bandPx;
                _report["forest"] = report;
            }

            // Custom monuments (made in RustEdit around one original monument, stored by the service): every prefab of the
            // template is placed around each monument of the same prefab on this map, with the same offset and turn
            // relative to it. Heights stay relative to the monument, which flattens the ground under itself.
            public class CustomTransform { public float[] pos; public float[] rot; public float[] scale; }
            public class CustomItem { public uint id; public string category; public float[] pos; public float[] rot; public float[] scale; }
            // replaceOriginal: the original monument prefab goes, only the template's items stay (a template whose
            // monument was broken into parts in RustEdit, the original kept only as the anchor).
            // standalone: an object of its own (arena…), placed once at `placement` (ne, n, … nw, center), `edgeMargin` metres
            // from the map edge; heightMode "template" keeps the heights built in RustEdit, "surface" sets its lowest part
            // on the ground or the water.
            public class CustomMonumentDef
            {
                public string id; public string name; public uint anchorId; public string anchorPath; public CustomTransform anchor;
                public List<CustomItem> items; public bool replaceOriginal;
                public bool standalone; public string placement = "ne"; public int edgeMargin = 100; public string heightMode = "template"; public float radius;
            }

            private static Vector3 V(float[] a, float def = 0f) =>
                a != null && a.Length == 3 ? new Vector3(a[0], a[1], a[2]) : new Vector3(def, def, def);

            private void InsertCustomMonuments(WorldSerialization ser, string path)
            {
                var defs = JsonConvert.DeserializeObject<List<CustomMonumentDef>>(File.ReadAllText(path)) ?? new List<CustomMonumentDef>();
                var report = new List<object>();
                foreach (var cm in defs)
                {
                    if (cm?.anchor == null || cm.items == null) continue;
                    if (cm.standalone) { report.Add(PlaceStandalone(ser, cm)); continue; }
                    // The monuments to dress: same prefab as the template's anchor. Listed first, the list grows below.
                    var targets = ser.world.prefabs.Where(p => p.id == cm.anchorId).ToList();
                    var pa = V(cm.anchor.pos);
                    var qaInv = Quaternion.Inverse(Quaternion.Euler(V(cm.anchor.rot)));
                    int added = 0;
                    foreach (var m in targets)
                    {
                        var pm = new Vector3(m.position.x, m.position.y, m.position.z);
                        var turn = Quaternion.Euler(m.rotation.x, m.rotation.y, m.rotation.z) * qaInv;
                        foreach (var it in cm.items)
                        {
                            var wp = pm + turn * (V(it.pos) - pa);
                            var wr = (turn * Quaternion.Euler(V(it.rot))).eulerAngles;
                            var sc = V(it.scale, 1f);
                            ser.world.prefabs.Add(new ProtoBuf.PrefabData
                            {
                                category = string.IsNullOrEmpty(it.category) ? "Decor" : it.category,
                                id = it.id,
                                position = new ProtoBuf.VectorData(wp.x, wp.y, wp.z),
                                rotation = new ProtoBuf.VectorData(wr.x, wr.y, wr.z),
                                scale = new ProtoBuf.VectorData(sc.x, sc.y, sc.z),
                            });
                            added++;
                        }
                    }
                    if (cm.replaceOriginal) foreach (var m in targets) ser.world.prefabs.Remove(m);
                    report.Add(new Dictionary<string, object>
                    {
                        ["id"] = cm.id, ["name"] = cm.name, ["anchor"] = cm.anchorPath, ["instances"] = targets.Count,
                        ["itemsPerInstance"] = cm.items.Count, ["added"] = added, ["replaced"] = cm.replaceOriginal,
                    });
                }
                _report["customMonuments"] = report;
            }

            // Flat ground of `radius` metres at `top` metres (never lower than it was), easing down to the sea floor over
            // `slope` metres; the ground turns to sand there. Returns the plateau height.
            private static float RaiseIsland(Vector3 center, float radius, float slope, float top)
            {
                var hm = TerrainMeta.HeightMap;
                int res = hm.res;
                float mPerPx = TerrainMeta.Size.x / (res - 1), outer = radius + slope;
                int cx = Mathf.RoundToInt(TerrainMeta.NormalizeX(center.x) * (res - 1)), cz = Mathf.RoundToInt(TerrainMeta.NormalizeZ(center.z) * (res - 1));
                int rp = Mathf.CeilToInt(outer / mPerPx);
                for (int z = Mathf.Max(0, cz - rp); z <= Mathf.Min(res - 1, cz + rp); z++)
                for (int x = Mathf.Max(0, cx - rp); x <= Mathf.Min(res - 1, cx + rp); x++)
                {
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz)) * mPerPx;
                    if (d >= outer) continue;
                    float h = hm.GetHeight(x, z);
                    float w = d <= radius ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (d - radius) / slope);
                    float nh = Mathf.Max(h, Mathf.Lerp(h, top, w));
                    hm.SetHeight(x, z, Mathf.Clamp01((nh - TerrainMeta.Position.y) / TerrainMeta.Size.y));
                }
                // Sand on the island (splat channel 4 = sand), so it does not look like the sea floor.
                var splat = TerrainMeta.SplatMap;
                int rs = splat.res;
                float sPx = TerrainMeta.Size.x / rs;
                int sx = (int)(TerrainMeta.NormalizeX(center.x) * rs), sz = (int)(TerrainMeta.NormalizeZ(center.z) * rs), sr = Mathf.CeilToInt(outer / sPx);
                for (int z = Mathf.Max(0, sz - sr); z <= Mathf.Min(rs - 1, sz + sr); z++)
                for (int x = Mathf.Max(0, sx - sr); x <= Mathf.Min(rs - 1, sx + sr); x++)
                {
                    float d = Mathf.Sqrt((x - sx) * (x - sx) + (z - sz) * (z - sz)) * sPx;
                    if (d < outer) splat.SetSplat(x, z, 4, 1f);
                }
                return top;
            }

            // A standalone object at a corner / edge / the centre of the map. Rocks, cliffs and icebergs under it go.
            private Dictionary<string, object> PlaceStandalone(WorldSerialization ser, CustomMonumentDef cm)
            {
                float half = World.Size / 2f;
                float r = Mathf.Max(cm.radius, 1f);
                float d = Mathf.Max(0f, half - Mathf.Max(0, cm.edgeMargin) - r);
                float sx = 0f, sz = 0f;   // +x = east, +z = north
                var p = (cm.placement ?? "ne").ToLowerInvariant();
                if (p.Contains("e")) sx = 1f; else if (p.Contains("w")) sx = -1f;
                if (p.StartsWith("n")) sz = 1f; else if (p.StartsWith("s")) sz = -1f;
                if (p == "center") { sx = 0f; sz = 0f; }
                var center = new Vector3(TerrainMeta.Position.x + half + sx * d, 0f, TerrainMeta.Position.z + half + sz * d);
                var pa = V(cm.anchor.pos);

                float lift = 0f;
                float islandTop = 0f;
                if (cm.heightMode == "island")
                {
                    // A flat island under the object (4 m above the sea, beach slope around it); the object stands on it.
                    islandTop = RaiseIsland(center, r + 25f, 45f, 4f);
                    lift = islandTop - cm.items.Min(it => V(it.pos).y);
                }
                else if (cm.heightMode == "surface")
                {
                    // The lowest prefab sits on the ground, or on the water where the ground is under the sea.
                    float minY = cm.items.Min(it => V(it.pos).y);
                    float ground = TerrainMeta.HeightMap.GetHeight(center);
                    lift = Mathf.Max(ground, 0f) - minY;
                }

                var rx = new System.Text.RegularExpressions.Regex("rock|cliff|formation|boulder|iceberg|ice_sheet");
                int cleared = ser.world.prefabs.RemoveAll(pd =>
                {
                    var dx = pd.position.x - center.x; var dz = pd.position.z - center.z;
                    if (dx * dx + dz * dz > (r + 20f) * (r + 20f)) return false;
                    var path = (StringPool.Get(pd.id) ?? "").ToLowerInvariant();
                    return rx.IsMatch(path) && !path.Contains("/monument/");
                });

                foreach (var it in cm.items)
                {
                    var ip = V(it.pos);
                    var wp = new Vector3(center.x + ip.x - pa.x, ip.y + lift, center.z + ip.z - pa.z);
                    var rot = V(it.rot); var sc = V(it.scale, 1f);
                    ser.world.prefabs.Add(new ProtoBuf.PrefabData
                    {
                        category = string.IsNullOrEmpty(it.category) ? "Decor" : it.category,
                        id = it.id,
                        position = new ProtoBuf.VectorData(wp.x, wp.y, wp.z),
                        rotation = new ProtoBuf.VectorData(rot.x, rot.y, rot.z),
                        scale = new ProtoBuf.VectorData(sc.x, sc.y, sc.z),
                    });
                }
                return new Dictionary<string, object>
                {
                    ["island"] = cm.heightMode == "island",
                    ["id"] = cm.id, ["name"] = cm.name, ["standalone"] = true, ["placement"] = p, ["instances"] = 1,
                    ["itemsPerInstance"] = cm.items.Count, ["added"] = cm.items.Count, ["cleared"] = cleared,
                    ["x"] = Mathf.Round(center.x), ["z"] = Mathf.Round(center.z), ["lift"] = Mathf.Round(lift * 10f) / 10f,
                };
            }

            // Swinging-vine trees are the one kind of tree written into the .map (PlaceJungleVines). After jungle is
            // repainted or its forest cut they would stand in a desert: drop those outside the remaining jungle forest.
            private void RemoveStrayVines(WorldSerialization ser)
            {
                int total = 0, removed = 0;
                ser.world.prefabs.RemoveAll(pd =>
                {
                    var path = StringPool.Get(pd.id) ?? "";
                    if (path.IndexOf("vine_swinging", StringComparison.OrdinalIgnoreCase) < 0) return false;
                    total++;
                    var pos = new Vector3(pd.position.x, pd.position.y, pd.position.z);
                    bool stray = TerrainMeta.BiomeMap.GetBiomeMaxType(pos) != JUNGLE;
                    if (!stray && _forestCut != null)
                    {
                        int x = Mathf.Clamp((int)((pos.x - TerrainMeta.Position.x) / TerrainMeta.Size.x * _rt), 0, _rt - 1);
                        int z = Mathf.Clamp((int)((pos.z - TerrainMeta.Position.z) / TerrainMeta.Size.z * _rt), 0, _rt - 1);
                        stray = _forestCut[z * _rt + x];
                    }
                    if (stray) removed++;
                    return stray;
                });
                _report["vines"] = new Dictionary<string, int> { ["total"] = total, ["removed"] = removed };
            }

            // Turn surplus jungle / temperate land into the nearest desert or tundra, growing those biomes outward.
            // Previews during generation repaint the biomes several times; the biome map itself does not change between
            // those moments (later steps touch heights, splat and topology), so the repaint is computed once per jungle
            // seed and replayed: the stored edited biome map plus the mask for topology and ground.
            public class BiomeCache { public string key; public int rb; public byte[] conv; public byte[] biome; }
            public BiomeCache Cache;

            private string JungleSeedKey()
            {
                if (!_s.jungleKeepMonuments) return "deepest";
                foreach (var m in TerrainMeta.Path.Monuments)
                    if (m != null && (m.name ?? "").IndexOf("ziggurat", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var p = m.transform.position;
                        return "ziggurat:" + Mathf.RoundToInt(p.x) + "," + Mathf.RoundToInt(p.z);
                    }
                return "deepest";
            }

            private void RepaintBiomes()
            {
                var biome = TerrainMeta.BiomeMap;
                int rb = Res(biome.ToByteArray(), 5);
                string key = Cache != null ? JungleSeedKey() : null;
                byte[] conv;
                if (Cache != null && Cache.conv != null && Cache.key == key && Cache.rb == rb)
                {
                    biome.FromByteArray(Cache.biome);
                    conv = Cache.conv;
                }
                else
                {
                    conv = ComputeRepaint(biome, rb);
                    BlurBiomeSeams(conv, rb);
                    if (Cache != null) { Cache.key = key; Cache.rb = rb; Cache.conv = conv; Cache.biome = biome.ToByteArray(); }
                }

                // The repainted land keeps woods: groves of its new biome over part of what was forest, the rest field.
                var topo = TerrainMeta.TopologyMap;
                int rt = Res(topo.ToByteArray(), 4);
                var grove = RegrowRepainted(conv, rb, topo, rt);
                RetextureSplat((nx, nz) =>
                {
                    int t = conv[Math.Min(rb - 1, (int)(nz * rb)) * rb + Math.Min(rb - 1, (int)(nx * rb))];
                    // Under the groves of forest and tundra the forest floor stays; desert and snow are still retextured.
                    if ((t == TEMPERATE || t == TUNDRA) && grove[Math.Min(rt - 1, (int)(nz * rt)) * rt + Math.Min(rt - 1, (int)(nx * rt))]) return 0;
                    return t;
                });
            }

            // Share of the repainted land's former forest that stays wooded, by its new biome. The jungle is ~90% forest
            // markup; neighbouring biomes ~20-30%. Groves of about half keep it wooded (monuments that stood in the jungle
            // stay among trees) without turning it into one solid forest; desert palms stay sparser.
            private static readonly Dictionary<int, int> RegrowPct = new Dictionary<int, int> { [TEMPERATE] = 55, [TUNDRA] = 55, [ARCTIC] = 45, [ARID] = 30 };

            // Removing the jungle's forest markup alone left land with neither forest nor field markup (90% of it), where
            // the server spawns almost nothing: a bare plain. Like the forest cut: clumps from a smooth noise field stay
            // forest of the new biome (temperate: pine or deciduous patches), the rest becomes field, and a ~10 m edge
            // (FORESTSIDE) is marked around the groves. The per-biome forest sliders then act on it like on any forest.
            private bool[] RegrowRepainted(byte[] conv, int rb, TerrainTopologyMap topo, int rt)
            {
                var target = new int[rt * rt]; // new biome of a repainted pixel that had forest markup, else 0
                float mPerPx = TerrainMeta.Size.x / rt;
                float f1 = mPerPx / 300f, f2 = mPerPx / 80f, f3 = mPerPx / 500f;
                float ox = (World.Seed % 829) * 1.91f, oz = (World.Seed % 557) * 2.37f;
                var nval = new float[rt * rt];
                var byBiome = new Dictionary<int, List<float>>();
                for (int z = 0; z < rt; z++) for (int x = 0; x < rt; x++)
                {
                    int t = conv[Math.Min(rb - 1, z * rb / rt) * rb + Math.Min(rb - 1, x * rb / rt)];
                    if (t == 0 || !topo.GetTopology(x, z, WOODS)) continue;
                    int i = z * rt + x;
                    target[i] = t;
                    nval[i] = Mathf.PerlinNoise(ox + x * f1, oz + z * f1) * 0.75f + Mathf.PerlinNoise(oz + x * f2, ox + z * f2) * 0.25f;
                    List<float> l;
                    if (!byBiome.TryGetValue(t, out l)) byBiome[t] = l = new List<float>();
                    l.Add(nval[i]);
                }
                var threshold = new Dictionary<int, float>();
                foreach (var kv in byBiome)
                {
                    kv.Value.Sort();
                    int pct; if (!RegrowPct.TryGetValue(kv.Key, out pct)) pct = 50;
                    int k = (int)(kv.Value.Count * (100 - pct) / 100.0);
                    threshold[kv.Key] = k >= kv.Value.Count ? float.MaxValue : kv.Value[Math.Max(0, k)];
                }

                var grove = new bool[rt * rt];
                int groves = 0, fields = 0;
                for (int i = 0; i < target.Length; i++)
                {
                    int t = target[i];
                    if (t == 0) continue;
                    int x = i % rt, z = i / rt;
                    topo.RemoveTopology(x, z, WOODS);
                    if (nval[i] >= threshold[t])
                    {
                        grove[i] = true; groves++;
                        // Temperate woods are pine (FOREST) or deciduous (ALT) in large patches; elsewhere FOREST.
                        bool deciduous = t == TEMPERATE && Mathf.PerlinNoise(oz + x * f3, ox + z * f3) > 0.5f;
                        topo.AddTopology(x, z, deciduous ? ALT : FOREST);
                    }
                    else { topo.AddTopology(x, z, FIELD); fields++; }
                }

                // Edge band: grove pixels within ~10 m of the new field become forest edge (core FOREST → FORESTSIDE,
                // deciduous ALT + FORESTSIDE), as the generator marks its own forests.
                const int band = 5;
                var dist = new int[rt * rt];
                var front = new Queue<int>();
                for (int i = 0; i < dist.Length; i++)
                {
                    dist[i] = int.MaxValue;
                    if (target[i] != 0 && !grove[i]) { dist[i] = 0; front.Enqueue(i); }
                }
                int edge = 0;
                while (front.Count > 0)
                {
                    int i = front.Dequeue();
                    if (dist[i] >= band) continue;
                    int x = i % rt, z = i / rt;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = x + (k == 0 ? -1 : k == 1 ? 1 : 0), nz = z + (k == 2 ? -1 : k == 3 ? 1 : 0);
                        if (nx < 0 || nz < 0 || nx >= rt || nz >= rt) continue;
                        int n = nz * rt + nx;
                        if (!grove[n] || dist[n] != int.MaxValue) continue;
                        dist[n] = dist[i] + 1;
                        if (topo.GetTopology(nx, nz, FOREST)) topo.RemoveTopology(nx, nz, FOREST);
                        topo.AddTopology(nx, nz, FORESTSIDE);
                        edge++;
                        front.Enqueue(n);
                    }
                }
                _report["repaintedWoods"] = new Dictionary<string, object> { ["groves"] = groves, ["field"] = fields, ["edge"] = edge };
                return grove;
            }

            private byte[] ComputeRepaint(TerrainBiomeMap biome, int rb)
            {
                var land = new bool[rb * rb];
                var dom = new int[rb * rb];
                int landN = 0, jungle = 0, temperate = 0;
                for (int z = 0; z < rb; z++) for (int x = 0; x < rb; x++)
                {
                    int i = z * rb + x;
                    // Beaches and shallows count too: else a thin strip of jungle would stay along the shore.
                    if (TerrainMeta.HeightMap.GetHeight((x + 0.5f) / rb, (z + 0.5f) / rb) <= -3f) continue;
                    land[i] = true; landN++;
                    dom[i] = biome.GetBiomeMaxType(x, z, -1);
                    if (dom[i] == JUNGLE) jungle++;
                    else if (dom[i] == TEMPERATE) temperate++;
                }
                int excessT = Math.Max(0, temperate - (int)(landN * _s.temperateMaxPct / 100.0));

                // Deserts and tundra spread outward like a front (Dijkstra over land). Perlin noise added to the distance
                // makes that front ragged and natural instead of the square/diamond patches a plain grid search leaves.
                var conv = new byte[rb * rb]; // 0 = untouched, else new biome flag
                var label = new byte[rb * rb];
                var dist = new float[rb * rb];
                var done = new bool[rb * rb];
                for (int i = 0; i < dist.Length; i++) dist[i] = float.MaxValue;
                float freq = 3f / rb * 4f, amp = rb * 0.035f;
                float ox = (World.Seed % 1000) * 0.37f, oz = (World.Seed % 777) * 0.53f;
                Func<int, float> noise = i => Mathf.PerlinNoise(ox + (i % rb) * freq, oz + (i / rb) * freq) * amp;
                // The jungle that stays is ONE solid region (like hand-made maps), not scattered leftovers: grown from the
                // Ziggurat (or the heart of the largest jungle) up to the asked share; every other jungle pixel converts.
                // Input of the jungle shaping, for offline tuning (tools/JungleLab): rb, target, seed, metres per px, then
                // per pixel one byte: bit 7 = land, low bits = dominant biome flag. Written only on request.
                if (Cfg("FLAMEMAPS_JUNGLE_DUMP") == "1" && _outDir != null)
                    using (var bw = new BinaryWriter(File.Create(Path.Combine(_outDir, "jungle-input.bin"))))
                    {
                        bw.Write(rb); bw.Write((int)(landN * _s.jungleMaxPct / 100.0)); bw.Write((int)World.Seed); bw.Write(TerrainMeta.Size.x / rb);
                        for (int i = 0; i < rb * rb; i++) bw.Write((byte)((land[i] ? 128 : 0) | (dom[i] & 31)));
                    }
                var keepJungle = JungleCore(rb, land, dom, (int)(landN * _s.jungleMaxPct / 100.0), noise);
                int keptJ = keepJungle.Count(k => k);
                int excessJ = _s.jungleMaxPct >= 100 ? 0 : Math.Max(0, jungle - keptJ);
                var heap = new MinHeap();
                // Surplus jungle takes the biome of whatever land is nearest: desert, tundra, forest or snow, so it
                // continues its neighbours instead of becoming a patch of a biome that is not around. Only the legacy
                // temperate cut needs fronts from desert and tundra alone (temperate cannot turn into temperate).
                bool temperateSeeds = _s.temperateMaxPct >= 100;
                for (int i = 0; i < land.Length; i++)
                    if (land[i] && (dom[i] == ARID || dom[i] == TUNDRA || dom[i] == ARCTIC || temperateSeeds && dom[i] == TEMPERATE))
                    { label[i] = (byte)dom[i]; dist[i] = 0; heap.Push(noise(i), i); }
                // A world config without desert and tundra: surplus jungle turns into plain (forest-less) temperate land.
                if (heap.Count == 0)
                    for (int i = 0; i < land.Length; i++)
                        if (land[i] && dom[i] == TEMPERATE) { label[i] = TEMPERATE; dist[i] = 0; heap.Push(noise(i), i); }
                int convJ = 0, convT = 0;
                int[] dx8 = { -1, 1, 0, 0, -1, -1, 1, 1 }, dz8 = { 0, 0, -1, 1, -1, 1, -1, 1 };
                while (heap.Count > 0 && (excessJ > 0 || excessT > 0))
                {
                    int i = heap.Pop();
                    if (done[i]) continue;
                    done[i] = true;
                    if (keepJungle[i]) { /* protected around a jungle monument: never repainted */ }
                    else if (dom[i] == JUNGLE && excessJ > 0) { conv[i] = label[i]; excessJ--; convJ++; biome.SetBiome(i % rb, i / rb, conv[i]); }
                    else if (dom[i] == TEMPERATE && excessT > 0) { conv[i] = label[i]; excessT--; convT++; biome.SetBiome(i % rb, i / rb, conv[i]); }
                    int x = i % rb, z = i / rb;
                    for (int k = 0; k < 8; k++)
                    {
                        int nx = x + dx8[k], nz = z + dz8[k];
                        if (nx < 0 || nz < 0 || nx >= rb || nz >= rb) continue;
                        int n = nz * rb + nx;
                        if (!land[n] || done[n]) continue;
                        float nd = dist[i] + (k < 4 ? 1f : 1.4142f);
                        if (nd >= dist[n]) continue;
                        dist[n] = nd;
                        label[n] = label[i];
                        heap.Push(nd + noise(n), n);
                    }
                }
                // Jungle no desert/tundra front reached (e.g. on an island): plain temperate land, never a stray jungle bit.
                if (_s.jungleMaxPct < 100)
                    for (int i = 0; i < land.Length; i++)
                        if (land[i] && dom[i] == JUNGLE && !keepJungle[i] && conv[i] == 0)
                        { conv[i] = TEMPERATE; convJ++; biome.SetBiome(i % rb, i / rb, TEMPERATE); }
                int haloCleared = _s.jungleMaxPct < 100 ? FadeJungleHalo(biome, rb, keepJungle) : 0;

                _report["biomes"] = new Dictionary<string, object>
                {
                    ["landPixels"] = landN,
                    ["jungleBefore"] = Math.Round(100.0 * jungle / Math.Max(1, landN), 1),
                    ["temperateBefore"] = Math.Round(100.0 * temperate / Math.Max(1, landN), 1),
                    ["jungleConverted"] = convJ,
                    ["temperateConverted"] = convT,
                    ["jungleHaloCleared"] = haloCleared,
                };
                return conv;
            }

            // The game blends biomes: around its jungle the jungle channel fades out over a wide band where another biome
            // already dominates. Those pixels are not converted above (their main biome is not jungle), yet they keep
            // tinting the ground like jungle once the jungle itself is gone. Jungle weight stays only as a soft edge
            // (HaloFadePx) around the jungle that remains; the rest goes to the pixel's strongest other biome.
            private const int HaloFadePx = 12; // ~23 m on a 4000 map

            private static int FadeJungleHalo(TerrainBiomeMap biome, int rb, bool[] keep)
            {
                var d = new int[rb * rb];
                var q = new Queue<int>();
                for (int i = 0; i < d.Length; i++)
                {
                    d[i] = int.MaxValue;
                    if (keep[i]) { d[i] = 0; q.Enqueue(i); }
                }
                while (q.Count > 0)
                {
                    int i = q.Dequeue();
                    if (d[i] >= HaloFadePx) continue;
                    int x = i % rb, z = i / rb;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = x + (k == 0 ? -1 : k == 1 ? 1 : 0), nz = z + (k == 2 ? -1 : k == 3 ? 1 : 0);
                        if (nx < 0 || nz < 0 || nx >= rb || nz >= rb) continue;
                        int n = nz * rb + nx;
                        if (d[n] != int.MaxValue) continue;
                        d[n] = d[i] + 1;
                        q.Enqueue(n);
                    }
                }

                int changed = 0;
                for (int z = 0; z < rb; z++) for (int x = 0; x < rb; x++)
                {
                    int i = z * rb + x;
                    if (keep[i]) continue;
                    float j = biome.GetBiome(x, z, JUNGLE);
                    if (j <= 0f) continue;
                    float allow = d[i] <= HaloFadePx ? 1f - d[i] / (float)HaloFadePx : 0f;
                    if (j <= allow) continue;
                    float a = biome.GetBiome(x, z, ARID), t = biome.GetBiome(x, z, TEMPERATE);
                    float u = biome.GetBiome(x, z, TUNDRA), c = biome.GetBiome(x, z, ARCTIC);
                    float extra = j - allow;
                    if (a > 0f && a >= t && a >= u && a >= c) a += extra;
                    else if (t > 0f && t >= u && t >= c) t += extra;
                    else if (u > 0f && u >= c) u += extra;
                    else if (c > 0f) c += extra;
                    else t += extra;
                    biome.SetBiomeRaw(x, z, a, t, u, c, allow, 1f);
                    changed++;
                }
                return changed;
            }

            // The jungle that stays: one solid region grown from a seed over the generated jungle, with a noisy edge.
            // Seed = the Ziggurat (if "keep the Ziggurat in the jungle") or the deepest point of the largest jungle area.
            private bool[] JungleCore(int rb, bool[] land, int[] dom, int target, Func<int, float> noise)
            {
                var keep = new bool[rb * rb];
                var info = new Dictionary<string, object> { ["target"] = target };
                _report["jungleCore"] = info;
                if (_s.jungleMaxPct >= 100) { for (int i = 0; i < keep.Length; i++) keep[i] = land[i] && dom[i] == JUNGLE; info["seed"] = "all"; return keep; }
                if (target <= 0) { info["seed"] = "none"; return keep; }
                Func<int, bool> isJ = i => land[i] && dom[i] == JUNGLE;
                int seed = -1;

                if (_s.jungleKeepMonuments)
                {
                    float pxPerM = rb / TerrainMeta.Size.x;
                    foreach (var m in TerrainMeta.Path.Monuments)
                    {
                        if (m == null || (m.name ?? "").IndexOf("ziggurat", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        var p = m.transform.position;
                        int cx = Mathf.Clamp((int)((p.x - TerrainMeta.Position.x) * pxPerM), 0, rb - 1);
                        int cz = Mathf.Clamp((int)((p.z - TerrainMeta.Position.z) * pxPerM), 0, rb - 1);
                        // Nearest jungle pixel to the Ziggurat (it normally stands in the jungle).
                        int best = -1; float bd = float.MaxValue; int reach = (int)(150 * pxPerM);
                        for (int z = Math.Max(0, cz - reach); z <= Math.Min(rb - 1, cz + reach); z++)
                            for (int x = Math.Max(0, cx - reach); x <= Math.Min(rb - 1, cx + reach); x++)
                            {
                                int i = z * rb + x; if (!isJ(i)) continue;
                                float d = (x - cx) * (x - cx) + (z - cz) * (z - cz);
                                if (d < bd) { bd = d; best = i; }
                            }
                        if (best >= 0) { seed = best; info["seed"] = "ziggurat"; }
                        break;
                    }
                }

                if (seed < 0)
                {
                    // Distance to the jungle's border (multi-source BFS); the farthest pixel is the heart of the biggest mass.
                    var depth = new int[rb * rb];
                    var q = new Queue<int>();
                    for (int i = 0; i < depth.Length; i++)
                    {
                        if (!isJ(i)) { depth[i] = 0; continue; }
                        int x = i % rb, z = i / rb;
                        bool border = x == 0 || z == 0 || x == rb - 1 || z == rb - 1 || !isJ(i - 1) || !isJ(i + 1) || !isJ(i - rb) || !isJ(i + rb);
                        depth[i] = border ? 1 : int.MaxValue;
                        if (border) q.Enqueue(i);
                    }
                    while (q.Count > 0)
                    {
                        int i = q.Dequeue(), x = i % rb, z = i / rb;
                        foreach (int n in new[] { x > 0 ? i - 1 : -1, x < rb - 1 ? i + 1 : -1, z > 0 ? i - rb : -1, z < rb - 1 ? i + rb : -1 })
                            if (n >= 0 && depth[n] == int.MaxValue) { depth[n] = depth[i] + 1; q.Enqueue(n); }
                    }
                    int bestD = 0;
                    for (int i = 0; i < depth.Length; i++) if (depth[i] > bestD && depth[i] != int.MaxValue) { bestD = depth[i]; seed = i; }
                    if (seed < 0) { info["seed"] = "none"; return keep; }
                    info["seed"] = "deepest";
                }

                return ShapeJungle(rb, land, isJ, seed, target, World.Seed, TerrainMeta.Size.x / rb, keep, info);
            }

            // ---- Jungle shaping: tuned offline in tools/JungleLab (Jungle.cs), keep the two in sync ----
            static readonly int[] DX = { -1, 1, 0, 0, -1, -1, 1, 1 }, DZ = { 0, 0, -1, 1, -1, 1, -1, 1 };
            static readonly float[] DW = { 1f, 1f, 1f, 1f, 1.4142f, 1.4142f, 1.4142f, 1.4142f };

            // Chamfer (8-neighbour) distance from the sources over the allowed pixels, up to `cap`: no grid-shaped iso-lines.
            static float[] Distance(int rb, IEnumerable<int> sources, Func<int, bool> allowed, float cap)
            {
                var d = new float[rb * rb];
                for (int i = 0; i < d.Length; i++) d[i] = float.MaxValue;
                var heap = new MinHeap();
                foreach (int s in sources) { d[s] = 0; heap.Push(0, s); }
                while (heap.Count > 0)
                {
                    int i = heap.Pop();
                    float di = d[i];
                    if (di >= cap) continue;
                    int x = i % rb, z = i / rb;
                    for (int k = 0; k < 8; k++)
                    {
                        int nx = x + DX[k], nz = z + DZ[k];
                        if (nx < 0 || nz < 0 || nx >= rb || nz >= rb) continue;
                        int n = nz * rb + nx;
                        if (!allowed(n)) continue;
                        float nd = di + DW[k];
                        if (nd < d[n]) { d[n] = nd; heap.Push(nd, n); }
                    }
                }
                return d;
            }

            static bool[] ShapeJungle(int rb, bool[] land, Func<int, bool> isJ, int seed, int target, uint worldSeed, float mPerPx, bool[] keep, Dictionary<string, object> info)
            {
                // The generated jungle connected to the seed, with the distance from the seed over it.
                var dist = Distance(rb, new[] { seed }, isJ, float.MaxValue);
                var comp = new List<int>();
                for (int i = 0; i < dist.Length; i++) if (dist[i] != float.MaxValue) comp.Add(i);
                if (comp.Count <= target)
                {
                    foreach (int i in comp) keep[i] = true;
                    info["kept"] = comp.Count; info["note"] = "whole jungle area is smaller than asked";
                    return keep;
                }

                float ox = (worldSeed % 997) * 0.71f, oz = (worldSeed % 619) * 1.13f;
                // Fractal noise in metres: domain-warped, 6 octaves 500 m → ~16 m; about -1..1.
                Func<int, float, float> fbm = (i, salt) =>
                {
                    float mx = (i % rb) * mPerPx, mz = (i / rb) * mPerPx;
                    float wx = mx + (Mathf.PerlinNoise(ox + salt + mx / 450f, oz + mz / 450f) - 0.5f) * 260f;
                    float wz = mz + (Mathf.PerlinNoise(oz + mx / 450f + 17.3f, ox + salt + mz / 450f + 5.1f) - 0.5f) * 260f;
                    float sum = 0f, amp = 1f, norm = 0f, wl = 500f;
                    for (int o = 0; o < 6; o++)
                    {
                        sum += (Mathf.PerlinNoise(ox + salt + o * 31.7f + wx / wl, oz + o * 11.9f + wz / wl) * 2f - 1f) * amp;
                        norm += amp; amp *= 0.68f; wl *= 0.5f;
                    }
                    return Mathf.Clamp(sum / norm * 2.2f, -1.5f, 1.5f);
                };
                var noise = new Dictionary<int, float>(comp.Count);
                foreach (int i in comp) noise[i] = fbm(i, 0f);

                // Distance to the sea (deeper than -3 m), up to the coastal corridor width.
                float corridor = 320f / mPerPx;
                var water = new List<int>();
                for (int i = 0; i < land.Length; i++) if (!land[i]) water.Add(i);
                var sd = Distance(rb, water, i => land[i], corridor * 1.4f);

                int fringe = Math.Max(8, (int)(60f / mPerPx));
                int lastShape = 0, lastFringe = 0, lastFill = 0;

                // One candidate jungle for a given shape size: mass + fringe + coastal fill. Returns its total size.
                Func<int, int> build = shapeTarget =>
                {
                    float radius = (float)Math.Sqrt(shapeTarget / Math.PI);
                    var score = new Dictionary<int, float>(comp.Count);
                    foreach (int i in comp) score[i] = dist[i] / radius + noise[i] * 1.1f;

                    // Mass: the region connected to the seed with score <= t, sized by binary search.
                    Func<float, int> flood = t =>
                    {
                        Array.Clear(keep, 0, keep.Length);
                        if (score[seed] > t) return 0;
                        var q = new Queue<int>(); q.Enqueue(seed); keep[seed] = true; int n = 1;
                        while (q.Count > 0)
                        {
                            int i = q.Dequeue(), x = i % rb, z = i / rb;
                            for (int k = 0; k < 4; k++)
                            {
                                int nx = x + DX[k], nz = z + DZ[k];
                                if (nx < 0 || nz < 0 || nx >= rb || nz >= rb) continue;
                                int m = nz * rb + nx;
                                float s; if (keep[m] || !score.TryGetValue(m, out s) || s > t) continue;
                                keep[m] = true; n++; q.Enqueue(m);
                            }
                        }
                        return n;
                    };
                    float lo = score[seed], hi = comp.Max(i => score[i]);
                    for (int it = 0; it < 24; it++)
                    {
                        float mid = (lo + hi) * 0.5f;
                        if (flood(mid) < shapeTarget) lo = mid; else hi = mid;
                    }
                    lastShape = flood(hi);
                    float thr = hi;

                    // Fringe: bits just outside the edge that pass the threshold (frayed border, specks).
                    var near = Distance(rb, comp.Where(i => keep[i]), isJ, fringe);
                    lastFringe = 0;
                    foreach (int i in comp)
                        if (!keep[i] && near[i] <= fringe && score[i] <= thr) { keep[i] = true; lastFringe++; }

                    // Coastal fill: generated jungle between the mass and the sea becomes jungle where that gap is narrower than
                    // the corridor (~320 m, varied by noise so the border is not a straight line). Wider land is left alone.
                    var dk = Distance(rb, comp.Where(i => keep[i]), isJ, corridor * 1.4f);
                    lastFill = 0;
                    foreach (int i in comp)
                    {
                        if (keep[i] || dk[i] == float.MaxValue || sd[i] == float.MaxValue) continue;
                        float w = corridor * (0.8f + 0.25f * fbm(i, 57.1f));
                        if (dk[i] + sd[i] <= w) { keep[i] = true; lastFill++; }
                    }
                    return lastShape + lastFringe + lastFill;
                };

                // The coastal fill adds area: shrink the mass by that much and rebuild (a few rounds), never below a third.
                int shapeTarget = target, total = build(shapeTarget);
                for (int round = 0; round < 4 && Math.Abs(total - target) > target * 0.04f; round++)
                {
                    shapeTarget = Math.Max(target / 3, shapeTarget - (total - target));
                    total = build(shapeTarget);
                }

                // Fill small enclosed holes (specks of desert inside the jungle); larger ones stay as glades.
                int maxHole = (int)(target * 0.012f) + 40, filled = 0;
                var seen = new bool[rb * rb];
                foreach (int start in comp)
                {
                    if (keep[start] || seen[start]) continue;
                    var hole = new List<int>(); var q = new Queue<int>(); q.Enqueue(start); seen[start] = true;
                    bool open = false;
                    while (q.Count > 0)
                    {
                        int i = q.Dequeue(), x = i % rb, z = i / rb; hole.Add(i);
                        for (int k = 0; k < 4; k++)
                        {
                            int nx = x + DX[k], nz = z + DZ[k];
                            if (nx < 0 || nz < 0 || nx >= rb || nz >= rb) { open = true; continue; }
                            int m = nz * rb + nx;
                            if (keep[m]) continue;
                            if (!isJ(m)) { open = true; continue; }
                            if (!seen[m]) { seen[m] = true; q.Enqueue(m); }
                        }
                    }
                    if (!open && hole.Count <= maxHole) { foreach (int i in hole) keep[i] = true; filled += hole.Count; }
                }
                info["mass"] = lastShape; info["fringe"] = lastFringe; info["toShore"] = lastFill; info["holesFilled"] = filled;
                info["kept"] = lastShape + lastFringe + lastFill + filled;
                return keep;
            }

            // Soft transition where a repainted area meets the untouched biome (the game's own biomes blend, too).
            private static void BlurBiomeSeams(byte[] conv, int rb)
            {
                var biome = TerrainMeta.BiomeMap;
                int[] flags = { 1, 2, 4, 8, 16 };
                var seam = new List<int>();
                for (int z = 1; z < rb - 1; z++) for (int x = 1; x < rb - 1; x++)
                {
                    int i = z * rb + x;
                    bool c = conv[i] != 0;
                    bool edge = false;
                    for (int dz = -6; dz <= 6 && !edge; dz++) for (int dx = -6; dx <= 6 && !edge; dx++)
                    {
                        int nx = x + dx, nz = z + dz;
                        if (nx < 0 || nz < 0 || nx >= rb || nz >= rb) continue;
                        if ((conv[nz * rb + nx] != 0) != c) edge = true;
                    }
                    if (edge) seam.Add(i);
                }
                for (int pass = 0; pass < 4; pass++)
                {
                    var vals = new float[seam.Count * 5];
                    for (int k = 0; k < seam.Count; k++)
                    {
                        int x = seam[k] % rb, z = seam[k] / rb;
                        for (int b = 0; b < 5; b++)
                        {
                            float s = 0;
                            for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++) s += biome.GetBiome(x + dx, z + dz, flags[b]);
                            vals[k * 5 + b] = s / 9f;
                        }
                    }
                    for (int k = 0; k < seam.Count; k++)
                        biome.SetBiomeRaw(seam[k] % rb, seam[k] / rb, vals[k * 5], vals[k * 5 + 1], vals[k * 5 + 2], vals[k * 5 + 3], vals[k * 5 + 4], 1f);
                }
            }

            private sealed class MinHeap
            {
                private readonly List<float> _p = new List<float>();
                private readonly List<int> _v = new List<int>();
                public int Count => _v.Count;
                public void Push(float p, int v)
                {
                    _p.Add(p); _v.Add(v);
                    int i = _v.Count - 1;
                    while (i > 0) { int up = (i - 1) / 2; if (_p[up] <= _p[i]) break; Swap(i, up); i = up; }
                }
                public int Pop()
                {
                    int top = _v[0], last = _v.Count - 1;
                    _p[0] = _p[last]; _v[0] = _v[last];
                    _p.RemoveAt(last); _v.RemoveAt(last);
                    int i = 0;
                    while (true)
                    {
                        int l = i * 2 + 1, r = l + 1, m = i;
                        if (l < _v.Count && _p[l] < _p[m]) m = l;
                        if (r < _v.Count && _p[r] < _p[m]) m = r;
                        if (m == i) break;
                        Swap(i, m); i = m;
                    }
                    return top;
                }
                private void Swap(int a, int b) { var tp = _p[a]; _p[a] = _p[b]; _p[b] = tp; var tv = _v[a]; _v[a] = _v[b]; _v[b] = tv; }
            }

            // target: ARID → grass/forest become sand; ARCTIC → snow; TUNDRA or TEMPERATE (forest cut) → forest floor becomes grass.
            private static void RetextureSplat(Func<float, float, int> targetAt)
            {
                var splat = TerrainMeta.SplatMap;
                int rs = Res(splat.ToByteArray(), 8);
                for (int z = 0; z < rs; z++) for (int x = 0; x < rs; x++)
                {
                    int t = targetAt((x + 0.5f) / rs, (z + 0.5f) / rs);
                    if (t == 0) continue;
                    float dirt = splat.GetSplat(x, z, 1), snow = splat.GetSplat(x, z, 2), sand = splat.GetSplat(x, z, 4), rock = splat.GetSplat(x, z, 8);
                    float grass = splat.GetSplat(x, z, 16), forest = splat.GetSplat(x, z, 32), stones = splat.GetSplat(x, z, 64), gravel = splat.GetSplat(x, z, 128);
                    if (t == ARID)
                    {
                        // Real Rust desert is patchy: keep some grass in noisy spots instead of a flat sand sheet.
                        float keep = Mathf.Clamp01(Mathf.PerlinNoise(x * 0.045f, z * 0.045f) * 0.9f - 0.25f);
                        float green = grass + forest;
                        sand += green * (1f - keep); grass = green * keep; forest = 0;
                    }
                    else if (t == ARCTIC) { snow += grass + forest; grass = 0; forest = 0; }
                    else { grass += forest; forest = 0; }
                    splat.SetSplatRaw(x, z, new Vector4(dirt, snow, sand, rock), new Vector4(grass, forest, stones, gravel), 1f);
                }
            }

            // Rivers are carved into the terrain: fill each bed from its banks inward, then soften the seam.
            private void FillRivers()
            {
                var hm = TerrainMeta.HeightMap;
                var topo = TerrainMeta.TopologyMap;
                int rh = Res(hm.ToByteArray(), 2), rt = Res(topo.ToByteArray(), 4);
                var h = new float[rh * rh];
                var bed = new bool[rh * rh];
                var band = new bool[rh * rh];
                int bedN = 0;
                for (int z = 0; z < rh; z++) for (int x = 0; x < rh; x++)
                {
                    int i = z * rh + x;
                    h[i] = hm.GetHeight01(x, z);
                    int tx = Math.Min(rt - 1, x * rt / rh), tz = Math.Min(rt - 1, z * rt / rh);
                    if (topo.GetTopology(tx, tz, RIVER)) { bed[i] = true; bedN++; }
                    if (topo.GetTopology(tx, tz, RIVER | RIVERSIDE)) band[i] = true;
                }
                if (bedN == 0) { _report["rivers"] = "none"; return; }

                var known = new bool[rh * rh];
                for (int i = 0; i < known.Length; i++) known[i] = !bed[i];
                var frontier = new List<int>();
                for (int i = 0; i < bed.Length; i++) if (bed[i] && HasKnownNeighbour(i, rh, known)) frontier.Add(i);
                int layers = 0;
                while (frontier.Count > 0 && layers < 2000)
                {
                    var values = new float[frontier.Count];
                    for (int k = 0; k < frontier.Count; k++) values[k] = KnownAverage(frontier[k], rh, known, h);
                    for (int k = 0; k < frontier.Count; k++) { h[frontier[k]] = values[k]; known[frontier[k]] = true; }
                    var next = new HashSet<int>();
                    foreach (int i in frontier)
                    {
                        int x = i % rh, z = i / rh;
                        for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, nz = z + dz;
                            if (nx < 0 || nz < 0 || nx >= rh || nz >= rh) continue;
                            int n = nz * rh + nx;
                            if (bed[n] && !known[n]) next.Add(n);
                        }
                    }
                    frontier = next.ToList();
                    layers++;
                }
                // Smooth the filled bed and its banks so neither the old channel nor the fill layers show.
                for (int pass = 0; pass < 14; pass++)
                {
                    var copy = (float[])h.Clone();
                    for (int z = 1; z < rh - 1; z++) for (int x = 1; x < rh - 1; x++)
                    {
                        int i = z * rh + x;
                        if (!band[i]) continue;
                        float s = 0; for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++) s += copy[i + dz * rh + dx];
                        h[i] = s / 9f;
                    }
                }
                for (int z = 0; z < rh; z++) for (int x = 0; x < rh; x++) if (band[z * rh + x]) hm.SetHeight(x, z, h[z * rh + x]);

                // The river bed keeps its gravel texture: replace the ground in the bed and on its banks with the
                // texture of the surrounding land, filled from the outside in like the heights.
                InpaintSplat(topo, rt);

                // River water drops to sea level (so it sits under the new ground), and the river topology goes away.
                var wm = TerrainMeta.WaterMap;
                int rw = Res(wm.ToByteArray(), 2);
                float sea01 = wm.GetHeight01(0, 0);
                for (int z = 0; z < rw; z++) for (int x = 0; x < rw; x++)
                {
                    int tx = Math.Min(rt - 1, x * rt / rw), tz = Math.Min(rt - 1, z * rt / rw);
                    if (topo.GetTopology(tx, tz, RIVER)) wm.SetHeight(x, z, sea01);
                }
                for (int z = 0; z < rt; z++) for (int x = 0; x < rt; x++) topo.RemoveTopology(x, z, RIVER | RIVERSIDE);
                _report["rivers"] = new Dictionary<string, int> { ["bedPixels"] = bedN, ["fillLayers"] = layers };
            }

            private static void InpaintSplat(TerrainTopologyMap topo, int rt)
            {
                var splat = TerrainMeta.SplatMap;
                int rs = Res(splat.ToByteArray(), 8);
                int[] types = { 1, 2, 4, 8, 16, 32, 64, 128 };
                var hole = new bool[rs * rs];
                int holes = 0;
                for (int z = 0; z < rs; z++) for (int x = 0; x < rs; x++)
                {
                    int tx = Math.Min(rt - 1, x * rt / rs), tz = Math.Min(rt - 1, z * rt / rs);
                    if (topo.GetTopology(tx, tz, RIVER | RIVERSIDE)) { hole[z * rs + x] = true; holes++; }
                }
                if (holes == 0) return;
                var filled = new Dictionary<int, float[]>();
                Func<int, float[]> value = i =>
                {
                    float[] v;
                    if (filled.TryGetValue(i, out v)) return v;
                    v = new float[8];
                    for (int c = 0; c < 8; c++) v[c] = splat.GetSplat(i % rs, i / rs, types[c]);
                    return v;
                };
                var known = new bool[rs * rs];
                for (int i = 0; i < known.Length; i++) known[i] = !hole[i];
                var frontier = new List<int>();
                for (int i = 0; i < hole.Length; i++) if (hole[i] && HasKnownNeighbour(i, rs, known)) frontier.Add(i);
                int guard = 0;
                while (frontier.Count > 0 && guard++ < 4000)
                {
                    var next = new HashSet<int>();
                    var batch = new List<KeyValuePair<int, float[]>>();
                    foreach (int i in frontier)
                    {
                        int x = i % rs, z = i / rs, c = 0;
                        var acc = new float[8];
                        for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, nz = z + dz;
                            if ((dx == 0 && dz == 0) || nx < 0 || nz < 0 || nx >= rs || nz >= rs) continue;
                            int n = nz * rs + nx;
                            if (known[n]) { var v = value(n); for (int k = 0; k < 8; k++) acc[k] += v[k]; c++; }
                            else if (hole[n]) next.Add(n);
                        }
                        if (c > 0) for (int k = 0; k < 8; k++) acc[k] /= c;
                        batch.Add(new KeyValuePair<int, float[]>(i, acc));
                    }
                    foreach (var kv in batch) { filled[kv.Key] = kv.Value; known[kv.Key] = true; next.Remove(kv.Key); }
                    frontier = next.Where(n => !known[n]).ToList();
                }
                // Layer-by-layer filling leaves blocky patches: blur the filled area a few times.
                var holeList = filled.Keys.ToList();
                for (int pass = 0; pass < 6; pass++)
                {
                    var blurred = new Dictionary<int, float[]>(holeList.Count);
                    foreach (int i in holeList)
                    {
                        int x = i % rs, z = i / rs, c = 0;
                        var acc = new float[8];
                        for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, nz = z + dz;
                            if (nx < 0 || nz < 0 || nx >= rs || nz >= rs) continue;
                            var v = value(nz * rs + nx);
                            for (int k = 0; k < 8; k++) acc[k] += v[k];
                            c++;
                        }
                        for (int k = 0; k < 8; k++) acc[k] /= c;
                        blurred[i] = acc;
                    }
                    foreach (var kv in blurred) filled[kv.Key] = kv.Value;
                }
                foreach (var kv in filled)
                {
                    var v = kv.Value;
                    splat.SetSplatRaw(kv.Key % rs, kv.Key / rs, new Vector4(v[0], v[1], v[2], v[3]), new Vector4(v[4], v[5], v[6], v[7]), 1f);
                }
            }

            private static bool HasKnownNeighbour(int i, int r, bool[] known)
            {
                int x = i % r, z = i / r;
                for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if ((dx != 0 || dz != 0) && nx >= 0 && nz >= 0 && nx < r && nz < r && known[nz * r + nx]) return true;
                }
                return false;
            }

            private static float KnownAverage(int i, int r, bool[] known, float[] h)
            {
                int x = i % r, z = i / r, c = 0;
                float s = 0;
                for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if ((dx == 0 && dz == 0) || nx < 0 || nz < 0 || nx >= r || nz >= r) continue;
                    int n = nz * r + nx;
                    if (known[n]) { s += h[n]; c++; }
                }
                return c > 0 ? s / c : h[i];
            }
        }

        // Monument names in the languages the site shows, taken from the game's own server translations
        // (the same strings the in-game map uses). Languages without a translation are left out.
        private Dictionary<string, string> TranslateAll(string token, string english, string[] languages)
        {
            var names = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(token)) return names;
            foreach (var raw in languages)
            {
                string text = TranslateToken(token, raw);
                if (!string.IsNullOrEmpty(text) && text != token && text != english)
                    names[raw] = text;
            }
            return names;
        }

        private string TranslateToken(string token, string lang)
        {
            try
            {
                string code = Translate.ValidateServerLanguage(lang);
                string text = Translate.GetServerTranslation(token, code);
                if (string.IsNullOrEmpty(text) && !_translationsInitialized)
                {
                    _translationsInitialized = true;
                    Translate.InitServerTranslations();
                    text = Translate.GetServerTranslation(token, code);
                }
                return text;
            }
            catch (Exception e)
            {
                PrintWarning($"[FlameMaps] translation of {token} to {lang} failed: {e.Message}");
                return null;
            }
        }

        // Trees and bushes of a procedural map are not in the .map prefab list: the server places them from the
        // seed as live entities. Counting server entities by type is how we see them (TreeEntity, BushEntity, ...).
        private Dictionary<string, int> CountEntities(HeatGrids heat, out int total)
        {
            total = 0;
            var counts = new Dictionary<string, int>();
            foreach (var e in BaseNetworkable.serverEntities)
            {
                if (e == null) continue;
                total++;
                string name = e.GetType().Name;
                int c;
                counts.TryGetValue(name, out c);
                counts[name] = c + 1;
                if (name == "TreeEntity") heat.Add("trees", e.transform.position);
                else if (name == "BushEntity") heat.Add("bushes", e.transform.position);
                else if (name == "OreResourceEntity") heat.Add("ores", e.transform.position);
            }
            return counts.OrderByDescending(kv => kv.Value).Take(40).ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        // Entity counts on an N×N grid over the world (row 0 = north), for the site's heatmap overlays.
        private sealed class HeatGrids
        {
            private readonly int _size, _n;
            private readonly Dictionary<string, int[]> _grids = new Dictionary<string, int[]>();
            public HeatGrids(int size, int n) { _size = size; _n = n; }
            public void Add(string key, Vector3 p)
            {
                int[] g;
                if (!_grids.TryGetValue(key, out g)) _grids[key] = g = new int[_n * _n];
                int col = (int)((p.x + _size / 2f) / _size * _n);
                int row = (int)((_size / 2f - p.z) / _size * _n);
                if (col >= 0 && row >= 0 && col < _n && row < _n) g[row * _n + col]++;
            }
            public Dictionary<string, object> ToJson()
            {
                var d = new Dictionary<string, object> { ["n"] = _n };
                foreach (var kv in _grids) d[kv.Key] = kv.Value;
                return d;
            }
        }

        // Road / rail / river / powerline polylines as flat [x0, z0, x1, z1, ...] arrays, thinned by `step`.
        private static List<object> ExportPaths(List<PathList> list, int step)
        {
            var result = new List<object>();
            if (list == null) return result;
            foreach (var p in list)
            {
                var pts = p?.Path?.Points;
                if (pts == null || pts.Length < 2) continue;
                var flat = new List<float>();
                for (int i = 0; i < pts.Length; i += step) { flat.Add(Round1(pts[i].x)); flat.Add(Round1(pts[i].z)); }
                var last = pts[pts.Length - 1];
                flat.Add(Round1(last.x)); flat.Add(Round1(last.z));
                result.Add(new Dictionary<string, object> { ["name"] = p.Name ?? "", ["width"] = Round1(p.Width), ["pts"] = flat });
            }
            return result;
        }

        // A closed loop of points as one flat [x0, z0, …, x0, z0] polyline (empty when there is none).
        private static List<object> ExportLoop(List<Vector3> pts)
        {
            var result = new List<object>();
            if (pts == null || pts.Count < 3) return result;
            var flat = new List<float>();
            foreach (var p in pts) { flat.Add(Round1(p.x)); flat.Add(Round1(p.z)); }
            flat.Add(Round1(pts[0].x)); flat.Add(Round1(pts[0].z));
            double m = 0;
            for (int i = 0; i < pts.Count; i++) m += Vector3.Distance(pts[i], pts[(i + 1) % pts.Count]);
            result.Add(new Dictionary<string, object> { ["name"] = "Cargo", ["width"] = 0, ["pts"] = flat, ["km"] = Math.Round(m / 1000, 1) });
            return result;
        }

        // The cargo ship's way into each harbour: a path (BasePath) built into the harbour monument. The ship leaves its
        // loop at the point nearest to it, follows it to the dock and back. Exported sea end first, like RustMaps.
        private static List<object> ExportHarborPaths(List<Vector3> loop)
        {
            var result = new List<object>();
            var seen = new HashSet<BasePath>();
            var found = new List<BasePath>();
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            // The harbours the cargo ship knows about (CargoShip.RegisterHarbor fills a static list of HarborInfo).
            foreach (var f in typeof(CargoShip).GetFields(any | System.Reflection.BindingFlags.Static))
            {
                if (f.FieldType == typeof(string) || !typeof(System.Collections.IEnumerable).IsAssignableFrom(f.FieldType)) continue;
                var list = f.GetValue(null) as System.Collections.IEnumerable;
                if (list == null) continue;
                foreach (var item in list)
                {
                    var hp = item?.GetType().GetField("harborPath", any | System.Reflection.BindingFlags.Instance);
                    if (hp == null) break;
                    var bp = hp.GetValue(item) as BasePath;
                    if (bp != null && seen.Add(bp)) found.Add(bp);
                }
            }
            // Fallback: paths placed inside harbour monuments.
            if (found.Count == 0)
                foreach (var bp in UnityEngine.Object.FindObjectsOfType<BasePath>())
                    if (bp != null && UnderHarbor(bp.transform) && seen.Add(bp)) found.Add(bp);

            foreach (var bp in found)
            {
                var pts = new List<Vector3>();
                if (bp.nodes != null && bp.nodes.Count > 1)
                {
                    foreach (var n in bp.nodes) if (n != null) pts.Add(n.transform.position);
                }
                else
                {
                    foreach (var n in bp.GetComponentsInChildren<BasePathNode>(true)) pts.Add(n.transform.position);
                }
                if (pts.Count < 2) continue;
                if (loop != null && loop.Count > 0 && DistToLoop(loop, pts[pts.Count - 1]) < DistToLoop(loop, pts[0])) pts.Reverse();
                var flat = new List<float>();
                foreach (var p in pts) { flat.Add(Round1(p.x)); flat.Add(Round1(p.z)); }
                result.Add(new Dictionary<string, object> { ["name"] = "Harbor", ["width"] = 0, ["pts"] = flat });
            }
            return result;
        }

        private static bool UnderHarbor(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.name.IndexOf("harbor", StringComparison.OrdinalIgnoreCase) >= 0 || t.name.IndexOf("harbour", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static float DistToLoop(List<Vector3> loop, Vector3 p)
        {
            float best = float.MaxValue;
            foreach (var q in loop) { var d = (q.x - p.x) * (q.x - p.x) + (q.z - p.z) * (q.z - p.z); if (d < best) best = d; }
            return best;
        }

        private static double LengthKm(List<PathList> list)
        {
            if (list == null) return 0;
            double m = 0;
            foreach (var p in list)
            {
                var pts = p?.Path?.Points;
                if (pts == null) continue;
                for (int i = 1; i < pts.Length; i++) m += Vector3.Distance(pts[i - 1], pts[i]);
            }
            return Math.Round(m / 1000.0, 2);
        }

        private static float Round1(float v) => (float)Math.Round(v, 1);

        private static string GroupOf(string path, string category)
        {
            if (string.IsNullOrEmpty(path)) return "unknown:" + (category ?? "");
            path = path.ToLowerInvariant();
            const string marker = "/autospawn/";
            int i = path.IndexOf(marker, StringComparison.Ordinal);
            if (i >= 0)
            {
                var parts = path.Substring(i + marker.Length).Split('/');
                return parts.Length >= 3 ? "autospawn/" + parts[0] + "/" + parts[1] : "autospawn/" + parts[0];
            }
            var segs = path.Split('/');
            return segs.Length >= 4 ? string.Join("/", segs.Skip(1).Take(3)) : path;
        }

        private static string SafeProtocol()
        {
            try { return Rust.Protocol.printable; } catch { return ""; }
        }
    }
}
