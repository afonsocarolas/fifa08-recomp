using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Fifa08Launcher;

/// <summary>
/// EA BIG4 archives (with their .bh index) as FIFA 08 uses them. The game
/// loads data7.big over its own archives (game/src/mod_archive.h), so mods go
/// there and the original files are never touched.
/// </summary>
public static class BigArchive
{
    public const string ModArchive = "data7.big";

    public sealed record Entry(string Name, uint Offset, uint Size);

    public static List<Entry> Entries(string path)
    {
        using var f = new BinaryReader(File.OpenRead(path));
        string magic = Encoding.ASCII.GetString(f.ReadBytes(4));
        if (magic != "BIG4" && magic != "BIGF")
            throw new InvalidDataException($"{path} is not a BIG archive");
        f.ReadBytes(4);
        uint count = BE(f.ReadBytes(4));
        f.ReadBytes(4);
        var list = new List<Entry>();
        for (uint i = 0; i < count; i++)
        {
            uint offset = BE(f.ReadBytes(4)), size = BE(f.ReadBytes(4));
            var name = new List<byte>();
            for (byte b; (b = f.ReadByte()) != 0;)
                name.Add(b);
            list.Add(new Entry(Encoding.Latin1.GetString(name.ToArray()), offset, size));
        }
        return list;
    }

    /// <summary>One file's bytes, unpacked if EA's RefPack compressed it.</summary>
    public static byte[] Read(string path, Entry e)
    {
        using var f = File.OpenRead(path);
        f.Position = e.Offset;
        var data = new byte[e.Size];
        for (int got = 0, n; got < data.Length; got += n)
            if ((n = f.Read(data, got, data.Length - got)) == 0)
                throw new EndOfStreamException(path);
        return RefPackDecompress(data);
    }

    /// <summary>The newest copy of a file: data7 first, then data6 down to data0.</summary>
    public static byte[]? Find(string dataFolder, string name, bool withMods = true)
    {
        for (int n = withMods ? 7 : 6; n >= 0; n--)
        {
            string path = Path.Combine(dataFolder, $"data{n}.big");
            if (!File.Exists(path))
                continue;
            var e = Entries(path).FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (e != null)
                return Read(path, e);
        }
        return null;
    }

    /// <summary>Writes a BIG4 archive (stored uncompressed) and the .bh index next to it.</summary>
    public static void Write(string path, IReadOnlyList<(string name, byte[] data)> files)
    {
        int indexSize = files.Sum(x => 8 + Encoding.Latin1.GetByteCount(x.name) + 1);
        int headerSize = 16 + indexSize + 8;
        int offset = (headerSize + 0x3F) & ~0x3F;
        var index = new MemoryStream();
        var offsets = new List<uint>();
        uint at = (uint)offset;
        foreach (var (name, data) in files)
        {
            offsets.Add(at);
            index.Write(BE(at)); index.Write(BE((uint)data.Length));
            index.Write(Encoding.Latin1.GetBytes(name)); index.WriteByte(0);
            at += (uint)((data.Length + 0x3F) & ~0x3F);
        }
        using (var f = new BinaryWriter(File.Create(path)))
        {
            f.Write(Encoding.ASCII.GetBytes("BIG4"));
            f.Write(at);  // total size, little-endian unlike the rest
            f.Write(BE((uint)files.Count)); f.Write(BE((uint)headerSize));
            f.Write(index.ToArray());
            f.Write(Encoding.ASCII.GetBytes("L277")); f.Write(new byte[] { 0x15, 0x05, 0, 0 });
            f.Write(new byte[offset - headerSize]);
            foreach (var (_, data) in files)
            {
                f.Write(data);
                f.Write(new byte[(-data.Length) & 0x3F]);
            }
        }

        // .bh: "ViV4", then (offset, size, unpacked size or 0, name hash) per file and an end record.
        int total = 16 + (files.Count + 1) * 20;
        using var bh = new BinaryWriter(File.Create(Path.ChangeExtension(path, ".bh")));
        bh.Write(Encoding.ASCII.GetBytes("ViV4")); bh.Write(total);
        bh.Write(BE((uint)files.Count)); bh.Write(BE((uint)total));
        for (int i = 0; i < files.Count; i++)
        {
            bh.Write(BE(offsets[i])); bh.Write(BE((uint)files[i].data.Length)); bh.Write(BE(0u));
            ulong h = NameHash(files[i].name);
            bh.Write(BE((uint)(h >> 32))); bh.Write(BE((uint)h));
        }
        bh.Write(BE(at)); bh.Write(new byte[16]);
    }

