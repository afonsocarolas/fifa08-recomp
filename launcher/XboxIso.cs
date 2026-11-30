using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Fifa08Launcher;

/// <summary>
/// Reads an Xbox 360 disc image (.iso) in the XDVDFS format: a full disc dump
/// (XGD2/XGD3, where the game partition starts part-way in) or a trimmed
/// "xiso" (partition at the start). Used to copy the game files out once.
/// </summary>
public sealed class XboxIso : IDisposable
{
    const int Sector = 2048;
    static readonly long[] PartitionOffsets = { 0, 0xFD90000, 0x2080000, 0xFDA0000, 0x18300000 };
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("MICROSOFT*XBOX*MEDIA");

    public sealed record FileEntry(string Path, long Offset, long Size);

    readonly FileStream stream;
    readonly long partition;
    public IReadOnlyList<FileEntry> Files { get; }
    public long TotalSize => Files.Sum(f => f.Size);

    public XboxIso(string path)
    {
        stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        var header = new byte[28];
        foreach (long offset in PartitionOffsets)
        {
            if (offset + 0x10000 + header.Length > stream.Length)
                continue;
            stream.Position = offset + 0x10000;
            ReadExactly(header);
            if (!header.AsSpan(0, Magic.Length).SequenceEqual(Magic))
                continue;
            partition = offset;
            var files = new List<FileEntry>();
            ReadDirectory(BitConverter.ToUInt32(header, 20), BitConverter.ToUInt32(header, 24), "", files, 0);
            Files = files;
            return;
        }
        stream.Dispose();
        throw new InvalidDataException("This is not an Xbox 360 disc image.");
    }

    void ReadDirectory(uint sector, uint size, string path, List<FileEntry> files, int depth)
    {
        if (size == 0 || depth > 32)
            return;
        var dir = new byte[size];
        stream.Position = partition + (long)sector * Sector;
        ReadExactly(dir);
        // Entries form a binary tree: left and right child offsets in 4-byte units.
        var pending = new Stack<int>();
        var seen = new HashSet<int>();
        pending.Push(0);
        while (pending.Count > 0)
        {
            int at = pending.Pop() * 4;
            if (at + 14 > dir.Length || !seen.Add(at))
                continue;
            ushort left = BitConverter.ToUInt16(dir, at), right = BitConverter.ToUInt16(dir, at + 2);
            if (left == 0xFFFF)
                continue;  // padding at the end of a sector
            uint entrySector = BitConverter.ToUInt32(dir, at + 4), entrySize = BitConverter.ToUInt32(dir, at + 8);
            byte attributes = dir[at + 12], nameLength = dir[at + 13];
            if (at + 14 + nameLength > dir.Length)
                continue;
            string name = Encoding.Latin1.GetString(dir, at + 14, nameLength);
            if (left != 0) pending.Push(left);
            if (right != 0) pending.Push(right);
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..")
                continue;
            string full = path.Length == 0 ? name : path + "/" + name;
            if ((attributes & 0x10) != 0)
                ReadDirectory(entrySector, entrySize, full, files, depth + 1);
            else
                files.Add(new FileEntry(full, partition + (long)entrySector * Sector, entrySize));
        }
    }

    /// <summary>Copies every file into the folder; reports progress 0..1.</summary>
    public void ExtractTo(string folder, IProgress<double>? progress, CancellationToken cancel)
    {
        long total = Math.Max(TotalSize, 1), done = 0;
        var buffer = new byte[4 << 20];
        string root = Path.GetFullPath(folder);
        // default.xex last: a folder only counts as the game once it is there,
        // so a copy that stops half-way never looks finished.
        foreach (var file in Files.OrderBy(f => f.Path.Equals("default.xex", StringComparison.OrdinalIgnoreCase)))
        {
            string target = Path.GetFullPath(Path.Combine(root, file.Path.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                continue;  // never write outside the folder
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
            stream.Position = file.Offset;
            for (long left = file.Size; left > 0;)
            {
                cancel.ThrowIfCancellationRequested();
                int n = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                if (n == 0)
                    throw new EndOfStreamException($"The disc image ends early (in {file.Path}).");
                output.Write(buffer, 0, n);
                left -= n;
                done += n;
                progress?.Report((double)done / total);
            }
        }
    }

    /// <summary>A piece of one file (offset relative to the file's start).</summary>
    public byte[] Read(FileEntry file, long offset, int count)
    {
        var buffer = new byte[Math.Max(0, (int)Math.Min(count, file.Size - offset))];
        stream.Position = file.Offset + offset;
        ReadExactly(buffer);
        return buffer;
    }

    void ReadExactly(byte[] buffer)
    {
        for (int got = 0, n; got < buffer.Length; got += n)
            if ((n = stream.Read(buffer, got, buffer.Length - got)) == 0)
                throw new EndOfStreamException("The disc image is cut short.");
    }

    public void Dispose() => stream.Dispose();
}
