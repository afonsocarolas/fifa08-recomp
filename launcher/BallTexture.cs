using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Fifa08Launcher;

/// <summary>
/// Ball colour. Every ball (data/sceneassets/ball/ball_N_textures.rx2) holds a
/// 512x512 DXT1 colour map ("ball_N_cm") and then a normal map. The colour map
/// is tinted by multiplying both end colours of every DXT1 block, so white
/// parts take the colour and dark parts stay dark; the copies go in data7.
/// </summary>
public static class BallTexture
{
    public static readonly (string name, byte r, byte g, byte b)[] Colors =
    {
        ("Original", 255, 255, 255),
        ("Red", 235, 40, 40),
        ("Orange", 255, 140, 20),
        ("Yellow", 255, 225, 30),
        ("Green", 40, 200, 70),
        ("Blue", 40, 110, 255),
        ("Purple", 150, 60, 230),
        ("Pink", 255, 105, 180),
        ("Black", 60, 60, 60),
        ("Rainbow", 0, 0, 0),  // stripes of every colour across the texture
        // Added later: kept after Rainbow so saved choices keep their index.
        ("Gold", 255, 196, 40),
        ("Silver", 205, 210, 220),
        ("Chrome", 0, 0, 1),  // the browser logo's red, yellow, green and blue, in bands
        ("My picture...", 0, 0, 2),  // the player's own picture, wrapped on the ball
        ("Christmas", 0, 0, 3),  // candy-cane red, white and green bands
        ("Tennis ball", 0, 0, 4),  // fuzzy yellow-green with a curving white seam
        ("Smiley face", 0, 0, 5),  // sunny yellow with a smiley face on each side
        ("Space stars (USA '94 style)", 0, 0, 6),  // white with black three-fin swirls full of little stars
    };

    // RGB565 of the tennis ball's yellow-green (205, 228, 45).
    const int TennisColor = (205 * 31 / 255) << 11 | (228 * 63 / 255) << 5 | (45 * 31 / 255);

    static bool IsTennis(int color) => color >= 0 && color < Colors.Length && Colors[color] is (_, 0, 0, 4);

    // RGB565 of the smiley's sunny yellow (255, 214, 0).
    const int SmileyColor = (255 * 31 / 255) << 11 | (214 * 63 / 255) << 5 | 0;

    static bool IsSmiley(int color) => color >= 0 && color < Colors.Length && Colors[color] is (_, 0, 0, 5);

    // RGB565 of the 1994-style ball seen from far away: white with a little grey from the swirls (205, 205, 210).
    const int QuestraColor = (205 * 31 / 255) << 11 | (205 * 63 / 255) << 5 | (210 * 31 / 255);

    static bool IsQuestra(int color) => color >= 0 && color < Colors.Length && Colors[color] is (_, 0, 0, 6);

