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
    };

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
    static bool Tint(byte[] rx2, byte r, byte g, byte b)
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
        for (int at = start; at + 8 <= end; at += 8)
            TintBlock(rx2, at, swap, r, g, b);
        return true;
    }

    static void TintBlock(byte[] d, int at, bool swap, byte r, byte g, byte b)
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
        int n0 = Mul(c0, r, g, b), n1 = Mul(c1, r, g, b);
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
    public static void WriteMod(string dataFolder, int color)
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        var files = new List<(string, byte[])>();
        if (File.Exists(path))
            foreach (var e in BigArchive.Entries(path))
                if (!IsBall(e.Name))
                    files.Add((e.Name, BigArchive.Read(path, e)));
        if (color > 0 && color < Colors.Length)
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
}
