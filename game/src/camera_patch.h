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
#include <chrono>
#include "net_pes.h"
#include "replay_cam.h"
#include <cmath>
#include <cstdint>
#include <cstring>
#include <mutex>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>

#include "free_camera.h"

REXCVAR_DEFINE_INT32(camera_height, 0, "Game", "Match camera height in percent (0 = original)");
REXCVAR_DEFINE_INT32(camera_distance, 0, "Game", "Match camera distance in percent (0 = original)");
REXCVAR_DEFINE_INT32(camera_zoom, 0, "Game", "Match camera zoom in percent (0 = original, 200 = twice as close)");
REXCVAR_DEFINE_INT32(camera_shake, 0, "Game", "Handheld camera wobble on the match view (0 off, 1 gentle, 2 medium, 3 strong)");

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
// The main 3D camera: the 16:9 perspective view of the pitch on screen.
inline bool IsMainCamera(const uint8_t* cam) {
  float tx = F(cam + 0x5C), ty = F(cam + 0x60), n = F(cam + 0x70), f = F(cam + 0x74);
  if (!(tx > 0.01f && ty > 0.01f && tx < 3.0f && n >= 5.0f && f > 1000.0f))
    return false;
  float aspect = tx / ty;
  if (aspect < 1.6f || aspect > 1.95f)
    return false;  // not the 16:9 screen camera (shadows, reflections)
  if (F(cam + 0x24) > -0.01f)
    return false;  // not looking down at the pitch (the 2D HUD camera looks straight ahead)
  uint32_t width = uint32_t(cam[0x80]) << 24 | uint32_t(cam[0x81]) << 16 | uint32_t(cam[0x82]) << 8 | cam[0x83];
  return width >= 1000;  // not a smaller view (the arena's big video screen)
}

// Handheld wobble: the view turns a little (left/right, up/down, tilt) along
// smooth waves of a few mixed speeds, like a TV camera held by hand.
inline void Shake(uint8_t* cam, int level) {
  static const float kDegrees[] = {0.0f, 0.15f, 0.35f, 0.7f};
  float amount = kDegrees[std::clamp(level, 0, 3)] * 3.14159265f / 180.0f;
  using clock = std::chrono::steady_clock;
  static const clock::time_point start = clock::now();
  float t = std::chrono::duration<float>(clock::now() - start).count();
  auto wave = [t](float a, float b, float c) {
    return 0.6f * std::sin(a * t) + 0.3f * std::sin(b * t + 1.3f) + 0.1f * std::sin(c * t + 2.1f);
  };
  float yaw = amount * wave(0.9f, 2.3f, 5.9f), pitch = amount * 0.7f * wave(1.1f, 2.9f, 6.7f),
        roll = amount * 0.5f * wave(0.7f, 1.9f, 4.3f);
  V right = Get(cam), up = Get(cam + 0x10), fwd = Get(cam + 0x20);
  V nfwd = Norm(Add(fwd, Add(Mul(right, yaw), Mul(up, pitch))));
  V nright = Add(Mul(right, std::cos(roll)), Mul(up, std::sin(roll)));
  nright = Norm(Sub(nright, Mul(nfwd, nright.x * nfwd.x + nright.y * nfwd.y + nright.z * nfwd.z)));
  Set(cam + 0x00, nright);
  Set(cam + 0x10, Cross(nfwd, nright));
  Set(cam + 0x20, nfwd);
}

inline void Record(const uint8_t* cam) {
  if (!IsMainCamera(cam))
    return;
  float tx = F(cam + 0x5C), ty = F(cam + 0x60);
  std::lock_guard lock(SnapshotMutex());
  Snapshot& s = LastCamera();
  s.right = Get(cam); s.up = Get(cam + 0x10); s.fwd = Get(cam + 0x20); s.pos = Get(cam + 0x30);
  s.tx = tx; s.ty = ty;
  s.frame++;
  // The ball just hit a net: remember which end the live camera is looking at.
  static uint32_t seen_hits = 0;
  if (uint32_t hits = fifa08::netpes::Hits(); hits != seen_hits && !fifa08::replaycam::InReplay()) {
    seen_hits = hits;
    if (s.fwd.y < -0.02f) {
      V target = Add(s.pos, Mul(s.fwd, -s.pos.y / s.fwd.y));
      if (std::fabs(target.x) > 1500)
        fifa08::replaycam::GoalSide() = target.x < 0 ? -1 : 1;
    }
  }
  static double last = 0;
  if (REXCVAR_GET(replay_probe) && fifa08::replaycam::Now() - last > 0.5) {
    last = fifa08::replaycam::Now();
    REXLOG_INFO("replaycam: t={:.2f} replay {} cam pos ({:.0f} {:.0f} {:.0f}) fwd ({:.2f} {:.2f} {:.2f}) tan {:.3f}", last,
                fifa08::replaycam::InReplay().load(), s.pos.x, s.pos.y, s.pos.z, s.fwd.x, s.fwd.y, s.fwd.z, tx);
  }
}

}  // namespace fifa08::camera

