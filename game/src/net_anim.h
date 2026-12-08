#pragma once

// Animated goal net (--net_anim=1..4):
//   1 = scrolling (the mesh slides along), 2 = rainbow (colours flow across),
//   3 = pulse (the net glows brighter and dimmer), 4 = disco (flashing colours).
//
// The net's pictures are loaded raw into guest memory (Xenos tiled layout,
// 16-bit swapped, 4 KB aligned), exactly as they are stored after the file's
// header: data/sceneassets/goalnet/netcolor_N_textures.rx2 (the colour, a
// 128x128 DXT1 with its mips in 32 KB) and goalnet_N.rx2 (the mesh, a 256x256
// DXT3; mip 0 is the first 64 KB). At start the game files are read (data7
// first, as the game does, then data1-6) to know what those pictures look
// like; a thread finds them in memory, then redraws them about 20 times a
// second from the originals. The GPU sees the writes like the game's own.
// Before each write the picture must still hold what was written last time,
// so memory that was freed and reused (a new match) is never touched.

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <fstream>
#include <string>
#include <thread>
#include <vector>

#include <rex/cvar.h>
#include <rex/filesystem.h>
#include <rex/logging.h>
#include <rex/memory/utils.h>
#include <rex/system/kernel_state.h>

#include "mod_archive.h"
#include "posts_patch.h"

REXCVAR_DEFINE_INT32(net_anim, 0, "Game", "Animated goal net: 0 off, 1 scrolling, 2 rainbow, 3 pulse, 4 disco");

