using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Fifa08Launcher;

/// <summary>
/// FIFA 07's square goal net in FIFA 08, taken on the player's PC from their own
/// FIFA 07 (Xbox 360) disc image. Nothing from FIFA 07 is shipped: the net is
/// read from the ISO and written only into the local mod archive (data7.big).
///
/// FIFA 07 keeps data/sceneassets/goalnet/goalnet_1.rx2 (RefPack packed) in one
/// of its .big files. Its first texture (goalnet_1_cm) has the very same layout
/// as FIFA 08's: 256 x 256 DXT3, Xenos tiled, data start 0x1000, all levels in
/// the first 0x20000 bytes. So those bytes are copied over FIFA 08's
/// goalnet_0..3 as they are.
/// </summary>
public static class Fifa07Net
{
    const string Source = "goalnet_1.rx2";
    const int TextureBytes = 0x20000;

    /// <summary>A small entry in data7 that says the goal net files there are FIFA 07's.</summary>
    public const string Marker = "data/sceneassets/goalnet/fifa07_net.txt";

    public static bool IsOn(string dataFolder)
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        return File.Exists(path) &&
               BigArchive.Entries(path).Any(e => e.Name.Equals(Marker, StringComparison.OrdinalIgnoreCase));
    }

    public static void Build(string isoPath, string dataFolder)
    {
        byte[] net = SquareNet(isoPath);
        var files = new Dictionary<string, byte[]?>();
        foreach (string name in PesNet.Files)
        {
            byte[] original = BigArchive.Find(dataFolder, name, withMods: false)
                              ?? throw new InvalidDataException($"{name} was not found in the FIFA 08 files.");
            int start = (int)BE(original, 0x28);
            if (start != 0x1000 || start + TextureBytes > original.Length)
                throw new InvalidDataException("FIFA 08's goal net file is not laid out as expected.");
            var output = (byte[])original.Clone();
            Array.Copy(net, start, output, start, TextureBytes);
            files[name] = output;
        }
        files[Marker] = System.Text.Encoding.ASCII.GetBytes("FIFA 07 net, made from the player's own disc\n");
        PesNet.WriteMod(dataFolder, files);
    }

    /// <summary>Takes the FIFA 07 net out of data7 again.</summary>
    public static void Remove(string dataFolder)
    {
        var files = PesNet.Files.ToDictionary(n => n, n => (byte[]?)null);
        files[Marker] = null;
        PesNet.WriteMod(dataFolder, files);
    }

    static uint BE(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);

    /// <summary>FIFA 07's goalnet_1.rx2, unpacked.</summary>
    static byte[] SquareNet(string isoPath)
    {
        using var iso = new XboxIso(isoPath);
        foreach (var big in iso.Files.Where(f => f.Path.EndsWith(".big", StringComparison.OrdinalIgnoreCase)))
        {
            if (big.Size < 16)
                continue;
            byte[] head = iso.Read(big, 0, 16);
            if (!(head[0] == 'B' && head[1] == 'I' && head[2] == 'G'))
                continue;
            int count = (int)BE(head, 8), headerSize = (int)BE(head, 12);
            if (count <= 0 || headerSize <= 16 || headerSize > big.Size)
                continue;
            byte[] index = iso.Read(big, 16, headerSize - 16);
            int p = 0;
            for (int k = 0; k < count && p + 9 <= index.Length; k++)
            {
                uint off = BE(index, p), size = BE(index, p + 4);
                int nameEnd = Array.IndexOf(index, (byte)0, p + 8);
                if (nameEnd < 0)
                    break;
                string name = System.Text.Encoding.Latin1.GetString(index, p + 8, nameEnd - p - 8);
                p = nameEnd + 1;
                if (!name.Replace('\\', '/').EndsWith("/" + Source, StringComparison.OrdinalIgnoreCase))
                    continue;
                byte[] data = iso.Read(big, off, (int)size);
                byte[] rx2 = data.Length > 2 && data[1] == 0xFB ? BigArchive.RefPackDecompress(data) : data;
                if (rx2.Length >= 0x1000 + TextureBytes && BE(rx2, 0x28) == 0x1000)
                    return rx2;
            }
        }
        throw new InvalidDataException("FIFA 07's goal net was not found. Is this FIFA 07 for the Xbox 360?");
    }
}
