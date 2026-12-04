using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NVorbis;

namespace Fifa08Launcher;

/// <summary>
/// FIFA Soccer 2005 (GameCube) crowd for FIFA 08, from crowd sound zips the
/// player downloaded themselves ("Crowds (Normal)" or "Crowds (Stadium
/// Version)"). Nothing of FIFA 2005 comes with the launcher: the long crowd
/// loops (Ogg Vorbis) are read from the player's zip, brought to the same
/// loudness, crossfaded into one loop and saved in the game files folder
/// (fifa2005_local) for the game's --crowd_pcm option.
/// </summary>
public static class FifaCrowd
{
    // The long crowd loops in each zip (the short ones are single sounds).
    static readonly string[] Normal = { "crowdloops [7].ogg", "crowdloops [8].ogg", "crowdloops [9].ogg" };
    static readonly string[] Stadium = { "crowdloopsSmStad [4].ogg", "crowdloopsSmStad [5].ogg", "crowdloopsSmStad [6].ogg" };
    const int Rate = 48000;

    /// <summary>The crowd sound (48 kHz stereo 16-bit) for the game.</summary>
    public static string OutputPath(string dataFolder, bool stadium) =>
        Path.Combine(dataFolder, "fifa2005_local", stadium ? "stadium_48k_s16le.raw" : "normal_48k_s16le.raw");

    /// <summary>Makes the crowd sound from the zip; throws with a message a player can read.</summary>
    public static void Build(string zipPath, string dataFolder, bool stadium)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        float[]? mix = null;
        foreach (string name in stadium ? Stadium : Normal)
        {
            var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException(stadium
                    ? "This is not the FIFA Soccer 2005 \"Crowds (Stadium Version)\" zip."
                    : "This is not the FIFA Soccer 2005 \"Crowds (Normal)\" zip.");
            var data = new MemoryStream();
            using (var s = entry.Open())
                s.CopyTo(data);
            data.Position = 0;
            float[] part = Normalize(Decode(data), 0.18f);
            mix = mix == null ? part : Crossfade(mix, part, Rate * 2);
        }

        var output = new byte[mix!.Length * 2];
        for (int i = 0; i < mix.Length; i++)
        {
            short s = (short)Math.Clamp((int)(mix[i] * 32767f), short.MinValue, short.MaxValue);
            output[2 * i] = (byte)s;
            output[2 * i + 1] = (byte)(s >> 8);
        }
        string path = OutputPath(dataFolder, stadium);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, output);
    }

    /// <summary>An Ogg Vorbis sound as 48 kHz interleaved stereo.</summary>
    static float[] Decode(Stream ogg)
    {
        using var reader = new VorbisReader(ogg, closeOnDispose: false);
        int channels = reader.Channels, rate = reader.SampleRate;
        var samples = new List<float>();
        var buffer = new float[channels * 4096];
        int got;
        while ((got = reader.ReadSamples(buffer, 0, buffer.Length)) > 0)
            samples.AddRange(new ArraySegment<float>(buffer, 0, got));
        int frames = samples.Count / channels;
        int outFrames = (int)((long)frames * Rate / rate);
        var output = new float[outFrames * 2];
        for (int i = 0; i < outFrames; i++)
        {
            double at = (double)i * rate / Rate;
            int a = Math.Min((int)at, frames - 1), b = Math.Min(a + 1, frames - 1);
            float t = (float)(at - a);
            for (int c = 0; c < 2; c++)
            {
                int sc = channels == 1 ? 0 : c;
                float va = samples[a * channels + sc], vb = samples[b * channels + sc];
                output[2 * i + c] = va + (vb - va) * t;
            }
        }
        return output;
    }

    static float[] Normalize(float[] s, float rms)
    {
        double sum = 0;
        foreach (float v in s)
            sum += (double)v * v;
        float gain = rms / (float)(Math.Sqrt(sum / Math.Max(1, s.Length)) + 1e-6);
        for (int i = 0; i < s.Length; i++)
            s[i] *= gain;
        return s;
    }

    /// <summary>a then b, overlapping by `fade` samples (interleaved).</summary>
    static float[] Crossfade(float[] a, float[] b, int fade)
    {
        fade = Math.Min(fade, Math.Min(a.Length, b.Length)) & ~1;
        var output = new float[a.Length + b.Length - fade];
        Array.Copy(a, output, a.Length - fade);
        for (int i = 0; i < fade; i++)
        {
            float t = (float)i / fade;
            output[a.Length - fade + i] = a[a.Length - fade + i] * (1 - t) + b[i] * t;
        }
        Array.Copy(b, fade, output, a.Length, b.Length - fade);
        return output;
    }
}
