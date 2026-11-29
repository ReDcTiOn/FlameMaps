// Jungle shaping, tuned here and copied into the plugin (MapLightener.JungleCore, from "seed found" on).
// Keep the two in sync.
static class Jungle
{
    const int JUNGLE = 16;

    public static bool[] Core(int rb, bool[] land, int[] dom, int target, uint worldSeed, float mPerPx, Dictionary<string, object> info)
    {
        var keep = new bool[rb * rb];
        Func<int, bool> isJ = i => land[i] && dom[i] == JUNGLE;

        // Seed: the deepest point of the largest jungle area (the plugin may use the Ziggurat instead).
        int seed = -1;
        {
            var depth = new int[rb * rb];
            var q = new Queue<int>();
            for (int i = 0; i < depth.Length; i++)
            {
                if (!isJ(i)) continue;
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
            int best = 0;
            for (int i = 0; i < depth.Length; i++) if (depth[i] > best && depth[i] != int.MaxValue) { best = depth[i]; seed = i; }
            if (seed < 0) return keep;
            info["seed"] = "deepest";
        }
        return Shape(rb, land, isJ, seed, target, worldSeed, mPerPx, keep, info);
    }

    // ---- everything below is copied into the plugin as is ----
    static readonly int[] DX = { -1, 1, 0, 0, -1, -1, 1, 1 }, DZ = { 0, 0, -1, 1, -1, 1, -1, 1 };
    static readonly float[] DW = { 1f, 1f, 1f, 1f, 1.4142f, 1.4142f, 1.4142f, 1.4142f };

    // Chamfer (8-neighbour) distance from the sources over the allowed pixels, up to `cap`: no grid-shaped iso-lines.
    static float[] Distance(int rb, IEnumerable<int> sources, Func<int, bool> allowed, float cap)
    {
        var d = new float[rb * rb];
        Array.Fill(d, float.MaxValue);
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

    static bool[] Shape(int rb, bool[] land, Func<int, bool> isJ, int seed, int target, uint worldSeed, float mPerPx, bool[] keep, Dictionary<string, object> info)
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
            return Math.Clamp(sum / norm * 2.2f, -1.5f, 1.5f);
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
                        if (keep[m] || !score.TryGetValue(m, out float s) || s > t) continue;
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
}
