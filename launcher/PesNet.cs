using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Fifa08Launcher;

/// <summary>
/// PES 6's hexagon goal net in FIFA 08, made on the player's PC from their own
/// PES 6 (Xbox 360) disc image. Nothing from PES 6 is shipped: the net is read
/// from the ISO and written only into the local mod archive (data7.big).
/// Same steps as tools/pes_net.py.
///
/// PES 6: cv.img is an AFS archive; its file 6 is a container (BE count, then
/// offset / size / 0xFFFFFFF0 entries) of WESYS blobs (0x00010157 + zlib, or
/// 0x01010057 stored), and blob 5 (depth first) holds the stadium textures:
/// "WE00" records with a 16-byte header (bpp at +7, BE width/height at +8), a
/// 256-colour RGBA palette and 8-bit indices. The net is the 256 x 256 one with
/// light rope and see-through holes.
///
/// FIFA 08: the first texture of data/sceneassets/goalnet/goalnet_N.rx2 is the
/// net's shape, 256 x 256 DXT3 (alpha = holes), Xenos tiled and 16-bit
/// swapped, levels at data start + 0 / 0x10000 / 0x14000 / 0x18000 (pitch at
/// least 32 blocks) and the small ones packed at 0x1C000, before the rope
/// texture at 0x20000.
/// </summary>
public static class PesNet
{
    public static readonly string[] Files =
        Enumerable.Range(0, 4).Select(n => $"data/sceneassets/goalnet/goalnet_{n}.rx2").ToArray();