    /// <summary>The game's file-name hash: djb2 (h * 33 + c) on signed chars, in 64 bits.</summary>
    public static ulong NameHash(string name)
    {
        ulong h = 5381;
        foreach (byte b in Encoding.Latin1.GetBytes(name))
            h = unchecked(h * 33 + (ulong)(long)(sbyte)b);
        return h;
    }

    public static byte[] RefPackDecompress(byte[] d)
    {
        if (d.Length < 5 || d[1] != 0xFB || (d[0] & 0x3E) != 0x10)
            return d;
        int sizeBytes = (d[0] & 0x80) != 0 ? 4 : 3, pos = 2;
        if ((d[0] & 0x01) != 0)
            pos += sizeBytes;
        int outSize = 0;
        for (int i = 0; i < sizeBytes; i++)
            outSize = outSize << 8 | d[pos++];
        var o = new byte[outSize];
        int op = 0;
        while (pos < d.Length && op < outSize)
        {
            int b0 = d[pos], lit, len = 0, dist = 0;
            if (b0 < 0x80)
            {
                int b1 = d[pos + 1];
                lit = b0 & 3; len = ((b0 >> 2) & 7) + 3; dist = ((b0 & 0x60) << 3) + b1 + 1; pos += 2;
            }
            else if (b0 < 0xC0)
            {
                int b1 = d[pos + 1], b2 = d[pos + 2];
                lit = b1 >> 6; len = (b0 & 0x3F) + 4; dist = ((b1 & 0x3F) << 8) + b2 + 1; pos += 3;
            }
            else if (b0 < 0xE0)
            {
                int b1 = d[pos + 1], b2 = d[pos + 2], b3 = d[pos + 3];
                lit = b0 & 3; len = ((b0 & 0x0C) << 6) + b3 + 5; dist = ((b0 & 0x10) << 12) + (b1 << 8) + b2 + 1; pos += 4;
            }
            else if (b0 < 0xFC) { lit = ((b0 & 0x1F) << 2) + 4; pos += 1; }
            else { lit = b0 & 3; pos += 1; }
            for (int i = 0; i < lit && op < outSize; i++)
                o[op++] = d[pos++];
            for (int i = 0; i < len && op < outSize; i++, op++)
                o[op] = o[op - dist];
            if (b0 >= 0xFC)
                break;
        }
        return o;
    }