extern "C" REX_FUNC(__imp__sub_826BD808);
extern "C" REX_FUNC(sub_826BD808) {
  using namespace fifa08::camera;
  float h = Percent(REXCVAR_GET(camera_height)), d = Percent(REXCVAR_GET(camera_distance)),
        z = Percent(REXCVAR_GET(camera_zoom));
  uint8_t* cam = base + ctx.r3.u32;
  // Free camera (free_camera.h): the main view is replaced by the flown one.
  if (ctx.r3.u32 && fifa08::freecam::Active() && IsMainCamera(cam)) {
    uint8_t saved[0x70];
    std::memcpy(saved, cam, sizeof saved);
    V gf = Get(cam + 0x20), gp = Get(cam + 0x30);
    float game_fwd[3] = {gf.x, gf.y, gf.z}, game_pos[3] = {gp.x, gp.y, gp.z};
    float fwd[3], right[3], up[3], pos[3], zoom;
    fifa08::freecam::Update(game_fwd, game_pos, fwd, right, up, pos, zoom);
    Set(cam + 0x00, {right[0], right[1], right[2]});
    Set(cam + 0x10, {up[0], up[1], up[2]});
    Set(cam + 0x20, {fwd[0], fwd[1], fwd[2]});
    Set(cam + 0x30, {pos[0], pos[1], pos[2]});
    float tx = F(cam + 0x5C) / zoom, ty = F(cam + 0x60) / zoom;
    Put(cam + 0x5C, tx);
    Put(cam + 0x60, ty);
    Put(cam + 0x64, 1.0f / tx);
    Put(cam + 0x68, 1.0f / ty);
    Record(cam);
    __imp__sub_826BD808(ctx, base);
    std::memcpy(cam, saved, sizeof saved);
    return;
  }
  if (ctx.r3.u32 && REXCVAR_GET(replay_probe) && fifa08::replaycam::InReplay()) {
    static std::mutex lm;
    static std::vector<std::pair<uint32_t, double>> seen;
    std::lock_guard g(lm);
    double now = fifa08::replaycam::Now();
    auto it = std::find_if(seen.begin(), seen.end(), [&](auto& e) { return e.first == ctx.r3.u32; });
    if (it == seen.end()) { seen.push_back({ctx.r3.u32, -9}); it = seen.end() - 1; }
    if (now - it->second > 1.0) {
      it->second = now;
      V p = Get(cam + 0x30), f = Get(cam + 0x20);
      uint32_t width = uint32_t(cam[0x80]) << 24 | uint32_t(cam[0x81]) << 16 | uint32_t(cam[0x82]) << 8 | cam[0x83];
      REXLOG_INFO("replaycam: cam {:08X} flag {} main {} pos ({:.0f} {:.0f} {:.0f}) fwd ({:.2f} {:.2f} {:.2f}) tan {:.3f}/{:.3f} near {:.1f} far {:.0f} w {}",
                  ctx.r3.u32, ctx.r4.u32, IsMainCamera(cam), p.x, p.y, p.z, f.x, f.y, f.z, F(cam + 0x5C), F(cam + 0x60),
                  F(cam + 0x70), F(cam + 0x74), width);
    }
  }
  // Goal replay from behind the net (replay_cam.h).
  // The main view's camera object, remembered: in replays FIFA's own low goal
  // shot looks up, which IsMainCamera rejects, so it is matched by address.
  static std::atomic<uint32_t> main_obj{0};
  if (ctx.r3.u32 && !fifa08::replaycam::InReplay() && IsMainCamera(cam))
    main_obj = ctx.r3.u32;
  if (ctx.r3.u32 && fifa08::replaycam::InReplay() && (ctx.r3.u32 == main_obj || IsMainCamera(cam)) &&
      (REXCVAR_GET(replay_camera) == 1 || REXCVAR_GET(replay_fix_black))) {
    // The camera is left moved after the push (the game culls what to draw
    // with it later); the game's own view is kept here between frames.
    static V own_pos, own_fwd, mine_pos;
    static float own_tx = 0, own_ty = 0;
    V cur = Get(cam + 0x30);
    if (own_tx == 0 || cur.x != mine_pos.x || cur.y != mine_pos.y || cur.z != mine_pos.z) {
      own_pos = cur;  // the game wrote a new view this frame
      own_fwd = Get(cam + 0x20);
      own_tx = F(cam + 0x5C);
      own_ty = F(cam + 0x60);
    }
    V gp = own_pos, gf = own_fwd;
    float half = fifa08::replaycam::PitchHalf();
    int side_i = fifa08::replaycam::GoalSide();
    bool behind_net = REXCVAR_GET(replay_camera) == 1 && side_i != 0;
    // FIFA's low replay shots (in the goal, by the pitch) draw everything near
    // them black in this port; those are swapped for a high TV view.
    bool low_shot = REXCVAR_GET(replay_fix_black) && gp.y < 400.0f;
    if (behind_net || low_shot) {
      // Where FIFA's replay camera looks (the action), kept on the pitch.
      V flat = Norm(V{gf.x, 0, gf.z});
      V look = gf.y < -0.05f ? Add(gp, Mul(gf, (gp.y - 40.0f) / -gf.y)) : Add(V{gp.x, 60.0f, gp.z}, Mul(flat, 1500.0f));
      look.x = std::clamp(look.x, -half, half);
      look.y = std::clamp(look.y, 0.0f, 400.0f);
      look.z = std::clamp(look.z, -3500.0f, 3500.0f);
      static V smooth{0, 0, 0};
      static double last_t = -1;
      double now = fifa08::replaycam::Now();
      if (now - last_t > 0.5) smooth = look;  // a new shot: start on the action
      last_t = now;
      smooth = Add(smooth, Mul(Sub(look, smooth), 0.12f));
      V npos = behind_net ? V{float(side_i) * (half + 180.0f), 330.0f, smooth.z * 0.1f}  // over the net, in front of the boards
                          : V{smooth.x * 0.5f, 1700.0f, -6260.0f};  // like the live TV camera
      V nfwd = Norm(Sub(smooth, npos));
      V right = Norm(Cross({0, 1, 0}, nfwd));
      V up = Cross(nfwd, right);
      Set(cam + 0x00, right);
      Set(cam + 0x10, up);
      Set(cam + 0x20, nfwd);
      Set(cam + 0x30, npos);
      float tx = behind_net ? 0.4f : 0.2f, ty = tx * own_ty / own_tx;
      Put(cam + 0x5C, tx);
      Put(cam + 0x60, ty);
      Put(cam + 0x64, 1.0f / tx);
      Put(cam + 0x68, 1.0f / ty);
      mine_pos = npos;
      static double last_log = 0;
      if (now - last_log > 2) {
        last_log = now;
        REXLOG_INFO("replaycam: {} instead of FIFA's shot at ({:.0f} {:.0f} {:.0f})", behind_net ? "behind the net" : "TV view",
                    gp.x, gp.y, gp.z);
      }
      Record(cam);
      __imp__sub_826BD808(ctx, base);
      return;
    }
    // FIFA's own shot: put its view back if ours is still in the object.
    if (cur.x == mine_pos.x && cur.y == mine_pos.y && cur.z == mine_pos.z) {
      V right = Norm(Cross({0, 1, 0}, own_fwd));
      Set(cam + 0x00, right);
      Set(cam + 0x10, Cross(own_fwd, right));
      Set(cam + 0x20, own_fwd);
      Set(cam + 0x30, own_pos);
      Put(cam + 0x5C, own_tx);
      Put(cam + 0x60, own_ty);
      Put(cam + 0x64, 1.0f / own_tx);
      Put(cam + 0x68, 1.0f / own_ty);
      mine_pos = V{1e9f, 1e9f, 1e9f};
    }
  }
  int shake = REXCVAR_GET(camera_shake);
  bool edit = ctx.r3.u32 && !(h == 1.0f && d == 1.0f && z == 1.0f) && IsMatchCamera(cam);
  bool wobble = ctx.r3.u32 && shake > 0 && IsMainCamera(cam);
  if (!edit && !wobble) {
    if (ctx.r3.u32)
      Record(cam);
    __imp__sub_826BD808(ctx, base);
    return;
  }
  uint8_t saved[0x70];
  std::memcpy(saved, cam, sizeof saved);
  if (wobble && !edit) {
    Shake(cam, shake);
    Record(cam);
    __imp__sub_826BD808(ctx, base);
    std::memcpy(cam, saved, sizeof saved);
    return;
  }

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
  if (wobble)
    Shake(cam, shake);
  Record(cam);
  __imp__sub_826BD808(ctx, base);
  std::memcpy(cam, saved, sizeof saved);
}
