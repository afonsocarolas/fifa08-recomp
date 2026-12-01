"""Find float3 positions in the running game's guest memory (big-endian), e.g.
the match camera: x in [-6000, 6000], y (height) in [800, 4000], z in [-12000, -3000].

Usage: py -I tools/find_camera.py fifa08.exe [ylo yhi zlo zhi] [--keep prev.txt]
Prints the 4-byte aligned guest addresses holding such a triple, with values.
With --keep, only addresses listed in prev.txt (from an earlier run) are checked.
"""
import struct
import sys

import numpy as np

sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from guest_mem import open_process, read, regions  # noqa: E402

args = [a for a in sys.argv[1:] if not a.startswith("--")]
name = args[0]
ylo, yhi, zlo, zhi = (float(x) for x in args[1:5]) if len(args) >= 5 else (800, 4000, -12000, -3000)
h = open_process(name)
keep = None
if "--keep" in sys.argv:
    keep = [int(l.split()[0], 16) for l in open(sys.argv[sys.argv.index("--keep") + 1]) if l.strip()]

if keep is not None:
    for a in keep:
        b = read(h, a, 12)
        if len(b) == 12:
            x, y, z = struct.unpack(">3f", b)
            print(f"{a:08X} {x:.3f} {y:.3f} {z:.3f}")
    raise SystemExit

for base, size in regions(h, 0x40000000, 0x100000000):
    for off in range(0, size, 1 << 24):
        n = min(1 << 24, size - off)
        chunk = read(h, base + off, n + 8)
        if len(chunk) < 12:
            continue
        a = np.frombuffer(chunk[: len(chunk) // 4 * 4], dtype=">f4")
        y = a[1:-1]
        z = a[2:]
        x = a[:-2]
        m = (y > ylo) & (y < yhi) & (z > zlo) & (z < zhi) & (np.abs(x) < 6000)
        for i in np.where(m)[0]:
            print(f"{base + off + i * 4:08X} {x[i]:.3f} {y[i]:.3f} {z[i]:.3f}")
