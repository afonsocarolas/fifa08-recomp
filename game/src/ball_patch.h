#pragma once

// Ball size. The physics settings are loaded from attribdb by sub_8281E978
// into globals at 0x83095B80.. (the hidden "Physics/Attributes" page lists
// them): +0x24 ball mass 0.454, +0x28 ball radius 0.365 ft, +0x2C net shape
// passes. The net's contact code (sub_8281EFC8) has its own copy of the
// radius at 0x820DA53C.
//   --ball_size=200   percent of the original (0 or 100 = original)
//
// Gravity: the ball physics (sub_828125C0, sub_828167D0) and one more user
// (sub_827A9160) build their gravity vector from -9.81 at 0x820CCC94.
//   --gravity=17      percent (17 = the Moon; 0 or 100 = original)
// Bounce: the ball's material (32 bytes at 0x83095C50, next to the field's
// at 0x83095C10/0x83095C30) starts with its bounciness 0.85, four times.
//   --ball_bounce=140 percent (0 or 100 = original)
// Match speed: the game runs on the guest clock, so scaling it
// (Clock::set_guest_time_scalar) makes everything slower or faster.
//   --game_speed=50   percent (0 or 100 = original)
// Ice pitch (look): the grass shader's colours come from attribdb (one set
// for every pitch): pitch_grassColor 0.4308 0.4487 0.2244, pitch_dirtColor
// 0.6 0.5244 0.33 (in the practice arena; each stadium and lighting has its
// own, mixed into the pitch material every frame by code not found yet). So
// with Ice on a thread looks in guest memory every 2 s: attribdb's grass
// colours and the pitch materials' colour blocks become icy. The launcher
// also brightens the grass texture (pitchcolor_N). The white lines are a
// mask texture: painting it red made them vanish, so they stay white.
// Ice pitch (physics): the field's two materials (short and long grass, picked by
// angle) are each a bounciness splat then three more numbers, most likely
// the friction: 0.55 0.1 0.025 and 0.15 0.1 0.017. Ice makes them tiny.
//   --ice_pitch=true   (the sliding)   --pitch_theme=1..9   (the look: ice, lava, desert, neon, candy, night sky, retro, beach, futsal)

#include <algorithm>
#include <chrono>
#include <cmath>
#include <iterator>
#include <cstdint>
#include <cstring>
#include <thread>

#include <rex/chrono/clock.h>
#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/memory/utils.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>
#include <rex/system/kernel_state.h>

#include "goalnet_patch.h"
#include "ad_anim.h"
#include "net_anim.h"
#include "posts_patch.h"

REXCVAR_DEFINE_INT32(ball_size, 0, "Game", "Ball size in percent of the original (0 = original)");
REXCVAR_DEFINE_INT32(gravity, 0, "Game", "Gravity in percent of the original (17 = Moon, 0 = original)");
REXCVAR_DEFINE_INT32(ball_bounce, 0, "Game", "Ball bounciness in percent of the original (0 = original)");
REXCVAR_DEFINE_BOOL(ice_pitch, false, "Game", "Ice pitch: almost no grass friction, the ball slides on");
REXCVAR_DEFINE_INT32(pitch_theme, 0, "Game", "Pitch colours: 0 = original, 1 = ice, 2 = lava, 3 = desert, 4 = neon, 5 = candy, 6 = night sky, 7 = retro, 8 = beach, 9 = futsal");
REXCVAR_DEFINE_INT32(game_speed, 0, "Game", "Match speed in percent (50 = slow motion, 0 = original)");

