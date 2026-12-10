#pragma once

// Goal net size. FIFA 08 ignores the stadium table's net fields and builds
// both nets from two constants in its code (the match setup in sub_824B0F70
// loads them; the pitch size sits next to them), in feet:
//   0x8206354C  net height 8.202 ft (250 cm)
//   0x82063550  net width 24.409 ft (744 cm)
// They are read at boot, so they are patched right after the XEX is loaded.
// Depth (7.5 ft = 229 cm) is a constant the pitch layout copies, so a wrapper
// around that function (below) writes the new depth.
//
// Shape: the net is a cloth (sub_82826388 builds it) whose roof ends at the
// roof depth (6.5 ft) and whose back reaches the ground one "bottom offset"
// (1 ft) further out. sub_82825F60 then puts 4 support poles behind it,
// 3 ft above the crossbar and 2 ft behind the bottom, and hangs the net
// from them. Those 3 and 2 are shared constants, so the wrapper shifts the
// net's own height and offset while the poles are made, then puts them back.
//   --goalnet_width=1000 --goalnet_height=300 --goalnet_depth=300
//   --goalnet_roof=150 --goalnet_pole_height=60 --goalnet_pole_back=40
//   (centimetres, 0 = original)
// Softness: --goalnet_iterations=1 (very soft) .. 3 (original) .. stiffer.

#ifndef _WIN32
#include <unistd.h>
#endif
#include <cmath>
#include <cstdint>
#include <cstring>
#include <algorithm>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/memory/utils.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>
#include <rex/system/kernel_state.h>

#include "net_pes.h"
#include "replay_cam.h"

REXCVAR_DEFINE_INT32(goalnet_width, 0, "Game", "Goal net width in cm (0 = original 744)");
REXCVAR_DEFINE_INT32(goalnet_height, 0, "Game", "Goal net height in cm (0 = original 250)");
REXCVAR_DEFINE_INT32(goalnet_depth, 0, "Game", "Goal net depth at the ground in cm (0 = original 229)");
REXCVAR_DEFINE_INT32(goalnet_roof, 0, "Game", "Goal net roof depth in cm, at most the depth (0 = original: depth - 30)");
REXCVAR_DEFINE_INT32(goalnet_pole_height, 0, "Game", "Net support poles: height above the crossbar in cm (0 = original 91)");
REXCVAR_DEFINE_DOUBLE(goalnet_iterations, 0, "Game", "Goal net stiffness: shape passes per step, 1 = very soft, 3 = original, 20 = stiffest (0 = original)");
REXCVAR_DEFINE_INT32(goalnet_lift, 0, "Game", "Box net: how far the top-back of the net is raised above (or, negative, lowered below) the crossbar, in cm (0 = original flat roof)");
REXCVAR_DEFINE_DOUBLE(goalnet_tightness, 0, "Game", "Goal net tightness: 1.01 = original, lower = looser and baggier (0.9..1.1, 0 = original)");
REXCVAR_DEFINE_INT32(goalnet_bounce, 0, "Game", "Goal net bounce in percent (how much the ball bounces back out; 0 = original)");
REXCVAR_DEFINE_INT32(goalnet_pole_back, 0, "Game", "Net support poles: distance behind the net bottom in cm (0 = original 61)");

