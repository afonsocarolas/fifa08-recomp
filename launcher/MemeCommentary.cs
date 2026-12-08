using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Fifa08Launcher;

/// <summary>
/// Meme goal commentary for FIFA 08, made on the player's PC from their own
/// Winning Eleven 10 / Bomba Patch (PS2) disc image. Nothing from that disc is
/// shipped: the clips are read from the ISO and written only into a local
/// folder next to the game files.
///
/// PS2 side: J_SOUND.AFS (ISO 9660) is an AFS archive of mono CRI ADX clips.
/// The 30 loudest different clips of 1.5 to 8 seconds are the shouts.
///
/// FIFA side: audiodata/speechdata/eng_us/speech_sth.big holds a 12-byte entry
/// per line (BE offset into the bank in speech_dat.big, then an EA SNR header).
/// Every line of the goal banks is pointed at a clip added to the end of a
/// copy of speech_dat.big, as EA-XMA blocks of "marker" frames ('BOMB', clip
/// number, frame number). The game's --xma_marker_dir option plays clips/N.raw
/// (44.1 kHz mono 16-bit) for those frames, and --speech_dir makes the game
/// read the two copies instead of the originals (which are never changed).
/// </summary>
public static class MemeCommentary
{
    const int Rate = 44100, ClipCount = 30;
    const string Speech = "audiodata/speechdata/eng_us";

    public static string Folder(string dataFolder) => Path.Combine(dataFolder, "bomba_local");
    public static string ClipFolder(string dataFolder) => Path.Combine(Folder(dataFolder), "clips");

    public static bool IsReady(string dataFolder) =>
        File.Exists(Path.Combine(Folder(dataFolder), "speech_sth.big")) &&
        File.Exists(Path.Combine(Folder(dataFolder), "speech_dat.big")) &&
        File.Exists(Path.Combine(ClipFolder(dataFolder), "1.raw"));

    /// <summary>Builds the meme commentary folder; throws with a message a player can read.</summary>
    public static void Build(string isoPath, string dataFolder)
    {
        string datSource = Path.Combine(dataFolder, Speech, "speech_dat.big");
        string sthSource = Path.Combine(dataFolder, Speech, "speech_sth.big");
        if (!File.Exists(datSource) || !File.Exists(sthSource))
            throw new InvalidDataException("The FIFA 08 English commentary files were not found.");

        List<short[]> clips = ReadClips(isoPath);
        string folder = Folder(dataFolder), clipFolder = ClipFolder(dataFolder);
        Directory.CreateDirectory(clipFolder);
        foreach (string old in Directory.GetFiles(clipFolder, "*.raw"))
            File.Delete(old);
        for (int k = 0; k < clips.Count; k++)
        {
            var bytes = new byte[clips[k].Length * 2];
            Buffer.BlockCopy(clips[k], 0, bytes, 0, bytes.Length);
            File.WriteAllBytes(Path.Combine(clipFolder, $"{k + 1}.raw"), bytes);
        }

        // speech_dat.big copy with the marker blocks at the end.
        string datTarget = Path.Combine(folder, "speech_dat.big");
        File.Copy(datSource, datTarget, overwrite: true);
        var starts = new List<(long Offset, byte[] Snr)>();
        using (var f = new FileStream(datTarget, FileMode.Open, FileAccess.ReadWrite))
        {
            f.Seek(0, SeekOrigin.End);
            for (int k = 0; k < clips.Count; k++)
            {
                f.Write(new byte[(int)((-f.Position) & 0x7F)]);
                var snr = new byte[8];
                PutBE(snr, 0, (3u << 24) | Rate);                        // EA-XMA, mono, 44.1 kHz
                PutBE(snr, 4, (1u << 30) | (uint)clips[k].Length);       // streamed, samples
                starts.Add((f.Position, snr));
                f.Write(MarkerBlocks(clips[k].Length, k + 1));
            }
        }

        var banks = BigArchive.Entries(datSource)
            .ToDictionary(e => e.Name.ToLowerInvariant(), e => (long)e.Offset);
        byte[] sth = File.ReadAllBytes(sthSource);
        int line = 0;
        foreach (var e in BigArchive.Entries(sthSource))
        {
            string name = e.Name.ToLowerInvariant();
            if (!name.EndsWith(".sth") || !name.Contains("goal") || name.StartsWith("bft_"))
                continue;
            if (!banks.TryGetValue(name[..^4] + ".dat", out long bank))
                continue;
            for (long p = e.Offset; p + 12 <= e.Offset + e.Size; p += 12, line++)
            {
                var (offset, snr) = starts[line % starts.Count];
                PutBE(sth, (int)p, (uint)(offset - bank));
                Array.Copy(snr, 0, sth, (int)p + 4, 8);
            }
        }
        File.WriteAllBytes(Path.Combine(folder, "speech_sth.big"), sth);
    }

