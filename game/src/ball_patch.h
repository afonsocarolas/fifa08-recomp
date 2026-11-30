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

#include <cmath>
#include <cstdint>
#include <cstring>

#include <rex/chrono/clock.h>
#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/memory/utils.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>
#include <rex/system/kernel_state.h>

REXCVAR_DEFINE_INT32(ball_size, 0, "Game", "Ball size in percent of the original (0 = original)");
REXCVAR_DEFINE_INT32(gravity, 0, "Game", "Gravity in percent of the original (17 = Moon, 0 = original)");
REXCVAR_DEFINE_INT32(ball_bounce, 0, "Game", "Ball bounciness in percent of the original (0 = original)");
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
  rex::memory::Protect(p, 4, rex::memory::PageAccess::kReadWrite, &old);
  Store(p, value);
  rex::memory::Protect(p, 4, old);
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
}
