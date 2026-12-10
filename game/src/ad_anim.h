#pragma once

// Animated ad boards (--ad_anim=N, N frames a second; 0 off).
//
// Each data/sceneassets/adboard/adboard_N.rx2 is a 512x512 DXT1 picture of 8
// strips (512x64) that the boards show one at a time. For a flip-book the
// launcher draws the 8 frames of an animation into the 8 strips (in data7).
// Here a thread finds those pictures in guest memory, the same way the
// animated nets do (see net_anim.h), and copies frame k onto every strip, then
// frame k+1, and so on: whichever strip a board shows, it plays the animation.
// Levels 0-4 (512 to 32 pixels wide) are redrawn; the small packed mips stay.

#include <algorithm>
#include <atomic>
#include <random>
#include <chrono>
#include <cstdint>
#include <cstring>
#include <string>
#include <thread>
#include <vector>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/memory/utils.h>
#include <rex/thread/mutex.h>
#include <rex/system/kernel_state.h>

#include "net_anim.h"

REXCVAR_DEFINE_INT32(ad_anim, 0, "Game", "Animated ad boards: frames a second (0 off); the 8 strips are the frames");
REXCVAR_DEFINE_INT32(ad_rotate, 0, "Game", "Dynamic ad boards: seconds between ad changes (0 off, -1 after every goal); each board moves on to another ad");
REXCVAR_DEFINE_BOOL(ad_random, false, "Game", "Dynamic ad boards: jump to a random other ad instead of the next one");

namespace fifa08::adanim {

constexpr uint32_t kSpan = 0x2E000;  // levels 0-4

struct Board {
  std::vector<uint8_t> raw;
};

// The big picture (level 0) and the smaller ones (levels 1-3) can sit apart
// in memory (a Xenos texture has a base and a mip address), so each part is
// found on its own.
struct Part {
  uint32_t offset, size;
};
constexpr Part kParts[2] = {{0, 0x20000}, {0x20000, kSpan - 0x20000}};

struct Live {
  uint32_t addr;
  const Board* board;
  Part part;
  std::vector<uint8_t> last;
};

inline std::vector<Board> LoadBoards() {
  std::vector<Board> boards;
  for (int n = 0; n < 64; n++) {
    std::vector<uint8_t> d =
        fifa08::netanim::ReadGameFile("data/sceneassets/adboard/adboard_" + std::to_string(n) + ".rx2");
    if (d.size() < 0x30)
      continue;
    uint32_t start = uint32_t(d[0x28]) << 24 | uint32_t(d[0x29]) << 16 | uint32_t(d[0x2A]) << 8 | d[0x2B];
    if (start < 0x30 || start + 0x30000 > d.size())
      continue;  // not a 512x512 board
    Board b{std::vector<uint8_t>(d.begin() + start, d.begin() + start + kSpan)};
    if (std::none_of(boards.begin(), boards.end(), [&b](const Board& o) { return o.raw == b.raw; }))
      boards.push_back(std::move(b));
  }
  return boards;
}

/// Frame k on all 8 strips. With rotate, strip s shows strip (s + k) % 8
/// instead, so every board moves on to its next ad and boards stay different.
inline bool g_rotate = false;
inline std::atomic<uint32_t> g_goals{0};

/// A goal went in (called from the goal confetti hook).
inline void Goal() { g_goals++; }
inline std::vector<uint8_t> Frame(const Board& board, uint32_t k) {
  std::vector<uint8_t> out = board.raw;
  static const uint32_t offsets[5] = {0, 0x20000, 0x28000, 0x2A000, 0x2C000};
  for (uint32_t level = 0; level < 5; level++) {
    uint32_t width = 128 >> level, rows = 16 >> level;  // blocks; block rows per strip
    const uint8_t* src = board.raw.data() + offsets[level];
    uint8_t* dst = out.data() + offsets[level];
    for (uint32_t strip = 0; strip < 8; strip++)
      for (uint32_t r = 0; r < rows; r++)
        for (uint32_t x = 0; x < width; x++)
          std::memcpy(dst + fifa08::netanim::TiledOffset(x, strip * rows + r, width, 3),
                      src + fifa08::netanim::TiledOffset(x, ((g_rotate ? strip + k : k) % 8) * rows + r, width, 3), 8);
  }
  return out;
}

/// Tells the GPU the picture changed, so it loads it again.
inline void Changed(uint32_t addr, uint32_t size) {
  REX_KERNEL_MEMORY()->TriggerPhysicalMemoryCallbacks(rex::thread::global_critical_region::AcquireDirect(),
                                                      addr, size, true, false);
}

inline void Scan(const std::vector<Board>& boards, std::vector<Live>& live, uint32_t k) {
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
      for (uint64_t o = 0; o + 0x1000 <= end - addr; o += 0x1000) {
        bool found = false;
        for (const Board& b : boards) {
          for (const Part& part : kParts) {
            const uint8_t* want = b.raw.data() + part.offset;
            if (o + part.size > end - addr || std::memcmp(p + o, want, 64) != 0 ||
                std::memcmp(p + o, want, part.size) != 0)
              continue;
            uint32_t at = uint32_t(addr + o);
            if (std::any_of(live.begin(), live.end(), [at](const Live& l) { return l.addr == at; }))
              continue;
            std::vector<uint8_t> frame = Frame(b, k);
            Live l{at, &b, part, std::vector<uint8_t>(frame.begin() + part.offset, frame.begin() + part.offset + part.size)};
            std::memcpy(p + o, l.last.data(), part.size);
            Changed(at, part.size);
            live.push_back(std::move(l));
            REXLOG_INFO("adanim: board {} at {:08X}", part.offset ? "small sizes" : "picture", at);
            found = true;
            break;
          }
          if (found)
            break;
        }
      }
    }
    addr = std::max<uint64_t>(end, addr + 0x1000);
  }
}