    /// <summary>Takes the meme commentary away again (FIFA's own comes back).</summary>
    public static void Remove(string dataFolder)
    {
        if (Directory.Exists(Folder(dataFolder)))
            Directory.Delete(Folder(dataFolder), recursive: true);
    }

    // ---- FIFA side --------------------------------------------------------

    static void PutBE(byte[] b, int at, uint v)
    {
        b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v;
    }

    /// <summary>EA SNS blocks of one XMA packet each, 10 marker frames (512 samples) per block.</summary>
    static byte[] MarkerBlocks(int samples, int clip)
    {
        int frames = (samples + 511) / 512 + 1, left = samples;
        var output = new MemoryStream();
        for (int first = 0; first < frames; first += 10)
        {
            int n = Math.Min(10, frames - first);
            var block = new byte[8 + 4 + 4 + 16 * n];
            int body = block.Length - 8;
            int count = Math.Min(n * 512 - (first == 0 ? 512 : 0), left);
            left -= count;
            bool last = first + 10 >= frames;
            PutBE(block, 0, (last ? 0x80000000u : 0) | (uint)block.Length);
            PutBE(block, 4, (uint)count);
            PutBE(block, 8, ((uint)body << 2) | 2);
            PutBE(block, 12, (uint)n << 26);                             // packet header: frame count
            for (int k = 0; k < n; k++)
            {
                // 128 bits: 15-bit size, 'BOMB', clip, frame, zeros, "another frame follows" bit.
                var frame = new System.Numerics.BigInteger(128) << 113;
                frame |= new System.Numerics.BigInteger(0x424F4D42) << 81;
                frame |= new System.Numerics.BigInteger(clip) << 65;
                frame |= new System.Numerics.BigInteger(first + k) << 49;
                if (k + 1 < n)
                    frame |= 1;
                byte[] le = frame.ToByteArray(isUnsigned: true, isBigEndian: true);
                Array.Copy(le, 0, block, 16 + 16 * k + (16 - le.Length), le.Length);
            }
            output.Write(block);
        }
        return output.ToArray();
    }

    // ---- PS2 side ---------------------------------------------------------

    static List<short[]> ReadClips(string isoPath)
    {
        using var iso = File.OpenRead(isoPath);
        var (afsStart, _) = FindFile(iso, "J_SOUND.AFS")
            ?? throw new InvalidDataException("This disc image has no J_SOUND.AFS: it is not the Bomba Patch (PS2) disc.");
        byte[] head = ReadAt(iso, afsStart, 8);
        if (head[0] != 'A' || head[1] != 'F' || head[2] != 'S')
            throw new InvalidDataException("J_SOUND.AFS is not the archive the game uses.");
        int count = BitConverter.ToInt32(head, 4);
        byte[] toc = ReadAt(iso, afsStart + 8, count * 8);

        var found = new List<(double Loud, int Index, double Seconds)>();
        for (int i = 0; i < count; i++)
        {
            int offset = BitConverter.ToInt32(toc, i * 8), size = BitConverter.ToInt32(toc, i * 8 + 4);
            if (size < 0x20)
                continue;
            byte[] h = ReadAt(iso, afsStart + offset, 0x20);
            if (h[0] != 0x80 || h[1] != 0)
                continue;
            double seconds = (double)BE(h, 12) / BE(h, 8);
            if (seconds < 1.5 || seconds > 8)
                continue;
            byte[] d = ReadAt(iso, afsStart + offset, size);
            int start = (d[2] << 8 | d[3]) + 4, block = d[5];
            var scales = new List<int>();
            for (int p = start; p + block < d.Length; p += block)
            {
                int s = d[p] << 8 | d[p + 1];
                if (s < 0x8000)
                    scales.Add(s);
            }
            if (scales.Count == 0)
                continue;
            scales.Sort();
            int half = scales.Count / 2;
            found.Add((scales.Skip(half).Average(), i, seconds));
        }
        found.Sort((a, b) => a.Loud != b.Loud ? b.Loud.CompareTo(a.Loud) : b.Index.CompareTo(a.Index));

        var seen = new HashSet<string>();
        var clips = new List<short[]>();
        foreach (var (_, i, _) in found)
        {
            int offset = BitConverter.ToInt32(toc, i * 8), size = BitConverter.ToInt32(toc, i * 8 + 4);
            byte[] d = ReadAt(iso, afsStart + offset, size);
            if (!seen.Add(Convert.ToHexString(MD5.HashData(d.AsSpan(32)))))
                continue;
            clips.Add(DecodeTo44k(d));
            if (clips.Count == ClipCount)
                break;
        }
        if (clips.Count == 0)
            throw new InvalidDataException("No commentary clips were found in J_SOUND.AFS.");
        return clips;
    }