namespace fifa08::netanim {

/// EA RefPack (QFS); data that isn't packed comes back unchanged.
inline std::vector<uint8_t> Unpack(const std::vector<uint8_t>& d) {
  if (d.size() < 5 || d[1] != 0xFB || (d[0] & 0x3E) != 0x10)
    return d;
  size_t sizeBytes = (d[0] & 0x80) ? 4 : 3, pos = 2;
  if (d[0] & 0x01)
    pos += sizeBytes;
  size_t outSize = 0;
  for (size_t i = 0; i < sizeBytes; i++)
    outSize = outSize << 8 | d[pos + i];
  pos += sizeBytes;
  std::vector<uint8_t> out;
  out.reserve(outSize);
  while (pos < d.size() && out.size() < outSize) {
    uint8_t b0 = d[pos];
    size_t lit, len, dist;
    if (b0 < 0x80) {
      uint8_t b1 = d[pos + 1];
      lit = b0 & 3, len = ((b0 >> 2) & 7) + 3, dist = ((b0 & 0x60) << 3) + b1 + 1;
      pos += 2;
    } else if (b0 < 0xC0) {
      uint8_t b1 = d[pos + 1], b2 = d[pos + 2];
      lit = b1 >> 6, len = (b0 & 0x3F) + 4, dist = ((b1 & 0x3F) << 8) + b2 + 1;
      pos += 3;
    } else if (b0 < 0xE0) {
      uint8_t b1 = d[pos + 1], b2 = d[pos + 2], b3 = d[pos + 3];
      lit = b0 & 3, len = ((b0 & 0x0C) << 6) + b3 + 5, dist = ((b0 & 0x10) << 12) + (b1 << 8) + b2 + 1;
      pos += 4;
    } else if (b0 < 0xFC) {
      lit = ((b0 & 0x1F) << 2) + 4, len = 0, dist = 0;
      pos += 1;
    } else {
      lit = b0 & 3, len = 0, dist = 0;
      pos += 1;
    }
    for (size_t i = 0; i < lit && pos < d.size(); i++)
      out.push_back(d[pos++]);
    for (size_t i = 0; i < len && dist <= out.size(); i++)
      out.push_back(out[out.size() - dist]);
    if (b0 >= 0xFC)
      break;
  }
  return out;
}

/// A file from the game's archives, the way the game finds it: the mod
/// archive (data7) first, then data1-6.
inline std::vector<uint8_t> ReadGameFile(const std::string& name) {
  for (const char* arc : {"data7.big", "data1.big", "data2.big", "data3.big", "data4.big", "data5.big", "data6.big"}) {
    // rex::filesystem::OpenFile also reaches a USB drive on the Xbox.
    FILE* f = rex::filesystem::OpenFile(fifa08::mods::DataRoot() / arc, "rb");
    if (!f)
      continue;
    struct Closer {
      FILE* f;
      ~Closer() { std::fclose(f); }
    } closer{f};
    bool ok = true;
    auto be32 = [&] {
      uint8_t b[4] = {};
      ok = ok && std::fread(b, 1, 4, f) == 4;
      return uint32_t(b[0]) << 24 | uint32_t(b[1]) << 16 | uint32_t(b[2]) << 8 | b[3];
    };
    char magic[4] = {};
    if (std::fread(magic, 1, 4, f) != 4 ||
        (std::memcmp(magic, "BIG4", 4) != 0 && std::memcmp(magic, "BIGF", 4) != 0))
      continue;
    be32();
    uint32_t count = be32();
    be32();
    for (uint32_t i = 0; i < count && ok; i++) {
      uint32_t offset = be32(), size = be32();
      std::string entry;
      for (int c; (c = std::fgetc(f)) > 0;)
        entry += char(c);
      if (entry != name)
        continue;
      std::vector<uint8_t> data(size);
      ok = rex::filesystem::Seek(f, offset, SEEK_SET) && std::fread(data.data(), 1, size, f) == size;
      return ok ? Unpack(data) : std::vector<uint8_t>{};
    }
  }
  return {};
}

/// Xenos XGAddress2DTiledOffset; b = log2 of the block size (3 DXT1, 4 DXT3),
/// width in blocks (at least 32).
inline uint32_t TiledOffset(uint32_t x, uint32_t y, uint32_t width, uint32_t b) {
  uint32_t alignedWidth = (width + 31) & ~31u;
  uint32_t macro = ((x >> 5) + (y >> 5) * (alignedWidth >> 5)) << (b + 7);
  uint32_t micro = ((x & 7) + ((y & 6) << 2)) << b;
  uint32_t offset = macro + ((micro & ~15u) << 1) + (micro & 15) + ((y & 8) << (3 + b)) + ((y & 1) << 4);
  return ((offset & ~511u) << 3) + ((offset & 448) << 2) + (offset & 63) + ((y & 16) << 7) +
         (((((y & 8) >> 2) + (x >> 3)) & 3) << 6);
}

/// A net picture as stored in guest memory.
struct Picture {
  std::vector<uint8_t> raw;
  bool mesh;  // goalnet_N (DXT3 mesh) rather than netcolor_N (DXT1 colour)
};

/// One copy of a picture found in guest memory, and what was written there last.
struct Live {
  uint32_t addr;
  const Picture* pic;
  std::vector<uint8_t> last;
};

inline std::vector<Picture> LoadPictures(int style) {
  std::vector<Picture> pics;
  auto add = [&pics](const std::string& name, uint32_t span, bool mesh) {
    std::vector<uint8_t> d = ReadGameFile(name);
    if (d.size() < 0x30)
      return;
    uint32_t start = uint32_t(d[0x28]) << 24 | uint32_t(d[0x29]) << 16 | uint32_t(d[0x2A]) << 8 | d[0x2B];
    if (start < 0x30 || start + span > d.size())
      return;
    Picture p{std::vector<uint8_t>(d.begin() + start, d.begin() + start + span), mesh};
    for (const Picture& q : pics)
      if (q.raw == p.raw)
        return;  // the same picture as another net style
    pics.push_back(std::move(p));
  };
  if (style == 1)
    for (int n = 0; n < 4; n++)
      add("data/sceneassets/goalnet/goalnet_" + std::to_string(n) + ".rx2", 0x10000, true);
  else
    for (int n = 0; n < 8; n++)
      add("data/sceneassets/goalnet/netcolor_" + std::to_string(n) + "_textures.rx2", 0x8000, false);
  return pics;
}

inline fifa08::posts::Rgb Hsv(float h, float s, float v) {
  h = (h - std::floor(h)) * 6.0f;
  int i = int(h);
  float f = h - i, p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f));
  float r, g, b;
  switch (i % 6) {
    case 0: r = v, g = t, b = p; break;
    case 1: r = q, g = v, b = p; break;
    case 2: r = p, g = v, b = t; break;
    case 3: r = p, g = q, b = v; break;
    case 4: r = t, g = p, b = v; break;
    default: r = v, g = p, b = q; break;
  }
  return {int(r * 255), int(g * 255), int(b * 255)};
}

