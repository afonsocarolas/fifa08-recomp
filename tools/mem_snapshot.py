"""Snapshot the running game's guest memory, then compare two snapshots.

  py tools/mem_snapshot.py save <out.npz>           all committed memory in 0x40000000-0xC0000000
  py tools/mem_snapshot.py diff <a.npz> <b.npz> <va> <vb> [--int] [--tol 1.5]

diff lists 4-byte aligned addresses whose big-endian float (or u32 with
--int) was about va in the first snapshot and about vb in the second, e.g.
the match clock in seconds at two paused moments.
"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from guest_mem import open_process, read, regions  # noqa: E402


def save(path):
    h = open_process("fifa08.exe")
    bases, chunks = [], []
    for base, size in regions(h, 0x40000000, 0xC0000000):
        for off in range(0, size, 1 << 24):
            n = min(1 << 24, size - off)
            data = read(h, base + off, n)
            if len(data) == n:
                bases.append(base + off)
                chunks.append(np.frombuffer(data, dtype=np.uint8))
    np.savez(path, bases=np.array(bases, dtype=np.uint64), **{f"c{i}": c for i, c in enumerate(chunks)})
    print(f"saved {sum(len(c) for c in chunks) >> 20} MB in {len(chunks)} chunks")


def diff(a_path, b_path, va, vb, as_int, tol):
    a, b = np.load(a_path), np.load(b_path)
    amap = {int(x): i for i, x in enumerate(a["bases"])}
    hits = 0
    for j, base in enumerate(b["bases"]):
        i = amap.get(int(base))
        if i is None:
            continue
        ca, cb = a[f"c{i}"], b[f"c{j}"]
        n = min(len(ca), len(cb)) // 4 * 4
        dt = ">u4" if as_int else ">f4"
        xa = ca[:n].view(dt).astype(np.float64)
        xb = cb[:n].view(dt).astype(np.float64)
        m = (np.abs(xa - va) <= tol) & (np.abs(xb - vb) <= tol)
        for k in np.where(m)[0][:50]:
            print(f"{int(base) + k * 4:08X} {xa[k]:.3f} -> {xb[k]:.3f}")
            hits += 1
    print(hits, "hits")


if __name__ == "__main__":
    if sys.argv[1] == "save":
        save(sys.argv[2])
    else:
        tol = float(sys.argv[sys.argv.index("--tol") + 1]) if "--tol" in sys.argv else 1.5
        diff(sys.argv[2], sys.argv[3], float(sys.argv[4]), float(sys.argv[5]), "--int" in sys.argv, tol)