    static uint BE(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);

    static byte[] ReadAt(Stream s, long at, int count)
    {
        var b = new byte[count];
        s.Position = at;
        for (int got = 0, n; got < count; got += n)
            if ((n = s.Read(b, got, count - got)) == 0)
                throw new InvalidDataException("The disc image ends too early.");
        return b;
    }

    /// <summary>ISO 9660: byte offset and size of a file, searched in every folder.</summary>
    static (long, long)? FindFile(Stream iso, string name)
    {
        byte[] pvd = ReadAt(iso, 16 * 2048, 2048);
        if (pvd[0] != 1 || Encoding.ASCII.GetString(pvd, 1, 5) != "CD001")
            throw new InvalidDataException("This is not a PS2 disc image (.iso).");
        var folders = new Queue<(long, int)>();
        folders.Enqueue((BitConverter.ToUInt32(pvd, 156 + 2), (int)BitConverter.ToUInt32(pvd, 156 + 10)));
        var visited = new HashSet<long>();
        while (folders.Count > 0)
        {
            var (sector, size) = folders.Dequeue();
            if (!visited.Add(sector) || size > 1 << 22)
                continue;
            byte[] dir = ReadAt(iso, sector * 2048, size);
            for (int p = 0; p < dir.Length;)
            {
                int len = dir[p];
                if (len == 0)
                {
                    p = (p / 2048 + 1) * 2048;  // records don't cross sectors
                    continue;
                }
                uint extent = BitConverter.ToUInt32(dir, p + 2), bytes = BitConverter.ToUInt32(dir, p + 10);
                bool isDir = (dir[p + 25] & 2) != 0;
                int nameLength = dir[p + 32];
                string entry = Encoding.ASCII.GetString(dir, p + 33, nameLength).Split(';')[0];
                if (isDir && nameLength == 1 && dir[p + 33] <= 1) { }  // "." and ".."
                else if (isDir)
                    folders.Enqueue((extent, (int)bytes));
                else if (entry.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return (extent * 2048L, bytes);
                p += len;
            }
        }
        return null;
    }

    /// <summary>CRI ADX (4-bit, mono or stereo mixed down) to 44.1 kHz mono 16-bit, at half volume.</summary>
    static short[] DecodeTo44k(byte[] d)
    {
        int dataStart = (d[2] << 8 | d[3]) + 4, blockSize = d[5], channels = Math.Max(1, (int)d[7]);
        int rate = (int)BE(d, 8), samples = (int)BE(d, 12), cutoff = d[16] << 8 | d[17];
        double a = Math.Sqrt(2) - Math.Cos(2 * Math.PI * cutoff / rate), b = Math.Sqrt(2) - 1;
        double c = (a - Math.Sqrt((a + b) * (a - b))) / b;
        int c1 = (int)(c * 8192), c2 = (int)(c * c * -4096);
        int perBlock = (blockSize - 2) * 2;
        var mono = new double[samples];
        var h1 = new int[channels];
        var h2 = new int[channels];
        int done = 0;
        for (int pos = dataStart; done < samples && pos + blockSize * channels <= d.Length; pos += blockSize * channels)
        {
            bool end = false;
            for (int ch = 0; ch < channels; ch++)
            {
                int blk = pos + ch * blockSize;
                int raw = d[blk] << 8 | d[blk + 1];
                if ((raw & 0x8000) != 0) { end = true; break; }
                int scale = (raw & 0x1FFF) + 1;
                for (int k = 0; k < perBlock && done + k < samples; k++)
                {
                    int nib = (d[blk + 2 + k / 2] >> ((k & 1) == 0 ? 4 : 0)) & 15;
                    if (nib >= 8)
                        nib -= 16;
                    int p = Math.Clamp(nib * scale + ((c1 * h1[ch] + c2 * h2[ch]) >> 12), -32768, 32767);
                    h2[ch] = h1[ch];
                    h1[ch] = p;
                    mono[done + k] += p / 2.0 / channels;   // half volume: the clips are very loud
                }
            }
            if (end)
                break;
            done = Math.Min(done + perBlock, samples);
        }
        int length = (int)((long)done * Rate / rate);
        var output = new short[length];
        for (int i = 0; i < length; i++)
        {
            double at = (double)i * rate / Rate;
            int j = (int)at;
            double t = at - j, x = mono[j], y = j + 1 < done ? mono[j + 1] : x;
            output[i] = (short)Math.Clamp((int)(x + (y - x) * t), short.MinValue, short.MaxValue);
        }
        return output;
    }
}