namespace fifa08::goalnet {

// Makes a few bytes of the (read-only) game image writable or puts the old
// access back. Linux and Android only accept whole pages (Windows rounds by
// itself), so the range is widened to the pages around it.
inline void ProtectBytes(void* at, size_t size, rex::memory::PageAccess access, rex::memory::PageAccess* old) {
#ifdef _WIN32
  const uintptr_t page = 4096;
#else
  const uintptr_t page = uintptr_t(sysconf(_SC_PAGESIZE));
#endif
  uintptr_t lo = uintptr_t(at) & ~(page - 1);
  uintptr_t hi = (uintptr_t(at) + size + page - 1) & ~(page - 1);
  rex::memory::Protect(reinterpret_cast<void*>(lo), hi - lo, access, old);
}

constexpr uint32_t kHeightAddr = 0x8206354C;
constexpr uint32_t kWidthAddr = 0x82063550;
constexpr float kCmPerFoot = 30.48f;

inline float LoadBE(const uint8_t* p) {
  uint32_t u = uint32_t(p[0]) << 24 | uint32_t(p[1]) << 16 | uint32_t(p[2]) << 8 | p[3];
  float f;
  std::memcpy(&f, &u, 4);
  return f;
}

inline void StoreBE(uint8_t* p, float f) {
  uint32_t u;
  std::memcpy(&u, &f, 4);
  p[0] = uint8_t(u >> 24); p[1] = uint8_t(u >> 16); p[2] = uint8_t(u >> 8); p[3] = uint8_t(u);
}

inline void Apply() {
  int width = REXCVAR_GET(goalnet_width), height = REXCVAR_GET(goalnet_height);
  if (width <= 0 && height <= 0)
    return;
  uint8_t* h = REX_KERNEL_MEMORY()->TranslateVirtual<uint8_t*>(kHeightAddr);
  uint8_t* w = REX_KERNEL_MEMORY()->TranslateVirtual<uint8_t*>(kWidthAddr);
  // Only patch the image this was worked out on.
  if (std::abs(LoadBE(h) - 8.202f) > 0.001f || std::abs(LoadBE(w) - 24.409f) > 0.001f) {
    REXLOG_WARN("goalnet: unexpected constants ({}, {}), not patching", LoadBE(h), LoadBE(w));
    return;
  }
  rex::memory::PageAccess old;
  ProtectBytes(h, 8, rex::memory::PageAccess::kReadWrite, &old);
  if (height > 0)
    StoreBE(h, height / kCmPerFoot);
  if (width > 0)
    StoreBE(w, width / kCmPerFoot);
  ProtectBytes(h, 8, old, nullptr);
  REXLOG_INFO("goalnet: width {} cm, height {} cm", width > 0 ? width : 744, height > 0 ? height : 250);
}

}  // namespace fifa08::goalnet

// Replaces the weak alias of the recompiled pitch-layout function, which
// stores the net depth (7.5 ft, at +32 and +36) next to the pitch, box and
// goal sizes.
extern "C" REX_FUNC(__imp__sub_82663A00);
extern "C" REX_FUNC(sub_82663A00) {
  uint32_t pitch = ctx.r3.u32;
  __imp__sub_82663A00(ctx, base);
  {
    float a = fifa08::goalnet::LoadBE(base + pitch), b = fifa08::goalnet::LoadBE(base + pitch + 4);
    float len = std::max(a, b);
    if (len > 200 && len < 500)  // feet
      fifa08::replaycam::PitchHalf() = len * fifa08::goalnet::kCmPerFoot / 2;
    REXLOG_INFO("goalnet: pitch {:.1f} x {:.1f} ft", a, b);
  }
  if (int depth = REXCVAR_GET(goalnet_depth); depth > 0) {
    float feet = depth / fifa08::goalnet::kCmPerFoot;
    fifa08::goalnet::StoreBE(base + pitch + 32, feet);
    fifa08::goalnet::StoreBE(base + pitch + 36, feet);
    REXLOG_INFO("goalnet: depth {} cm", depth);
  }
}