    /// <summary>
    /// A 1994-style ball, 512 x 512 (our own drawing, no logos): white with
    /// small black three-fin swirls around a ring, sprinkled with little white
    /// stars. Small motifs in a grid, like the smiley ball, so the ball's
    /// panels don't cut them up.
    /// </summary>
    static System.Windows.Media.Imaging.BitmapSource QuestraPicture()
    {
        const int Size = 512, Cell = 128;
        const double Scale = Cell * 0.47;
        var random = new Random(1994);
        var stars = new (double x, double y, int size)[40];
        for (int i = 0; i < stars.Length; i++)
            stars[i] = (random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1, random.Next(3) == 0 ? 2 : 1);
        var px = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int row = y / Cell;
                int sx = (x + (row % 2) * Cell / 2) % Size;
                double cx = (sx % Cell - Cell / 2.0) / Scale, cy = (y % Cell - Cell / 2.0) / Scale;
                double r = Math.Sqrt(cx * cx + cy * cy), turn = Math.Atan2(cy, cx) - 0.9 * r;
                bool fin = r > 0.30 && r < 1.0 && Math.Cos(3 * turn) > 0.05 + 0.9 * Math.Pow(r - 0.3, 1.5);
                bool ring = r > 0.22 && r < 0.28;
                (byte r, byte g, byte b) c = (250, 250, 250);
                if (fin || ring)
                {
                    c = (18, 18, 22);
                    foreach (var (stx, sty, size) in stars)
                    {
                        double dx = Math.Abs(cx - stx) * Scale, dy = Math.Abs(cy - sty) * Scale;
                        if ((dx < size + 0.5 && dy < 0.6) || (dy < size + 0.5 && dx < 0.6))
                        {
                            c = (225, 228, 240);
                            break;
                        }
                    }
                }
                int o = (y * Size + x) * 4;
                px[o] = c.b; px[o + 1] = c.g; px[o + 2] = c.r; px[o + 3] = 255;
            }
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(Size, Size, 96, 96,
            System.Windows.Media.PixelFormats.Bgra32, null, px, Size * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>
    /// A smiley face ball, 512 x 512: sunny yellow covered in small smiley
    /// faces. The ball's picture is cut into patches (its panels), so one big
    /// face would be split up; small ones in a grid stay whole.
    /// </summary>
    static System.Windows.Media.Imaging.BitmapSource SmileyPicture()
    {
        const int Size = 512;
        var px = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                // A 4 x 4 grid of faces; every other row shifted by half a face.
                const int Cell = 128;
                int row = y / Cell;
                int sx = (x + (row % 2) * Cell / 2) % Size;
                // Face coordinates: -1..1 across the face, y down.
                double fx = (sx % Cell - Cell / 2.0) / (Cell * 0.4), fy = (y % Cell - Cell / 2.0) / (Cell * 0.4);
                // Small oval eyes, the right one a little bigger (like the 1963 original).
                double ex = fx < 0 ? fx + 0.33 : fx - 0.33, eh = fx < 0 ? 0.17 : 0.19;
                bool eye = Math.Abs(fx) < 0.6 && (ex * ex) / (0.08 * 0.08) + ((fy + 0.3) * (fy + 0.3)) / (eh * eh) <= 1;
                // The smile: a curved band below the eyes, a bit thicker on the right.
                double d = Math.Sqrt(fx * fx + (fy + 0.3) * (fy + 0.3));
                bool smile = d > 0.62 && d < 0.74 + 0.05 * Math.Max(0, fx) && fy > 0.0 && Math.Abs(fx) < 0.68;
                bool black = eye || smile;
                int o = (y * Size + x) * 4;
                (byte r, byte g, byte b) c = black ? ((byte)25, (byte)25, (byte)25) : ((byte)255, (byte)214, (byte)0);
                px[o] = c.b; px[o + 1] = c.g; px[o + 2] = c.r; px[o + 3] = 255;
            }
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(Size, Size, 96, 96,
            System.Windows.Media.PixelFormats.Bgra32, null, px, Size * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>A tennis ball's cover, 512 x 512, for wrapping on the ball like a picture.</summary>
    static System.Windows.Media.Imaging.BitmapSource TennisPicture()
    {
        const int Size = 512;
        var px = new byte[Size * Size * 4];
        var random = new Random(8);
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                double u = (double)x / Size, v = (double)y / Size;
                // The seam: one wavy line around the ball, up and down twice.
                double seam = 0.5 + 0.27 * Math.Sin(4 * Math.PI * u);
                bool white = Math.Abs(v - seam) < 0.022;
                double fuzz = 0.88 + 0.12 * random.NextDouble();
                int o = (y * Size + x) * 4;
                (byte r, byte g, byte b) c = white ? ((byte)245, (byte)245, (byte)235)
                    : ((byte)(205 * fuzz), (byte)(228 * fuzz), (byte)(45 * fuzz));
                px[o] = c.b; px[o + 1] = c.g; px[o + 2] = c.r; px[o + 3] = 255;
            }
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(Size, Size, 96, 96,
            System.Windows.Media.PixelFormats.Bgra32, null, px, Size * 4);
        bmp.Freeze();
        return bmp;
    }

    static bool IsRainbow(byte r, byte g, byte b) => r == 0 && g == 0 && b == 0;
    static bool IsChrome(byte r, byte g, byte b) => r == 0 && g == 0 && b == 1;
    public static bool IsPicture(int color) =>
        color >= 0 && color < Colors.Length && Colors[color] is (_, 0, 0, 2);

    static bool IsChristmas(byte r, byte g, byte b) => r == 0 && g == 0 && b == 3;

    static readonly (byte, byte, byte)[] ChristmasColors =
        { (215, 30, 40), (255, 255, 255), (20, 150, 60), (255, 255, 255) };

    static readonly (byte, byte, byte)[] ChromeColors =
        { (219, 68, 55), (244, 180, 0), (15, 157, 88), (66, 133, 244) };

    /// <summary>The colour for a place across the texture (0..1) or a mip block number.</summary>
    static Func<double, (byte, byte, byte)> painter = Hue;

    /// <summary>A bright colour for hue 0..1 (red, yellow, green, cyan, blue, magenta).</summary>
    static (byte, byte, byte) Hue(double h)
    {
        h = (h % 1 + 1) % 1 * 6;
        int i = (int)h;
        double f = h - i;
        byte up = (byte)(255 * f), down = (byte)(255 * (1 - f));
        return i switch
        {
            0 => (255, up, 0), 1 => (down, 255, 0), 2 => (0, 255, up),
            3 => (0, down, 255), 4 => (up, 0, 255), _ => (255, 0, down),
        };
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

    static bool IsBall(string name) =>
        name.StartsWith("data/sceneassets/ball/ball_", StringComparison.OrdinalIgnoreCase) &&
        name.EndsWith("_textures.rx2", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every ball texture file, in the order the game looks (data1 first).</summary>
    static List<(string name, string archive, BigArchive.Entry entry)> Originals(string dataFolder)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<(string, string, BigArchive.Entry)>();
        for (int n = 0; n <= 6; n++)
        {
            string path = Path.Combine(dataFolder, $"data{n}.big");
            if (!File.Exists(path))
                continue;
            foreach (var e in BigArchive.Entries(path))
                if (IsBall(e.Name) && seen.Add(e.Name))
                    list.Add((e.Name, path, e));
        }
        return list;
    }

    static uint D(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);

    /// <summary>Tints the colour map of one (unpacked) ball file; false if it is not laid out as expected.</summary>
    internal static bool Tint(byte[] rx2, byte r, byte g, byte b) =>
        IsChrome(r, g, b) ? Banded(rx2, x => ChromeColors[(int)(x * 4) % 4])
        : IsChristmas(r, g, b) ? Banded(rx2, x => ChristmasColors[(int)(x * 8) % 4])
        : IsRainbow(r, g, b) ? Banded(rx2, x => Hue(3.0 * x))
        : Recolor(rx2, c => Mul(c, r, g, b));

    static bool Banded(byte[] rx2, Func<double, (byte, byte, byte)> colorAt)
    {
        painter = colorAt;
        return Recolor(rx2, null);
    }

    /// <summary>Maps every block of the first (DXT1) texture; null = rainbow by position.</summary>
    static bool Recolor(byte[] rx2, Func<int, int>? map)
    {
        // Fetch constants follow 0xffff0000 0xffff0000; the first is the colour map.
        var fetches = new List<int>();
        byte[] marker = { 0xFF, 0xFF, 0, 0, 0xFF, 0xFF, 0, 0 };
        for (int i = 0; i + 32 <= Math.Min(rx2.Length, 0x1000); i += 4)
            if (rx2.AsSpan(i, 8).SequenceEqual(marker))
                fetches.Add(i + 8);
        if (fetches.Count == 0)
            return false;
        int f = fetches[0];
        if ((D(rx2, f + 4) & 0x3F) != 0x12)
            return false;  // not DXT1
        bool swap = ((D(rx2, f + 4) >> 6) & 3) == 1;
        int w = (int)(D(rx2, f + 8) & 0x1FFF) + 1, h = (int)((D(rx2, f + 8) >> 13) & 0x1FFF) + 1;
        int start = (int)D(rx2, 0x28);
        // Top level, then the mips packed after it (half as much again).
        int level0 = Math.Max(w / 4, 32) * Math.Max(h / 4, 32) * 8;
        int end = Math.Min(rx2.Length, start + level0 + level0 / 2);
        if (start <= 0 || start >= end)
            return false;
        if (map != null)
        {
            for (int at = start; at + 8 <= end; at += 8)
                MapBlock(rx2, at, swap, map);
            return true;
        }
        // Rainbow: the top level by position (the hue runs across the texture,
        // three times), the small mips after it by block number.
        var done = new bool[(end - start) / 8];
        int bw = w / 4, bh = h / 4;
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                int at = start + (bw >= 32 ? TiledOffset(bx, by, bw) : (by * bw + bx) * 8);
                if (at + 8 > end || done[(at - start) / 8])
                    continue;
                var (cr, cg, cb) = painter((double)bx / bw);
                TintBlock(rx2, at, swap, cr, cg, cb);
                done[(at - start) / 8] = true;
            }
        for (int k = 0; k < done.Length; k++)
            if (!done[k])
            {
                var (cr, cg, cb) = painter(k / 64.0 % 1);
                TintBlock(rx2, start + k * 8, swap, cr, cg, cb);
            }
        return true;
    }

    static void TintBlock(byte[] d, int at, bool swap, byte r, byte g, byte b) =>
        MapBlock(d, at, swap, c => Mul(c, r, g, b));

    /// <summary>Maps both end colours (RGB565) of one DXT1 block, keeping its mode.</summary>
    static void MapBlock(byte[] d, int at, bool swap, Func<int, int> map)
    {
        // DXT1 is little-endian words (c0, c1, indices low, indices high); the
        // Xenos 16-bit swap stores each word big-endian.
        int U16(int o) => swap ? d[o] << 8 | d[o + 1] : d[o] | d[o + 1] << 8;
        void Put16(int o, int v)
        {
            if (swap) { d[o] = (byte)(v >> 8); d[o + 1] = (byte)v; }
            else { d[o] = (byte)v; d[o + 1] = (byte)(v >> 8); }
        }
        int c0 = U16(at), c1 = U16(at + 2);
        bool fourColor = c0 > c1;
        int n0 = map(c0), n1 = map(c1);
        bool flip = false;
        if (fourColor && n0 <= n1)
        {
            if (n0 == n1) { if (n0 < 0xFFFF) n0++; else n1--; }
            else flip = true;
        }
        else if (!fourColor && n0 > n1)
            flip = true;
        if (flip)
        {
            (n0, n1) = (n1, n0);
            // Swap index 0 and 1 (and 2 with 3 in four-colour blocks).
            uint bits = (uint)(U16(at + 4) | U16(at + 6) << 16);
            uint res = 0;
            for (int i = 0; i < 16; i++)
            {
                uint k = (bits >> (2 * i)) & 3;
                k = k switch { 0 => 1u, 1 => 0u, 2 => fourColor ? 3u : 2u, _ => fourColor ? 2u : 3u };
                res |= k << (2 * i);
            }
            Put16(at + 4, (int)(res & 0xFFFF));
            Put16(at + 6, (int)(res >> 16));
        }
        Put16(at, n0);
        Put16(at + 2, n1);
    }

    static int Mul(int c, byte r, byte g, byte b)
    {
        int cr = (c >> 11) & 31, cg = (c >> 5) & 63, cb = c & 31;
        return (cr * r + 127) / 255 << 11 | (cg * g + 127) / 255 << 5 | (cb * b + 127) / 255;
    }

    /// <summary>
    /// Puts tinted copies of every ball in data7 (colour index 0 removes them
    /// again), keeping any other files there.
    /// </summary>
    public static void WriteMod(string dataFolder, int color, string picturePath = "")
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        var files = new List<(string, byte[])>();
        if (File.Exists(path))
            foreach (var e in BigArchive.Entries(path))
                if (!IsBall(e.Name))
                    files.Add((e.Name, BigArchive.Read(path, e)));
        if (IsPicture(color) || IsTennis(color) || IsSmiley(color) || IsQuestra(color))
        {
            System.Windows.Media.Imaging.BitmapSource picture;
            if (IsTennis(color))
                picture = TennisPicture();
            else if (IsSmiley(color))
                picture = SmileyPicture();
            else if (IsQuestra(color))
                picture = QuestraPicture();
            else
            {
                if (!File.Exists(picturePath))
                    throw new FileNotFoundException("The ball picture was not found: " + picturePath);
                var image = new System.Windows.Media.Imaging.BitmapImage();
                image.BeginInit();
                image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(picturePath);
                image.EndInit();
                image.Freeze();
                picture = image;
            }
            foreach (var (name, archive, entry) in Originals(dataFolder))
            {
                byte[] data = BigArchive.Read(archive, entry);
                try
                {
                    // Only the colour map's big levels: what follows it is the normal map.
                    // A tennis ball is yellow on every level (far away the game
                    // uses the small ones, which the picture does not reach).
                    if (IsTennis(color))
                        Recolor(data, _ => TennisColor);
                    else if (IsSmiley(color))
                        Recolor(data, _ => SmileyColor);
                    else if (IsQuestra(color))
                        Recolor(data, _ => QuestraColor);
                    // The 1994-style ball also draws its 128 and 64 pixel levels (each
                    // padded to 32 x 32 blocks), so its swirls still show from afar.
                    int levels = 512 * 512 / 2 + 256 * 256 / 2 + (IsQuestra(color) ? 2 * 32 * 32 * 8 : 0);
                    files.Add((name, NetTexture.Encode(data, picture, levels)));
                }
                catch (InvalidDataException)
                {
                    // A ball laid out differently keeps its own look.
                }
            }
        }
        else if (color > 0 && color < Colors.Length)
        {
            var (_, r, g, b) = Colors[color];
            foreach (var (name, archive, entry) in Originals(dataFolder))
            {
                byte[] data = BigArchive.Read(archive, entry);
                if (Tint(data, r, g, b))
                    files.Add((name, data));
            }
        }
        if (files.Count == 0)
        {
            File.Delete(path);
            File.Delete(Path.ChangeExtension(path, ".bh"));
            return;
        }
        BigArchive.Write(path, files);
    }

