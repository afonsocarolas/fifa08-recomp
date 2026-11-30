using System;
using System.IO;
using System.Linq;

namespace Fifa08Launcher;

/// <summary>
/// Builds a crowd sound for FIFA 08 from the player's own PES 6 (Xbox 360)
/// disc image, for the game's --crowd_pcm option. Nothing from PES 6 is
/// shipped: the sound is made on the player's PC from their ISO.
///
/// PES 6 keeps its crowd sounds in cs.img, an AFS archive ("AFS\0", u32 count,
/// then (u32 offset, u32 size) per entry, little-endian) of CRI ADX files:
/// header 0x80 0x00, u16 data offset - 4, encoding 3, block size 18, 4 bits,
/// channels, u32 rate, u32 samples, u16 high-pass cutoff; then blocks of a
/// u16 scale and 32 4-bit samples per channel.
/// </summary>
public static class PesCrowd
{
    // Long crowd recordings (24 kHz stereo) found by listening; stitched into one loop.
    static readonly int[] Entries = { 260, 310, 210, 410 };
    const int Rate = 24000;

    public static string OutputPath(string dataFolder) =>
        Path.Combine(dataFolder, "pes_local", "crowd_48k_s16le.raw");

    /// <summary>Makes the 48 kHz stereo 16-bit file; throws with a message a player can read.</summary>
    public static void Build(string isoPath, string dataFolder)
    {
        using var iso = new XboxIso(isoPath);
        var cs = iso.Files.FirstOrDefault(f => f.Path.Equals("cs.img", StringComparison.OrdinalIgnoreCase))
                 ?? throw new InvalidDataException("This disc image has no cs.img: it is not PES 6 for Xbox 360.");
        byte[] head = iso.Read(cs, 0, 8);
        if (head[0] != 'A' || head[1] != 'F' || head[2] != 'S')
            throw new InvalidDataException("cs.img is not the archive PES 6 uses.");
        int count = BitConverter.ToInt32(head, 4);
        byte[] toc = iso.Read(cs, 8, count * 8);

        float[]? mix = null;
        foreach (int e in Entries)
        {
            if (e >= count)
                throw new InvalidDataException("This PES 6 disc image has fewer sounds than expected.");
            int offset = BitConverter.ToInt32(toc, e * 8), size = BitConverter.ToInt32(toc, e * 8 + 4);
            float[] part = Normalize(DecodeAdx(iso.Read(cs, offset, size)), 6000);
            mix = mix == null ? part : Crossfade(mix, part, 2400 * 2);
        }

        // 24 kHz -> 48 kHz (linear), stereo frames.
        int frames = mix!.Length / 2;
        var output = new byte[frames * 2 * 2 * 2];
        int at = 0;
        for (int i = 0; i < frames * 2; i++)
        {
            int a = i / 2, b = Math.Min(a + 1, frames - 1);
            float t = (i & 1) * 0.5f;
            for (int c = 0; c < 2; c++)
            {
                float v = mix[2 * a + c] * (1 - t) + mix[2 * b + c] * t;
                short s = (short)Math.Clamp((int)v, short.MinValue, short.MaxValue);
                output[at++] = (byte)s;
                output[at++] = (byte)(s >> 8);
            }
        }
        string path = OutputPath(dataFolder);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, output);
    }

    /// <summary>CRI ADX (4-bit) to interleaved stereo floats in the 16-bit range.</summary>
    static float[] DecodeAdx(byte[] d)
    {
        if (d.Length < 0x20 || d[0] != 0x80 || d[4] != 3 || d[6] != 4)
            throw new InvalidDataException("A PES 6 crowd sound is not in the expected format.");
        int dataStart = (d[2] << 8 | d[3]) + 4, blockSize = d[5], channels = d[7];
        int rate = d[8] << 24 | d[9] << 16 | d[10] << 8 | d[11];
        int samples = d[12] << 24 | d[13] << 16 | d[14] << 8 | d[15];
        int cutoff = d[16] << 8 | d[17];
        if (channels != 2 || rate != Rate)
            throw new InvalidDataException("A PES 6 crowd sound is not 24 kHz stereo.");
        double a = Math.Sqrt(2) - Math.Cos(2 * Math.PI * cutoff / rate), b = Math.Sqrt(2) - 1;
        double c = (a - Math.Sqrt((a + b) * (a - b))) / b;
        int c1 = (int)(c * 8192), c2 = (int)(c * c * -4096);
        int perBlock = (blockSize - 2) * 2;
        var output = new float[samples * 2];
        var h1 = new int[2];
        var h2 = new int[2];
        int done = 0;
        for (int pos = dataStart; done < samples && pos + blockSize * 2 <= d.Length; pos += blockSize * 2)
        {
            for (int ch = 0; ch < 2; ch++)
            {
                int blk = pos + ch * blockSize;
                int scale = ((d[blk] << 8 | d[blk + 1]) & 0x1FFF) + 1;
                for (int k = 0; k < perBlock && done + k < samples; k++)
                {
                    int nib = (d[blk + 2 + k / 2] >> ((k & 1) == 0 ? 4 : 0)) & 15;
                    if (nib >= 8)
                        nib -= 16;
                    int p = Math.Clamp(nib * scale + ((c1 * h1[ch] + c2 * h2[ch]) >> 12), -32768, 32767);
                    h2[ch] = h1[ch];
                    h1[ch] = p;
                    output[2 * (done + k) + ch] = p;
                }
            }
            done += perBlock;
        }
        return output;
    }

    static float[] Normalize(float[] x, double targetRms)
    {
        double sum = 0;
        foreach (float v in x)
            sum += v * v;
        double rms = Math.Sqrt(sum / Math.Max(1, x.Length));
        float g = (float)(targetRms / Math.Max(1, rms));
        for (int i = 0; i < x.Length; i++)
            x[i] *= g;
        return x;
    }

    /// <summary>Joins two stereo sounds with a short crossfade (fade in floats, stereo-aligned).</summary>
    static float[] Crossfade(float[] first, float[] second, int fade)
    {
        fade = Math.Min(fade, Math.Min(first.Length, second.Length)) & ~1;
        var output = new float[first.Length + second.Length - fade];
        Array.Copy(first, output, first.Length - fade);
        for (int i = 0; i < fade; i++)
        {
            float w = (i / 2) / (float)(fade / 2);
            output[first.Length - fade + i] = first[first.Length - fade + i] * (1 - w) + second[i] * w;
        }
        Array.Copy(second, fade, output, first.Length, second.Length - fade);
        return output;
    }
}
