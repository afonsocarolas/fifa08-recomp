"""Read and write the single texture in an EA RenderWare 4 (Xbox 360) .rx2 file,
like FIFA 08's data/sceneassets/goalnet/netcolor_N_textures.rx2.

    py -I tools/rw4_texture.py info  <file.rx2>
    py -I tools/rw4_texture.py export <file.rx2> <out.png>
    py -I tools/rw4_texture.py import <file.rx2> <in.png> <out.rx2>

The image is a Xenos texture: DXT1 (format 0x12) or 8888 (0x06), stored in
the GPU's tiled layout with 16-bit byte swapping. The fetch constant (6
big-endian dwords) sits right after the 0xffff0000 0xffff0000 marker pair;
the pixel data starts at the file's data section (header dword at 0x28).
Only DXT1 is written (import re-encodes every mip level).
"""
import struct
import sys

import numpy as np

FMT_DXT1 = 0x12
FMT_8888 = 0x06


def find_fetch(data):
    marker = bytes.fromhex("ffff0000ffff0000")
    i = data.find(marker)
    if i < 0:
        raise ValueError("no texture fetch constant found")
    return i + 8


def info(data):
    f = find_fetch(data)
    d = struct.unpack(">6I", data[f:f + 24])
    fmt = d[1] & 0x3F
    endian = (d[1] >> 6) & 3
    width = (d[2] & 0x1FFF) + 1
    height = ((d[2] >> 13) & 0x1FFF) + 1
    tiled = bool(d[0] >> 31)
    mips = ((d[5] >> 6) & 0xF) + 1 if d[5] else 1  # max mip level + 1
    data_start = struct.unpack(">I", data[0x28:0x2C])[0]
    return dict(fetch_at=f, dwords=d, format=fmt, endian=endian, width=width, height=height, tiled=tiled,
                mips=mips, data_start=data_start)


def tiled_offset(x, y, width, bpp_log2):
    """Xenos XGAddress2DTiledOffset: element (x, y) in a tiled surface `width` elements wide."""
    aligned_width = (width + 31) & ~31
    macro = ((x >> 5) + (y >> 5) * (aligned_width >> 5)) << (bpp_log2 + 7)
    micro = ((x & 7) + ((y & 6) << 2)) << bpp_log2
    offset = macro + ((micro & ~15) << 1) + (micro & 15) + ((y & 8) << (3 + bpp_log2)) + ((y & 1) << 4)
    return ((offset & ~511) << 3) + ((offset & 448) << 2) + (offset & 63) + ((y & 16) << 7) + \
        (((((y & 8) >> 2) + (x >> 3)) & 3) << 6)


def untile(raw, blocks_w, blocks_h, block_bytes):
    bpp_log2 = block_bytes.bit_length() - 1
    out = bytearray(blocks_w * blocks_h * block_bytes)
    pitch = max(blocks_w, 32)
    for y in range(blocks_h):
        for x in range(blocks_w):
            src = tiled_offset(x, y, pitch, bpp_log2)
            dst = (y * blocks_w + x) * block_bytes
            out[dst:dst + block_bytes] = raw[src:src + block_bytes]
    return bytes(out)


def tile(linear, blocks_w, blocks_h, block_bytes, size):
    bpp_log2 = block_bytes.bit_length() - 1
    out = bytearray(size)
    pitch = max(blocks_w, 32)
    for y in range(blocks_h):
        for x in range(blocks_w):
            dst = tiled_offset(x, y, pitch, bpp_log2)
            src = (y * blocks_w + x) * block_bytes
            out[dst:dst + block_bytes] = linear[src:src + block_bytes]
    return bytes(out)


def swap16(b):
    a = np.frombuffer(b, dtype=np.uint8).reshape(-1, 2)[:, ::-1]
    return a.tobytes()


def rgb565(c):
    r = ((c >> 11) & 31) * 255 // 31
    g = ((c >> 5) & 63) * 255 // 63
    b = (c & 31) * 255 // 31
    return np.array([r, g, b, 255], dtype=np.int32)