// Net builder. Settings struct in r4: +16 width, +20 height, +24 roof depth,
// +80 bottom offset (the back's foot is at roof + offset), all in feet.
extern "C" REX_FUNC(__imp__sub_82826388);
extern "C" REX_FUNC(sub_82826388) {
  using namespace fifa08::goalnet;
  {
    // Some stadiums hand the builder their own net size instead of the
    // patched constants: use the chosen size there too.
    uint8_t* p = base + ctx.r4.u32;
    int width = REXCVAR_GET(goalnet_width), height = REXCVAR_GET(goalnet_height);
    static int logged = 0;
    if (logged < 4) {
      logged++;
      REXLOG_INFO("goalnet: builder got {:.1f} x {:.1f} ft", LoadBE(p + 16), LoadBE(p + 20));
    }
    if (width > 0)
      StoreBE(p + 16, width / kCmPerFoot);
    if (height > 0)
      StoreBE(p + 20, height / kCmPerFoot);
  }
  if (int roof = REXCVAR_GET(goalnet_roof); roof > 0) {
    uint8_t* p = base + ctx.r4.u32;
    float bottom = LoadBE(p + 24) + LoadBE(p + 80);
    // May reach past the bottom: the bottom offset then goes negative and the
    // back leans in toward the goal as it goes down (a box net's overhang).
    float r = roof / kCmPerFoot;
    StoreBE(p + 24, r);
    StoreBE(p + 80, bottom - r);
  }
  __imp__sub_82826388(ctx, base);
}

// Box net (--goalnet_lift, cm). The builder makes the cloth's points first
// (net +80/+84: begin/end, 96 bytes each; position at +32, previous at +48,
// rest at +64; feet: x depth away from the pitch, y height, z across), then
// sub_82825C30 measures the springs between them. Lifting the points just
// before that, the springs' lengths fit the new shape, so the net keeps it
// instead of springing back into humps. Points are raised the more the
// further back and the higher they are; crossbar and ground stay put.
extern "C" REX_FUNC(__imp__sub_82825C30);
extern "C" REX_FUNC(sub_82825C30) {
  using namespace fifa08::goalnet;
  if (int lift_cm = REXCVAR_GET(goalnet_lift); lift_cm != 0) {
    uint8_t* q = base + ctx.r3.u32;
    auto u32 = [](uint8_t* v) { return uint32_t(v[0]) << 24 | v[1] << 16 | v[2] << 8 | v[3]; };
    uint32_t arr = u32(q + 80), end = u32(q + 84);
    int count = arr && end > arr ? int((end - arr) / 96) : 0;
    float front = 1e9f, back = 0, top = 0;
    for (int i = 0; i < count; i++) {
      uint8_t* pt = base + arr + i * 96 + 32;
      float ax = std::fabs(LoadBE(pt)), y = LoadBE(pt + 4);
      front = std::fmin(front, ax);
      back = std::fmax(back, ax);
      top = std::fmax(top, y);
    }
    float lift = lift_cm / kCmPerFoot, span = back - front;
    if (count > 0 && span > 0.5f && top > 1) {
      for (int i = 0; i < count; i++)
        for (int k : {32, 48, 64}) {
          uint8_t* pt = base + arr + i * 96 + k;
          float x = LoadBE(pt), y = LoadBE(pt + 4);
          float t = (std::fabs(x) - front) / span;
          StoreBE(pt + 4, y + lift * std::clamp(t * 1.2f, 0.0f, 1.0f) * (y / top));
        }
      REXLOG_INFO("goalnet: box net, back raised {} cm ({} points)", lift_cm, count);
    }
  }
  uint32_t net_obj = ctx.r3.u32;
  __imp__sub_82825C30(ctx, base);
  fifa08::netpes::Register(base, net_obj);
}

// Support poles. Net object in r3: +148 height, +208 bottom offset.
extern "C" REX_FUNC(__imp__sub_82825F60);
extern "C" REX_FUNC(sub_82825F60) {
  using namespace fifa08::goalnet;
  int pole_h = REXCVAR_GET(goalnet_pole_height), pole_b = REXCVAR_GET(goalnet_pole_back);
  if (pole_h <= 0 && pole_b <= 0) {
    __imp__sub_82825F60(ctx, base);
    return;
  }
  uint8_t* h = base + ctx.r3.u32 + 148;
  uint8_t* b = base + ctx.r3.u32 + 208;
  float height = LoadBE(h), offset = LoadBE(b);
  if (pole_h > 0)
    StoreBE(h, height + pole_h / kCmPerFoot - 3.0f);
  if (pole_b > 0)
    StoreBE(b, offset + pole_b / kCmPerFoot - 2.0f);
  __imp__sub_82825F60(ctx, base);
  StoreBE(h, height);
  StoreBE(b, offset);
}

