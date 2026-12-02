"""Put PES 6's hexagon goal net into FIFA 08, read from YOUR PES 6 Xbox 360 disc.

    py tools/pes_net.py <PES6.iso> <FIFA 08 game data folder>      (put it in)
    py tools/pes_net.py --remove <FIFA 08 game data folder>         (take it out)

Nothing from PES is stored in this repository: the net picture is read from
the disc image each time and only written into the local mod archive
(data7.big next to the FIFA 08 data files).

PES 6 (Xbox 360) keeps its graphics in cv.img, an AFS archive. Stadium file 6
is a container (BE count, then offset/size/0xfffffff0 entries) of WESYS blobs
(0x00010157 + zlib, or 0x01010057 stored); its textures are "WE00" records:
16-byte header (bpp at +7, BE width/height at +8), a 256-entry RGBA palette,
then 8-bit indices. The hexagon net is a 256 x 256 one: white rope, see-through
holes.

FIFA 08's net shape comes from the first texture of
data/sceneassets/goalnet/goalnet_N.rx2 (N = 0..3): 256 x 256 DXT3 (alpha =
the holes), Xenos tiled, 16-bit swapped, at the data start (0x1000), with
mip 1 right after mip 0 and smaller mips packed behind. The tool writes the
hexagon into mip 0 and mip 1 and fills the small mips with an even, faint
rope colour (what a net looks like from far away).
"""
import os
import struct
import sys
import zlib

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import big_list  # noqa: E402
import rw4_texture  # noqa: E402
import xiso_extract  # noqa: E402

NET_FILES = [f"data/sceneassets/goalnet/goalnet_{n}.rx2" for n in range(4)]
PES_FILE, PES_BLOB = 6, 5  # stadium file and blob (depth-first) holding the net


# ---- PES side ---------------------------------------------------------------

def iso_file(iso, name):
    f = open(iso, "rb")
    base = xiso_extract.find_partition(f)
    f.seek(base + 32 * xiso_extract.SECTOR)
    root, size = struct.unpack("<II", f.read(xiso_extract.SECTOR)[20:28])
    for n, sector, sz, is_dir in xiso_extract.read_dir(f, base, root, size):
        if n == name and not is_dir:
            return f, base + sector * xiso_extract.SECTOR
    raise SystemExit(f"{name} not found on the disc (is this PES 6 for the Xbox 360?)")


def wesys(b):
    if b[:8] == b"\x00\x01\x01WESYS":
        zs = struct.unpack("<I", b[8:12])[0]
        return zlib.decompress(b[16:16 + zs])
    if b[:8] == b"\x01\x01\x00WESYS":
        return b[16:]
    return b


def items(d):
    if len(d) < 8:
        return []
    n = struct.unpack(">I", d[:4])[0]
    if not 1 <= n <= 64:
        return []
    out = []
    for k in range(n):
        e = d[8 + k * 12:20 + k * 12]
        if len(e) < 12:
            return []
        off, sz, flag = struct.unpack(">III", e)
        if flag != 0xFFFFFFF0 or off + sz > len(d):
            return []
        out.append(wesys(d[off:off + sz]))
    return out


def blobs(d, depth=0):
    yield d
    if depth < 2:
        for it in items(d):
            yield from blobs(it, depth + 1)


def pes_hexagon_net(iso):
    """The 256 x 256 RGBA hexagon net from PES 6's cv.img."""
    f, start = iso_file(iso, "cv.img")
    f.seek(start)
    count = struct.unpack("<I", f.read(8)[4:])[0]
    table = f.read(count * 8)
    off, size = struct.unpack("<II", table[PES_FILE * 8:PES_FILE * 8 + 8])
    f.seek(start + off)
    d = list(blobs(wesys(f.read(size))))[PES_BLOB]
    p = 0
    while (p := d.find(b"WE00", p)) >= 0:
        h = d[p:p + 16]
        w, hh = struct.unpack(">HH", h[8:12])
        if h[7] == 8 and (w, hh) == (256, 256):
            pal = np.frombuffer(d[p + 16:p + 1040], dtype=np.uint8).reshape(256, 4)
            pix = np.frombuffer(d[p + 1040:p + 1040 + w * hh], dtype=np.uint8)
            img = pal[pix].reshape(hh, w, 4)
            a = img[:, :, 3]
            # The net: mostly see-through, the rest light grey.
            if 0.5 < (a < 64).mean() < 0.95 and img[a >= 64][:, :3].mean() > 150:
                return img
        p += 4
    raise SystemExit("The hexagon net was not found on this disc.")


# ---- FIFA side --------------------------------------------------------------