def decode_dxt1(linear, w, h):
    img = np.zeros((h, w, 4), dtype=np.uint8)
    bw = w // 4
    for i in range(len(linear) // 8):
        c0, c1, bits = struct.unpack("<HHI", linear[i * 8:i * 8 + 8])
        p0, p1 = rgb565(c0), rgb565(c1)
        if c0 > c1:
            pal = [p0, p1, (2 * p0 + p1) // 3, (p0 + 2 * p1) // 3]
        else:
            pal = [p0, p1, (p0 + p1) // 2, np.array([0, 0, 0, 0])]
        bx, by = i % bw, i // bw
        for py in range(4):
            for px in range(4):
                img[by * 4 + py, bx * 4 + px] = pal[(bits >> (2 * (py * 4 + px))) & 3]
    return img


def to565(rgb):
    r, g, b = (int(v) for v in rgb[:3])
    return ((r * 31 + 127) // 255) << 11 | ((g * 63 + 127) // 255) << 5 | ((b * 31 + 127) // 255)


def encode_dxt1(img):
    """Simple DXT1: end points = darkest/brightest pixel of each block, alpha < 128 -> transparent."""
    h, w = img.shape[:2]
    out = bytearray()
    for by in range(0, h, 4):
        for bx in range(0, w, 4):
            block = img[by:by + 4, bx:bx + 4].reshape(-1, 4).astype(np.int32)
            opaque = block[:, 3] >= 128
            has_alpha = not opaque.all()
            colors = block[opaque, :3] if opaque.any() else block[:, :3]
            lum = colors @ np.array([3, 6, 1])
            hi, lo = to565(colors[lum.argmax()]), to565(colors[lum.argmin()])
            if has_alpha:
                c0, c1 = min(hi, lo), max(hi, lo)  # c0 <= c1: 3 colours + transparent
                pal = [rgb565(c0)[:3], rgb565(c1)[:3], (rgb565(c0)[:3] + rgb565(c1)[:3]) // 2]
            else:
                if hi == lo:
                    hi = min(hi + 1, 0xFFFF) if hi < 0xFFFF else hi
                    lo = hi - 1 if hi == 0xFFFF else lo
                c0, c1 = max(hi, lo), min(hi, lo)
                p0, p1 = rgb565(c0)[:3], rgb565(c1)[:3]
                pal = [p0, p1, (2 * p0 + p1) // 3, (p0 + 2 * p1) // 3]
            bits = 0
            for k, px in enumerate(block):
                if has_alpha and px[3] < 128:
                    idx = 3
                else:
                    idx = int(np.argmin([((px[:3] - p) ** 2).sum() for p in pal]))
                bits |= idx << (2 * k)
            out += struct.pack("<HHI", c0, c1, bits)
    return bytes(out)


def mip_chain(i):
    """(offset, width, height) of each mip level in the data section."""
    levels = []
    w, h, off = i["width"], i["height"], 0
    for level in range(i["mips"]):
        bw, bh = max(w // 4, 1), max(h // 4, 1)
        size = max(bw, 32) * max(bh, 32) * 8  # tiled surfaces pad to 32x32 blocks
        levels.append((off, w, h, size))
        off += size
        w, h = max(w // 2, 4), max(h // 2, 4)
    return levels


def export(data, path):
    from PIL import Image
    i = info(data)
    if i["format"] != FMT_DXT1:
        raise ValueError(f"format {i['format']:#x} not supported")
    off, w, h, size = mip_chain(i)[0]
    raw = data[i["data_start"] + off:i["data_start"] + off + size]
    if i["endian"] == 1:
        raw = swap16(raw)
    linear = untile(raw, w // 4, h // 4, 8) if i["tiled"] else raw
    Image.fromarray(decode_dxt1(linear, w, h)).save(path)


def import_png(data, png, out_path):
    from PIL import Image
    i = info(data)
    if i["format"] != FMT_DXT1:
        raise ValueError(f"format {i['format']:#x} not supported")
    src = Image.open(png).convert("RGBA")
    out = bytearray(data)
    for off, w, h, size in mip_chain(i):
        level = np.asarray(src.resize((w, h), Image.LANCZOS))
        linear = encode_dxt1(level)
        raw = tile(linear, w // 4, h // 4, 8, size) if i["tiled"] else linear
        if i["endian"] == 1:
            raw = swap16(raw)
        start = i["data_start"] + off
        if start + len(raw) > len(out):
            break
        out[start:start + len(raw)] = raw
    open(out_path, "wb").write(out)


if __name__ == "__main__":
    cmd, src = sys.argv[1], sys.argv[2]
    data = open(src, "rb").read()
    if cmd == "info":
        i = info(data)
        print({k: (v if k != "dwords" else " ".join(f"{x:08X}" for x in v)) for k, v in i.items()})
        print("mips:", mip_chain(i))
    elif cmd == "export":
        export(data, sys.argv[3])
    elif cmd == "import":
        import_png(data, sys.argv[3], sys.argv[4])