namespace fifa08::ball {

constexpr uint32_t kRadius = 0x83095BA8;     // physics global
constexpr uint32_t kNetRadius = 0x820DA53C;  // constant in the net contact code
constexpr float kOriginal = 0.365f;
constexpr uint32_t kGravity = 0x820CCC94;    // -9.81
constexpr uint32_t kBallMaterial = 0x83095C50;

inline float Percent(int pct, int lo, int hi) {
  return pct > 0 && pct != 100 ? std::fmin(std::fmax(pct, lo), hi) / 100.0f : 1.0f;
}

inline float Load(const uint8_t* p) {
  uint32_t u = uint32_t(p[0]) << 24 | uint32_t(p[1]) << 16 | uint32_t(p[2]) << 8 | p[3];
  float f;
  std::memcpy(&f, &u, 4);
  return f;
}

inline void Store(uint8_t* p, float f) {
  uint32_t u;
  std::memcpy(&u, &f, 4);
  p[0] = uint8_t(u >> 24); p[1] = uint8_t(u >> 16); p[2] = uint8_t(u >> 8); p[3] = uint8_t(u);
}

inline float Scale() {
  int pct = REXCVAR_GET(ball_size);
  return pct > 0 ? std::fmin(std::fmax(pct, 25), 500) / 100.0f : 1.0f;
}

// Writes a float constant in the (read-only) image, if it holds `expect`.
inline void PatchConstant(uint32_t addr, float expect, float value, const char* what) {
  uint8_t* p = REX_KERNEL_MEMORY()->TranslateVirtual<uint8_t*>(addr);
  if (std::abs(Load(p) - expect) > 0.0001f) {
    REXLOG_WARN("ball: unexpected {} {}, not patching", what, Load(p));
    return;
  }
  rex::memory::PageAccess old;
  fifa08::goalnet::ProtectBytes(p, 4, rex::memory::PageAccess::kReadWrite, &old);
  Store(p, value);
  fifa08::goalnet::ProtectBytes(p, 4, old, nullptr);
  REXLOG_INFO("ball: {} {} -> {}", what, expect, value);
}

// After the XEX is loaded.
inline void PatchNetConstant() {
  if (float s = Scale(); s != 1.0f)
    PatchConstant(kNetRadius, kOriginal, kOriginal * s, "net ball radius");
  if (float g = Percent(REXCVAR_GET(gravity), 5, 300); g != 1.0f)
    PatchConstant(kGravity, -9.81f, -9.81f * g, "gravity");
  if (float v = Percent(REXCVAR_GET(game_speed), 25, 200); v != 1.0f) {
    rex::chrono::Clock::set_guest_time_scalar(v);
    REXLOG_INFO("ball: game speed x{}", v);
  }
}

// Pitch themes (the look; see the top of the file): the grass and dirt
// colours put in. Stadium lights are warm, so the colours lean cool.
struct Theme { float grass[3], dirt[3]; };
inline constexpr Theme kThemes[] = {
    {{0, 0, 0}, {0, 0, 0}},                   // 0 none
    {{0.62f, 0.80f, 1.0f}, {0.75f, 0.88f, 1.0f}},  // 1 ice
    {{0.95f, 0.20f, 0.03f}, {0.25f, 0.04f, 0.02f}},  // 2 lava: glowing red, dark cracks
    {{0.88f, 0.66f, 0.38f}, {0.72f, 0.52f, 0.30f}},  // 3 desert sand
    {{0.85f, 0.12f, 0.95f}, {0.15f, 0.90f, 1.0f}},   // 4 neon: purple, cyan
    {{1.0f, 0.45f, 0.75f}, {1.0f, 0.85f, 0.95f}},   // 5 candy: pink, white sugar
    {{0.06f, 0.10f, 0.35f}, {0.75f, 0.80f, 1.0f}},  // 6 night sky: deep blue, starry spots
    {{0.55f, 0.55f, 0.28f}, {0.62f, 0.50f, 0.32f}},  // 7 retro: faded olive, worn brown
    {{0.62f, 0.54f, 0.36f}, {0.55f, 0.47f, 0.31f}},  // 8 beach: pale golden sand
    {{0.02f, 0.26f, 0.52f}, {0.02f, 0.22f, 0.46f}},  // 9 futsal: blue indoor court
};
inline const Theme* PitchTheme() {
  int t = REXCVAR_GET(pitch_theme);
  return t >= 1 && t < int(std::size(kThemes)) ? &kThemes[t] : nullptr;
}
inline bool IsThemed(const uint8_t* c, const Theme& t) {
  return Load(c) == t.grass[0] && Load(c + 4) == t.grass[1];
}
inline void PutColor(uint8_t* c, const float* rgb) {
  Store(c, rgb[0]); Store(c + 4, rgb[1]); Store(c + 8, rgb[2]);
}

// attribdb (data/attribdb/attribdb.bin, unpacked) stays loaded whole; it
// holds the grass colours of every stadium and lighting, which the game mixes
// into the pitch material each frame. Found by its first bytes; every green
// colour in it (alpha 1, g > r > b) becomes icy, once.
inline void IceAttribdb(uint8_t* p, uint64_t len, uint32_t guest, const Theme& th) {
  static constexpr uint8_t kHeader[16] = {0x53, 0x74, 0x72, 0x45, 0x00, 0x00, 0x3A, 0x00,
                                          0x6E, 0x65, 0x77, 0x73, 0x68, 0x61, 0x64, 0x6F};  // "StrE" .. "newshado"
  static uint32_t done_at = 0;
  constexpr uint64_t kSize = 389156;
  for (uint64_t o = 0; o + kSize <= len; o += 16) {
    if (p[o] != 0x53 || std::memcmp(p + o, kHeader, 16) != 0)
      continue;
    if (done_at == guest + uint32_t(o) && IsThemed(p + o + 0x24AC0, th))
      return;  // this copy is done (0x24AC0: the practice arena's grass)
    int n = 0;
    for (uint64_t v = o; v + 16 <= o + kSize; v += 16) {
      float r = Load(p + v), g = Load(p + v + 4), b = Load(p + v + 8), w = Load(p + v + 12);
      if (w == 1.0f && g > r && r > b && b >= 0 && g >= 0.3f && g <= 0.85f && g - b > 0.15f) {
        PutColor(p + v, th.grass);
        n++;
      }
    }
    done_at = guest + uint32_t(o);
    REXLOG_INFO("ball: attribdb at {:08X}: {} grass colours themed", done_at, n);
    return;
  }
}

inline void IceScan() {
  const Theme* theme = PitchTheme();
  if (!theme)
    return;
  const Theme& th = *theme;
  // The pitch material's colour block, found by its shape: (1, 3, -10, 0),
  // (x, 3, 0, 0.5) with x 0.5 in the arena and 0.43 in stadiums, (1, 1, 1, 1),
  // diffCoeff, then grassColor (+0x40) and dirtColor (+0x50). Each stadium
  // has its own colours; the shape is the same.
  static constexpr uint8_t kHead[16] = {0x3F, 0x80, 0, 0, 0x40, 0x40, 0, 0, 0xC1, 0x20, 0, 0, 0, 0, 0, 0};
  static constexpr uint8_t kMarker[16] = {0x41, 0xC8, 0, 0, 0x41, 0x90, 0, 0, 0x41, 0, 0, 0, 0, 0, 0, 0};
  static constexpr uint8_t kOnes[16] = {0x3F, 0x80, 0, 0, 0x3F, 0x80, 0, 0, 0x3F, 0x80, 0, 0, 0x3F, 0x80, 0, 0};
  auto* memory = REX_KERNEL_MEMORY();
  int found = 0;
  // The heap the blocks were found in (0xBA..); other ranges are mapped
  // differently (reading 0x70000000 crashed).
  for (uint64_t addr = 0xA0000000; addr < 0xC0000000;) {
    auto* heap = memory->LookupHeap(uint32_t(addr));
    rex::memory::HeapAllocationInfo info = {};
    if (!heap || !heap->QueryRegionInfo(uint32_t(addr), &info) || !info.region_size) {
      addr += 0x10000;
      continue;
    }
    uint64_t end = uint64_t(info.base_address) + info.region_size;
    if (info.state & rex::memory::kMemoryAllocationCommit) {
      uint8_t* p = memory->TranslateVirtual<uint8_t*>(uint32_t(addr));
      IceAttribdb(p, end - addr, uint32_t(addr), th);
      for (uint64_t o = 0; o + 0x60 <= end - addr; o += 16) {  // vectors are 16-byte aligned
        // attribdb's pitch settings (one per stadium and lighting): (25, 18,
        // 8, 0), then grassColor and dirtColor, each with alpha 1.
        if (p[o] == 0x41 && std::memcmp(p + o, kMarker, 16) == 0 && Load(p + o + 28) == 1.0f &&
            Load(p + o + 44) == 1.0f && !IsThemed(p + o + 16, th)) {
          PutColor(p + o + 16, th.grass);
          PutColor(p + o + 32, th.dirt);
          found++;
          continue;
        }
        if (p[o] != 0x3F || p[o + 4] != 0x40 || std::memcmp(p + o, kHead, 16) != 0 ||
            std::memcmp(p + o + 32, kOnes, 16) != 0 || Load(p + o + 20) != 3.0f || Load(p + o + 28) != 0.5f)
          continue;
        uint8_t* grass = p + o + 0x40;
        if (IsThemed(grass, th))
          continue;  // done already
        PutColor(grass, th.grass);
        if (Load(grass + 16) > 0.0f)  // dirt, when the block has one
          PutColor(grass + 16, th.dirt);
        found++;
      }
    }
    addr = std::max<uint64_t>(end, addr + 0x1000);
  }
  static int logged = 0;
  if (found && logged < 5) {  // the game keeps rebuilding them; log the first few
    logged++;
    REXLOG_INFO("ball: themed {} pitch materials", found);
  }
}

inline void StartIceWatch() {
  fifa08::posts::Start();  // goal post colour, same kind of memory watch
  fifa08::netanim::Start();  // animated goal net
  fifa08::adanim::Start();  // animated ad boards
  if (!PitchTheme())
    return;
  std::thread([] {
    for (;;) {
      std::this_thread::sleep_for(std::chrono::seconds(2));
      IceScan();
    }
  }).detach();
}

}  // namespace fifa08::ball

