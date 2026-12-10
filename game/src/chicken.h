#pragma once

// Rubber chicken (--save_chicken=1..3): when the keeper saves a shot, a
// squeaky rubber chicken squawk and a wobbly "BAWK!" on the screen.
// The game sends Audio::Event::ShotSavedEvent (sender sub_82463C50, the same
// pattern as Gameplay::BallHitPost in bonk.h); it is hooked here.

#include <atomic>
#include <chrono>
#include <cmath>
#include <vector>

#include <rex/cvar.h>
#include <rex/logging.h>

REXCVAR_DEFINE_INT32(save_chicken, 0, "Game", "Rubber chicken squawk when the keeper saves: 0 off, 1 soft, 2 normal, 3 loud");

namespace fifa08::chicken {

inline std::atomic<int>& Saves() {
  static std::atomic<int> n{0};
  return n;
}

inline double Now() {
  using namespace std::chrono;
  return duration<double>(steady_clock::now().time_since_epoch()).count();
}

inline void Save() {
  if (REXCVAR_GET(save_chicken) <= 0)
    return;
  static std::atomic<double> last{0};
  double now = Now();
  if (now - last.load() < 1.0)
    return;  // one squawk per save
  last = now;
  Saves()++;
  REXLOG_INFO("chicken: the keeper saved it");
}

// The squawk, made here at 48 kHz: a buzzy reed tone that jumps up in pitch
// ("squee"), wobbles, then sags down at the end ("-awk"), with a puff of air.
inline const std::vector<float>& Sound() {
  static const std::vector<float> pcm = [] {
    const float len = 0.75f;
    std::vector<float> v(size_t(48000 * len));
    double phase = 0;
    uint32_t seed = 4242;
    for (size_t i = 0; i < v.size(); i++) {
      float t = float(i) / 48000.0f;
      float f = 700.0f + 650.0f * (1.0f - std::exp(-t / 0.03f));  // squee: up fast
      if (t > 0.45f)
        f -= 700.0f * std::pow((t - 0.45f) / (len - 0.45f), 1.5f);  // awk: sags at the end
      f *= 1.0f + 0.035f * std::sin(6.2831853f * 9.0f * t);  // wobble
      phase += 6.2831853 * f / 48000.0;
      // Buzzy: many harmonics, the ones near 2.5 kHz loudest (a squeaky "ee").
      float tone = 0;
      for (int k = 1; k <= 10; k++) {
        float hz = f * k, peak = (hz - 2500.0f) / 900.0f;
        tone += float(std::sin(k * phase)) / k * (1.0f + 2.5f * std::exp(-peak * peak));
      }
      seed = seed * 1664525u + 1013904223u;
      float air = float(int32_t(seed)) / 2147483648.0f * 0.12f;
      float env = std::fmin(t / 0.01f, 1.0f) * std::fmin((len - t) / 0.08f, 1.0f);
      v[i] = (tone * 0.22f + air) * env;
    }
    return v;
  }();
  return pcm;
}

inline float Volume() {
  int level = REXCVAR_GET(save_chicken);
  return level == 1 ? 0.2f : level == 2 ? 0.35f : 0.55f;
}

}  // namespace fifa08::chicken

extern "C" REX_FUNC(__imp__sub_82463C50);
extern "C" REX_FUNC(sub_82463C50) {
  fifa08::chicken::Save();
  __imp__sub_82463C50(ctx, base);
}
