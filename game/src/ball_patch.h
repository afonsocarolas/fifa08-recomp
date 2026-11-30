#pragma once

// Ball size. The physics settings are loaded from attribdb by sub_8281E978
// into globals at 0x83095B80.. (the hidden "Physics/Attributes" page lists
// them): +0x24 ball mass 0.454, +0x28 ball radius 0.365 ft, +0x2C net shape
// passes. The net's contact code (sub_8281EFC8) has its own copy of the
// radius at 0x820DA53C.
//   --ball_size=200   percent of the original (0 or 100 = original)

#include <cmath>
#include <cstdint>
#include <cstring>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/memory/utils.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>
#include <rex/system/kernel_state.h>

REXCVAR_DEFINE_INT32(ball_size, 0, "Game", "Ball size in percent of the original (0 = original)");

namespace fifa08::ball {

constexpr uint32_t kRadius = 0x83095BA8;     // physics global
constexpr uint32_t kNetRadius = 0x820DA53C;  // constant in the net contact code
constexpr float kOriginal = 0.365f;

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

// After the XEX is loaded: the net code's constant (read-only page).
inline void PatchNetConstant() {
  float s = Scale();
  if (s == 1.0f)
    return;
  uint8_t* p = REX_KERNEL_MEMORY()->TranslateVirtual<uint8_t*>(kNetRadius);
  if (std::abs(Load(p) - kOriginal) > 0.0001f) {
    REXLOG_WARN("ball: unexpected net radius {}, not patching", Load(p));
    return;
  }
  rex::memory::PageAccess old;
  rex::memory::Protect(p, 4, rex::memory::PageAccess::kReadWrite, &old);
  Store(p, kOriginal * s);
  rex::memory::Protect(p, 4, old);
}

}  // namespace fifa08::ball

// Physics settings loader.
extern "C" REX_FUNC(__imp__sub_8281E978);
extern "C" REX_FUNC(sub_8281E978) {
  using namespace fifa08::ball;
  __imp__sub_8281E978(ctx, base);
  float s = Scale();
  if (s == 1.0f)
    return;
  float r = Load(base + kRadius);
  Store(base + kRadius, r * s);
  REXLOG_INFO("ball: radius {} -> {} ft", r, r * s);
}