// Physics settings loader.
extern "C" REX_FUNC(__imp__sub_8281E978);
extern "C" REX_FUNC(sub_8281E978) {
  using namespace fifa08::ball;
  __imp__sub_8281E978(ctx, base);
  if (float s = Scale(); s != 1.0f) {
    float r = Load(base + kRadius);
    Store(base + kRadius, r * s);
    REXLOG_INFO("ball: radius {} -> {} ft", r, r * s);
  }
  if (float b = Percent(REXCVAR_GET(ball_bounce), 10, 200); b != 1.0f) {
    // Set, not multiplied: the loader runs several times.
    for (int i = 0; i < 4; i++)
      Store(base + kBallMaterial + 4 * i, 0.85f * b);
    REXLOG_INFO("ball: bounciness x{} ({})", b, Load(base + kBallMaterial));
  }
  if (REXCVAR_GET(ice_pitch)) {
    // Set, not multiplied (the loader runs several times): 5% of the originals.
    static constexpr float kLow[3] = {0.55f, 0.1f, 0.025f}, kHigh[3] = {0.15f, 0.1f, 0.017f};
    for (int i = 0; i < 3; i++) {
      Store(base + 0x83095C20 + 4 * i, kLow[i] * 0.05f);
      Store(base + 0x83095C40 + 4 * i, kHigh[i] * 0.05f);
    }
    REXLOG_INFO("ball: ice pitch");
  }
}