// Net physics setup (net class vtable slot 1, called once per net). It copies
// the cloth tuning from attribdb; +32 is how many times per step the cloth is
// pulled back into shape (3). Fewer passes make a softer, baggier net.
// Between whole numbers (1.5), the net's contact step (slot 4, sub_82820A40)
// gets the higher count on that share of the calls (1, 2, 1, 2...). Below 1
// some calls get 0 passes; much below 1 (0.7) the net stretches a little more
// on every hit and ends up torn apart, so the launcher stops at 1.
namespace fifa08::goalnet {
inline void SetPasses(uint8_t* base, uint32_t net, uint32_t v) {
  uint8_t* p = base + net + 32;
  p[0] = uint8_t(v >> 24); p[1] = uint8_t(v >> 16); p[2] = uint8_t(v >> 8); p[3] = uint8_t(v);
}
inline double Passes() { return std::clamp(REXCVAR_GET(goalnet_iterations), 0.0, 20.0); }
inline constexpr uint32_t kNetVtable = 0x820DA5B4;
}  // namespace fifa08::goalnet

extern "C" REX_FUNC(__imp__sub_8281E190);
extern "C" REX_FUNC(sub_8281E190) {
  using namespace fifa08::goalnet;
  __imp__sub_8281E190(ctx, base);
  if (double passes = Passes(); passes > 0) {
    SetPasses(base, ctx.r3.u32, uint32_t(std::max(1.0, std::floor(passes))));
    REXLOG_INFO("goalnet: {} shape passes", passes);
  }
  // The same copy puts the net's tightness (1.01, four times) at +48 and its
  // material (bounciness 0.05 first, four times) at +240.
  uint8_t* net = base + ctx.r3.u32;
  auto put4 = [](uint8_t* p, float v) {
    uint32_t u;
    std::memcpy(&u, &v, 4);
    for (int i = 0; i < 4; i++) {
      p[i * 4] = uint8_t(u >> 24); p[i * 4 + 1] = uint8_t(u >> 16); p[i * 4 + 2] = uint8_t(u >> 8); p[i * 4 + 3] = uint8_t(u);
    }
  };
  if (double tight = REXCVAR_GET(goalnet_tightness); tight > 0)
    put4(net + 48, float(std::clamp(tight, 0.9, 1.1)));
  if (int bounce = REXCVAR_GET(goalnet_bounce); bounce > 0)
    put4(net + 240, 0.05f * std::clamp(bounce, 0, 400) / 100.0f);
}

extern "C" REX_FUNC(__imp__sub_82820A40);
extern "C" REX_FUNC(sub_82820A40) {
  using namespace fifa08::goalnet;
  double passes = Passes();
  if (passes > 0 && passes != std::floor(passes)) {
    uint8_t* vt = base + ctx.r3.u32;
    uint32_t vtable = uint32_t(vt[0]) << 24 | uint32_t(vt[1]) << 16 | uint32_t(vt[2]) << 8 | vt[3];
    if (vtable == kNetVtable) {
      static thread_local double share = 0;
      share += passes - std::floor(passes);
      uint32_t v = uint32_t(std::floor(passes));
      if (share >= 1) { share -= 1; ++v; }
      SetPasses(base, ctx.r3.u32, v);
    }
  }
  uint32_t net_obj = ctx.r3.u32;
  bool is_net = fifa08::netpes::U32(base + net_obj) == kNetVtable;
  __imp__sub_82820A40(ctx, base);
  if (is_net) {
    fifa08::netpes::NoteStep(net_obj);
    fifa08::netpes::Step(base, net_obj);
  }
}
