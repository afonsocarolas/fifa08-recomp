using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Fifa08Launcher;

/// <summary>
/// The player's own sound as the referee's whistle.
///
/// The whistle is sound 0 of audiodata/aemsdata/pitch_sfx_01.abk (an EA ABKC bank
/// with an S10A sub-bank). It is an EA-XMA "RAM" sound: one block, one sub-packet,
/// real 2048-byte XMA packets. A copy of the bank goes into data7 with sound 0 made
/// of "marker" frames ('BOMB', clip number, frame number), and the game's
/// --xma_marker_dir option plays clips/900.raw for them. The bank is read from the
/// player's own game files; nothing of EA's is shipped.
/// </summary>
public static class Whistle
{
    const string Bank = "audiodata/aemsdata/pitch_sfx_01.abk";
    public const int ClipId = 900;
    const int Sound = 0;
    const double MaxSeconds = 5;

    public static string Folder(string dataFolder) => Path.Combine(dataFolder, "custom_whistle");
    public static string ClipFile(string dataFolder) => Path.Combine(Folder(dataFolder), $"{ClipId}.raw");
    public static bool IsReady(string dataFolder) => File.Exists(ClipFile(dataFolder));

    /// <summary>Makes the custom whistle; throws with a message a player can read.</summary>
    public static void Build(string soundFile, string dataFolder)
    {
        byte[] bank = BigArchive.Find(dataFolder, Bank, withMods: false)
                      ?? throw new InvalidDataException("The pitch sounds were not found in the FIFA 08 files.");
        int s10a = IndexOf(bank, System.Text.Encoding.ASCII.GetBytes("S10A"));
        if (s10a < 0 || BE(bank, s10a + 8) <= Sound)
            throw new InvalidDataException("FIFA 08's pitch sounds are not laid out as expected.");
        int at = s10a + (int)BE(bank, s10a + 12 + 4 * Sound);
        uint head = BE(bank, at);
        int rate = (int)(head & 0x3FFFF);
        int blockSize = (int)(BE(bank, at + 8) & 0x7FFFFFFF);
        if (head >> 28 != 0 || (head >> 24 & 15) != 3 || rate < 8000 || BE(bank, at + 12) != BE(bank, at + 4))
            throw new InvalidDataException("FIFA 08's whistle is not laid out as expected.");

        short[] pcm = Decode(soundFile, rate);
        if (pcm.Length == 0)
            throw new InvalidDataException("That sound file could not be read. Try a WAV or MP3 file.");
        if (pcm.Length > rate * MaxSeconds)
            pcm = pcm[..(int)(rate * MaxSeconds)];

        int frames = (pcm.Length + 511) / 512 + 1;
        int packets = (frames + 62) / 63;
        int size = 12 + packets * 2048;
        if (size > blockSize)
            throw new InvalidDataException("That sound is too long for the whistle.");

        var output = (byte[])bank.Clone();
        PutBE(output, at + 4, (uint)pcm.Length);
        PutBE(output, at + 8, (uint)size);
        PutBE(output, at + 12, (uint)pcm.Length);
        PutBE(output, at + 16, (uint)(packets * 2048 + 4) << 2 | 2);
        Array.Clear(output, at + 20, blockSize - 12);
        for (int p = 0; p < packets; p++)
        {
            int start = at + 20 + p * 2048, first = p * 63, n = Math.Min(63, frames - first);
            output.AsSpan(start, 2048).Fill(0xFF);                     // all ones after the last frame: no more frames
            PutBE(output, start, (uint)n << 26);                        // packet header: frame count
            for (int k = 0; k < n; k++)
                MarkerFrame(first + k, first + k + 1 < frames).CopyTo(output, start + 4 + 16 * k);
        }

        Directory.CreateDirectory(Folder(dataFolder));
        var raw = new byte[pcm.Length * 2];
        Buffer.BlockCopy(pcm, 0, raw, 0, raw.Length);
        File.WriteAllBytes(ClipFile(dataFolder), raw);
        PesNet.WriteMod(dataFolder, new Dictionary<string, byte[]?> { [Bank] = output });
    }

    /// <summary>FIFA's own whistle comes back.</summary>
    public static void Remove(string dataFolder)
    {
        PesNet.WriteMod(dataFolder, new Dictionary<string, byte[]?> { [Bank] = null });
        if (Directory.Exists(Folder(dataFolder)))
            Directory.Delete(Folder(dataFolder), recursive: true);
    }

