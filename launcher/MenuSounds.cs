using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Fifa08Launcher;

/// <summary>
/// The player's own menu sounds. FIFA 08's menu sounds are the 27 sounds of
/// audiodata/aemsdata/ui_ionaudioevents.abk, EA-XMA "RAM" sounds like the whistle
/// (see Whistle.cs). The bank has no names, so the sounds are split by length:
/// the short ones (clicks, moves) get the player's first sound, the longer ones
/// (select, confirm) the second. Each becomes marker frames for clip 901 or 902,
/// played by the game's --xma_marker_dir option. Sounds too small to hold one XMA
/// packet keep FIFA's own sound. Nothing of EA's is shipped.
/// </summary>
public static class MenuSounds
{
    const string Bank = "audiodata/aemsdata/ui_ionaudioevents.abk";
    public const int ShortClip = 901, LongClip = 902;
    const double ShortSeconds = 0.4;   // FIFA sounds shorter than this are the "short" ones
    const double MaxSeconds = 2.5;     // fits in the 2-packet sounds

    public static string Folder(string dataFolder) => Path.Combine(dataFolder, "custom_menu_sounds");
    static string Clip(string dataFolder, int id) => Path.Combine(Folder(dataFolder), $"{id}.raw");
    public static IEnumerable<string> ClipFiles(string dataFolder) =>
        new[] { Clip(dataFolder, ShortClip), Clip(dataFolder, LongClip) }.Where(File.Exists);
    public static bool IsReady(string dataFolder) => File.Exists(Clip(dataFolder, ShortClip));

    /// <summary>Makes the menu sounds; throws with a message a player can read. Returns how many were changed.</summary>
    public static int Build(string shortFile, string longFile, string dataFolder)
    {
        byte[] bank = BigArchive.Find(dataFolder, Bank, withMods: false)
                      ?? throw new InvalidDataException("The menu sounds were not found in the FIFA 08 files.");
        int s10a = IndexOf(bank, System.Text.Encoding.ASCII.GetBytes("S10A"));
        if (s10a < 0)
            throw new InvalidDataException("FIFA 08's menu sounds are not laid out as expected.");
        int count = (int)BE(bank, s10a + 8);

        int rate = 0;
        for (int s = 0; s < count && rate == 0; s++)
        {
            uint head = BE(bank, s10a + (int)BE(bank, s10a + 12 + 4 * s));
            if ((head >> 24 & 15) == 3)
                rate = (int)(head & 0x3FFFF);
        }
        if (rate < 8000)
            throw new InvalidDataException("FIFA 08's menu sounds are not laid out as expected.");

        short[] Load(string file)
        {
            short[] pcm = Whistle.Decode(file, rate);
            if (pcm.Length == 0)
                throw new InvalidDataException("That sound file could not be read. Try a WAV or MP3 file: " + file);
            return pcm.Length > rate * MaxSeconds ? pcm[..(int)(rate * MaxSeconds)] : pcm;
        }
        short[] shortPcm = Load(shortFile), longPcm = Load(longFile);

        var output = (byte[])bank.Clone();
        int changed = 0;
        for (int s = 0; s < count; s++)
        {
            int at = s10a + (int)BE(bank, s10a + 12 + 4 * s);
            uint head = BE(bank, at);
            int blockSize = (int)(BE(bank, at + 8) & 0x7FFFFFFF);
            if (head >> 28 != 0 || (head >> 24 & 15) != 3 || (head & 0x3FFFF) != rate ||
                BE(bank, at + 12) != BE(bank, at + 4) || (BE(bank, at + 8) >> 31) != 0)
                continue;  // empty or not a plain RAM sound
            bool isShort = BE(bank, at + 4) < rate * ShortSeconds;
            short[] pcm = isShort ? shortPcm : longPcm;
            int clip = isShort ? ShortClip : LongClip;
            int frames = (pcm.Length + 511) / 512 + 1;
            int packets = (frames + 62) / 63;
            int size = 12 + packets * 2048;
            if (size > blockSize)
                continue;  // too small for an XMA packet: FIFA's own sound stays
            PutBE(output, at + 4, (uint)pcm.Length);
            PutBE(output, at + 8, (uint)size);
            PutBE(output, at + 12, (uint)pcm.Length);
            PutBE(output, at + 16, (uint)(packets * 2048 + 4) << 2 | 2);
            Array.Clear(output, at + 20, blockSize - 12);
            for (int p = 0; p < packets; p++)
            {
                int start = at + 20 + p * 2048, first = p * 63, n = Math.Min(63, frames - first);
                output.AsSpan(start, 2048).Fill(0xFF);
                PutBE(output, start, (uint)n << 26);
                for (int k = 0; k < n; k++)
                    MarkerFrame(clip, first + k, first + k + 1 < frames).CopyTo(output, start + 4 + 16 * k);
            }
            changed++;
        }
        if (changed == 0)
            throw new InvalidDataException("None of FIFA 08's menu sounds could be changed.");

        Directory.CreateDirectory(Folder(dataFolder));
        WriteRaw(Clip(dataFolder, ShortClip), shortPcm);
        WriteRaw(Clip(dataFolder, LongClip), longPcm);
        PesNet.WriteMod(dataFolder, new Dictionary<string, byte[]?> { [Bank] = output });
        return changed;
    }

    /// <summary>FIFA's own menu sounds come back.</summary>
    public static void Remove(string dataFolder)
    {
        PesNet.WriteMod(dataFolder, new Dictionary<string, byte[]?> { [Bank] = null });
        if (Directory.Exists(Folder(dataFolder)))
            Directory.Delete(Folder(dataFolder), recursive: true);
    }

    static void WriteRaw(string path, short[] pcm)
    {
        var raw = new byte[pcm.Length * 2];
        Buffer.BlockCopy(pcm, 0, raw, 0, raw.Length);
        File.WriteAllBytes(path, raw);
    }

    /// <summary>128 bits: 15-bit size, 'BOMB', clip, frame, zeros, "another frame follows" bit.</summary>
    static byte[] MarkerFrame(int clip, int index, bool more)
    {
        var frame = new System.Numerics.BigInteger(128) << 113;
        frame |= new System.Numerics.BigInteger(0x424F4D42) << 81;
        frame |= new System.Numerics.BigInteger(clip) << 65;
        frame |= new System.Numerics.BigInteger(index) << 49;
        if (more)
            frame |= 1;
        byte[] be = frame.ToByteArray(isUnsigned: true, isBigEndian: true);
        var bytes = new byte[16];
        Array.Copy(be, 0, bytes, 16 - be.Length, be.Length);
        return bytes;
    }

    static int IndexOf(byte[] b, byte[] what)
    {
        for (int i = 0; i + what.Length <= b.Length; i++)
            if (b.AsSpan(i, what.Length).SequenceEqual(what))
                return i;
        return -1;
    }

    static uint BE(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);

    static void PutBE(byte[] b, int at, uint v)
    {
        b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v;
    }
}
