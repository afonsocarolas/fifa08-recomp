using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Fifa08Launcher;

/// <summary>
/// Ball shapes: the ball models (data/sceneassets/ball/ball_N.rx2, 114 of them)
/// reshaped in data7. Only the drawing changes: the game's physics still treat
/// the ball as round, so it rolls and bounces as before.
///
/// A ball model is an RW4 file; the first base resource (type 0x10031 in the
/// object table at header 0x30, count at 0x20, data section start at 0x44) is
/// the vertex buffer: big-endian float x, y, z first in each vertex (radius
/// about 10), then normals and texture coordinates; 28 or 32 bytes per vertex,
/// found by walking the vertices while they sit on the sphere.
/// </summary>
public static class BallShape
{
    public static readonly string[] Names =
    {
        "Round (original)", "Rugby ball", "Flying saucer", "Cube", "Egg", "Diamond", "Pill",
    };

    static readonly Regex Model = new(@"^data/sceneassets/ball/ball_\d+\.rx2$", RegexOptions.IgnoreCase);

    static uint D(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);

    static float F(byte[] b, int at)
    {
        uint u = D(b, at);
        return BitConverter.Int32BitsToSingle((int)u);
    }

    static void Put(byte[] b, int at, float v)
    {
        uint u = (uint)BitConverter.SingleToInt32Bits(v);
        b[at] = (byte)(u >> 24); b[at + 1] = (byte)(u >> 16); b[at + 2] = (byte)(u >> 8); b[at + 3] = (byte)u;
    }

    /// <summary>The new position of a point of the round ball (radius r) for a shape.</summary>
    static (float x, float y, float z) Shape(int shape, float x, float y, float z)
    {
        float r = MathF.Sqrt(x * x + y * y + z * z);
        if (r < 1e-4f)
            return (x, y, z);
        switch (shape)
        {
            case 1:  // rugby ball: long along x
                return (x * 1.55f, y * 0.85f, z * 0.85f);
            case 2:  // flying saucer: wide and flat
                return (x * 1.25f, y * 0.5f, z * 1.25f);
            case 3:  // cube
            {
                float m = Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z)));
                float k = r * 0.85f / m;
                return (x * k, y * k, z * k);
            }
            case 4:  // egg: the top half taller
                return (x * 0.9f, y > 0 ? y * 1.35f : y, z * 0.9f);
            case 5:  // diamond (octahedron)
            {
                float k = r * 1.3f / (Math.Abs(x) + Math.Abs(y) + Math.Abs(z));
                return (x * k, y * k, z * k);
            }
            case 6:  // pill: round ends pulled apart along x
                return (x + MathF.Sign(x) * r * 0.55f, y * 0.9f, z * 0.9f);
            default:
                return (x, y, z);
        }
    }

    /// <summary>Reshapes one (unpacked) ball model; false if it is not laid out as expected.</summary>
    internal static bool Reshape(byte[] rx2, int shape)
    {
        int data = (int)D(rx2, 0x44), table = (int)D(rx2, 0x30), count = (int)D(rx2, 0x20);
        if (data <= 0 || table <= 0 || count <= 0 || count > 200 || table + count * 24 > rx2.Length)
            return false;
        for (int i = 0; i < count; i++)
        {
            int at = table + i * 24;
            if (D(rx2, at + 20) != 0x10031)
                continue;
            int start = data + (int)D(rx2, at), size = (int)D(rx2, at + 8);
            if (start + size > rx2.Length)
                return false;
            // Vertex size: the first one where the points keep lying on the sphere
            // all the way to (nearly) the end of the buffer.
            for (int stride = 12; stride <= 64; stride += 4)
            {
                int n = 0;
                while ((n + 1) * stride <= size)
                {
                    int o = start + n * stride;
                    float x = F(rx2, o), y = F(rx2, o + 4), z = F(rx2, o + 8);
                    float r = MathF.Sqrt(x * x + y * y + z * z);
                    if (!float.IsFinite(r) || r < 5 || r > 20)
                        break;
                    n++;
                }
                if (n <= 50 || n * stride < size - 256)
                    continue;
                for (int k = 0; k < n; k++)
                {
                    int o = start + k * stride;
                    var (nx, ny, nz) = Shape(shape, F(rx2, o), F(rx2, o + 4), F(rx2, o + 8));
                    Put(rx2, o, nx); Put(rx2, o + 4, ny); Put(rx2, o + 8, nz);
                }
                return true;
            }
            return false;  // only the first buffer holds the ball's points
        }
        return false;
    }

    /// <summary>
    /// Puts reshaped copies of every ball model in data7 (shape 0 removes them
    /// again), keeping any other files there.
    /// </summary>
    public static void WriteMod(string dataFolder, int shape)
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        var files = new List<(string, byte[])>();
        if (File.Exists(path))
            foreach (var e in BigArchive.Entries(path))
                if (!Model.IsMatch(e.Name))
                    files.Add((e.Name, BigArchive.Read(path, e)));
        if (shape > 0 && shape < Names.Length)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int n = 0; n <= 6; n++)
            {
                string big = Path.Combine(dataFolder, $"data{n}.big");
                if (!File.Exists(big))
                    continue;
                foreach (var e in BigArchive.Entries(big))
                    if (Model.IsMatch(e.Name) && seen.Add(e.Name))
                    {
                        byte[] data = BigArchive.Read(big, e);
                        if (Reshape(data, shape))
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