    static uint BE(byte[] b) => (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    static byte[] BE(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
}

/// <summary>
/// FIFA 08's goal net colour textures: data/sceneassets/goalnet/netcolor_N_textures.rx2
/// (N = 0-7, one per net style; 6 is the practice arena). Each is a RenderWare 4
/// file holding one 128x128 DXT1 image in the Xbox 360 GPU's tiled layout with
/// 16-bit byte swapping, plus its smaller mip levels.
/// </summary>
public static class NetTexture
{
    public const int Count = 8;
    public const int Size = 128;
    public static string FileName(int n) => $"data/sceneassets/goalnet/netcolor_{n}_textures.rx2";

    public static readonly string[] StyleNames =
    {
        "White", "Red stripes", "Green stripes", "Blue stripes",
        "Red bars", "Blue bars", "EA SPORTS (arena)", "Fan photo",
    };

    /// <summary>The game's own texture N (never a modded one).</summary>
    public static byte[] Original(string dataFolder, int n) =>
        BigArchive.Find(dataFolder, FileName(n), withMods: false)
        ?? throw new FileNotFoundException($"{FileName(n)} was not found in the game files.");

    record Layout(int DataStart, bool Swap, bool Tiled, int Width, int Height);

    static Layout Parse(byte[] rx2)
    {
        // The texture fetch constant follows the 0xffff0000 0xffff0000 marker.
        byte[] marker = { 0xFF, 0xFF, 0, 0, 0xFF, 0xFF, 0, 0 };
        int at = -1;
        for (int i = 0; i + marker.Length <= rx2.Length; i += 4)
            if (rx2.AsSpan(i, marker.Length).SequenceEqual(marker)) { at = i + 8; break; }
        if (at < 0)
            throw new InvalidDataException("No texture found in the net file.");
        uint D(int k) => (uint)(rx2[at + k * 4] << 24 | rx2[at + k * 4 + 1] << 16 | rx2[at + k * 4 + 2] << 8 | rx2[at + k * 4 + 3]);
        if ((D(1) & 0x3F) != 0x12)
            throw new InvalidDataException("The net texture is not DXT1.");
        int dataStart = rx2[0x28] << 24 | rx2[0x29] << 16 | rx2[0x2A] << 8 | rx2[0x2B];
        return new Layout(dataStart, ((D(1) >> 6) & 3) == 1, (D(0) >> 31) != 0,
                          (int)(D(2) & 0x1FFF) + 1, (int)((D(2) >> 13) & 0x1FFF) + 1);
    }

    /// <summary>Xenos XGAddress2DTiledOffset for 8-byte DXT1 blocks (bpp log2 = 3).</summary>
    static int TiledOffset(int x, int y, int width)
    {
        const int b = 3;
        int alignedWidth = (width + 31) & ~31;
        int macro = ((x >> 5) + (y >> 5) * (alignedWidth >> 5)) << (b + 7);
        int micro = ((x & 7) + ((y & 6) << 2)) << b;
        int offset = macro + ((micro & ~15) << 1) + (micro & 15) + ((y & 8) << (3 + b)) + ((y & 1) << 4);
        return ((offset & ~511) << 3) + ((offset & 448) << 2) + (offset & 63) + ((y & 16) << 7) +
               (((((y & 8) >> 2) + (x >> 3)) & 3) << 6);
    }

    /// <summary>The top mip level as a 128x128 BGRA image.</summary>
    public static BitmapSource Decode(byte[] rx2)
    {
        var l = Parse(rx2);
        int bw = l.Width / 4, bh = l.Height / 4;
        var pixels = new byte[l.Width * l.Height * 4];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                int src = l.DataStart + (l.Tiled ? TiledOffset(bx, by, Math.Max(bw, 32)) : (by * bw + bx) * 8);
                var blk = new byte[8];
                Array.Copy(rx2, src, blk, 0, 8);
                if (l.Swap)
                    for (int i = 0; i < 8; i += 2) (blk[i], blk[i + 1]) = (blk[i + 1], blk[i]);
                int c0 = blk[0] | blk[1] << 8, c1 = blk[2] | blk[3] << 8;
                uint bits = BitConverter.ToUInt32(blk, 4);
                var pal = Palette(c0, c1);
                for (int py = 0; py < 4; py++)
                    for (int px = 0; px < 4; px++)
                    {
                        var c = pal[(bits >> (2 * (py * 4 + px))) & 3];
                        int o = ((by * 4 + py) * l.Width + bx * 4 + px) * 4;
                        pixels[o] = c.B; pixels[o + 1] = c.G; pixels[o + 2] = c.R; pixels[o + 3] = c.A;
                    }
            }
        var bmp = BitmapSource.Create(l.Width, l.Height, 96, 96, PixelFormats.Bgra32, null, pixels, l.Width * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Replaces the image (and every mip level that fits) in a net texture file.</summary>
    public static byte[] Encode(byte[] template, BitmapSource picture, int maxBytes = int.MaxValue)
    {
        var l = Parse(template);
        var output = (byte[])template.Clone();
        int w = l.Width, h = l.Height, offset = l.DataStart;
        while (w >= 4 && h >= 4)
        {
            int bw = w / 4, bh = h / 4, levelSize = Math.Max(bw, 32) * Math.Max(bh, 32) * 8;
            if (offset + levelSize > output.Length || offset + levelSize - l.DataStart > maxBytes)
                break;
            byte[] px = Pixels(picture, w, h);
            for (int by = 0; by < bh; by++)
                for (int bx = 0; bx < bw; bx++)
                {
                    byte[] blk = EncodeBlock(px, w, bx * 4, by * 4);
                    if (l.Swap)
                        for (int i = 0; i < 8; i += 2) (blk[i], blk[i + 1]) = (blk[i + 1], blk[i]);
                    int dst = offset + (l.Tiled ? TiledOffset(bx, by, Math.Max(bw, 32)) : (by * bw + bx) * 8);
                    Array.Copy(blk, 0, output, dst, 8);
                }
            offset += levelSize;
            if (w == 4 || h == 4)
                break;
            w /= 2; h /= 2;
        }
        return output;
    }

    /// <summary>The picture scaled to w x h as BGRA bytes.</summary>
    static byte[] Pixels(BitmapSource picture, int w, int h)
    {
        var scaled = new TransformedBitmap(new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0),
                                           new ScaleTransform((double)w / picture.PixelWidth, (double)h / picture.PixelHeight));
        var bytes = new byte[w * h * 4];
        var exact = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
        if (exact.PixelWidth == w && exact.PixelHeight == h)
        {
            exact.CopyPixels(bytes, w * 4, 0);
            return bytes;
        }
        // Rounding gave a pixel more or less: copy what overlaps.
        var tmp = new byte[exact.PixelWidth * exact.PixelHeight * 4];
        exact.CopyPixels(tmp, exact.PixelWidth * 4, 0);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int sx = Math.Min(x, exact.PixelWidth - 1), sy = Math.Min(y, exact.PixelHeight - 1);
                Array.Copy(tmp, (sy * exact.PixelWidth + sx) * 4, bytes, (y * w + x) * 4, 4);
            }
        return bytes;
    }

    /// <summary>One opaque DXT1 block: end points are the darkest and brightest pixel.</summary>
    static byte[] EncodeBlock(byte[] px, int width, int x0, int y0)
    {
        var colors = new Color[16];
        for (int i = 0; i < 16; i++)
        {
            int o = ((y0 + i / 4) * width + x0 + i % 4) * 4;
            colors[i] = Color.FromRgb(px[o + 2], px[o + 1], px[o]);
        }
        static int Lum(Color c) => c.R * 3 + c.G * 6 + c.B;
        Color hi = colors.MaxBy(Lum), lo = colors.MinBy(Lum);
        int c0 = To565(hi), c1 = To565(lo);
        if (c0 == c1)
        {
            if (c0 < 0xFFFF) c0++; else c1--;  // c0 > c1 keeps the block opaque
        }
        else if (c0 < c1)
            (c0, c1) = (c1, c0);
        var pal = Palette(c0, c1);
        uint bits = 0;
        for (int i = 0; i < 16; i++)
        {
            int best = 0, bestDist = int.MaxValue;
            for (int k = 0; k < 4; k++)
            {
                int dr = colors[i].R - pal[k].R, dg = colors[i].G - pal[k].G, db = colors[i].B - pal[k].B;
                int dist = dr * dr + dg * dg + db * db;
                if (dist < bestDist) { bestDist = dist; best = k; }
            }
            bits |= (uint)best << (2 * i);
        }
        var blk = new byte[8];
        blk[0] = (byte)c0; blk[1] = (byte)(c0 >> 8); blk[2] = (byte)c1; blk[3] = (byte)(c1 >> 8);
        BitConverter.GetBytes(bits).CopyTo(blk, 4);
        return blk;
    }

    static int To565(Color c) => (c.R * 31 + 127) / 255 << 11 | (c.G * 63 + 127) / 255 << 5 | (c.B * 31 + 127) / 255;

    static Color From565(int c) =>
        Color.FromRgb((byte)(((c >> 11) & 31) * 255 / 31), (byte)(((c >> 5) & 63) * 255 / 63), (byte)((c & 31) * 255 / 31));

    static Color[] Palette(int c0, int c1)
    {
        Color a = From565(c0), b = From565(c1);
        Color Mix(int wa, int wb, int d) => Color.FromRgb((byte)((a.R * wa + b.R * wb) / d),
                                                          (byte)((a.G * wa + b.G * wb) / d), (byte)((a.B * wa + b.B * wb) / d));
        return c0 > c1
            ? new[] { a, b, Mix(2, 1, 3), Mix(1, 2, 3) }
            : new[] { a, b, Mix(1, 1, 2), Color.FromArgb(0, 0, 0, 0) };
    }

    /// <summary>
    /// Puts the given texture files in data7 (null removes them again), keeping
    /// any other files a mod put there.
    /// </summary>
    public static void WriteMod(string dataFolder, IReadOnlyList<byte[]>? textures)
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        var names = Enumerable.Range(0, Count).Select(FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = new List<(string, byte[])>();
        if (File.Exists(path))
            foreach (var e in BigArchive.Entries(path))
                if (!names.Contains(e.Name))
                    files.Add((e.Name, BigArchive.Read(path, e)));
        if (textures != null)
            for (int n = 0; n < Count; n++)
                files.Add((FileName(n), textures[n]));
        if (files.Count == 0)
        {
            File.Delete(path);
            File.Delete(Path.ChangeExtension(path, ".bh"));
            return;
        }
        BigArchive.Write(path, files);
    }
}