def dxt3_block(px):
    """16 RGBA pixels (4x4) -> one DXT3 block (alpha 4-bit, then a DXT1 colour block), little-endian."""
    a = (px[:, 3].astype(int) + 8) // 17
    alpha = 0
    for i in range(16):
        alpha |= int(a[i]) << (4 * i)
    rgb = px[:, :3].astype(int)
    lum = rgb @ np.array([3, 6, 1])
    hi, lo = rgb[lum.argmax()], rgb[lum.argmin()]

    def c565(c):
        return (int(c[0]) * 31 + 127) // 255 << 11 | (int(c[1]) * 63 + 127) // 255 << 5 | (int(c[2]) * 31 + 127) // 255

    # DXT3 colour blocks always use four colours, whatever the end point order.
    c0, c1 = c565(hi), c565(lo)
    pal = np.array([hi, lo, (2 * hi + lo) // 3, (hi + 2 * lo) // 3])
    idx = ((rgb[:, None, :] - pal[None, :, :]) ** 2).sum(2).argmin(1)
    bits = 0
    for i in range(16):
        bits |= int(idx[i]) << (2 * i)
    return struct.pack("<QHHI", alpha, c0, c1, bits)


def encode_level(img):
    """RGBA image -> tiled, 16-bit swapped DXT3 bytes (pitch at least 32 blocks)."""
    h, w = img.shape[:2]
    bw, bh = w // 4, h // 4
    lin = bytearray()
    for by in range(bh):
        for bx in range(bw):
            lin += dxt3_block(img[by * 4:by * 4 + 4, bx * 4:bx * 4 + 4].reshape(16, 4))
    size = max(bw, 32) * max(bh, 32) * 16
    return rw4_texture.swap16(rw4_texture.tile(bytes(lin), bw, bh, 16, size))


def downscale(img):
    """Half size: colour averaged over the rope, alpha the maximum, so thin ropes stay solid
    (the game cuts the net out with an alpha test; averaged alpha would make it vanish)."""
    h, w = img.shape[0] // 2, img.shape[1] // 2
    q = img.reshape(h, 2, w, 2, 4).astype(int)
    a = q[..., 3]
    weight = a[..., None] + 1
    rgb = (q[..., :3] * weight).sum((1, 3)) // weight.sum((1, 3))
    out = np.zeros((h, w, 4), dtype=np.uint8)
    out[..., :3] = rgb
    out[..., 3] = a.max((1, 3))
    return out


# Where each level starts, after the data start (from FIFA's own goalnet_N.rx2):
# levels 0..3 tiled with a pitch of at least 32 blocks, level 4 and smaller
# packed in one 32 x 32 block tile at 0x1C000.
LEVELS = [(0x00000, 256), (0x10000, 128), (0x14000, 64), (0x18000, 32), (0x1C000, 16)]
TAIL_END = 0x20000  # the rope texture follows


def make_net_file(rx2, hexnet):
    b = bytearray(rx2)
    start = struct.unpack(">I", b[0x28:0x2C])[0]  # 0x1000
    img = hexnet
    tail_fill = None
    for at, size in LEVELS:
        while img.shape[0] > size:
            img = downscale(img)
        data = encode_level(img)
        if size == 16:
            # The rest of the packed tail (2x2 and 1x1 levels): the same far-away rope.
            far = img
            while far.shape[0] > 4:
                far = downscale(far)
            tail_fill = rw4_texture.swap16(dxt3_block(far.reshape(16, 4)))
            for o in range(start + at, start + TAIL_END, 16):
                b[o:o + 16] = tail_fill
            # Level 4 itself: 4 x 4 blocks at the start of the tail tile.
            lin = rw4_texture.untile(rw4_texture.swap16(data), 4, 4, 16)
            for by in range(4):
                for bx in range(4):
                    dst = start + at + rw4_texture.tiled_offset(bx, by, 32, 4)
                    b[dst:dst + 16] = rw4_texture.swap16(lin[(by * 4 + bx) * 16:(by * 4 + bx) * 16 + 16])
        else:
            b[start + at:start + at + len(data)] = data
    return bytes(b)


def original(data_folder, name):
    for n in range(1, 7):
        path = os.path.join(data_folder, f"data{n}.big")
        if not os.path.exists(path):
            continue
        for off, size, entry in big_list.entries(path):
            if entry == name:
                with open(path, "rb") as f:
                    f.seek(off)
                    return big_list.refpack_decompress(f.read(size))
    raise SystemExit(f"{name} not found in the FIFA 08 data")


def write_mod(data_folder, new_files):
    """Rewrites data7.big/.bh with new_files (name -> bytes, None = remove), keeping the rest."""
    path = os.path.join(data_folder, "data7.big")
    files = []
    if os.path.exists(path):
        for off, size, entry in big_list.entries(path):
            if entry not in new_files:
                with open(path, "rb") as f:
                    f.seek(off)
                    files.append((entry, f.read(size)))
    files += [(n, d) for n, d in new_files.items() if d is not None]

    def be(v):
        return struct.pack(">I", v)

    index, offsets = b"", []
    header = 16 + sum(8 + len(n) + 1 for n, _ in files) + 8
    at = first = (header + 0x3F) & ~0x3F
    for n, d in files:
        offsets.append(at)
        index += be(at) + be(len(d)) + n.encode("latin-1") + b"\0"
        at += (len(d) + 0x3F) & ~0x3F
    with open(path, "wb") as f:
        f.write(b"BIG4" + struct.pack("<I", at) + be(len(files)) + be(header) + index + b"L277\x15\x05\0\0")
        f.write(b"\0" * (first - header))
        for _, d in files:
            f.write(d + b"\0" * ((-len(d)) & 0x3F))
    total = 16 + (len(files) + 1) * 20
    with open(path[:-4] + ".bh", "wb") as f:
        f.write(b"ViV4" + struct.pack("<I", total) + be(len(files)) + be(total))
        for (n, d), o in zip(files, offsets):
            h = 5381
            for c in n.encode("latin-1"):
                h = (h * 33 + (c - 256 if c > 127 else c)) & 0xFFFFFFFFFFFFFFFF
            f.write(be(o) + be(len(d)) + be(0) + be(h >> 32) + be(h & 0xFFFFFFFF))
        f.write(be(at) + b"\0" * 16)


def main():
    if sys.argv[1] == "--remove":
        write_mod(sys.argv[2], {n: None for n in NET_FILES})
        print("PES 6 net removed")
        return
    iso, data_folder = sys.argv[1], sys.argv[2]
    hexnet = pes_hexagon_net(iso)
    write_mod(data_folder, {n: make_net_file(original(data_folder, n), hexnet) for n in NET_FILES})
    print("PES 6 hexagon net put in", os.path.join(data_folder, "data7.big"))


if __name__ == "__main__":
    main()