    /// <summary>128 bits: 15-bit size, 'BOMB', clip, frame, zeros, "another frame follows" bit.</summary>
    static byte[] MarkerFrame(int index, bool more)
    {
        var frame = new System.Numerics.BigInteger(128) << 113;
        frame |= new System.Numerics.BigInteger(0x424F4D42) << 81;
        frame |= new System.Numerics.BigInteger(ClipId) << 65;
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

    // ---- Decoding with Windows' Media Foundation (MP3, WAV, M4A, WMA...) ----

    /// <summary>Any sound file Windows can play, as mono 16-bit at the given rate.</summary>
    internal static short[] Decode(string path, int rate)
    {
        var (src, channels, srcRate) = ReadFloat(path);
        if (channels == 0 || srcRate == 0 || src.Count < channels)
            return Array.Empty<short>();
        int frames = src.Count / channels;
        int outFrames = (int)((long)frames * rate / srcRate);
        var output = new short[outFrames];
        for (int i = 0; i < outFrames; i++)
        {
            double pos = (double)i * srcRate / rate;
            int a = Math.Min((int)pos, frames - 1), b = Math.Min(a + 1, frames - 1);
            float t = (float)(pos - a), sum = 0;
            for (int c = 0; c < channels; c++)
                sum += src[a * channels + c] + (src[b * channels + c] - src[a * channels + c]) * t;
            output[i] = (short)Math.Clamp(sum / channels * 32767f, -32768f, 32767f);
        }
        return output;
    }

    static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    static readonly Guid Audio = new("73647561-0000-0010-8000-00aa00389b71");
    static readonly Guid SubType = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    static readonly Guid FloatAudio = new("00000003-0000-0010-8000-00aa00389b71");
    static readonly Guid Channels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    static readonly Guid SampleRate = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    const uint FirstAudioStream = 0xFFFFFFFD, AllStreams = 0xFFFFFFFE, EndOfStream = 2;

    [DllImport("mfplat.dll")] static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] static extern int MFShutdown();
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfreadwrite.dll")]
    static extern int MFCreateSourceReaderFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IntPtr attributes,
                                                  out IntPtr reader);

    // COM calls by vtable slot (IUnknown 0-2, IMFAttributes 3-32, IMFSourceReader 3+).
    static unsafe IntPtr Slot(IntPtr obj, int n) => (*(IntPtr**)obj)[n];
    static unsafe void Release(IntPtr obj)
    {
        if (obj != IntPtr.Zero)
            ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(obj, 2))(obj);
    }

    static unsafe (List<float>, int, int) ReadFloat(string path)
    {
        var samples = new List<float>();
        uint channels = 0, rate = 0;
        if (MFStartup(0x00020070, 0) < 0)
            return (samples, 0, 0);
        IntPtr reader = IntPtr.Zero;
        try
        {
            if (MFCreateSourceReaderFromURL(path, IntPtr.Zero, out reader) < 0)
                return (samples, 0, 0);
            var select = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int>)Slot(reader, 4);
            select(reader, AllStreams, 0);
            select(reader, FirstAudioStream, 1);
            if (MFCreateMediaType(out IntPtr want) >= 0)
            {
                var setGuid = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Slot(want, 24);
                Guid k1 = MajorType, v1 = Audio, k2 = SubType, v2 = FloatAudio;
                setGuid(want, &k1, &v1);
                setGuid(want, &k2, &v2);
                ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)Slot(reader, 7))(
                    reader, FirstAudioStream, IntPtr.Zero, want);
                Release(want);
            }
            IntPtr got;
            if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(reader, 6))(reader, FirstAudioStream, &got) >= 0)
            {
                var getU32 = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint*, int>)Slot(got, 7);
                Guid kc = Channels, kr = SampleRate;
                getU32(got, &kc, &channels);
                getU32(got, &kr, &rate);
                Release(got);
            }
            var readSample = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)Slot(reader, 9);
            while (channels > 0 && rate > 0 && samples.Count < rate * channels * 30)
            {
                uint stream, flags = 0;
                long time;
                IntPtr sample = IntPtr.Zero;
                if (readSample(reader, FirstAudioStream, 0, &stream, &flags, &time, &sample) < 0)
                    break;
                if (sample != IntPtr.Zero)
                {
                    IntPtr buffer;
                    if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(sample, 41))(sample, &buffer) >= 0)
                    {
                        byte* data;
                        uint max, len;
                        if (((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)Slot(buffer, 3))(buffer, &data, &max, &len) >= 0)
                        {
                            var f = (float*)data;
                            for (uint i = 0; i < len / 4; i++)
                                samples.Add(f[i]);
                            ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(buffer, 4))(buffer);
                        }
                        Release(buffer);
                    }
                    Release(sample);
                }
                if ((flags & EndOfStream) != 0)
                    break;
            }
        }
        finally
        {
            Release(reader);
            MFShutdown();
        }
        return (samples, (int)channels, (int)rate);
    }
}
