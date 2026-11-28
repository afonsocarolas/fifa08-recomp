"""List the float constants that guest functions in an address range load.

Usage: py -I tools/func_floats.py <default.xex> <xenon/ppc dir> <start hex> <end hex>

Follows `lis rX,HI` + `lfs/lfd fY,LO(rX)` pairs in the XenonRecomp output and
reads the constant from the decrypted image, so code that works with sizes
(goal width 7.32, height 2.44 ...) stands out.
"""
import os
import re
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from find_fn_pointers import load_image  # noqa: E402


def main(xex, gen_dir, start, end):
    start, end = int(start, 16), int(end, 16)
    base, image = load_image(xex)
    func_re = re.compile(r"PPC_FUNC_IMPL\(__imp__sub_([0-9A-F]+)\)")
    lis_re = re.compile(r"// lis (r\d+),(-?\d+)")
    lf_re = re.compile(r"// (lfs|lfd) (f\d+),(-?\d+)\((r\d+)\)")
    for name in sorted(os.listdir(gen_dir)):
        if not name.endswith(".cpp"):
            continue
        func, his, found = None, {}, []
        for line in open(os.path.join(gen_dir, name), encoding="utf-8", errors="replace"):
            if (m := func_re.search(line)):
                if func is not None and found:
                    print(f"sub_{func:08X}: " + "  ".join(found))
                func, his, found = int(m.group(1), 16), {}, []
                continue
            if func is None or not start <= func < end:
                continue
            if (m := lis_re.search(line)):
                his[m.group(1)] = (int(m.group(2)) & 0xFFFF) << 16
            elif (m := lf_re.search(line)) and m.group(4) in his:
                addr = (his[m.group(4)] + int(m.group(3))) & 0xFFFFFFFF
                off = addr - base
                if 0 <= off < len(image) - 8:
                    v = struct.unpack_from(">f" if m.group(1) == "lfs" else ">d", image, off)[0]
                    found.append(f"{v:g}")
        if func is not None and found and start <= func < end:
            print(f"sub_{func:08X}: " + "  ".join(found))


if __name__ == "__main__":
    if len(sys.argv) != 5:
        raise SystemExit(__doc__)
    main(*sys.argv[1:])
