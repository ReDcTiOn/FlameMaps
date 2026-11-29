using System.Buffers.Binary;
using System.Text;

namespace FlameMaps.Web;

/// <summary>
/// Reader/writer for Rust's .map (WorldSerialization): uint version, [long timestamp if version ≥ 10], then an
/// lz4net LZ4Stream (chunks: varint flags, varint original length, [varint compressed length], LZ4 block) of the
/// protobuf ProtoBuf.WorldData { uint size = 1; MapData maps = 2; PrefabData prefabs = 3; PathData paths = 4 }.
/// Prefabs are decoded; maps and paths are kept as raw protobuf bytes so a file can be written back unchanged.
/// </summary>
public sealed class MapFile
{
    public uint Version { get; set; } = 10;
    public long Timestamp { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public uint Size { get; set; }
    public List<MapLayer> Maps { get; } = new();
    public List<MapPrefab> Prefabs { get; } = new();
    /// <summary>Raw PathData messages (field 4), kept as they are.</summary>
    public List<byte[]> Paths { get; } = new();

    public sealed record MapLayer(string Name, byte[] Data);

    public sealed class MapPrefab
    {
        public string Category { get; set; } = "";
        public uint Id { get; set; }
        public Vec3 Position { get; set; }
        public Vec3 Rotation { get; set; }   // Euler angles, degrees (VectorData)
        public Vec3 Scale { get; set; } = new(1, 1, 1);
    }

    public readonly record struct Vec3(float X, float Y, float Z);

    // ---------------- reading ----------------

    public static MapFile Read(string path)
    {
        using var fs = File.OpenRead(path);
        return Read(fs);
    }

    public static MapFile Read(Stream s)
    {
        var br = new BinaryReader(s);
        var map = new MapFile { Version = br.ReadUInt32() };
        if (map.Version < 9 || map.Version > 1000) throw new InvalidDataException($"Не похоже на .map Rust (версия {map.Version}).");
        if (map.Version >= 10) map.Timestamp = br.ReadInt64();
        var data = Lz4StreamDecode(s);
        map.Parse(data);
        return map;
    }

    private void Parse(byte[] buf)
    {
        int pos = 0;
        while (pos < buf.Length)
        {
            ulong key = ReadVarint(buf, ref pos);
            int field = (int)(key >> 3), wire = (int)(key & 7);
            if (field == 1 && wire == 0) { Size = (uint)ReadVarint(buf, ref pos); continue; }
            if (wire != 2) { Skip(buf, ref pos, wire); continue; }
            int len = (int)ReadVarint(buf, ref pos);
            var span = new ReadOnlySpan<byte>(buf, pos, len);
            pos += len;
            switch (field)
            {
                case 2: Maps.Add(ParseMap(span)); break;
                case 3: Prefabs.Add(ParsePrefab(span)); break;
                case 4: Paths.Add(span.ToArray()); break;
            }
        }
    }

    private static MapLayer ParseMap(ReadOnlySpan<byte> b)
    {
        string name = ""; byte[] data = Array.Empty<byte>();
        var buf = b.ToArray(); int pos = 0;
        while (pos < buf.Length)
        {
            ulong key = ReadVarint(buf, ref pos);
            int field = (int)(key >> 3), wire = (int)(key & 7);
            if (wire != 2) { Skip(buf, ref pos, wire); continue; }
            int len = (int)ReadVarint(buf, ref pos);
            if (field == 1) name = Encoding.UTF8.GetString(buf, pos, len);
            else if (field == 2) data = buf.AsSpan(pos, len).ToArray();
            pos += len;
        }
        return new MapLayer(name, data);
    }

    private static MapPrefab ParsePrefab(ReadOnlySpan<byte> b)
    {
        var p = new MapPrefab();
        var buf = b.ToArray(); int pos = 0;
        while (pos < buf.Length)
        {
            ulong key = ReadVarint(buf, ref pos);
            int field = (int)(key >> 3), wire = (int)(key & 7);
            if (field == 2 && wire == 0) { p.Id = (uint)ReadVarint(buf, ref pos); continue; }
            if (wire != 2) { Skip(buf, ref pos, wire); continue; }
            int len = (int)ReadVarint(buf, ref pos);
            switch (field)
            {
                case 1: p.Category = Encoding.UTF8.GetString(buf, pos, len); break;
                case 3: p.Position = ParseVec(buf.AsSpan(pos, len)); break;
                case 4: p.Rotation = ParseVec(buf.AsSpan(pos, len)); break;
                case 5: p.Scale = ParseVec(buf.AsSpan(pos, len), 1f); break;
            }
            pos += len;
        }
        return p;
    }

    // VectorData { float x = 1; float y = 2; float z = 3; } (fixed32); missing fields are the default.
    private static Vec3 ParseVec(ReadOnlySpan<byte> b, float def = 0f)
    {
        float x = def, y = def, z = def;
        int pos = 0;
        while (pos < b.Length)
        {
            int key = b[pos++];
            int field = key >> 3, wire = key & 7;
            if (wire != 5) throw new InvalidDataException("Неожиданный формат вектора в .map");
            float v = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(pos, 4));
            pos += 4;
            if (field == 1) x = v; else if (field == 2) y = v; else if (field == 3) z = v;
        }
        return new Vec3(x, y, z);
    }