inline void Start() {
  int fps = REXCVAR_GET(ad_anim);
  int every = REXCVAR_GET(ad_rotate);
  if (fps >= 1) {
    fps = std::min(fps, 30);
  } else if (every >= 1 || every == -1) {
    g_rotate = true;
    fps = 2;  // look twice a second
  } else {
    return;
  }
  bool random = REXCVAR_GET(ad_random);
  std::thread([fps, every, random] {
    std::this_thread::sleep_for(std::chrono::seconds(2));  // the kernel is set up after this starts
    std::vector<Board> boards = LoadBoards();
    if (boards.empty()) {
      REXLOG_WARN("adanim: no ad boards found in the game files");
      return;
    }
    std::vector<Live> live;
    std::mt19937 rng{std::random_device{}()};
    uint32_t k = 0, last_step = 0;
    auto start = std::chrono::steady_clock::now();
    for (uint32_t tick = 0;; tick++) {
      std::this_thread::sleep_for(std::chrono::milliseconds(1000 / fps));
      if (!REX_KERNEL_STATE() || !REX_KERNEL_MEMORY())
        continue;
      double t = std::chrono::duration<double>(std::chrono::steady_clock::now() - start).count();
      bool new_k = !g_rotate;
      if (!g_rotate) {
        k = uint32_t(t * fps) % 8;
      } else {
        // How many changes so far: by the clock, or by the goals.
        uint32_t step = every == -1 ? g_goals.load() : uint32_t(t / every);
        if (step != last_step) {
          last_step = step;
          k = random ? (k + 1 + rng() % 7) % 8 : (k + 1) % 8;
          new_k = true;
          REXLOG_INFO("adanim: ads change ({})", k);
        }
      }
      auto* memory = REX_KERNEL_MEMORY();
      for (auto it = live.begin(); it != live.end();) {
        uint8_t* p = memory->TranslateVirtual<uint8_t*>(it->addr);
        size_t n = it->part.size;
        if (std::memcmp(p, it->last.data(), 64) != 0 || std::memcmp(p + n - 64, it->last.data() + n - 64, 64) != 0) {
          REXLOG_INFO("adanim: board at {:08X} changed by the game, let go", it->addr);
          it = live.erase(it);  // gone (freed or reloaded)
          continue;
        }
        if (new_k) {
          std::vector<uint8_t> frame = Frame(*it->board, k);
          it->last.assign(frame.begin() + it->part.offset, frame.begin() + it->part.offset + n);
          std::memcpy(p, it->last.data(), n);
          Changed(it->addr, uint32_t(n));
        }
        ++it;
      }
      if (tick % uint32_t(fps * 2) == 0)
        Scan(boards, live, k);
    }
  }).detach();
}

}  // namespace fifa08::adanim
