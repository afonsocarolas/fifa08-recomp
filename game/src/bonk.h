#pragma once

// Bonk (--post_bonk=1..3): when the ball hits the post or the crossbar, a
// cartoon "bonk" sound and a big BONK! with little stars on the screen.
// The game sends Gameplay::BallHitPost (sub_82680730) and
// Gameplay::BallHitBar (sub_82680788); both are hooked here.

#include <atomic>
#include <chrono>
#include <cmath>
#include <vector>

#include <rex/cvar.h>
#include <rex/logging.h>

REXCVAR_DEFINE_INT32(post_bonk, 0, "Game", "Cartoon BONK when the ball hits the post or bar: 0 off, 1 soft, 2 normal, 3 loud");

namespace fifa08::bonk {

inline std::atomic<int>& Hits() {
  static std::atomic<int> n{0};
  return n;
}

inline double Now() {
  using namespace std::chrono;
  return duration<double>(steady_clock::now().time_since_epoch()).count();
}

inline void Hit(const char* what) {
  if (REXCVAR_GET(post_bonk) <= 0)
    return;
  // One bonk per touch: the message can come a few times in a row.
  static std::atomic<double> last{0};
  double now = Now();
  if (now - last.load() < 0.5)
    return;
  last = now;
  Hits()++;
  REXLOG_INFO("bonk: ball hit the {}", what);
}

// The sound, made here at 48 kHz: a hollow wooden knock and a "boing" that
// slides down in pitch and wobbles.
inline const std::vector<float>& Sound() {
  static const std::vector<float> pcm = [] {
    std::vector<float> v(48000 * 55 / 100);
    double phase = 0;
    uint32_t seed = 777;
    for (size_t i = 0; i < v.size(); i++) {
      float t = float(i) / 48000.0f;
      float f = 220.0f + 520.0f * std::exp(-t / 0.06f);  // pitch falls
      f *= 1.0f + 0.05f * std::sin(6.2831853f * 14.0f * t);  // wobble
      phase += 6.2831853 * f / 48000.0;
      float boing = float(std::sin(phase) + 0.3 * std::sin(2 * phase)) * std::exp(-t / 0.16f);
      seed = seed * 1664525u + 1013904223u;
      float noise = float(int32_t(seed)) / 2147483648.0f;
      float knock = (std::sin(6.2831853f * 1100.0f * t) * 0.6f + noise * 0.4f) * std::exp(-t / 0.012f);
      float attack = std::fmin(t / 0.002f, 1.0f);
      v[i] = (boing * 0.55f + knock * 0.7f) * attack;
    }
    return v;
  }();
  return pcm;
}

inline float Volume() {
  int level = REXCVAR_GET(post_bonk);
  return level == 1 ? 0.25f : level == 2 ? 0.45f : 0.7f;
}

}  // namespace fifa08::bonk

extern "C" REX_FUNC(__imp__sub_82680730);
extern "C" REX_FUNC(sub_82680730) {
  fifa08::bonk::Hit("post");
  __imp__sub_82680730(ctx, base);
}

extern "C" REX_FUNC(__imp__sub_82680788);
extern "C" REX_FUNC(sub_82680788) {
  fifa08::bonk::Hit("bar");
  __imp__sub_82680788(ctx, base);
}
