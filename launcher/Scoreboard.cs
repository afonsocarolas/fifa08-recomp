using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Fifa08Launcher;

/// <summary>
/// The in-match scoreboard: data/ui/game/overlays/overlay_2.big (in data1), a
/// BIGF archive of the scoreboard's Flash parts; entry "2" is its 284x96 DXT5
/// texture (Xenos tiled, 16-bit swapped): a see-through "EA SPORTS" strip on
/// the left (x 0..22) and the black, 30% opaque bars the teams, score and
/// clock are drawn on (x 24..). The bars can take a colour and the strip the
/// player's logo; the changed archive goes in data7.
/// </summary>
public static class Scoreboard
{
    const string FileName = "data/ui/game/overlays/overlay_2.big";

    public static readonly (string name, byte r, byte g, byte b)[] Colors =
    {
        ("Original", 0, 0, 0),
        ("Red", 200, 30, 40), ("Blue", 30, 80, 210), ("Green", 25, 140, 60), ("Gold", 210, 160, 30),
        ("Purple", 120, 40, 180), ("Pink", 220, 70, 150), ("Christmas", 180, 20, 30),
    };

    static uint BE(byte[] d, int at) => (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]);

    /// <summary>Writes the scoreboard (colour 0 and no logo removes it again), keeping other data7 files.</summary>
    public static void WriteMod(string dataFolder, int color, string logoPath, string fullPicture = "")
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        var files = new List<(string, byte[])>();
        if (File.Exists(path))
            foreach (var e in BigArchive.Entries(path))
                if (!e.Name.Equals(FileName, StringComparison.OrdinalIgnoreCase))
                    files.Add((e.Name, BigArchive.Read(path, e)));
        if (color > 0 || logoPath.Length > 0 || fullPicture.Length > 0)
        {
            byte[] big = BigArchive.Find(dataFolder, FileName, withMods: false)
                         ?? throw new FileNotFoundException("The scoreboard file was not found in the game files.");
            files.Add((FileName, Paint(big, color, logoPath, fullPicture)));
        }
        if (files.Count == 0)
        {
            File.Delete(path);
            File.Delete(Path.ChangeExtension(path, ".bh"));
            return;
        }
        BigArchive.Write(path, files);
    }

    /// <summary>The archive with entry "2" (the texture) repainted in place (same size).</summary>
    static byte[] Paint(byte[] big, int color, string logoPath, string fullPicture)
    {
        if (big[0] != 'B' || big[1] != 'I' || big[2] != 'G')
            throw new InvalidDataException("The scoreboard file is not the expected archive.");
        int count = (int)BE(big, 8), at = 16;
        int texOffset = -1, texSize = 0;
        for (int i = 0; i < count; i++)
        {
            int offset = (int)BE(big, at), size = (int)BE(big, at + 4);
            at += 8;
            int end = Array.IndexOf(big, (byte)0, at);
            string name = System.Text.Encoding.ASCII.GetString(big, at, end - at);
            at = end + 1;
            if (name == "2")
                (texOffset, texSize) = (offset, size);
        }
        if (texOffset < 0)
            throw new InvalidDataException("The scoreboard texture was not found.");
        var tex = new byte[texSize];
        Array.Copy(big, texOffset, tex, 0, texSize);

        var (w, h, start) = Layout(tex);
        byte[] rgba = Decode(tex, w, h, start);
        if (fullPicture.Length > 0)
            DrawWhole(rgba, w, h, fullPicture);
        else if (color > 0 && color < Colors.Length)
            Tint(rgba, w, h, Colors[color]);
        if (logoPath.Length > 0)
            DrawLogo(rgba, w, h, logoPath);
        Encode(tex, w, h, start, rgba);

        var output = (byte[])big.Clone();
        Array.Copy(tex, 0, output, texOffset, texSize);
        return output;
    }

    static (int w, int h, int start) Layout(byte[] tex)
    {
        byte[] marker = { 0xFF, 0xFF, 0, 0, 0xFF, 0xFF, 0, 0 };
        int f = -1;
        for (int i = 0; i + 32 <= Math.Min(tex.Length, 0x1000); i += 4)
            if (tex.AsSpan(i, 8).SequenceEqual(marker)) { f = i + 8; break; }
        if (f < 0 || (BE(tex, f + 4) & 0x3F) != 0x14)
            throw new InvalidDataException("The scoreboard texture is not in the expected format.");
        int w = (int)(BE(tex, f + 8) & 0x1FFF) + 1, h = (int)((BE(tex, f + 8) >> 13) & 0x1FFF) + 1;
        return (w, h, (int)BE(tex, 0x28));
    }

    /// <summary>Xenos XGAddress2DTiledOffset for 16-byte blocks (bpp log2 = 4), in bytes.</summary>
    static int Tiled(int x, int y, int width)
    {
        const int b = 4;
        int alignedWidth = (width + 31) & ~31;
        int macro = ((x >> 5) + (y >> 5) * (alignedWidth >> 5)) << (b + 7);
        int micro = ((x & 7) + ((y & 6) << 2)) << b;
        int offset = macro + ((micro & ~15) << 1) + (micro & 15) + ((y & 8) << (3 + b)) + ((y & 1) << 4);
        return ((offset & ~511) << 3) + ((offset & 448) << 2) + (offset & 63) + ((y & 16) << 7) +
               (((((y & 8) >> 2) + (x >> 3)) & 3) << 6);
    }

    static byte[] Block(byte[] tex, int start, int bx, int by, int bw)
    {
        var blk = new byte[16];
        Array.Copy(tex, start + Tiled(bx, by, Math.Max(bw, 32)), blk, 0, 16);
        for (int k = 0; k < 16; k += 2)
            (blk[k], blk[k + 1]) = (blk[k + 1], blk[k]);
        return blk;
    }

    static (int r, int g, int b) From565(int c) =>
        (((c >> 11) & 31) * 255 / 31, ((c >> 5) & 63) * 255 / 63, (c & 31) * 255 / 31);

    static int To565(int r, int g, int b) =>
        (r * 31 + 127) / 255 << 11 | (g * 63 + 127) / 255 << 5 | (b * 31 + 127) / 255;

    static byte[] Decode(byte[] tex, int w, int h, int start)
    {
        int bw = (w + 3) / 4, bh = (h + 3) / 4;
        var rgba = new byte[bw * 4 * bh * 4 * 4];
        int stride = bw * 4;
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                byte[] blk = Block(tex, start, bx, by, bw);
                int a0 = blk[0], a1 = blk[1];
                ulong abits = 0;
                for (int k = 0; k < 6; k++)
                    abits |= (ulong)blk[2 + k] << (8 * k);
                var alpha = new int[8];
                alpha[0] = a0;
                alpha[1] = a1;
                if (a0 > a1)
                    for (int k = 1; k < 7; k++) alpha[k + 1] = (a0 * (7 - k) + a1 * k) / 7;
                else
                {
                    for (int k = 1; k < 5; k++) alpha[k + 1] = (a0 * (5 - k) + a1 * k) / 5;
                    alpha[6] = 0;
                    alpha[7] = 255;
                }
                int c0 = blk[8] | blk[9] << 8, c1 = blk[10] | blk[11] << 8;
                uint bits = BitConverter.ToUInt32(blk, 12);
                var p0 = From565(c0);
                var p1 = From565(c1);
                var pal = new (int r, int g, int b)[]
                {
                    p0, p1, ((2 * p0.r + p1.r) / 3, (2 * p0.g + p1.g) / 3, (2 * p0.b + p1.b) / 3),
                    ((p0.r + 2 * p1.r) / 3, (p0.g + 2 * p1.g) / 3, (p0.b + 2 * p1.b) / 3),
                };
                for (int k = 0; k < 16; k++)
                {
                    var (r, g, b) = pal[(bits >> (2 * k)) & 3];
                    int o = ((by * 4 + k / 4) * stride + bx * 4 + k % 4) * 4;
                    rgba[o] = (byte)r; rgba[o + 1] = (byte)g; rgba[o + 2] = (byte)b;
                    rgba[o + 3] = (byte)alpha[(int)((abits >> (3 * k)) & 7)];
                }
            }
        return rgba;
    }

    static void Encode(byte[] tex, int w, int h, int start, byte[] rgba)
    {
        int bw = (w + 3) / 4, bh = (h + 3) / 4, stride = bw * 4;
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                var px = new (int r, int g, int b, int a)[16];
                for (int k = 0; k < 16; k++)
                {
                    int o = ((by * 4 + k / 4) * stride + bx * 4 + k % 4) * 4;
                    px[k] = (rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]);
                }
                var blk = new byte[16];
                // Alpha: 8 levels between the block's highest and lowest.
                int amax = px.Max(p => p.a), amin = px.Min(p => p.a);
                if (amax == amin) { if (amax < 255) amax++; else amin--; }
                blk[0] = (byte)amax;
                blk[1] = (byte)amin;
                var levels = new int[8];
                levels[0] = amax;
                levels[1] = amin;
                for (int k = 1; k < 7; k++) levels[k + 1] = (amax * (7 - k) + amin * k) / 7;
                ulong abits = 0;
                for (int k = 0; k < 16; k++)
                {
                    int best = 0;
                    for (int l = 1; l < 8; l++)
                        if (Math.Abs(levels[l] - px[k].a) < Math.Abs(levels[best] - px[k].a)) best = l;
                    abits |= (ulong)best << (3 * k);
                }
                for (int k = 0; k < 6; k++)
                    blk[2 + k] = (byte)(abits >> (8 * k));
                // Colour: the darkest and brightest of the visible pixels.
                var seen = px.Where(p => p.a > 0).DefaultIfEmpty(px[0]).ToArray();
                static int Lum((int r, int g, int b, int a) p) => p.r * 3 + p.g * 6 + p.b;
                var hi = seen.MaxBy(Lum);
                var lo = seen.MinBy(Lum);
                int c0 = To565(hi.r, hi.g, hi.b), c1 = To565(lo.r, lo.g, lo.b);
                if (c0 < c1) (c0, c1) = (c1, c0);
                var p0 = From565(c0);
                var p1 = From565(c1);
                var pal = new (int r, int g, int b)[]
                {
                    p0, p1, ((2 * p0.r + p1.r) / 3, (2 * p0.g + p1.g) / 3, (2 * p0.b + p1.b) / 3),
                    ((p0.r + 2 * p1.r) / 3, (p0.g + 2 * p1.g) / 3, (p0.b + 2 * p1.b) / 3),
                };
                uint bits = 0;
                for (int k = 0; k < 16; k++)
                {
                    int best = 0, bestDist = int.MaxValue;
                    for (int l = 0; l < 4; l++)
                    {
                        int dr = px[k].r - pal[l].r, dg = px[k].g - pal[l].g, db = px[k].b - pal[l].b;
                        int dist = dr * dr + dg * dg + db * db;
                        if (dist < bestDist) { bestDist = dist; best = l; }
                    }
                    bits |= (uint)best << (2 * k);
                }
                blk[8] = (byte)c0; blk[9] = (byte)(c0 >> 8); blk[10] = (byte)c1; blk[11] = (byte)(c1 >> 8);
                BitConverter.GetBytes(bits).CopyTo(blk, 12);
                for (int k = 0; k < 16; k += 2)
                    (blk[k], blk[k + 1]) = (blk[k + 1], blk[k]);
                Array.Copy(blk, 0, tex, start + Tiled(bx, by, Math.Max(bw, 32)), 16);
            }
    }

    /// <summary>The dark bars take the colour (and more cover, so it shows); white stays white.</summary>
    static void Tint(byte[] rgba, int w, int h, (string, byte r, byte g, byte b) c)
    {
        for (int o = 0; o < rgba.Length; o += 4)
        {
            if (rgba[o + 3] == 0)
                continue;
            double lum = (rgba[o] * 0.3 + rgba[o + 1] * 0.59 + rgba[o + 2] * 0.11) / 255;
            rgba[o] = (byte)(c.r + (255 - c.r) * lum);
            rgba[o + 1] = (byte)(c.g + (255 - c.g) * lum);
            rgba[o + 2] = (byte)(c.b + (255 - c.b) * lum);
            if (lum < 0.3 && rgba[o + 3] < 200)
                rgba[o + 3] = (byte)Math.Min(255, rgba[o + 3] * 2 + 40);
        }
    }

    /// <summary>
    /// A whole scoreboard drawn by the player, stretched to the texture
    /// (284 x 96; a drawing at 3x that size fits exactly). Its own see-through
    /// parts stay see-through, and so does the dark green the launcher's
    /// preview put behind the scoreboard (40, 90, 40), so it can be painted over.
    /// </summary>
    static void DrawWhole(byte[] rgba, int w, int h, string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("The scoreboard picture was not found: " + path);
        var picture = new BitmapImage();
        picture.BeginInit();
        picture.CacheOption = BitmapCacheOption.OnLoad;
        picture.UriSource = new Uri(path);
        picture.EndInit();
        picture.Freeze();
        var scaled = new FormatConvertedBitmap(
            new TransformedBitmap(picture, new ScaleTransform((double)w / picture.PixelWidth, (double)h / picture.PixelHeight)),
            PixelFormats.Bgra32, null, 0);
        int sw = Math.Min(scaled.PixelWidth, w), sh = Math.Min(scaled.PixelHeight, h);
        var px = new byte[scaled.PixelWidth * scaled.PixelHeight * 4];
        scaled.CopyPixels(px, scaled.PixelWidth * 4, 0);
        int stride = (w + 3) / 4 * 4;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int o = (y * stride + x) * 4;
                if (x >= sw || y >= sh)
                {
                    rgba[o + 3] = 0;
                    continue;
                }
                int s = (y * scaled.PixelWidth + x) * 4;
                byte b = px[s], g = px[s + 1], r = px[s + 2], a = px[s + 3];
                bool backdrop = Math.Abs(r - 40) + Math.Abs(g - 90) + Math.Abs(b - 40) < 36;
                rgba[o] = r; rgba[o + 1] = g; rgba[o + 2] = b;
                rgba[o + 3] = backdrop ? (byte)0 : (byte)(a * 235 / 255);
            }
    }

    /// <summary>The logo in the strip on the left (x 0..22, full height), instead of "EA SPORTS".</summary>
    static void DrawLogo(byte[] rgba, int w, int h, string logoPath)
    {
        if (!File.Exists(logoPath))
            throw new FileNotFoundException("The scoreboard logo was not found: " + logoPath);
        var picture = new BitmapImage();
        picture.BeginInit();
        picture.CacheOption = BitmapCacheOption.OnLoad;
        picture.UriSource = new Uri(logoPath);
        picture.EndInit();
        picture.Freeze();
        const int stripW = 23;
        int stride = (w + 3) / 4 * 4;
        // Fit the logo into the strip, keeping its shape.
        double scale = Math.Min((double)stripW / picture.PixelWidth, (double)h / picture.PixelHeight);
        int lw = Math.Max(1, (int)(picture.PixelWidth * scale)), lh = Math.Max(1, (int)(picture.PixelHeight * scale));
        var scaled = new FormatConvertedBitmap(
            new TransformedBitmap(picture, new ScaleTransform((double)lw / picture.PixelWidth, (double)lh / picture.PixelHeight)),
            PixelFormats.Bgra32, null, 0);
        lw = scaled.PixelWidth;
        lh = scaled.PixelHeight;
        var logo = new byte[lw * lh * 4];
        scaled.CopyPixels(logo, lw * 4, 0);
        int x0 = (stripW - lw) / 2, y0 = (h - lh) / 2;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < stripW; x++)
            {
                int o = (y * stride + x) * 4;
                rgba[o + 3] = 0;  // clear "EA SPORTS"
                int lx = x - x0, ly = y - y0;
                if (lx < 0 || ly < 0 || lx >= lw || ly >= lh)
                    continue;
                int s = (ly * lw + lx) * 4;
                rgba[o] = logo[s + 2]; rgba[o + 1] = logo[s + 1]; rgba[o + 2] = logo[s]; rgba[o + 3] = logo[s + 3];
            }
    }
}