    // ---- Ice pitch: the grass colour (data/sceneassets/pitch/pitchcolor_N_textures.rx2,
    // one 512x512 DXT1 "grass_color") mapped by brightness onto icy blue-white.

    const string PitchLines = "data/sceneassets/pitch/pitch_common_textures.rx2";  // first: grass_pitchlines

    // The lines texture is no longer changed (painting it red made the lines
    // vanish: the shader reads it as a mask), but an old copy in data7 is
    // still recognised so it gets removed.
    static bool IsPitch(string name) =>
        name.Equals(PitchLines, StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("data/sceneassets/pitch/pitchcolor_", StringComparison.OrdinalIgnoreCase) &&
        name.EndsWith("_textures.rx2", StringComparison.OrdinalIgnoreCase);

    static int Ice(int c)
    {
        double r = ((c >> 11) & 31) * 255 / 31.0, g = ((c >> 5) & 63) * 255 / 63.0, b = (c & 31) * 255 / 31.0;
        double t = Math.Clamp((0.3 * r + 0.59 * g + 0.11 * b - 20) / 110, 0, 1);
        // Clearly blue: stadium lights are warm (the practice arena's turn white yellow).
        double R = 90 + 110 * t, G = 150 + 80 * t, B = 230 + 25 * t;
        return (int)(R * 31 / 255 + 0.5) << 11 | (int)(G * 63 / 255 + 0.5) << 5 | (int)(B * 31 / 255 + 0.5);
    }

    /// <summary>Puts icy copies of the grass colour in data7 (false removes them), keeping other files.</summary>
    /// <summary>Brightness only (light grey), so the game's grass colour (themed in the game) shows.</summary>
    static int Bright(int c)
    {
        double r = ((c >> 11) & 31) * 255 / 31.0, g = ((c >> 5) & 63) * 255 / 63.0, b = (c & 31) * 255 / 31.0;
        double v = 150 + 100 * Math.Clamp((0.3 * r + 0.59 * g + 0.11 * b - 20) / 110, 0, 1);
        return (int)(v * 31 / 255 + 0.5) << 11 | (int)(v * 63 / 255 + 0.5) << 5 | (int)(v * 31 / 255 + 0.5);
    }

    /// <summary>theme 0 removes the grass texture copies; 1 ice (blue-white), others light grey.</summary>
    public static void WritePitchMod(string dataFolder, int theme)
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        var files = new List<(string, byte[])>();
        if (File.Exists(path))
            foreach (var e in BigArchive.Entries(path))
                if (!IsPitch(e.Name))
                    files.Add((e.Name, BigArchive.Read(path, e)));
        if (theme > 0)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int n = 0; n <= 6; n++)
            {
                string big = Path.Combine(dataFolder, $"data{n}.big");
                if (!File.Exists(big))
                    continue;
                foreach (var e in BigArchive.Entries(big))
                    if (IsPitch(e.Name) && !e.Name.Equals(PitchLines, StringComparison.OrdinalIgnoreCase) &&
                        seen.Add(e.Name))
                    {
                        byte[] data = BigArchive.Read(big, e);
                        if (Recolor(data, theme == 1 ? Ice : Bright))
                            files.Add((e.Name, data));
                    }
            }
        }
        if (files.Count == 0)
        {
            File.Delete(path);
            File.Delete(Path.ChangeExtension(path, ".bh"));
            return;
        }
        BigArchive.Write(path, files);
    }
}
