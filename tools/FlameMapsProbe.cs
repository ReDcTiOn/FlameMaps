using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace Oxide.Plugins
{
    // Temporary diagnostics: where do trees come from on a levelurl map, and which biome do they stand in.
    [Info("FlameMapsProbe", "FlameMaps", "0.1.0")]
    public class FlameMapsProbe : RustPlugin
    {
        private void OnServerInitialized()
        {
            var prefix = Environment.GetEnvironmentVariable("FLAMEMAPS_PROBE");
            if (string.IsNullOrEmpty(prefix)) prefix = @"C:\RustMapGen\probe";
            var sb = new StringBuilder();
            try { Dump(sb); } catch (Exception e) { sb.AppendLine("ERROR " + e); }
            File.WriteAllText(prefix + ".txt", sb.ToString());
            try { WriteTrees(prefix + "-trees.csv"); } catch (Exception e) { File.AppendAllText(prefix + ".txt", "CSV ERROR " + e); }
            Puts("probe written: " + prefix);
            if (Environment.GetEnvironmentVariable("FLAMEMAPS_PROBE_QUIT") == "1") ConsoleSystem.Run(ConsoleSystem.Option.Server, "quit");
        }

        // Every tree / bush: folder, world x/z, biome under it. Biome histogram of the whole land too.
        private void WriteTrees(string path)
        {
            var sb = new StringBuilder("kind,group,x,z,biome\n");
            foreach (var e in BaseNetworkable.serverEntities)
            {
                var kind = e is TreeEntity ? "tree" : e is BushEntity ? "bush" : null;
                if (kind == null) continue;
                var parts = e.PrefabName.Split('/');
                var pos = e.transform.position;
                sb.Append(kind).Append(',').Append(parts.Length >= 2 ? parts[parts.Length - 2] : e.PrefabName).Append(',')
                  .Append(pos.x.ToString("0")).Append(',').Append(pos.z.ToString("0")).Append(',')
                  .Append(Biome(TerrainMeta.BiomeMap.GetBiomeMaxType(pos))).Append('\n');
            }
            File.WriteAllText(path, sb.ToString());
        }

        private static string Biome(int b) =>
            b == 1 ? "Arid" : b == 2 ? "Temperate" : b == 4 ? "Tundra" : b == 8 ? "Arctic" : b == 16 ? "Jungle" : "b" + b;

        private void Dump(StringBuilder sb)
        {
            sb.AppendLine("World.Procedural=" + World.Procedural + " Size=" + World.Size + " Name=" + World.Name);
            // Biome shares of land (above sea level), sampled every 10 m.
            var shares = new Dictionary<string, int>(); int land = 0; float half = World.Size / 2f;
            for (float x = -half; x < half; x += 10f)
                for (float z = -half; z < half; z += 10f)
                {
                    var p = new Vector3(x, 0, z);
                    if (TerrainMeta.HeightMap.GetHeight(p) <= TerrainMeta.WaterMap.GetHeight(p)) continue;
                    land++; var b = Biome(TerrainMeta.BiomeMap.GetBiomeMaxType(p));
                    shares[b] = (shares.ContainsKey(b) ? shares[b] : 0) + 1;
                }
            sb.AppendLine("BIOMES " + string.Join(" ", shares.OrderByDescending(k => k.Value).Select(k => k.Key + "=" + (100.0 * k.Value / land).ToString("0.0") + "%")));

            // 1) Trees by prefab folder x biome under them.
            var byGroup = new Dictionary<string, Dictionary<string, int>>();
            var topoJungleTrees = new Dictionary<string, int>();
            foreach (var e in BaseNetworkable.serverEntities)
            {
                var t = e as TreeEntity;
                if (t == null) continue;
                var p = t.PrefabName;
                var parts = p.Split('/');
                var group = parts.Length >= 2 ? parts[parts.Length - 2] : p;
                var pos = t.transform.position;
                var biome = Biome(TerrainMeta.BiomeMap.GetBiomeMaxType(pos));
                Dictionary<string, int> d;
                if (!byGroup.TryGetValue(group, out d)) byGroup[group] = d = new Dictionary<string, int>();
                d[biome] = (d.ContainsKey(biome) ? d[biome] : 0) + 1;
                if (group.Contains("jungle"))
                {
                    var topo = TerrainMeta.TopologyMap.GetTopology(pos);
                    var key = "biome=" + biome + " forest=" + ((topo & 32) != 0) + " forestside=" + ((topo & 64) != 0)
                        + " splat=" + TerrainMeta.SplatMap.GetSplatMaxType(pos);
                    topoJungleTrees[key] = (topoJungleTrees.ContainsKey(key) ? topoJungleTrees[key] : 0) + 1;
                }
            }
            sb.AppendLine("\n== TreeEntity by folder -> biome under the tree ==");
            foreach (var kv in byGroup.OrderByDescending(k => k.Value.Values.Sum()))
                sb.AppendLine(kv.Key + " total=" + kv.Value.Values.Sum() + "  " + string.Join(", ", kv.Value.OrderByDescending(x => x.Value).Select(x => x.Key + ":" + x.Value)));
            sb.AppendLine("\n== jungle trees by topology ==");
            foreach (var kv in topoJungleTrees) sb.AppendLine(kv.Key + " : " + kv.Value);

            // 2) Spawn populations known to SpawnHandler (reflection: field names differ between versions).
            sb.AppendLine("\n== SpawnHandler populations ==");
            var sh = SpawnHandler.Instance;
            foreach (var f in sh.GetType().GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                var v = f.GetValue(sh) as IEnumerable;
                if (v == null || v is string) continue;
                int n = 0;
                foreach (var item in v)
                {
                    var so = item as UnityEngine.Object;
                    if (so == null) continue;
                    if (n++ == 0) sb.AppendLine("-- field " + f.Name + " (" + f.FieldType.Name + ")");
                    sb.AppendLine("   " + so.name + " [" + item.GetType().Name + "] " + Describe(item));
                }
            }

            // 2b) The world config class the generator reads (field names + loaded values).
            var asm0 = typeof(TreeEntity).Assembly;
            foreach (var t in asm0.GetTypes().Where(t => t.Name.Contains("WorldConfig") || t.Name == "WorldSetup"))
            {
                sb.AppendLine("\n== " + t.FullName + " ==");
                foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
                {
                    string val = "";
                    if (f.IsStatic) { try { var v = f.GetValue(null); val = " = " + (v == null ? "null" : Inner(v).Length > 0 ? "{" + Inner(v) + "}" : v.ToString()); } catch { } }
                    sb.AppendLine("   " + (f.IsStatic ? "static " : "") + f.FieldType.Name + " " + f.Name + val);
                }
                foreach (var pr in t.GetProperties(BindingFlags.Public | BindingFlags.Static))
                { try { var v = pr.GetValue(null); sb.AppendLine("   prop " + pr.Name + " = " + (v == null ? "null" : "{" + Inner(v) + "}")); } catch { } }
            }
            var cfgField = typeof(World).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).FirstOrDefault(f => f.FieldType.Name.Contains("Config"));
            if (cfgField != null) sb.AppendLine("World." + cfgField.Name + " = {" + Inner(cfgField.GetValue(null)) + "}");
            foreach (var pr in typeof(World).GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Where(p => p.PropertyType.Name.Contains("Config")))
            { try { sb.AppendLine("World." + pr.Name + " = {" + Inner(pr.GetValue(null)) + "}"); } catch { } }

            // 3) Generator steps that place decor/trees (procedural only), to see the procedural pipeline.
            sb.AppendLine("\n== ProceduralComponent types in Assembly-CSharp ==");
            var asm = typeof(TreeEntity).Assembly;
            var pc = asm.GetType("ProceduralComponent");
            if (pc != null)
                foreach (var t in asm.GetTypes().Where(t => pc.IsAssignableFrom(t) && !t.IsAbstract).OrderBy(t => t.Name))
                    sb.AppendLine("   " + t.Name);
        }

        private static string Describe(object o)
        {
            var sb = new StringBuilder();
            foreach (var f in o.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var v = f.GetValue(o);
                if (v == null) continue;
                var ft = f.FieldType;
                if (ft.IsPrimitive || ft.IsEnum || ft == typeof(string)) sb.Append(f.Name + "=" + v + " ");
                else if (v is UnityEngine.Object uo) sb.Append(f.Name + "=" + uo.name + " ");
                else if (ft.Name.Contains("Filter")) sb.Append(f.Name + "={" + Inner(v) + "} ");
                else if (v is Array arr) sb.Append(f.Name + "[" + arr.Length + "] ");
            }
            return sb.ToString();
        }

        private static string Inner(object o)
        {
            var sb = new StringBuilder();
            foreach (var f in o.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var v = f.GetValue(o);
                if (v != null && (f.FieldType.IsPrimitive || f.FieldType.IsEnum || f.FieldType == typeof(string))) sb.Append(f.Name + "=" + v + " ");
            }
            return sb.ToString();
        }
    }
}
