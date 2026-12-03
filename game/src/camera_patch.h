#pragma once

// Camera editor: higher or lower, nearer or farther, zoom.
//   --camera_height=150     percent of the camera's height above the pitch (0 = original)
//   --camera_distance=120   percent of its distance to what it looks at (0 = original)
//   --camera_zoom=130       percent zoom (130 = 30% closer view, 0 = original)
//
// Every 3D camera is pushed with sub_826BD808(r3 camera, r4 flag), which
// builds its view and projection matrices for the frame. The camera object:
// +0x00 right, +0x10 up, +0x20 forward (each a float4, w 0), +0x30 position
// (cm, y up), +0x5C/+0x60 tan of the half field of view (x, y), +0x64/+0x68
// their inverses, +0x70 near, +0x74 far. The hook changes a copy of those
// numbers for the push only (the game keeps its own camera untouched):
// the point the camera looks at on the pitch stays in the middle, the
// camera moves up/back around it, then turns to look at it again.

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <mutex>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>

REXCVAR_DEFINE_INT32(camera_height, 0, "Game", "Match camera height in percent (0 = original)");
REXCVAR_DEFINE_INT32(camera_distance, 0, "Game", "Match camera distance in percent (0 = original)");
REXCVAR_DEFINE_INT32(camera_zoom, 0, "Game", "Match camera zoom in percent (0 = original, 200 = twice as close)");

namespace fifa08::camera {

inline float F(const uint8_t* p) {
  uint32_t u = uint32_t(p[0]) << 24 | uint32_t(p[1]) << 16 | uint32_t(p[2]) << 8 | p[3];
  float f;
  std::memcpy(&f, &u, 4);
  return f;
}
inline void Put(uint8_t* p, float f) {
  uint32_t u;
  std::memcpy(&u, &f, 4);
  p[0] = uint8_t(u >> 24); p[1] = uint8_t(u >> 16); p[2] = uint8_t(u >> 8); p[3] = uint8_t(u);
}

struct V {
  float x, y, z;
};
inline V Get(const uint8_t* p) { return {F(p), F(p + 4), F(p + 8)}; }
inline void Set(uint8_t* p, V v) { Put(p, v.x); Put(p + 4, v.y); Put(p + 8, v.z); }
inline V Sub(V a, V b) { return {a.x - b.x, a.y - b.y, a.z - b.z}; }
inline V Add(V a, V b) { return {a.x + b.x, a.y + b.y, a.z + b.z}; }
inline V Mul(V a, float s) { return {a.x * s, a.y * s, a.z * s}; }
inline V Cross(V a, V b) { return {a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x}; }
inline float Len(V a) { return std::sqrt(a.x * a.x + a.y * a.y + a.z * a.z); }
inline V Norm(V a) {
  float l = Len(a);
  return l > 1e-6f ? Mul(a, 1.0f / l) : a;
}

inline float Percent(int p) { return p <= 0 ? 1.0f : std::clamp(p, 10, 500) / 100.0f; }

// A match-like camera: perspective, far out above the pitch.
inline bool IsMatchCamera(const uint8_t* cam) {
  float tx = F(cam + 0x5C), ty = F(cam + 0x60), n = F(cam + 0x70), f = F(cam + 0x74);
  V pos = Get(cam + 0x30), fwd = Get(cam + 0x20);
  return tx > 0.01f && tx < 3.0f && ty > 0.01f && ty < 3.0f && n >= 5.0f && f > 1000.0f && pos.y > 300.0f &&
         fwd.y < -0.02f && fwd.y > -0.9f && std::fabs(Len(fwd) - 1.0f) < 0.01f;  // not straight down (map, shadows)
}

// The last main 3D camera pushed (16:9 perspective), as it is drawn, for
// overlays that put things on the pitch (ball trail).
struct Snapshot {
  V right{}, up{}, fwd{}, pos{};
  float tx = 0, ty = 0;
  uint64_t frame = 0;
};
inline std::mutex& SnapshotMutex() {
  static std::mutex m;
  return m;
}
inline Snapshot& LastCamera() {
  static Snapshot s;
  return s;
}
inline void Record(const uint8_t* cam) {
  float tx = F(cam + 0x5C), ty = F(cam + 0x60), n = F(cam + 0x70), f = F(cam + 0x74);
  if (!(tx > 0.01f && ty > 0.01f && tx < 3.0f && n >= 5.0f && f > 1000.0f))
    return;
  float aspect = tx / ty;
  if (aspect < 1.6f || aspect > 1.95f)
    return;  // not the 16:9 screen camera (shadows, reflections)
  if (F(cam + 0x24) > -0.01f)
    return;  // not looking down at the pitch (the 2D HUD camera looks straight ahead)
  uint32_t width = uint32_t(cam[0x80]) << 24 | uint32_t(cam[0x81]) << 16 | uint32_t(cam[0x82]) << 8 | cam[0x83];
  if (width < 1000)
    return;  // a smaller view (the arena's big video screen)
  std::lock_guard lock(SnapshotMutex());
  Snapshot& s = LastCamera();
  s.right = Get(cam); s.up = Get(cam + 0x10); s.fwd = Get(cam + 0x20); s.pos = Get(cam + 0x30);
  s.tx = tx; s.ty = ty;
  s.frame++;
}

}  // namespace fifa08::camera

extern "C" REX_FUNC(__imp__sub_826BD808);
extern "C" REX_FUNC(sub_826BD808) {
  using namespace fifa08::camera;
  float h = Percent(REXCVAR_GET(camera_height)), d = Percent(REXCVAR_GET(camera_distance)),
        z = Percent(REXCVAR_GET(camera_zoom));
  uint8_t* cam = base + ctx.r3.u32;
  if ((h == 1.0f && d == 1.0f && z == 1.0f) || !ctx.r3.u32 || !IsMatchCamera(cam)) {
    if (ctx.r3.u32)
      Record(cam);
    __imp__sub_826BD808(ctx, base);
    return;
  }
  uint8_t saved[0x70];
  std::memcpy(saved, cam, sizeof saved);

  V pos = Get(cam + 0x30), fwd = Get(cam + 0x20);
  // The point looked at: where the view meets the pitch.
  float t = -pos.y / fwd.y;
  V target = Add(pos, Mul(fwd, t));
  // Move around it: height scales the camera's height, distance the whole offset.
  V off = Sub(pos, target);
  off.y *= h;
  off = Mul(off, d);
  V npos = Add(target, off);
  V nfwd = Norm(Sub(target, npos));
  V right = Norm(Cross({0, 1, 0}, nfwd));  // the game's right = up x forward
  V up = Cross(nfwd, right);
  Set(cam + 0x00, right);
  Set(cam + 0x10, up);
  Set(cam + 0x20, nfwd);
  Set(cam + 0x30, npos);
  if (z != 1.0f) {
    float tx = F(cam + 0x5C) / z, ty = F(cam + 0x60) / z;
    Put(cam + 0x5C, tx);
    Put(cam + 0x60, ty);
    Put(cam + 0x64, 1.0f / tx);
    Put(cam + 0x68, 1.0f / ty);
  }
  static int logged = 0;
  if (logged < 3) {
    logged++;
    REXLOG_INFO("camera: ({:.0f} {:.0f} {:.0f}) -> ({:.0f} {:.0f} {:.0f}), looking at ({:.0f} {:.0f} {:.0f})", pos.x,
                pos.y, pos.z, npos.x, npos.y, npos.z, target.x, target.y, target.z);
  }
  Record(cam);
  __imp__sub_826BD808(ctx, base);
  std::memcpy(cam, saved, sizeof saved);
}
