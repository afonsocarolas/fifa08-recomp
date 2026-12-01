#pragma once

// Goal post colour (--goal_post_color=RRGGBB, "" = original white).
//
// The posts and crossbar are one model in each stadium container
// (data/sceneassets/stadium/stadium_N_M_container_0.rx2) with a DXT1
// texture: white paint, grass stains at the foot. About 35 stadiums (and the
// practice arena) share one 128x512 picture; Alvalade (158) has its own
// 32x256 one; other stadiums have pictures not found yet. A container is
// loaded raw into guest memory (Xenos tiled layout, 16-bit swapped), 4 KB
// aligned, mip 0 first and the smaller mips right after. So a thread looks
// in guest memory every second for those pictures (by a few of their
// blocks) and multiplies every block's two end colours by the chosen colour,
// before the stadium is first drawn. A painted copy no longer matches, so
// each copy is painted once.

#include <algorithm>
#include <chrono>
#include <cstdint>
#include <cstring>
#include <string>
#include <thread>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/memory/utils.h>
#include <rex/system/kernel_state.h>

REXCVAR_DEFINE_STRING(goal_post_color, "", "Game", "Goal post colour as RRGGBB (empty = original white)");

namespace fifa08::posts {

// A few blocks of each post texture (as stored in guest memory), and how
// many bytes from its start to paint.
struct Probe {
  uint32_t at;
  uint8_t bytes[8];
};
struct Picture {
  Probe probes[3];
  uint32_t span;
};
constexpr Picture kPictures[] = {
    // 128x512, shared: mip 0 (32 KB) + mips 1, 2 and the packed tail.
    {{{0x0000, {0xEF, 0x5D, 0xC6, 0x58, 0xBE, 0xAB, 0x0A, 0x55}},
      {0x4000, {0xDF, 0x1C, 0xD6, 0xBA, 0x02, 0x2A, 0x55, 0x2F}},
      {0x7FF8, {0x8C, 0x4F, 0x6B, 0x6C, 0xAF, 0x5F, 0xA0, 0x00}}},
     0x10000},
    // 32x256, Alvalade (stadium 158): mip 0 (16 KB, padded rows) + mip 1 and tail.
    {{{0x0000, {0xFF, 0xFF, 0xD6, 0x9A, 0xA5, 0xAD, 0x28, 0x03}},
      {0x0800, {0xEF, 0x7D, 0xCE, 0x59, 0x20, 0xA2, 0xF8, 0x5C}},
      {0x2000, {0xDE, 0xFB, 0xC6, 0x18, 0x00, 0x20, 0x85, 0x0F}}},
     0x6000},
};
constexpr uint32_t kMaxSpan = 0x10000;

struct Rgb {
  int r, g, b;
};

inline bool ParseColor(const std::string& s, Rgb& c) {
  std::string h = s;
  if (!h.empty() && h[0] == '#')
    h.erase(0, 1);
  if (h.size() != 6)
    return false;
  try {
    unsigned v = std::stoul(h, nullptr, 16);
    c = {int(v >> 16 & 255), int(v >> 8 & 255), int(v & 255)};
  } catch (...) {
    return false;
  }
  return !(c.r == 255 && c.g == 255 && c.b == 255);
}

inline uint16_t Tint(uint16_t c, const Rgb& t) {
  int r = (c >> 11 & 31) * t.r / 255, g = (c >> 5 & 63) * t.g / 255, b = (c & 31) * t.b / 255;
  return uint16_t(r << 11 | g << 5 | b);
}

// One DXT1 block in guest layout: each 16-bit word is stored big-endian.
inline void PaintBlock(uint8_t* p, const Rgb& t) {
  uint16_t c0 = uint16_t(p[0] << 8 | p[1]), c1 = uint16_t(p[2] << 8 | p[3]);
  uint32_t bits = uint32_t(p[4] << 8 | p[5]) | uint32_t(p[6] << 8 | p[7]) << 16;
  uint16_t n0 = Tint(c0, t), n1 = Tint(c1, t);
  if (c0 > c1) {  // four colours: keep n0 > n1
    if (n0 < n1) {
      std::swap(n0, n1);
      bits ^= 0x55555555;  // 0<->1, 2<->3
    } else if (n0 == n1) {
      bits = 0;  // one colour
    }
  } else if (n0 > n1) {  // three colours + transparent: keep n0 <= n1
    std::swap(n0, n1);
    for (int i = 0; i < 16; i++) {
      uint32_t v = bits >> (2 * i) & 3;
      if (v < 2)
        bits ^= 1u << (2 * i);  // 0<->1
    }
  }
  p[0] = uint8_t(n0 >> 8); p[1] = uint8_t(n0);
  p[2] = uint8_t(n1 >> 8); p[3] = uint8_t(n1);
  p[4] = uint8_t(bits >> 8); p[5] = uint8_t(bits);
  p[6] = uint8_t(bits >> 24); p[7] = uint8_t(bits >> 16);
}

inline int Scan(const Rgb& t) {
  auto* memory = REX_KERNEL_MEMORY();
  int painted = 0;
  // Physical memory (the container was found in the 0xE0000000 view; the
  // views overlap, but a painted copy no longer matches).
  for (uint64_t addr = 0xA0000000; addr < 0x100000000;) {
    auto* heap = memory->LookupHeap(uint32_t(addr));
    rex::memory::HeapAllocationInfo info = {};
    if (!heap || !heap->QueryRegionInfo(uint32_t(addr), &info) || !info.region_size) {
      addr += 0x10000;
      continue;
    }
    uint64_t end = uint64_t(info.base_address) + info.region_size;
    if (info.state & rex::memory::kMemoryAllocationCommit) {
      uint8_t* p = memory->TranslateVirtual<uint8_t*>(uint32_t(addr));
      for (uint64_t o = 0; o + kMaxSpan <= end - addr; o += 0x1000) {  // textures are 4 KB aligned
        for (const Picture& pic : kPictures) {
          bool same = true;
          for (const Probe& pr : pic.probes)
            same = same && std::memcmp(p + o + pr.at, pr.bytes, 8) == 0;
          if (!same)
            continue;
          for (uint32_t b = 0; b < pic.span; b += 8)
            PaintBlock(p + o + b, t);
          painted++;
          REXLOG_INFO("posts: painted the goal posts at {:08X}", uint32_t(addr + o));
        }
      }
    }
    addr = std::max<uint64_t>(end, addr + 0x1000);
  }
  return painted;
}

inline void Start() {
  Rgb t{};
  if (!ParseColor(REXCVAR_GET(goal_post_color), t))
    return;
  std::thread([t] {
    for (;;) {
      std::this_thread::sleep_for(std::chrono::seconds(1));
      Scan(t);
    }
  }).detach();
}

}  // namespace fifa08::posts
