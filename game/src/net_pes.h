#pragma once

// PES 6 style net movement (--net_pes).
// FIFA 08's net cloth only steps while the ball touches it (slot 4,
// sub_82820A40, ~60 steps a second then, a few or none otherwise), so after a
// hit it stays bent. Here the ball's push is watched during those steps; once
// the push stops growing, the net is pulled back to rest along the snap-back
// and wobble measured on PES 6's net (Xenia memory, 2026-12-08): the hit point
// returns in ~0.3 s, swings a little past rest and is still after ~1.6 s.
// The drawn net follows the cloth points (tested), so the pose is written from
// a small timer thread too, between the game's own steps.
// Cloth points: net +80/+84 begin/end, 96 bytes each, position +32,
// previous +48, +64 (set to the shape when built, but not kept at rest);
// feet: x depth, y height, z across.

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <mutex>
#include <thread>
#include <vector>

#include <rex/cvar.h>
#include <rex/logging.h>

REXCVAR_DEFINE_INT32(net_sound, 0, "Game", "Swish when the ball hits the goal net: 0 off, 1 soft, 2 normal, 3 loud");
REXCVAR_DEFINE_BOOL(net_pes, false, "Game", "PES 6 style goal net: deep bulge, quick snap back and a soft wobble");
REXCVAR_DEFINE_INT32(net_wind, 0, "Game", "Wind in the goal nets: 0 off, 1 light breeze, 2 windy");

