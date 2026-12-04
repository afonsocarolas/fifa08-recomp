using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Fifa08Launcher;

/// <summary>
/// FIFA Soccer 2005 (PC) fans in the stands, from the crowd picture zip the
/// player downloaded themselves ("Crowd (Day)": strips of fans, hi00-09 and
/// lo00-03). Nothing of FIFA 2005 comes with the launcher. Each of FIFA 08's
/// 3D fans (data/sceneassets/crowd/crowd_0_N_M.rx2) gets one FIFA 2005 fan,
/// cut from the strips, as its texture, put on from the front. The copies go in data7.
/// </summary>
public static class CrowdLook
{
    static readonly Regex Model = new(@"^data/sceneassets/crowd/crowd_0_(\d)_(\d)\.rx2$", RegexOptions.IgnoreCase);
    static readonly Regex Texture = new(@"^data/sceneassets/crowd/crowd_0_(\d)_(\d)_textures\.rx2$", RegexOptions.IgnoreCase);

    static bool IsOurs(string name) => Model.IsMatch(name) || Texture.IsMatch(name);

    public static bool IsOn(string dataFolder)
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        return File.Exists(path) && BigArchive.Entries(path).Any(e => IsOurs(e.Name));
    }

    /// <summary>Makes the FIFA 2005 crowd from the zip; throws with a message a player can read.</summary>
    public static void Build(string zipPath, string dataFolder)
    {
        var fans = Fans(zipPath);
        var files = new List<(string, byte[])>();
        int next = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int n = 0; n <= 6; n++)
        {
            string big = Path.Combine(dataFolder, $"data{n}.big");
            if (!File.Exists(big))
                continue;
            foreach (var e in BigArchive.Entries(big))
            {
                if (!seen.Add(e.Name))
                    continue;
                if (Model.IsMatch(e.Name))
                    files.Add((e.Name, Project(BigArchive.Read(big, e))));
                else if (Texture.IsMatch(e.Name))
                    files.Add((e.Name, Paint(BigArchive.Read(big, e), fans[next++ % fans.Count])));
            }
        }
        if (files.Count == 0)
            throw new InvalidDataException("FIFA 08's crowd files were not found in the game files folder.");
        WriteMod(dataFolder, files);
    }

    /// <summary>Takes the FIFA 2005 fans out of data7 again (FIFA 08's own fans come back).</summary>
    public static void Remove(string dataFolder) => WriteMod(dataFolder, new());

    static void WriteMod(string dataFolder, List<(string, byte[])> ours)
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        var files = new List<(string, byte[])>();
        if (File.Exists(path))
            foreach (var e in BigArchive.Entries(path))
                if (!IsOurs(e.Name))
                    files.Add((e.Name, BigArchive.Read(path, e)));
        files.AddRange(ours);
        if (files.Count == 0)
        {
            File.Delete(path);
            File.Delete(Path.ChangeExtension(path, ".bh"));
            return;
        }
        BigArchive.Write(path, files);
    }

    // ---- The fans: standing people from the front row of the "hi" strips ----

    const int StripWidth = 512, StripHeight = 128;
    const int FanWidth = 32, FanTop = 36;            // one fan in a strip (front row, head to feet)
    const int Size = 256;                            // the crowd textures are 256 x 256

    /// <summary>Every front-row fan, as a 256 x 256 BGRA picture filling the texture.</summary>
    static List<byte[]> Fans(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var fans = new List<byte[]>();
        foreach (string name in new[] { "hi00.png", "hi05.png" })
        {
            var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException("This is not the FIFA Soccer 2005 \"Crowd (Day)\" zip.");
            var data = new MemoryStream();
            using (var s = entry.Open())
                s.CopyTo(data);
            data.Position = 0;
            var bmp = new FormatConvertedBitmap(BitmapFrame.Create(data, BitmapCreateOptions.None, BitmapCacheOption.OnLoad),
                                                PixelFormats.Bgra32, null, 0);
            if (bmp.PixelWidth != StripWidth || bmp.PixelHeight != StripHeight)
                throw new InvalidDataException("This is not the FIFA Soccer 2005 \"Crowd (Day)\" zip.");
            var px = new byte[StripWidth * StripHeight * 4];
            bmp.CopyPixels(px, StripWidth * 4, 0);
            for (int x0 = 0; x0 + FanWidth <= StripWidth; x0 += FanWidth)
            {
                var fan = Cut(px, x0, FanTop, FanWidth, StripHeight - FanTop);
                if (fan != null)
                    fans.Add(fan);
            }
        }
        if (fans.Count == 0)
            throw new InvalidDataException("No fans found in the zip.");
        return fans;
    }

    /// <summary>
    /// One fan scaled to the whole texture, or null if that part of the strip
    /// is mostly empty. See-through pixels take the colour of the nearest solid
    /// pixel in their row (the 3D fan has no holes).
    /// </summary>
    static byte[]? Cut(byte[] strip, int x0, int y0, int w, int h)
    {
        int solid = 0;
        for (int y = y0; y < y0 + h; y++)
            for (int x = x0; x < x0 + w; x++)
                if (strip[(y * StripWidth + x) * 4 + 3] > 128)
                    solid++;
        if (solid < w * h / 3)
            return null;
        var output = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
        {
            int sy = y0 + y * h / Size;
            for (int x = 0; x < Size; x++)
            {
                int sx = x0 + x * w / Size, best = -1;
                for (int d = 0; d < StripWidth && best < 0; d++)
                    foreach (int cx in new[] { sx - d, sx + d })
                        if (cx >= 0 && cx < StripWidth && strip[(sy * StripWidth + cx) * 4 + 3] > 128) { best = cx; break; }
                if (best >= 0)
                    Array.Copy(strip, (sy * StripWidth + best) * 4, output, (y * Size + x) * 4, 3);
                output[(y * Size + x) * 4 + 3] = 255;
            }
        }
        return output;
    }

    // ---- The model: FIFA 08's 3D fan, with the picture put on from the front ----

    // How much of the fan (in the model's centimetres, y up) the picture covers.
    const float PictureWidth = 64, PictureHeight = 180;

    static uint D(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);

    static void H(byte[] b, int at, float v)
    {
        ushort h = BitConverter.HalfToUInt16Bits((Half)v);
        b[at] = (byte)(h >> 8);
        b[at + 1] = (byte)h;
    }

    /// <summary>
    /// The fan model with new texture coordinates: the picture is projected
    /// onto the body from the front, so the 3D fan wears the FIFA 2005 fan
    /// (and still sits, stands and cheers like before).
    /// </summary>
    static byte[] Project(byte[] rx2)
    {
        const int Stride = 28;
        var b = (byte[])rx2.Clone();
        int table = (int)D(b, 0x30), count = (int)D(b, 0x20);
        var res = new List<(int off, int size)>();
        for (int i = 0; i < count; i++)
        {
            int at = table + i * 24;
            if (D(b, at + 20) == 0x10031)
                res.Add(((int)D(b, at), (int)D(b, at + 8)));
        }
        if (res.Count != 2)
            throw new InvalidDataException("Unexpected crowd model.");
        var (vbOff, vbSize) = res[0];
        var (ibOff, ibSize) = res[1];
        int data = b.Length - (ibOff + ibSize);
        if (data <= 0 || data % 0x1000 != 0)
            throw new InvalidDataException("Unexpected crowd model.");
        float Get(int at) => (float)BitConverter.UInt16BitsToHalf((ushort)(b[at] << 8 | b[at + 1]));
        for (int i = 0; i < vbSize / Stride; i++)
        {
            int at = data + vbOff + i * Stride;
            float x = Get(at), y = Get(at + 2);
            H(b, at + 16, Math.Clamp(0.5f + x / PictureWidth, 0.002f, 0.998f));
            H(b, at + 18, Math.Clamp(1 - y / PictureHeight, 0.002f, 0.998f));
        }
        return b;
    }

    // ---- The texture: DXT1 with see-through pixels, every mip level ----

    /// <summary>The crowd texture file with its picture (and mip levels) replaced by the fan.</summary>
    static byte[] Paint(byte[] rx2, byte[] fan)
    {
        byte[] marker = { 0xFF, 0xFF, 0, 0, 0xFF, 0xFF, 0, 0 };
        int fc = -1;
        for (int i = 0; i + marker.Length <= rx2.Length; i += 4)
            if (rx2.AsSpan(i, marker.Length).SequenceEqual(marker)) { fc = i + 8; break; }
        if (fc < 0)
            throw new InvalidDataException("Unexpected crowd texture.");
        uint F(int k) => D(rx2, fc + k * 4);
        if ((F(1) & 0x3F) != 0x12)
            throw new InvalidDataException("Unexpected crowd texture.");
        bool tiled = (F(0) >> 31) != 0, swap = ((F(1) >> 6) & 3) == 1;
        int width = (int)(F(2) & 0x1FFF) + 1, height = (int)((F(2) >> 13) & 0x1FFF) + 1;
        if (width != Size || height != Size)
            throw new InvalidDataException("Unexpected crowd texture.");
        int start = (int)D(rx2, 0x28);

        var output = (byte[])rx2.Clone();
        byte[] px = fan;
        int w = Size, offset = start;
        while (w >= 4)
        {
            int bw = w / 4, levelSize = Math.Max(bw, 32) * Math.Max(bw, 32) * 8;
            if (offset + levelSize > output.Length)
                break;
            for (int by = 0; by < bw; by++)
                for (int bx = 0; bx < bw; bx++)
                {
                    byte[] blk = EncodeBlock(px, w, bx * 4, by * 4);
                    if (swap)
                        for (int i = 0; i < 8; i += 2) (blk[i], blk[i + 1]) = (blk[i + 1], blk[i]);
                    int dst = offset + (tiled ? TiledOffset(bx, by, Math.Max(bw, 32)) : (by * bw + bx) * 8);
                    Array.Copy(blk, 0, output, dst, 8);
                }
            offset += levelSize;
            if (w == 4)
                break;
            px = Half(px, w);
            w /= 2;
        }
        return output;
    }

    /// <summary>The picture at half size (colour averaged over the solid pixels).</summary>
    static byte[] Half(byte[] px, int w)
    {
        int h = w / 2;
        var output = new byte[h * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < h; x++)
            {
                int r = 0, g = 0, bl = 0, a = 0, n = 0;
                for (int k = 0; k < 4; k++)
                {
                    int o = ((2 * y + k / 2) * w + 2 * x + k % 2) * 4;
                    a += px[o + 3];
                    if (px[o + 3] > 128) { bl += px[o]; g += px[o + 1]; r += px[o + 2]; n++; }
                }
                int d = ((y * h) + x) * 4;
                if (n > 0) { output[d] = (byte)(bl / n); output[d + 1] = (byte)(g / n); output[d + 2] = (byte)(r / n); }
                output[d + 3] = (byte)(a / 4);
            }
        return output;
    }

    /// <summary>One DXT1 block; see-through pixels use the 3-colour mode's transparent index.</summary>
    static byte[] EncodeBlock(byte[] px, int width, int x0, int y0)
    {
        var colors = new (int r, int g, int b, bool solid)[16];
        bool anyClear = false, anySolid = false;
        for (int i = 0; i < 16; i++)
        {
            int o = ((y0 + i / 4) * width + x0 + i % 4) * 4;
            bool solid = px[o + 3] > 128;
            colors[i] = (px[o + 2], px[o + 1], px[o], solid);
            anyClear |= !solid;
            anySolid |= solid;
        }
        var blk = new byte[8];
        if (!anySolid)
        {
            // c0 <= c1 (both 0) and every index 3: fully see-through.
            for (int i = 4; i < 8; i++) blk[i] = 0xFF;
            return blk;
        }
        static int Lum((int r, int g, int b, bool s) c) => c.r * 3 + c.g * 6 + c.b;
        var solidOnes = colors.Where(c => c.solid).ToArray();
        var hi = solidOnes.MaxBy(Lum);
        var lo = solidOnes.MinBy(Lum);
        int c0 = To565(hi.r, hi.g, hi.b), c1 = To565(lo.r, lo.g, lo.b);
        if (anyClear)
        {
            if (c0 > c1) (c0, c1) = (c1, c0);       // c0 <= c1: 3 colours + see-through
        }
        else
        {
            if (c0 == c1) { if (c0 < 0xFFFF) c0++; else c1--; }
            if (c0 < c1) (c0, c1) = (c1, c0);       // c0 > c1: 4 colours, opaque
        }
        var pal = Palette(c0, c1);
        uint bits = 0;
        for (int i = 0; i < 16; i++)
        {
            int best = 3;
            if (colors[i].solid)
            {
                int bestDist = int.MaxValue;
                for (int k = 0; k < (c0 > c1 ? 4 : 3); k++)
                {
                    int dr = colors[i].r - pal[k].r, dg = colors[i].g - pal[k].g, db = colors[i].b - pal[k].b;
                    int dist = dr * dr + dg * dg + db * db;
                    if (dist < bestDist) { bestDist = dist; best = k; }
                }
            }
            bits |= (uint)best << (2 * i);
        }
        blk[0] = (byte)c0; blk[1] = (byte)(c0 >> 8); blk[2] = (byte)c1; blk[3] = (byte)(c1 >> 8);
        BitConverter.GetBytes(bits).CopyTo(blk, 4);
        return blk;
    }

    static int To565(int r, int g, int b) => (r * 31 + 127) / 255 << 11 | (g * 63 + 127) / 255 << 5 | (b * 31 + 127) / 255;

    static (int r, int g, int b)[] Palette(int c0, int c1)
    {
        (int r, int g, int b) Rgb(int c) => (((c >> 11) & 31) * 255 / 31, ((c >> 5) & 63) * 255 / 63, (c & 31) * 255 / 31);
        var a = Rgb(c0);
        var b = Rgb(c1);
        (int, int, int) Mix(int wa, int wb, int d) => ((a.r * wa + b.r * wb) / d, (a.g * wa + b.g * wb) / d, (a.b * wa + b.b * wb) / d);
        return c0 > c1
            ? new[] { a, b, Mix(2, 1, 3), Mix(1, 2, 3) }
            : new[] { a, b, Mix(1, 1, 2), (0, 0, 0) };
    }

    /// <summary>Xenos XGAddress2DTiledOffset for 8-byte DXT1 blocks (as in NetTexture).</summary>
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
}
