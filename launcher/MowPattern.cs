using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Fifa08Launcher;

/// <summary>
/// New mowing patterns for the pitch (waves, spiral).
///
/// The game's data/sceneassets/pitch/pitchmowpattern_0..13_textures.rx2 are
/// 512x512 DXT1 maps of which way the grass is brushed: red is the lean along
/// the pitch's width, green and blue stay nearly fixed, and a ~16 pixel flat
/// border lies around the pitch. Light and dark stripes come from the red
/// value flipping between two leans, the same values the game's own striped
/// pattern uses. The chosen pattern replaces all 14 in data7, so every
/// stadium shows it. The files are read from the player's own game.
/// </summary>
public static class MowPattern
{
    public const int Count = 14;
    public static string FileName(int n) => $"data/sceneassets/pitch/pitchmowpattern_{n}_textures.rx2";

    /// <summary>A small entry in data7 that says which pattern is there (1 waves, 2 spiral).</summary>
    const string Marker = "data/sceneassets/pitch/mowpattern_choice.txt";

    const int Size = 512, Border = 18;
    const double Band = 30;                       // stripe width in pixels, like the game's stripes
    static readonly (byte r, byte g, byte b) Edge = (106, 172, 222), Lean1 = (93, 173, 222), Lean2 = (148, 173, 222);

    /// <summary>0 = the game's own patterns, 1 waves, 2 spiral.</summary>
    public static int Current(string dataFolder)
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        if (!File.Exists(path))
            return 0;
        foreach (var e in BigArchive.Entries(path))
            if (e.Name.Equals(Marker, StringComparison.OrdinalIgnoreCase))
                return int.TryParse(System.Text.Encoding.ASCII.GetString(BigArchive.Read(path, e)).Trim(), out int n) ? n : 0;
        return 0;
    }

    /// <summary>Writes pattern 1 or 2 into data7, or 0 takes ours out again.</summary>
    public static void Write(string dataFolder, int pattern)
    {
        var files = new Dictionary<string, byte[]?>();
        for (int n = 0; n < Count; n++)
            files[FileName(n)] = null;
        files[Marker] = null;
        if (pattern is 1 or 2)
        {
            BitmapSource picture = Picture(pattern);
            for (int n = 0; n < Count; n++)
            {
                byte[]? original = BigArchive.Find(dataFolder, FileName(n), withMods: false);
                if (original != null)
                    files[FileName(n)] = NetTexture.Encode(original, picture);
            }
            files[Marker] = System.Text.Encoding.ASCII.GetBytes(pattern.ToString());
        }
        PesNet.WriteMod(dataFolder, files);
    }

    /// <summary>The pattern as a 512x512 picture (also used for a preview).</summary>
    public static BitmapSource Picture(int pattern)
    {
        var px = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                var c = Edge;
                if (x >= Border && y >= Border && x < Size - Border && y < Size - Border)
                {
                    // 4x4 samples per pixel keep the stripe edges soft.
                    double t = 0;
                    for (int s = 0; s < 16; s++)
                        t += Stripe(pattern, x + (s % 4 + 0.5) / 4, y + (s / 4 + 0.5) / 4);
                    t /= 16;
                    c = ((byte)(Lean1.r + (Lean2.r - Lean1.r) * t), Lean1.g, Lean1.b);
                }
                int o = (y * Size + x) * 4;
                px[o] = c.b; px[o + 1] = c.g; px[o + 2] = c.r; px[o + 3] = 255;
            }
        var bmp = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Bgra32, null, px, Size * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>0 or 1: which way the grass leans at this point.</summary>
    static int Stripe(int pattern, double x, double y)
    {
        double s;
        if (pattern == 1)
        {
            // Stripes across the pitch that bend into waves.
            s = y + 14 * Math.Sin(2 * Math.PI * x / 160);
        }
        else
        {
            // One spiral turning out from the centre spot.
            double dx = x - Size / 2.0, dy = y - Size / 2.0;
            double turn = (Math.Atan2(dy, dx) + Math.PI) / (2 * Math.PI);
            s = Math.Sqrt(dx * dx + dy * dy) + 2 * Band * turn;
        }
        return (int)Math.Floor(s / Band) & 1;
    }
}