namespace fifa08::netpes {

inline uint32_t U32(const uint8_t* p) { return uint32_t(p[0]) << 24 | p[1] << 16 | p[2] << 8 | p[3]; }
inline float F(const uint8_t* p) {
  uint32_t u = U32(p);
  float f;
  std::memcpy(&f, &u, 4);
  return f;
}
inline void SetF(uint8_t* p, float f) {
  uint32_t u;
  std::memcpy(&u, &f, 4);
  p[0] = uint8_t(u >> 24); p[1] = uint8_t(u >> 16); p[2] = uint8_t(u >> 8); p[3] = uint8_t(u);
}

// PES 6 hit point after its deepest push, as a share of that push, every 1/30 s.
inline constexpr float kCurve[] = {
    1.000f,  0.928f,  0.823f,  0.743f,  0.583f,  0.425f,  0.285f,  0.172f,  0.074f,  0.059f,  0.059f,
    0.060f,  0.069f,  0.074f,  0.073f,  0.067f,  0.054f,  0.030f,  0.006f,  -0.015f, -0.031f, -0.043f,
    -0.053f, -0.060f, -0.064f, -0.064f, -0.062f, -0.057f, -0.046f, -0.033f, -0.020f, -0.008f, 0.005f,
    0.016f,  0.023f,  0.028f,  0.032f,  0.031f,  0.028f,  0.022f,  0.017f,  0.008f,  0.000f,  -0.006f,
    -0.010f, -0.011f, -0.008f, -0.004f, 0.000f};
inline constexpr int kCurveLen = int(sizeof(kCurve) / sizeof(kCurve[0]));
inline float Curve(double t) {
  double f = t * 30.0;
  int i = int(f);
  if (i >= kCurveLen - 1) return 0;
  float a = float(f - i);
  return kCurve[i] * (1 - a) + kCurve[i + 1] * a;
}
inline constexpr float kPesDepth = 3.1f;  // PES 6 push, feet (0.96 m)
inline constexpr float kMaxMove = 6.0f;   // anything further is not a normal net point

struct Net {
  uint32_t obj, vtable, arr, end;
  std::vector<float> rest;  // positions when built (+64 is not kept at rest)
  std::vector<float> peak;  // push per point (xyz) at the deepest moment
  float peak_size = 0;
  double last_step = 0, anim_start = -1;
  bool watching = false;
  std::vector<float> wind;  // how much each point sways in the wind (0 = held by the frame)
  float phase = 0;
};

// Wind: each point gets a weight from where it sits in the net. The open
// mouth (posts and crossbar) and the bottom edge stay put; the back and the
// roof sway most. Which end of the box is the mouth / the ground: the side
// with fewer cloth points near it (the mouth is open, the net has no floor).
inline void WindWeights(Net& n) {
  int count = int(n.rest.size() / 3);
  n.wind.assign(count, 0.0f);
  if (count < 8) return;
  float lo[3], hi[3];
  for (int k = 0; k < 3; k++) {
    lo[k] = hi[k] = n.rest[k];
    for (int i = 1; i < count; i++) {
      lo[k] = std::min(lo[k], n.rest[i * 3 + k]);
      hi[k] = std::max(hi[k], n.rest[i * 3 + k]);
    }
  }
  // For depth (x) and height (y): the held side is the one with fewer points near it.
  float held[2];
  for (int k = 0; k < 2; k++) {
    float span = std::max(hi[k] - lo[k], 0.01f);
    int near_lo = 0, near_hi = 0;
    for (int i = 0; i < count; i++) {
      float v = n.rest[i * 3 + k];
      near_lo += v < lo[k] + span * 0.1f;
      near_hi += v > hi[k] - span * 0.1f;
    }
    held[k] = near_lo <= near_hi ? lo[k] : hi[k];
  }
  for (int i = 0; i < count; i++) {
    float w = 1;
    for (int k = 0; k < 2; k++) {
      float span = std::max(hi[k] - lo[k], 0.01f);
      float d = std::fabs(n.rest[i * 3 + k] - held[k]) / span;  // 0 at the held side, 1 across
      w *= std::clamp(d * 2.0f, 0.0f, 1.0f);
    }
    n.wind[i] = w;
  }
}

// Moves the cloth a little toward rest + a gentle sway. Easing toward it also
// brings a net the ball left bent slowly back into shape.
inline void Wind(uint8_t* base, Net& n, double t, int level) {
  if (n.wind.empty()) return;
  float amp = level >= 2 ? 0.35f : 0.14f;  // feet
  float gust = 0.75f + 0.25f * float(std::sin(t * 0.37 + n.phase) * std::sin(t * 0.61));
  int count = int(n.wind.size());
  float span_z = 1;
  for (int i = 0; i < count; i++) span_z = std::max(span_z, std::fabs(n.rest[i * 3 + 2]));
  for (int i = 0; i < count; i++) {
    uint8_t* p = base + n.arr + i * 96;
    float w = n.wind[i];
    const float* r = &n.rest[i * 3];
    // A ripple that travels across the net.
    float wave = float(std::sin(t * (level >= 2 ? 2.2 : 1.4) + n.phase + r[2] / span_z * 2.5f + r[1] * 0.3f));
    float target[3] = {r[0] + w * amp * gust * (0.6f + 0.4f * wave), r[1] + w * amp * 0.15f * wave,
                       r[2] + w * amp * 0.35f * wave};
    for (int k = 0; k < 3; k++) {
      float cur = F(p + 32 + 4 * k);
      if (std::fabs(cur - r[k]) > kMaxMove) cur = r[k];
      float v = cur + (target[k] - cur) * 0.12f;
      SetF(p + 32 + 4 * k, v);
      SetF(p + 48 + 4 * k, v);
    }
  }
}
inline std::mutex& Lock() { static std::mutex m; return m; }
inline std::vector<Net>& Nets() { static std::vector<Net> v; return v; }
inline double Now() {
  using namespace std::chrono;
  static const auto t0 = steady_clock::now();
  return duration<double>(steady_clock::now() - t0).count();
}
inline bool Alive(uint8_t* base, const Net& n) {
  // +84 grows a little after the build (support pole points are added), so only
  // the first points (the cloth) are used.
  return U32(base + n.obj) == n.vtable && U32(base + n.obj + 80) == n.arr && U32(base + n.obj + 84) >= n.end;
}

// Writes rest + peak * curve(t) (scaled to PES depth) into position and previous.
inline void Pose(uint8_t* base, Net& n, double t) {
  // First 0.1 s: carry on deeper to PES 6's depth, then swing back on its curve.
  float scale = std::clamp(kPesDepth / std::max(n.peak_size, 0.01f), 1.0f, 2.5f);
  double s = t - n.anim_start;
  float w = s < 0.1 ? float(1 + (scale - 1) * (s / 0.1)) / scale : Curve(s - 0.1);
  int count = int((n.end - n.arr) / 96);
  for (int i = 0; i < count; i++) {
    float* d = &n.peak[i * 3];
    if (d[0] == 0 && d[1] == 0 && d[2] == 0) continue;  // points the ball never moved
    uint8_t* p = base + n.arr + i * 96;
    for (int k = 0; k < 3; k++) {
      float v = n.rest[i * 3 + k] + d[k] * scale * w;
      SetF(p + 32 + 4 * k, v);
      SetF(p + 48 + 4 * k, v);
    }
  }
  if (s > 0.1 + kCurveLen / 30.0) n.anim_start = -1;  // back at rest
}

inline void Thread(uint8_t* base) {
  for (;;) {
    std::this_thread::sleep_for(std::chrono::milliseconds(16));
    double t = Now();
    std::lock_guard g(Lock());
    auto& v = Nets();
    std::erase_if(v, [&](const Net& n) {
      if (Alive(base, n)) return false;
      REXLOG_INFO("netpes: net {:08X} gone (vtable {:08X}, points {:08X}-{:08X})", n.obj, U32(base + n.obj),
                  U32(base + n.obj + 80), U32(base + n.obj + 84));
      return true;
    });
    for (auto& n : v) {
      // The ball stopped pushing (no steps for a moment): start the swing back.
      if (n.watching && n.anim_start < 0 && t - n.last_step > 0.08) {
        n.watching = false;
        if (n.peak_size > 0.2f) {
          n.anim_start = t;
          REXLOG_INFO("netpes: swing back from {:.2f} ft (ball left)", n.peak_size);
        }
      }
      if (n.anim_start >= 0) {
        Pose(base, n, t);
        continue;
      }
      // Wind only while the ball has left the net alone for a moment.
      int wind = REXCVAR_GET(net_wind);
      if (wind > 0 && !n.watching && t - n.last_step > 1.0) Wind(base, n, t, wind);
    }
  }
}

// Called right after the builder made the cloth points (sub_82825C30).
inline void Register(uint8_t* base, uint32_t obj) {
  if (!REXCVAR_GET(net_pes) && REXCVAR_GET(net_wind) <= 0) return;
  uint32_t arr = U32(base + obj + 80), end = U32(base + obj + 84);
  if (!arr || end <= arr || (end - arr) % 96) return;
  static std::once_flag started;
  std::call_once(started, [base] { std::thread(Thread, base).detach(); });
  std::lock_guard g(Lock());
  auto& v = Nets();
  std::erase_if(v, [&](const Net& n) { return n.obj == obj || n.arr == arr; });
  Net n{obj, U32(base + obj), arr, end};
  n.peak.assign((end - arr) / 96 * 3, 0.0f);
  for (uint32_t a = arr; a < end; a += 96)
    for (int k = 0; k < 3; k++) n.rest.push_back(F(base + a + 32 + 4 * k));
  WindWeights(n);
  n.phase = float(v.size()) * 2.1f;  // the two nets don't sway in step
  v.push_back(std::move(n));
  REXLOG_INFO("netpes: PES net on {:08X} ({} points)", obj, (end - arr) / 96);
}

// Ball hits on any net: the net's steps start again after a quiet moment
// (a ball resting in the net keeps them going a few times a second).
inline std::atomic<uint32_t>& Hits() { static std::atomic<uint32_t> h{0}; return h; }
inline void NoteStep(uint32_t obj) {
  static std::mutex m;
  static std::vector<std::pair<uint32_t, double>> last;  // net, time of its last step
  static double last_hit = -10;
  double t = Now();
  std::lock_guard g(m);
  auto it = std::find_if(last.begin(), last.end(), [&](auto& e) { return e.first == obj; });
  if (it == last.end()) {
    last.push_back({obj, -10});
    it = last.end() - 1;
  }
  if (t - it->second > 0.6 && t - last_hit > 1.0) {
    last_hit = t;
    Hits().fetch_add(1);
  }
  it->second = t;
}

// After each of the net's own steps (slot 4, sub_82820A40).
inline void Step(uint8_t* base, uint32_t obj) {
  if (!REXCVAR_GET(net_pes) && REXCVAR_GET(net_wind) <= 0) return;
  double t = Now();
  std::lock_guard g(Lock());
  for (auto& n : Nets()) {
    if (n.obj != obj) continue;
    if (!Alive(base, n)) return;
    n.last_step = t;  // the ball is in the net: the wind waits
    if (!REXCVAR_GET(net_pes)) return;
    if (n.anim_start >= 0) {  // swinging back: our pose wins over the step
      Pose(base, n, t);
      return;
    }
    int count = int((n.end - n.arr) / 96);
    float size = 0;
    for (int i = 0; i < count; i++) {
      uint8_t* p = base + n.arr + i * 96;
      float d2 = 0;
      for (int k = 0; k < 3; k++) {
        float d = F(p + 32 + 4 * k) - n.rest[i * 3 + k];
        d2 += d * d;
      }
      if (d2 < kMaxMove * kMaxMove) size = std::max(size, std::sqrt(d2));
    }
    if (!n.watching) {
      n.watching = true;
      n.peak_size = 0;
    }
    if (size > n.peak_size) {  // deeper than before: remember this shape
      n.peak_size = size;
      for (int i = 0; i < count; i++) {
        uint8_t* p = base + n.arr + i * 96;
        float d[3], d2 = 0;
        for (int k = 0; k < 3; k++) {
          d[k] = F(p + 32 + 4 * k) - n.rest[i * 3 + k];
          d2 += d[k] * d[k];
        }
        bool ok = d2 > 1e-6f && d2 < kMaxMove * kMaxMove;
        for (int k = 0; k < 3; k++) n.peak[i * 3 + k] = ok ? d[k] : 0.0f;
      }
    } else if (size < n.peak_size * 0.7f && n.peak_size > 0.2f) {
      // The net is already coming back by itself: take over now.
      n.watching = false;
      n.anim_start = t;
      REXLOG_INFO("netpes: swing back from {:.2f} ft", n.peak_size);
      Pose(base, n, t);
    }
    return;
  }
}

}  // namespace fifa08::netpes
