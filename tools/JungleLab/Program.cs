// JungleLab: runs the jungle-shaping step of the FlameMaps plugin on a dumped map and writes a picture.
// Usage: dotnet run -- <jungle-input.bin> <out.bmp>
// The dump (plugin, FLAMEMAPS_JUNGLE_DUMP=1): int rb, int target, int seed, float mPerPx, rb*rb bytes (bit7 land, low bits biome).
using System.Diagnostics;

var input = args.Length > 0 ? args[0] : @"C:\RustMapGen\junglelab\jungle-input.bin";
var output = args.Length > 1 ? args[1] : Path.ChangeExtension(input, ".bmp");
using var br = new BinaryReader(File.OpenRead(input));
int rb = br.ReadInt32(), target = br.ReadInt32(), worldSeed = br.ReadInt32();
float mPerPx = br.ReadSingle();
var raw = br.ReadBytes(rb * rb);
var land = new bool[rb * rb];
var dom = new int[rb * rb];
for (int i = 0; i < raw.Length; i++) { land[i] = (raw[i] & 128) != 0; dom[i] = raw[i] & 31; }
Console.WriteLine($"rb={rb} target={target} seed={worldSeed} m/px={mPerPx:F2} jungle={dom.Count(d => d == 16)}");

var sw = Stopwatch.StartNew();
var info = new Dictionary<string, object>();
var keep = Jungle.Core(rb, land, dom, target, (uint)worldSeed, mPerPx, info);
Console.WriteLine($"{sw.ElapsedMilliseconds} ms; kept={keep.Count(k => k)} " + string.Join(" ", info.Select(kv => kv.Key + "=" + kv.Value)));
Bmp.Write(output, rb, i =>
{
    if (!land[i]) return (20, 60, 80);
    if (keep[i]) return (230, 40, 140);
    return dom[i] switch
    {
        1 => (214, 190, 120), 2 => (110, 150, 80), 4 => (150, 150, 120), 8 => (235, 240, 245),
        16 => (120, 60, 90),           // generated jungle that would be repainted
        _ => (0, 0, 0),
    };
}, 2);
Console.WriteLine("wrote " + output);

static class Bmp
{
    // Downscaled by `step`, rows north (high z) first.
    public static void Write(string path, int rb, Func<int, (int r, int g, int b)> color, int step)
    {
        int w = rb / step, h = rb / step, stride = (w * 3 + 3) & ~3;
        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);
        bw.Write((byte)'B'); bw.Write((byte)'M'); bw.Write(54 + stride * h); bw.Write(0); bw.Write(54);
        bw.Write(40); bw.Write(w); bw.Write(h); bw.Write((short)1); bw.Write((short)24); bw.Write(0); bw.Write(stride * h); bw.Write(2835); bw.Write(2835); bw.Write(0); bw.Write(0);
        var row = new byte[stride];
        for (int y = 0; y < h; y++)               // BMP rows go bottom-up = south first = z ascending
        {
            for (int x = 0; x < w; x++)
            {
                var (r, g, b) = color((y * step) * rb + x * step);
                row[x * 3] = (byte)b; row[x * 3 + 1] = (byte)g; row[x * 3 + 2] = (byte)r;
            }
            bw.Write(row);
        }
    }
}

static class Mathf
{
    public static float Sqrt(float v) => (float)Math.Sqrt(v);
    public const float PI = (float)Math.PI;
    public static int Max(int a, int b) => Math.Max(a, b);
    public static float Clamp01(float v) => Math.Clamp(v, 0f, 1f);
    // Classic 2D Perlin, 0..1 like Unity's Mathf.PerlinNoise (not bit-identical; enough to tune shapes).
    static readonly int[] P = Enumerable.Range(0, 512).Select(i => Perm[i & 255]).ToArray();
    static int[] Perm => Mix(new Random(1337), Enumerable.Range(0, 256).ToArray());
    static int[] Mix(Random r, int[] a) { for (int i = a.Length - 1; i > 0; i--) { int j = r.Next(i + 1); (a[i], a[j]) = (a[j], a[i]); } return a; }
    static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);
    static float Grad(int h, float x, float y) => ((h & 1) == 0 ? x : -x) + ((h & 2) == 0 ? y : -y);
    public static float PerlinNoise(float x, float y)
    {
        int xi = (int)Math.Floor(x) & 255, yi = (int)Math.Floor(y) & 255;
        float xf = x - (float)Math.Floor(x), yf = y - (float)Math.Floor(y);
        float u = Fade(xf), v = Fade(yf);
        int aa = P[P[xi] + yi], ab = P[P[xi] + yi + 1], ba = P[P[xi + 1] + yi], bb = P[P[xi + 1] + yi + 1];
        float x1 = Lerp(Grad(aa, xf, yf), Grad(ba, xf - 1, yf), u), x2 = Lerp(Grad(ab, xf, yf - 1), Grad(bb, xf - 1, yf - 1), u);
        return (Lerp(x1, x2, v) + 1f) * 0.5f;
    }
    static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
