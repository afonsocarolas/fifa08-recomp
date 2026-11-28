"""List the files inside EA BIG4/BIGF archives (FIFA 08's data*.big).

Usage: python tools/big_list.py <archive.big>... [--grep TEXT]
Prints offset, size and name for each entry.
"""
import struct
import sys


def entries(path):
    with open(path, "rb") as f:
        magic, _total, count, _header_size = struct.unpack(">4sIII", f.read(16))
        if magic not in (b"BIG4", b"BIGF"):
            raise ValueError(f"{path}: not a BIG archive ({magic!r})")
        for _ in range(count):
            offset, size = struct.unpack(">II", f.read(8))
            name = bytearray()
            while (c := f.read(1)) not in (b"\0", b""):
                name += c
            yield offset, size, name.decode("latin-1")


def refpack_decompress(data):
    """Decompress EA RefPack (QFS) data; returns it unchanged if it isn't packed."""
    if len(data) < 5 or data[1] != 0xFB or data[0] & 0x3E != 0x10:
        return data
    flags = data[0]
    size_bytes = 4 if flags & 0x80 else 3
    pos = 2
    if flags & 0x01:  # compressed size present
        pos += size_bytes
    out_size = int.from_bytes(data[pos:pos + size_bytes], "big")
    pos += size_bytes
    out = bytearray()
    while pos < len(data) and len(out) < out_size:
        b0 = data[pos]
        if b0 < 0x80:
            b1 = data[pos + 1]
            lit, length, dist = b0 & 3, ((b0 >> 2) & 7) + 3, ((b0 & 0x60) << 3) + b1 + 1
            pos += 2
        elif b0 < 0xC0:
            b1, b2 = data[pos + 1], data[pos + 2]
            lit, length, dist = b1 >> 6, (b0 & 0x3F) + 4, ((b1 & 0x3F) << 8) + b2 + 1
            pos += 3
        elif b0 < 0xE0:
            b1, b2, b3 = data[pos + 1], data[pos + 2], data[pos + 3]
            lit = b0 & 3
            length = ((b0 & 0x0C) << 6) + b3 + 5
            dist = ((b0 & 0x10) << 12) + (b1 << 8) + b2 + 1
            pos += 4
        elif b0 < 0xFC:
            lit, length, dist = ((b0 & 0x1F) << 2) + 4, 0, 0
            pos += 1
        else:
            lit, length, dist = b0 & 3, 0, 0
            pos += 1
        out += data[pos:pos + lit]
        pos += lit
        for _ in range(length):
            out.append(out[-dist])
        if b0 >= 0xFC:
            break
    return bytes(out)


def read(path, offset, size):
    """Read one entry's bytes, decompressed."""
    with open(path, "rb") as f:
        f.seek(offset)
        return refpack_decompress(f.read(size))


def write_big(path, files):
    """Write a BIG4 archive from {name: bytes} (stored uncompressed)."""
    names = list(files)
    index_size = sum(8 + len(n.encode("latin-1")) + 1 for n in names)
    header_size = 16 + index_size + 8  # header, index, "L277" footer
    offset = (header_size + 0x3F) & ~0x3F
    index, blobs = bytearray(), bytearray()
    for name in names:
        data = files[name]
        index += struct.pack(">II", offset + len(blobs), len(data)) + name.encode("latin-1") + b"\0"
        blobs += data
        blobs += b"\0" * (-len(blobs) % 0x40)
    total = offset + len(blobs)
    with open(path, "wb") as f:
        # The total size is little-endian, unlike every other field.
        f.write(b"BIG4" + struct.pack("<I", total) + struct.pack(">II", len(names), header_size))
        f.write(index + b"L277" + bytes([0x15, 0x05, 0, 0]))  # footer as in FIFA 08's own archives
        f.write(b"\0" * (offset - header_size))
        f.write(blobs)


def name_hash(name):
    """The game's file-name hash: djb2 (h * 33 + c) on signed chars, in 64 bits."""
    h = 5381
    for c in name.encode("latin-1"):
        h = (h * 33 + (c - 256 if c > 127 else c)) & 0xFFFFFFFFFFFFFFFF
    return h


def write_bh(big_path, bh_path):
    """Write the .bh index FIFA 08 needs next to each .big: a "ViV4" header,
    then (offset, size, unpacked size or 0, name hash) per file and an end
    record holding the archive size. The game sorts it by hash itself."""
    files = list(entries(big_path))
    total = 16 + (len(files) + 1) * 20
    out = bytearray(b"ViV4" + struct.pack("<I", total) + struct.pack(">II", len(files), total))
    with open(big_path, "rb") as f:
        for offset, size, name in files:
            f.seek(offset)
            head = f.read(5)
            packed = len(head) == 5 and head[1] == 0xFB and head[0] & 0x3E == 0x10
            unpacked = int.from_bytes(head[2:5], "big") if packed else 0
            out += struct.pack(">IIIQ", offset, size, unpacked, name_hash(name))
        f.seek(0, 2)
        out += struct.pack(">IIIQ", f.tell(), 0, 0, 0)
    with open(bh_path, "wb") as f:
        f.write(out)


def main(argv):
    grep = None
    if "--grep" in argv:
        i = argv.index("--grep")
        grep = argv[i + 1].lower()
        argv = argv[:i] + argv[i + 2:]
    for path in argv:
        for offset, size, name in entries(path):
            if grep is None or grep in name.lower():
                print(f"{path}\t{offset:#010x}\t{size}\t{name}")


if __name__ == "__main__":
    main(sys.argv[1:])
