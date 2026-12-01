#pragma once

// Big head mode (--big_head=<percent>).
//
// Players are skinned on the GPU from a bone texture that sub_826118E8(r3 out,
// r4 A, r5 B) fills: C = A x B (row vectors: v' = v C, A affine), written as
// three texels = columns 0..2 of C. B is the bone's pose (translation = the
// joint in the world). sub_82613B90 calls it once per palette slot in order
// (A and B advance 64 bytes each), so a new run of B starts a new body. The
// head slots get a uniform scale around the neck joint.

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstring>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>

REXCVAR_DEFINE_INT32(big_head, 0, "Game", "Big head mode: head size in percent (0 = original)");

namespace fifa08::bighead {

inline uint32_t U32(const uint8_t* p) { return uint32_t(p[0]) << 24 | uint32_t(p[1]) << 16 | uint32_t(p[2]) << 8 | p[3]; }
inline void Store(uint8_t* p, float f) {
  uint32_t u;
  std::memcpy(&u, &f, 4);
  p[0] = uint8_t(u >> 24); p[1] = uint8_t(u >> 16); p[2] = uint8_t(u >> 8); p[3] = uint8_t(u);
}
inline float F(const uint8_t* p) {
  uint32_t u = U32(p);
  float f;
  std::memcpy(&f, &u, 4);
  return f;
}

// Which slots are the head: a player's bone palette has 251 slots, and,
// found by lifting groups of slots in the arena, 61 is the head and 61-119
// its face and hair; 60 is the neck. B's translation is the joint in the
// world (cm, y up). A body's slots arrive in order (B advances 64 bytes), so
// the run is measured at its first slot.

constexpr uint32_t kHeadFirst = 61, kHeadEnd = 120, kNeck = 60, kPalette = 251;

struct Body {
  uint32_t first_b = 0, count = 0;
  float neck[3] = {};
};

inline bool IsPose(const uint8_t* m) {
  if (U32(m + 12) != 0 || U32(m + 28) != 0 || U32(m + 44) != 0 || U32(m + 60) != 0x3F800000)
    return false;
  for (int i = 0; i < 16; i++)
    if (!std::isfinite(F(m + i * 4)) || std::fabs(F(m + i * 4)) > 1e6f)
      return false;
  return true;
}

inline void Measure(uint8_t* base, uint32_t b, Body& body) {
  body.first_b = b;
  // Only the neck and the head must look like poses (one odd bone elsewhere
  // must not switch the big head off for a frame).
  // Slot 250 too, so smaller skeletons (not players) are left alone.
  body.count = IsPose(base + b + kNeck * 64) && IsPose(base + b + kHeadFirst * 64) &&
                       IsPose(base + b + (kHeadEnd - 1) * 64) && IsPose(base + b + (kPalette - 1) * 64)
                   ? kPalette
                   : 0;
  if (body.count >= kHeadEnd) {
    const uint8_t* m = base + b + kNeck * 64;
    body.neck[0] = F(m + 48);
    body.neck[1] = F(m + 52);
    body.neck[2] = F(m + 56);
  }
}

}  // namespace fifa08::bighead

extern "C" REX_FUNC(__imp__sub_826118E8);
extern "C" REX_FUNC(sub_826118E8) {
  using namespace fifa08::bighead;
  uint32_t out = ctx.r3.u32, b = ctx.r5.u32;
  __imp__sub_826118E8(ctx, base);
  int percent = REXCVAR_GET(big_head);
  if (percent <= 0 || percent == 100)
    return;
  thread_local Body body;
  thread_local uint32_t last_b = 0;
  // A new body where B jumps, or after a full palette: two players' poses
  // can sit back to back in memory.
  if (b != last_b + 64 || body.first_b == 0 || (b - body.first_b) / 64 >= kPalette)
    Measure(base, b, body);
  last_b = b;
  uint32_t k = (b - body.first_b) / 64;
  if (body.count < kHeadEnd || k < kHeadFirst || k >= kHeadEnd)
    return;
  float s = std::clamp(percent, 25, 400) / 100.0f;
  uint8_t* o = base + out;  // texel c holds column c of C: rows 0..3 (row 3 = translation)
  for (int c = 0; c < 3; c++) {
    uint8_t* col = o + c * 16;
    Store(col, F(col) * s);
    Store(col + 4, F(col + 4) * s);
    Store(col + 8, F(col + 8) * s);
    Store(col + 12, F(col + 12) * s + body.neck[c] * (1.0f - s));
  }
}