    // ---------------- writing ----------------

    public void Write(string path)
    {
        using var fs = File.Create(path);
        Write(fs);
    }

    public void Write(Stream s)
    {
        var bw = new BinaryWriter(s);
        bw.Write(Version);
        if (Version >= 10) bw.Write(Timestamp);
        bw.Flush();
        var body = new MemoryStream();
        WriteVarintField(body, 1, Size);
        foreach (var m in Maps)
        {
            var inner = new MemoryStream();
            WriteBytesField(inner, 1, Encoding.UTF8.GetBytes(m.Name));
            WriteBytesField(inner, 2, m.Data);
            WriteBytesField(body, 2, inner.ToArray());
        }
        foreach (var p in Prefabs)
        {
            var inner = new MemoryStream();
            WriteBytesField(inner, 1, Encoding.UTF8.GetBytes(p.Category ?? ""));
            WriteVarintField(inner, 2, p.Id);
            WriteBytesField(inner, 3, VecBytes(p.Position));
            WriteBytesField(inner, 4, VecBytes(p.Rotation));
            WriteBytesField(inner, 5, VecBytes(p.Scale));
            WriteBytesField(body, 3, inner.ToArray());
        }
        foreach (var raw in Paths) WriteBytesField(body, 4, raw);
        Lz4StreamEncode(body.ToArray(), s);
    }