    /// <summary>True when the mod archive holds the PES net now.</summary>
    public static bool IsOn(string dataFolder)
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        return File.Exists(path) &&
               BigArchive.Entries(path).Any(e => e.Name.Equals(Files[0], StringComparison.OrdinalIgnoreCase)) &&
               !Fifa07Net.IsOn(dataFolder);
    }

    /// <summary>Builds the net from the ISO and puts it in data7; throws with a message a player can read.</summary>
    public static void Build(string isoPath, string dataFolder)
    {
        byte[] net = HexagonNet(isoPath);
        var files = new Dictionary<string, byte[]?>();
        foreach (string name in Files)
        {
            byte[] original = BigArchive.Find(dataFolder, name, withMods: false)
                              ?? throw new InvalidDataException($"{name} was not found in the FIFA 08 files.");
            files[name] = MakeNetFile(original, net);
        }
        files[Fifa07Net.Marker] = null;  // the PES net replaces a FIFA 07 one
        WriteMod(dataFolder, files);
    }

    /// <summary>Takes the PES net out of data7 again (FIFA's own net comes back).</summary>
    public static void Remove(string dataFolder) => WriteMod(dataFolder, Files.ToDictionary(n => n, n => (byte[]?)null));

    // ---- PES side ---------------------------------------------------------

    static uint BE(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);
    static uint LE(byte[] b, int at) => (uint)(b[at] | b[at + 1] << 8 | b[at + 2] << 16 | b[at + 3] << 24);

    static byte[] Wesys(byte[] b)
    {
        static bool Is(byte[] b, byte[] head) => b.Length >= 16 && b.AsSpan(0, 8).SequenceEqual(head);
        if (Is(b, new byte[] { 0, 1, 1, (byte)'W', (byte)'E', (byte)'S', (byte)'Y', (byte)'S' }))
        {
            // The zlib stream ends by itself (the size field after the magic is not always the packed size).
            using var input = new MemoryStream(b, 16, b.Length - 16);
            using var z = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            z.CopyTo(output);
            return output.ToArray();
        }
        if (Is(b, new byte[] { 1, 1, 0, (byte)'W', (byte)'E', (byte)'S', (byte)'Y', (byte)'S' }))
            return b[16..];
        return b;
    }

    static List<byte[]> Items(byte[] d)
    {
        var list = new List<byte[]>();
        if (d.Length < 8)
            return list;
        uint n = BE(d, 0);
        if (n < 1 || n > 64)
            return list;
        for (int k = 0; k < n; k++)
        {
            int at = 8 + k * 12;
            if (at + 12 > d.Length)
                return new List<byte[]>();
            uint off = BE(d, at), size = BE(d, at + 4), flag = BE(d, at + 8);
            if (flag != 0xFFFFFFF0 || off + size > d.Length)
                return new List<byte[]>();
            list.Add(Wesys(d[(int)off..(int)(off + size)]));
        }
        return list;
    }

    static IEnumerable<byte[]> Blobs(byte[] d, int depth = 0)
    {
        yield return d;
        if (depth < 2)
            foreach (var item in Items(d))
                foreach (var b in Blobs(item, depth + 1))
                    yield return b;
    }

    /// <summary>The 256 x 256 net as RGBA bytes.</summary>
    static byte[] HexagonNet(string isoPath)
    {
        using var iso = new XboxIso(isoPath);
        var cv = iso.Files.FirstOrDefault(f => f.Path.Equals("cv.img", StringComparison.OrdinalIgnoreCase))
                 ?? throw new InvalidDataException("This is not PES 6 for the Xbox 360 (cv.img is missing).");
        byte[] head = iso.Read(cv, 0, 8);
        if (head[0] != 'A' || head[1] != 'F' || head[2] != 'S')
            throw new InvalidDataException("cv.img on this disc is not what PES 6 has.");
        int count = (int)LE(head, 4);
        if (count <= 6)
            throw new InvalidDataException("cv.img on this disc is not what PES 6 has.");
        byte[] toc = iso.Read(cv, 8, count * 8);
        uint offset = LE(toc, 6 * 8), size = LE(toc, 6 * 8 + 4);
        byte[] stadium = Wesys(iso.Read(cv, offset, (int)size));
        byte[]? d = Blobs(stadium).Skip(5).FirstOrDefault()
                    ?? throw new InvalidDataException("The PES 6 net was not found on this disc.");
        byte[] magic = { (byte)'W', (byte)'E', (byte)'0', (byte)'0' };
        for (int p = d.AsSpan().IndexOf(magic); p >= 0 && p + 16 + 1024 + 65536 <= d.Length;)
        {
            int w = d[p + 8] << 8 | d[p + 9], h = d[p + 10] << 8 | d[p + 11];
            if (d[p + 7] == 8 && w == 256 && h == 256)
            {
                var rgba = new byte[256 * 256 * 4];
                int clear = 0, rope = 0;
                long light = 0;
                for (int i = 0; i < 256 * 256; i++)
                {
                    int c = p + 16 + d[p + 1040 + i] * 4;
                    Array.Copy(d, c, rgba, i * 4, 4);
                    if (d[c + 3] < 64) clear++;
                    else { rope++; light += d[c] + d[c + 1] + d[c + 2]; }
                }
                double clearShare = clear / 65536.0;
                if (clearShare > 0.5 && clearShare < 0.95 && rope > 0 && light / (3.0 * rope) > 150)
                    return rgba;
            }
            int next = d.AsSpan(p + 4).IndexOf(magic);
            p = next < 0 ? -1 : p + 4 + next;
        }
        throw new InvalidDataException("The PES 6 net was not found on this disc.");
    }

    // ---- FIFA side --------------------------------------------------------

    static readonly (int at, int size)[] Levels =
        { (0x00000, 256), (0x10000, 128), (0x14000, 64), (0x18000, 32), (0x1C000, 16) };
    const int TailEnd = 0x20000;

    /// <summary>Half size: colour averaged over the rope, alpha the largest, so thin ropes stay solid.</summary>
    static byte[] Downscale(byte[] img, int size)
    {
        int half = size / 2;
        var output = new byte[half * half * 4];
        for (int y = 0; y < half; y++)
            for (int x = 0; x < half; x++)
            {
                long r = 0, g = 0, b = 0, weight = 0;
                int alpha = 0;
                for (int k = 0; k < 4; k++)
                {
                    int o = ((y * 2 + k / 2) * size + x * 2 + k % 2) * 4;
                    int wgt = img[o + 3] + 1;
                    r += img[o] * wgt; g += img[o + 1] * wgt; b += img[o + 2] * wgt; weight += wgt;
                    alpha = Math.Max(alpha, img[o + 3]);
                }
                int d = (y * half + x) * 4;
                output[d] = (byte)(r / weight); output[d + 1] = (byte)(g / weight);
                output[d + 2] = (byte)(b / weight); output[d + 3] = (byte)alpha;
            }
        return output;
    }

    /// <summary>One DXT3 block from a 4x4 area (RGBA), 16-bit swapped as the Xbox stores it.</summary>
    static byte[] Dxt3Block(byte[] img, int size, int x0, int y0)
    {
        var px = new (int r, int g, int b, int a)[16];
        for (int i = 0; i < 16; i++)
        {
            int o = ((y0 + i / 4) * size + x0 + i % 4) * 4;
            px[i] = (img[o], img[o + 1], img[o + 2], img[o + 3]);
        }
        ulong alpha = 0;
        for (int i = 0; i < 16; i++)
            alpha |= (ulong)((px[i].a + 8) / 17) << (4 * i);
        static int Lum((int r, int g, int b, int a) c) => c.r * 3 + c.g * 6 + c.b;
        var hi = px.MaxBy(Lum);
        var lo = px.MinBy(Lum);
        static int To565((int r, int g, int b, int a) c) =>
            (c.r * 31 + 127) / 255 << 11 | (c.g * 63 + 127) / 255 << 5 | (c.b * 31 + 127) / 255;
        int c0 = To565(hi), c1 = To565(lo);
        // DXT3 colour blocks always use four colours, whatever the end point order.
        var pal = new (int r, int g, int b)[]
        {
            (hi.r, hi.g, hi.b), (lo.r, lo.g, lo.b),
            ((2 * hi.r + lo.r) / 3, (2 * hi.g + lo.g) / 3, (2 * hi.b + lo.b) / 3),
            ((hi.r + 2 * lo.r) / 3, (hi.g + 2 * lo.g) / 3, (hi.b + 2 * lo.b) / 3),
        };
        uint bits = 0;
        for (int i = 0; i < 16; i++)
        {
            int best = 0, bestDist = int.MaxValue;
            for (int k = 0; k < 4; k++)
            {
                int dr = px[i].r - pal[k].r, dg = px[i].g - pal[k].g, db = px[i].b - pal[k].b;
                int dist = dr * dr + dg * dg + db * db;
                if (dist < bestDist) { bestDist = dist; best = k; }
            }
            bits |= (uint)best << (2 * i);
        }
        var block = new byte[16];
        BitConverter.GetBytes(alpha).CopyTo(block, 0);
        block[8] = (byte)c0; block[9] = (byte)(c0 >> 8); block[10] = (byte)c1; block[11] = (byte)(c1 >> 8);
        BitConverter.GetBytes(bits).CopyTo(block, 12);
        for (int i = 0; i < 16; i += 2)
            (block[i], block[i + 1]) = (block[i + 1], block[i]);  // Xenos 16-bit swap
        return block;
    }

    /// <summary>Xenos XGAddress2DTiledOffset (bytes) for 16-byte blocks in a surface `width` blocks wide.</summary>
    static int TiledOffset(int x, int y, int width)
    {
        const int b = 4;
        int alignedWidth = (width + 31) & ~31;
        int macro = ((x >> 5) + (y >> 5) * (alignedWidth >> 5)) << (b + 7);
        int micro = ((x & 7) + ((y & 6) << 2)) << b;
        int offset = macro + ((micro & ~15) << 1) + (micro & 15) + ((y & 8) << (3 + b)) + ((y & 1) << 4);
        return ((offset & ~511) << 3) + ((offset & 448) << 2) + (offset & 63) + ((y & 16) << 7) +
               (((((y & 8) >> 2) + (x >> 3)) & 3) << 6);
    }

    static byte[] MakeNetFile(byte[] rx2, byte[] net)
    {
        var output = (byte[])rx2.Clone();
        int start = (int)BE(output, 0x28);
        if (start <= 0 || start + TailEnd > output.Length)
            throw new InvalidDataException("FIFA 08's goal net file is not laid out as expected.");
        byte[] img = net;
        int size = 256;
        foreach (var (at, levelSize) in Levels)
        {
            while (size > levelSize)
            {
                img = Downscale(img, size);
                size /= 2;
            }
            if (levelSize == 16)
            {
                // The packed tail: smaller levels get the far-away rope everywhere,
                // then level 4 (4 x 4 blocks) at the start of its tile.
                byte[] far = img;
                for (int s = 16; s > 4; s /= 2)
                    far = Downscale(far, s);
                byte[] fill = Dxt3Block(far, 4, 0, 0);
                for (int o = start + at; o + 16 <= start + TailEnd; o += 16)
                    Array.Copy(fill, 0, output, o, 16);
            }
            int blocks = levelSize / 4;
            for (int by = 0; by < blocks; by++)
                for (int bx = 0; bx < blocks; bx++)
                    Array.Copy(Dxt3Block(img, levelSize, bx * 4, by * 4), 0, output,
                               start + at + TiledOffset(bx, by, Math.Max(blocks, 32)), 16);
        }
        return output;
    }

    internal static void WriteMod(string dataFolder, Dictionary<string, byte[]?> changes)
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        var files = new List<(string, byte[])>();
        if (File.Exists(path))
            foreach (var e in BigArchive.Entries(path))
                if (!changes.Keys.Any(k => k.Equals(e.Name, StringComparison.OrdinalIgnoreCase)))
                    files.Add((e.Name, BigArchive.Read(path, e)));
        foreach (var (name, data) in changes)
            if (data != null)
                files.Add((name, data));
        if (files.Count == 0)
        {
            File.Delete(path);
            File.Delete(Path.ChangeExtension(path, ".bh"));
            return;
        }
        BigArchive.Write(path, files);
    }
}
