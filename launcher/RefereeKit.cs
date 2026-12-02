using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Fifa08Launcher;

/// <summary>
/// Referee kit colours. The referees' kits are data/sceneassets/kit/kit_6004..6010_5_0.rx2
/// (and _9_0, the same kits again): RW4 files with five rasters (crest, jersey
/// colour map, jersey specular map, shorts colour map, shorts specular map, in
/// that order). The colour maps are DXT1 (1024 x 1024 and 1024 x 512), stored in
/// the base resources listed in the RW4 object table. Painting keeps the white
/// and black details: only end colours close to the kit's main colour move, by
/// the same amount, to the chosen colour (so folds and shading stay).
/// </summary>
public static class RefereeKit
{
    public static readonly (string name, byte r, byte g, byte b)[] Colors =
    {
        ("Original", 0, 0, 0),
        ("Pink", 245, 90, 170),
        ("Red", 210, 30, 35),
        ("Blue", 35, 80, 200),
        ("Sky blue", 90, 175, 235),
        ("Green", 40, 170, 70),
        ("Orange", 245, 130, 20),
        ("Purple", 125, 55, 190),
        ("Gold", 225, 180, 60),
        ("White", 240, 240, 240),
        ("Black", 25, 25, 28),
    };

    static readonly Regex Name = new(@"^data/sceneassets/kit/kit_60\d\d_(5|9)_\d+\.rx2$", RegexOptions.IgnoreCase);

    static bool IsReferee(string name) => Name.IsMatch(name);

    static uint D(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);

    /// <summary>The (start, end) of each raster's pixels, in raster order, from the RW4 object table.</summary>
    static List<(int start, int end)> Rasters(byte[] rx2)
    {
        var list = new List<(int, int)>();
        int data = (int)D(rx2, 0x28), table = (int)D(rx2, 0x30), count = (int)D(rx2, 0x20);
        if (data <= 0 || table <= 0 || count <= 0 || count > 1000 || table + count * 24 > rx2.Length)
            return list;
        for (int i = 0; i < count; i++)
        {
            int at = table + i * 24;
            if (D(rx2, at + 20) != 0x10031)  // base resource (raw pixels)
                continue;
            int start = data + (int)D(rx2, at), size = (int)D(rx2, at + 8);
            if (start + size <= rx2.Length)
                list.Add((start, start + size));
        }
        return list;
    }

    /// <summary>The raster names in file order (crest, jersey cm, jersey sm, shorts cm, shorts sm).</summary>
    static List<string> RasterNames(byte[] rx2)
    {
        var text = Encoding.Latin1.GetString(rx2, 0, Math.Min(rx2.Length, 0x1000));
        return Regex.Matches(text, @"[\w.]+\.Raster").Select(m => m.Value).ToList();
    }

    static (int r, int g, int b) Rgb(int c) =>
        (((c >> 11) & 31) * 255 / 31, ((c >> 5) & 63) * 255 / 63, (c & 31) * 255 / 31);

    static int To565(int r, int g, int b) =>
        (Math.Clamp(r, 0, 255) * 31 + 127) / 255 << 11 | (Math.Clamp(g, 0, 255) * 63 + 127) / 255 << 5 |
        (Math.Clamp(b, 0, 255) * 31 + 127) / 255;

    /// <summary>The most common end colour of a DXT1 region (16-bit swapped), roughly.</summary>
    static (int r, int g, int b) MainColor(byte[] d, int start, int end)
    {
        var count = new Dictionary<int, int>();
        for (int at = start; at + 8 <= end; at += 8)
            for (int k = 0; k < 4; k += 2)
            {
                int c = d[at + k] << 8 | d[at + k + 1];
                int key = c & 0xE79C;  // drop the low bits of each channel
                count[key] = count.GetValueOrDefault(key) + 1;
            }
        int best = count.OrderByDescending(p => p.Value).First().Key;
        return Rgb(best);
    }

    /// <summary>Repaints the jersey and shorts colour maps of one (unpacked) referee kit.</summary>
    internal static bool Paint(byte[] rx2, byte tr, byte tg, byte tb)
    {
        var rasters = Rasters(rx2);
        var names = RasterNames(rx2);
        if (rasters.Count != names.Count || rasters.Count == 0)
            return false;
        bool any = false;
        for (int i = 0; i < rasters.Count; i++)
        {
            if (!names[i].EndsWith("_cm.Raster") || names[i].StartsWith("crest"))
                continue;
            var (start, end) = rasters[i];
            var (mr, mg, mb) = MainColor(rx2, start, end);
            int Map(int c)
            {
                var (r, g, b) = Rgb(c);
                int dist = Math.Abs(r - mr) + Math.Abs(g - mg) + Math.Abs(b - mb);
                if (dist > 120)
                    return c;  // a detail in another colour (white lines, black collar): keep
                return To565(tr + r - mr, tg + g - mg, tb + b - mb);
            }
            for (int at = start; at + 8 <= end; at += 8)
                MapBlock(rx2, at, Map);
            any = true;
        }
        return any;
    }

    /// <summary>Maps both end colours of one DXT1 block (16-bit swapped), keeping its mode.</summary>
    static void MapBlock(byte[] d, int at, Func<int, int> map)
    {
        int U16(int o) => d[o] << 8 | d[o + 1];
        void Put16(int o, int v) { d[o] = (byte)(v >> 8); d[o + 1] = (byte)v; }
        int c0 = U16(at), c1 = U16(at + 2);
        bool four = c0 > c1;
        int n0 = map(c0), n1 = map(c1);
        bool flip = false;
        if (four && n0 <= n1)
        {
            if (n0 == n1) { if (n0 < 0xFFFF) n0++; else n1--; }
            else flip = true;
        }
        else if (!four && n0 > n1)
            flip = true;
        if (flip)
        {
            (n0, n1) = (n1, n0);
            uint bits = (uint)(U16(at + 4) | U16(at + 6) << 16), res = 0;
            for (int i = 0; i < 16; i++)
            {
                uint k = (bits >> (2 * i)) & 3;
                k = k switch { 0 => 1u, 1 => 0u, 2 => four ? 3u : 2u, _ => four ? 2u : 3u };
                res |= k << (2 * i);
            }
            Put16(at + 4, (int)(res & 0xFFFF));
            Put16(at + 6, (int)(res >> 16));
        }
        Put16(at, n0);
        Put16(at + 2, n1);
    }

    /// <summary>
    /// Puts repainted copies of the referee kits in data7 (colour 0 removes
    /// them again), keeping any other files there.
    /// </summary>
    public static void WriteMod(string dataFolder, int color)
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        var files = new List<(string, byte[])>();
        if (File.Exists(path))
            foreach (var e in BigArchive.Entries(path))
                if (!IsReferee(e.Name))
                    files.Add((e.Name, BigArchive.Read(path, e)));
        if (color > 0 && color < Colors.Length)
        {
            var (_, r, g, b) = Colors[color];
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int n = 0; n <= 6; n++)
            {
                string big = Path.Combine(dataFolder, $"data{n}.big");
                if (!File.Exists(big))
                    continue;
                foreach (var e in BigArchive.Entries(big))
                    if (IsReferee(e.Name) && seen.Add(e.Name))
                    {
                        byte[] data = BigArchive.Read(big, e);
                        if (Paint(data, r, g, b))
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