    private static byte[] VecBytes(Vec3 v)
    {
        var b = new byte[15];
        b[0] = (1 << 3) | 5; BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(1), v.X);
        b[5] = (2 << 3) | 5; BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(6), v.Y);
        b[10] = (3 << 3) | 5; BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(11), v.Z);
        return b;
    }

    private static void WriteVarintField(Stream s, int field, ulong v) { WriteVarint(s, (ulong)(field << 3)); WriteVarint(s, v); }
    private static void WriteBytesField(Stream s, int field, byte[] data) { WriteVarint(s, (ulong)((field << 3) | 2)); WriteVarint(s, (ulong)data.Length); s.Write(data); }

    // ---------------- protobuf helpers ----------------

    private static ulong ReadVarint(byte[] b, ref int pos)
    {
        ulong v = 0; int shift = 0;
        while (true)
        {
            byte x = b[pos++];
            v |= (ulong)(x & 0x7F) << shift;
            if ((x & 0x80) == 0) return v;
            shift += 7;
            if (shift > 63) throw new InvalidDataException("Повреждённое число в .map");
        }
    }

    private static void Skip(byte[] b, ref int pos, int wire)
    {
        switch (wire)
        {
            case 0: ReadVarint(b, ref pos); break;
            case 1: pos += 8; break;
            case 2: pos += (int)ReadVarint(b, ref pos); break;
            case 5: pos += 4; break;
            default: throw new InvalidDataException($"Неизвестный тип поля {wire} в .map");
        }
    }

    private static void WriteVarint(Stream s, ulong v)
    {
        while (v >= 0x80) { s.WriteByte((byte)(v | 0x80)); v >>= 7; }
        s.WriteByte((byte)v);
    }

    // ---------------- lz4net LZ4Stream ----------------

    private const int Compressed = 1, PassesMask = 28;

    private static ulong ReadVarint(Stream s)
    {
        ulong v = 0; int shift = 0;
        while (true)
        {
            int x = s.ReadByte();
            if (x < 0) throw new EndOfStreamException();
            v |= (ulong)(x & 0x7F) << shift;
            if ((x & 0x80) == 0) return v;
            shift += 7;
        }
    }

    private static byte[] Lz4StreamDecode(Stream s)
    {
        var output = new MemoryStream();
        while (true)
        {
            int first = s.ReadByte();
            if (first < 0) break;
            // flags is a varint too; reassemble it from the byte already read
            ulong flags = (ulong)(first & 0x7F);
            if ((first & 0x80) != 0) { int shift = 7; while (true) { int x = s.ReadByte(); flags |= (ulong)(x & 0x7F) << shift; if ((x & 0x80) == 0) break; shift += 7; } }
            int original = (int)ReadVarint(s);
            bool compressed = ((int)flags & Compressed) != 0;
            int length = compressed ? (int)ReadVarint(s) : original;
            var chunk = new byte[length];
            s.ReadExactly(chunk);
            if (!compressed) { output.Write(chunk); continue; }
            int passes = ((int)flags & PassesMask) >> 2;
            var data = chunk;
            // Multi-pass chunks were compressed several times; the last pass yields `original` bytes.
            for (int p = Math.Max(1, passes); p > 1; p--) data = Lz4BlockDecodeUnknown(data);
            output.Write(Lz4BlockDecode(data, original));
        }
        return output.ToArray();
    }

    private static byte[] Lz4BlockDecodeUnknown(byte[] src)
    {
        // Intermediate pass sizes are not stored: decode into a growing buffer.
        var buf = new byte[Math.Max(64, src.Length * 4)];
        while (true)
        {
            try { int n = Lz4BlockDecodeInto(src, buf); return buf.AsSpan(0, n).ToArray(); }
            catch (IndexOutOfRangeException) { buf = new byte[buf.Length * 2]; }
            catch (ArgumentException) { buf = new byte[buf.Length * 2]; }
        }
    }

    private static byte[] Lz4BlockDecode(byte[] src, int originalLength)
    {
        var dst = new byte[originalLength];
        int n = Lz4BlockDecodeInto(src, dst);
        if (n != originalLength) throw new InvalidDataException("Повреждённый блок LZ4 в .map");
        return dst;
    }

    // Standard LZ4 block format.
    private static int Lz4BlockDecodeInto(byte[] src, byte[] dst)
    {
        int si = 0, di = 0;
        while (si < src.Length)
        {
            int token = src[si++];
            int lit = token >> 4;
            if (lit == 15) { int b; do { b = src[si++]; lit += b; } while (b == 255); }
            Buffer.BlockCopy(src, si, dst, di, lit);
            si += lit; di += lit;
            if (si >= src.Length) break;
            int offset = src[si] | (src[si + 1] << 8);
            si += 2;
            int ml = token & 15;
            if (ml == 15) { int b; do { b = src[si++]; ml += b; } while (b == 255); }
            ml += 4;
            int from = di - offset;
            if (offset <= 0 || from < 0) throw new InvalidDataException("Повреждённый блок LZ4 в .map");
            for (int k = 0; k < ml; k++) dst[di + k] = dst[from + k];
            di += ml;
        }
        return di;
    }

    // 1 MB chunks like the game; a chunk that does not shrink is stored (flags 0), which LZ4Stream readers accept.
    private static void Lz4StreamEncode(byte[] data, Stream s)
    {
        const int block = 1 << 20;
        var dst = new byte[block + block / 255 + 64];
        for (int off = 0; off < data.Length; off += block)
        {
            int n = Math.Min(block, data.Length - off);
            int c = Lz4BlockEncode(data, off, n, dst);
            if (c > 0 && c < n)
            {
                WriteVarint(s, Compressed);
                WriteVarint(s, (ulong)n);
                WriteVarint(s, (ulong)c);
                s.Write(dst, 0, c);
            }
            else
            {
                WriteVarint(s, 0);
                WriteVarint(s, (ulong)n);
                s.Write(data, off, n);
            }
        }
    }

    // Greedy LZ4 block compressor (hash of 4 bytes, 64 KB window); output follows the standard block format:
    // the last 5 bytes are literals and no match starts within the last 12 bytes.
    private static int Lz4BlockEncode(byte[] src, int start, int len, byte[] dst)
    {
        const int HashLog = 16, MfLimit = 12, LastLiterals = 5;
        var table = new int[1 << HashLog];
        Array.Fill(table, -1);
        int end = start + len, ip = start, anchor = start, op = 0;
        int mflimit = end - MfLimit, matchLimit = end - LastLiterals;
        while (ip < mflimit)
        {
            uint seq = BinaryPrimitives.ReadUInt32LittleEndian(src.AsSpan(ip));
            int h = (int)((seq * 2654435761u) >> (32 - HashLog));
            int r = table[h];
            table[h] = ip;
            if (r < 0 || ip - r > 65535 || BinaryPrimitives.ReadUInt32LittleEndian(src.AsSpan(r)) != seq) { ip++; continue; }
            int mEnd = ip + 4, rp = r + 4;
            while (mEnd < matchLimit && src[mEnd] == src[rp]) { mEnd++; rp++; }
            int lit = ip - anchor, ml = mEnd - ip - 4;
            int tokenPos = op++;
            int token = Math.Min(lit, 15) << 4;
            if (lit >= 15) { int l = lit - 15; while (l >= 255) { dst[op++] = 255; l -= 255; } dst[op++] = (byte)l; }
            Buffer.BlockCopy(src, anchor, dst, op, lit); op += lit;
            int offset = ip - r;
            dst[op++] = (byte)offset; dst[op++] = (byte)(offset >> 8);
            token |= Math.Min(ml, 15);
            if (ml >= 15) { int l = ml - 15; while (l >= 255) { dst[op++] = 255; l -= 255; } dst[op++] = (byte)l; }
            dst[tokenPos] = (byte)token;
            ip = mEnd; anchor = ip;
            if (op > len) return -1; // not worth it
        }
        int last = end - anchor;
        if (op + last + last / 255 + 2 > dst.Length) return -1;
        dst[op++] = (byte)(Math.Min(last, 15) << 4);
        if (last >= 15) { int l = last - 15; while (l >= 255) { dst[op++] = 255; l -= 255; } dst[op++] = (byte)l; }
        Buffer.BlockCopy(src, anchor, dst, op, last); op += last;
        return op;
    }
}