/// The picture at time t (seconds).
inline std::vector<uint8_t> Frame(const Picture& pic, int style, double t) {
  std::vector<uint8_t> out = pic.raw;
  if (pic.mesh) {
    // Scrolling: each row of the mesh's top level moves along, a block (4
    // pixels) at a time, wrapping around.
    uint32_t shift = uint32_t(t * 8.0) % 64;
    for (uint32_t y = 0; y < 64; y++)
      for (uint32_t x = 0; x < 64; x++)
        std::memcpy(&out[TiledOffset(x, y, 64, 4)], &pic.raw[TiledOffset((x + shift) % 64, y, 64, 4)], 16);
    return out;
  }
  // Where each 4x4 block of the colour's top level (32x32 blocks, 8 KB) sits.
  static const std::vector<uint16_t> where = [] {
    std::vector<uint16_t> w(1024);
    for (uint32_t y = 0; y < 32; y++)
      for (uint32_t x = 0; x < 32; x++)
        w[TiledOffset(x, y, 32, 3) / 8] = uint16_t(y << 5 | x);
    return w;
  }();
  static const fifa08::posts::Rgb disco[] = {
      {255, 40, 40}, {40, 255, 60}, {60, 90, 255}, {255, 230, 40}, {255, 50, 230}, {40, 240, 255}};
  const int step = int(t * 4.0);
  fifa08::posts::Rgb pulse{};
  if (style == 3) {
    float v = 0.3f + 0.7f * (0.5f + 0.5f * std::sin(float(t) * 4.4f));
    pulse = {int(255 * v), int(255 * v), int(255 * v)};
  }
  for (uint32_t o = 0; o + 8 <= out.size(); o += 8) {
    bool top = o < 0x2000;
    int x = top ? where[o / 8] & 31 : 0, y = top ? where[o / 8] >> 5 : 0;
    fifa08::posts::Rgb c;
    if (style == 2) {
      c = Hsv(float(t * 0.25) + x / 32.0f, 0.85f, 1.0f);  // a rainbow flowing across
    } else if (style == 3) {
      c = pulse;
    } else {
      uint32_t cell = top ? uint32_t(x / 8 + (y / 8) * 4) : 0;  // 4x4 squares
      uint32_t h = (cell + 1) * 2654435761u ^ uint32_t(step) * 40503u;
      c = disco[(h >> 13) % 6];
    }
    fifa08::posts::PaintBlock(&out[o], c);
  }
  return out;
}

inline void Scan(const std::vector<Picture>& pics, std::vector<Live>& live, int style, double t) {
  auto* memory = REX_KERNEL_MEMORY();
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
      for (uint64_t o = 0; o + 0x1000 <= end - addr; o += 0x1000) {  // 4 KB aligned
        for (const Picture& pic : pics) {
          if (o + pic.raw.size() > end - addr || std::memcmp(p + o, pic.raw.data(), 64) != 0 ||
              std::memcmp(p + o, pic.raw.data(), pic.raw.size()) != 0)
            continue;
          uint32_t at = uint32_t(addr + o);
          if (std::any_of(live.begin(), live.end(), [at](const Live& l) { return l.addr == at; }))
            continue;
          // Draw a frame straight away, so another view of the same memory
          // no longer matches.
          Live l{at, &pic, Frame(pic, style, t)};
          std::memcpy(p + o, l.last.data(), l.last.size());
          live.push_back(std::move(l));
          REXLOG_INFO("netanim: net {} at {:08X}", pic.mesh ? "mesh" : "colour", at);
          break;
        }
      }
    }
    addr = std::max<uint64_t>(end, addr + 0x1000);
  }
}

inline void Start() {
  int style = REXCVAR_GET(net_anim);
  if (style < 1 || style > 4)
    return;
  std::thread([style] {
    std::this_thread::sleep_for(std::chrono::seconds(2));  // the kernel is set up after this starts
    std::vector<Picture> pics = LoadPictures(style);
    if (pics.empty()) {
      REXLOG_WARN("netanim: the goal net pictures were not found in the game files");
      return;
    }
    std::vector<Live> live;
    auto start = std::chrono::steady_clock::now();
    for (int tick = 0;; tick++) {
      std::this_thread::sleep_for(std::chrono::milliseconds(50));
      if (!REX_KERNEL_STATE() || !REX_KERNEL_MEMORY())
        continue;
      double t = std::chrono::duration<double>(std::chrono::steady_clock::now() - start).count();
      auto* memory = REX_KERNEL_MEMORY();
      for (auto it = live.begin(); it != live.end();) {
        uint8_t* p = memory->TranslateVirtual<uint8_t*>(it->addr);
        size_t n = it->last.size();
        if (std::memcmp(p, it->last.data(), 64) != 0 || std::memcmp(p + n - 64, it->last.data() + n - 64, 64) != 0) {
          it = live.erase(it);  // gone (freed or reloaded)
          continue;
        }
        it->last = Frame(*it->pic, style, t);
        std::memcpy(p, it->last.data(), n);
        ++it;
      }
      if (tick % 40 == 0)
        Scan(pics, live, style, t);
    }
  }).detach();
}

}  // namespace fifa08::netanim
