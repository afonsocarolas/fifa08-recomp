#pragma once

// Crowd sound swap (local use only: the sound comes from the player's own
// copy of another game and is never shipped).
//
// FIFA's crowd ambience is a 6-channel EALayer3 stream (3 stereo layers,
// streamed from crowdstreamloops_0N.ast); 4-channel ones are reactions. Every
// EALayer3 stream is decoded by sub_82AF70D8(r3 decoder, r4 output, r5 samples
// wanted), which returns the samples written: output +4 is a float* (big-
// endian), +14 a u16 channel stride, channel c sample i at (c * stride + i).
// Decoder +46 is the channel count. With --crowd_pcm=<file> (48 kHz stereo
// 16-bit little-endian, looped), every crowd channel pair gets that sound
// instead of FIFA's.

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <mutex>
#include <set>
#include <string>
#include <unordered_map>
#include <vector>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>

#include "extras_patch.h"
#include "net_pes.h"
#include "bonk.h"
#include "chicken.h"

REXCVAR_DEFINE_STRING(crowd_pcm, "", "Game",
                      "Replace the crowd ambience with this file (48 kHz stereo s16le, looped)");
REXCVAR_DEFINE_DOUBLE(crowd_pcm_volume, 1.0, "Game", "Volume of the replacement crowd (1 = as recorded)");
REXCVAR_DEFINE_STRING(goal_cheer_pcm, "", "Game",
                      "Play this sound after every goal instead of FIFA's cheer (48 kHz mono s16le)");

namespace fifa08::crowd {

inline uint32_t U32(const uint8_t* p) { return uint32_t(p[0]) << 24 | uint32_t(p[1]) << 16 | uint32_t(p[2]) << 8 | p[3]; }

inline float LoadF(const uint8_t* p) {
  uint32_t u = U32(p);
  float f;
  std::memcpy(&f, &u, 4);
  return f;
}

inline void StoreF(uint8_t* p, float f) {
  uint32_t u;
  std::memcpy(&u, &f, 4);
  p[0] = uint8_t(u >> 24); p[1] = uint8_t(u >> 16); p[2] = uint8_t(u >> 8); p[3] = uint8_t(u);
}

struct Pcm {
  std::vector<int16_t> lr;  // interleaved
  bool tried = false;
};

inline Pcm& Sound() {
  static Pcm pcm;
  if (!pcm.tried) {
    pcm.tried = true;
    std::string path = REXCVAR_GET(crowd_pcm);
    if (FILE* f = path.empty() ? nullptr : std::fopen(path.c_str(), "rb")) {
      std::fseek(f, 0, SEEK_END);
      long size = std::ftell(f);
      std::fseek(f, 0, SEEK_SET);
      pcm.lr.resize(size_t(size) / 2);
      size_t got = std::fread(pcm.lr.data(), 2, pcm.lr.size(), f);
      pcm.lr.resize(got - got % 2);
      std::fclose(f);
      REXLOG_INFO("crowd: {} s of replacement crowd from {}", pcm.lr.size() / 2 / 48000.0, path);
    } else if (!path.empty()) {
      REXLOG_WARN("crowd: cannot open {}", path);
    }
  }
  return pcm;
}

// The custom goal cheer, read once.
inline const std::vector<int16_t>& Cheer() {
  static std::vector<int16_t> pcm;
  static bool tried = false;
  if (!tried) {
    tried = true;
    std::string path = REXCVAR_GET(goal_cheer_pcm);
    if (FILE* f = path.empty() ? nullptr : std::fopen(path.c_str(), "rb")) {
      std::fseek(f, 0, SEEK_END);
      long size = std::ftell(f);
      std::fseek(f, 0, SEEK_SET);
      pcm.resize(size_t(size) / 2);
      pcm.resize(std::fread(pcm.data(), 2, pcm.size(), f));
      std::fclose(f);
      REXLOG_INFO("cheer: {} s of goal cheer from {}", pcm.size() / 48000.0, path);
    } else if (!path.empty()) {
      REXLOG_WARN("cheer: cannot open {}", path);
    }
  }
  return pcm;
}

// FIFA's decoded samples are floats either around +-1 or +-32768: the scale
// that turns 16-bit sound into FIFA's (0 until real sound has been seen).
inline float SampleScale(const uint8_t* samples, uint32_t got) {
  static std::atomic<float> scale{0};
  if (scale == 0) {
    float peak = 0;
    for (uint32_t i = 0; i < got; i++)
      peak = std::fmax(peak, std::fabs(LoadF(samples + i * 4)));
    if (peak > 0) {  // wait for real sound, not the silent start
      scale = peak > 4.0f ? 1.0f : 1.0f / 32768.0f;
      REXLOG_INFO("crowd: FIFA's sound peak {} -> sample scale {}", peak, scale.load());
    }
  }
  return scale;
}

// Custom goal cheer: after a goal the player's sound is added to the
// ambience (the 6-channel stream, always playing), and FIFA's own reactions
// (4-channel streams) are silent while it plays.
inline void MixCheer(uint8_t* base, uint32_t dec, uint32_t out, uint32_t got, uint32_t channels) {
  if ((channels != 6 && channels != 4) || got == 0 || got > 4096 || Cheer().empty())
    return;
  static std::mutex cm;
  static uint32_t seen_goals = 0, cheer_dec = 0;
  static size_t cheer_pos = SIZE_MAX;
  std::lock_guard<std::mutex> lock(cm);
  const auto& cheer = Cheer();
  uint32_t goals = fifa08::extras::GoalCount();
  if (goals != seen_goals) {
    seen_goals = goals;
    cheer_pos = 0;
    cheer_dec = 0;
    REXLOG_INFO("cheer: goal {}, playing the custom cheer", goals);
  }
  if (cheer_pos >= cheer.size())
    return;
  uint8_t* samples = base + U32(base + out + 4);
  uint32_t stride = uint32_t(base[out + 14]) << 8 | base[out + 15];
  if (channels == 4) {
    for (uint32_t c = 0; c < channels; c++)
      for (uint32_t i = 0; i < got; i++)
        StoreF(samples + (c * stride + i) * 4, 0.0f);
    return;
  }
  float scale = SampleScale(samples, got);
  if (scale == 0 || (cheer_dec != 0 && cheer_dec != dec))
    return;
  cheer_dec = dec;
  for (uint32_t i = 0; i < got && cheer_pos + i < cheer.size(); i++) {
    float v = cheer[cheer_pos + i] * scale * 0.5f;
    for (uint32_t c = 0; c < channels; c++) {
      uint8_t* p = samples + (c * stride + i) * 4;
      StoreF(p, LoadF(p) * 0.3f + v);
    }
  }
  cheer_pos += got;
}

// Net swish (--net_sound): a short burst of airy noise (high, then fading),
// made here at 48 kHz, added to the ambience when the ball hits a net.
inline const std::vector<float>& Swish() {
  static const std::vector<float> pcm = [] {
    std::vector<float> v(48000 * 45 / 100);
    uint32_t seed = 12345;
    float lp1 = 0, lp2 = 0, hp_prev = 0, hp = 0;
    for (size_t i = 0; i < v.size(); i++) {
      seed = seed * 1664525u + 1013904223u;
      float noise = float(int32_t(seed)) / 2147483648.0f;
      // band: highpass ~1.5 kHz, then two lowpass ~7 kHz
      hp = 0.82f * (hp + noise - hp_prev);
      hp_prev = noise;
      lp1 += 0.6f * (hp - lp1);
      lp2 += 0.6f * (lp1 - lp2);
      float t = float(i) / 48000.0f;
      float env = std::fmin(t / 0.012f, 1.0f) * std::exp(-t / 0.09f);
      // a soft low "thump" of the net being pushed
      float thump = std::sin(6.2831853f * 90.0f * t) * std::exp(-t / 0.05f) * 0.5f;
      v[i] = (lp2 * 1.6f + thump) * env;
    }
    return v;
  }();
  return pcm;
}

// Vuvuzelas (--vuvuzela): a crowd of horns made here, each one blowing a
// buzzing B flat (about 233 Hz, a bit out of tune with the others) for a
// few seconds, resting, and blowing again. Mixed into the ambience.
REXCVAR_DEFINE_INT32(vuvuzela, 0, "Game", "Vuvuzela crowd: 0 off, 1 soft, 2 normal, 3 loud");

inline void MixVuvuzela(uint8_t* base, uint32_t dec, uint32_t out, uint32_t got, uint32_t channels) {
  int level = REXCVAR_GET(vuvuzela);
  if (level <= 0 || channels != 6 || got == 0 || got > 4096)
    return;
  struct Horn {
    double phase = 0;
    float freq = 233, amp = 0, target = 0, left = 0, pan = 0.5f;
  };
  static std::mutex vm;
  static std::vector<float> wave;
  static Horn horns[16];
  static uint32_t seed = 4242, vuv_dec = 0;
  static float lp = 0;
  std::lock_guard<std::mutex> lock(vm);
  auto rnd = [&] {
    seed = seed * 1664525u + 1013904223u;
    return float(seed >> 8) / 16777216.0f;
  };
  if (wave.empty()) {
    // One cycle of a buzzy horn: strong low harmonics, a bright edge on top.
    wave.resize(2048);
    for (size_t i = 0; i < wave.size(); i++) {
      double t = 6.283185307 * double(i) / double(wave.size()), v = 0;
      for (int n = 1; n <= 12; n++)
        v += std::sin(n * t) / (n <= 3 ? 1.0 : n * 0.45);
      wave[i] = float(v * 0.3);
    }
    for (Horn& h : horns) {
      h.freq = 226.0f + rnd() * 14.0f;
      h.phase = rnd();
      h.left = rnd() * 3.0f;
    }
  }
  uint8_t* samples = base + U32(base + out + 4);
  uint32_t stride = uint32_t(base[out + 14]) << 8 | base[out + 15];
  float scale = SampleScale(samples, got);
  if (scale == 0 || (vuv_dec != 0 && vuv_dec != dec))
    return;
  vuv_dec = dec;
  float vol = 32768.0f * scale * (level == 1 ? 0.04f : level == 2 ? 0.08f : 0.14f);
  const float dt = 1.0f / 48000.0f;
  for (uint32_t i = 0; i < got; i++) {
    float sum = 0;
    for (Horn& h : horns) {
      h.left -= dt;
      if (h.left <= 0) {  // start or stop blowing
        bool blowing = h.target > 0;
        h.target = blowing ? 0.0f : 0.6f + rnd() * 0.4f;
        h.left = blowing ? 0.4f + rnd() * 2.5f : 1.0f + rnd() * 4.0f;
        if (!blowing)
          h.freq = 226.0f + rnd() * 14.0f;
      }
      h.amp += (h.target - h.amp) * 0.0015f;  // soft start and end of a breath
      if (h.amp < 0.001f)
        continue;
      // A little wobble in the breath.
      double f = h.freq * (1.0 + 0.004 * std::sin(h.phase * 0.013));
      h.phase += f * dt;
      double frac = h.phase - std::floor(h.phase);
      sum += wave[size_t(frac * wave.size()) & 2047] * h.amp;
    }
    lp += 0.35f * (sum - lp);  // take the harsh top off, like horns far away
    float v = lp * vol;
    for (uint32_t c = 0; c < channels; c++) {
      uint8_t* p = samples + (c * stride + i) * 4;
      StoreF(p, LoadF(p) + v);
    }
  }
}

// The post/bar bonk (--post_bonk), mixed like the swish.
inline void MixBonk(uint8_t* base, uint32_t dec, uint32_t out, uint32_t got, uint32_t channels) {
  if (REXCVAR_GET(post_bonk) <= 0 || channels != 6 || got == 0 || got > 4096)
    return;
  static std::mutex bm;
  static int seen = 0;
  static uint32_t bonk_dec = 0;
  static size_t pos = SIZE_MAX;
  std::lock_guard<std::mutex> lock(bm);
  int hits = fifa08::bonk::Hits().load();
  if (hits != seen) {
    seen = hits;
    pos = 0;
  }
  const auto& snd = fifa08::bonk::Sound();
  if (pos >= snd.size())
    return;
  uint8_t* samples = base + U32(base + out + 4);
  uint32_t stride = uint32_t(base[out + 14]) << 8 | base[out + 15];
  float scale = SampleScale(samples, got);
  if (scale == 0 || (bonk_dec != 0 && bonk_dec != dec))
    return;
  bonk_dec = dec;
  float vol = 32768.0f * scale * fifa08::bonk::Volume();
  for (uint32_t i = 0; i < got && pos + i < snd.size(); i++) {
    float v = snd[pos + i] * vol;
    for (uint32_t c = 0; c < channels; c++) {
      uint8_t* p = samples + (c * stride + i) * 4;
      StoreF(p, LoadF(p) + v);
    }
  }
  pos += got;
}

// The rubber chicken (--save_chicken), mixed like the bonk.
inline void MixChicken(uint8_t* base, uint32_t dec, uint32_t out, uint32_t got, uint32_t channels) {
  if (REXCVAR_GET(save_chicken) <= 0 || channels != 6 || got == 0 || got > 4096)
    return;
  static std::mutex cm;
  static int seen = 0;
  static uint32_t chicken_dec = 0;
  static size_t pos = SIZE_MAX;
  std::lock_guard<std::mutex> lock(cm);
  int hits = fifa08::chicken::Saves().load();
  if (hits != seen) {
    seen = hits;
    pos = 0;
  }
  const auto& snd = fifa08::chicken::Sound();
  if (pos >= snd.size())
    return;
  uint8_t* samples = base + U32(base + out + 4);
  uint32_t stride = uint32_t(base[out + 14]) << 8 | base[out + 15];
  float scale = SampleScale(samples, got);
  if (scale == 0 || (chicken_dec != 0 && chicken_dec != dec))
    return;
  chicken_dec = dec;
  float vol = 32768.0f * scale * fifa08::chicken::Volume();
  for (uint32_t i = 0; i < got && pos + i < snd.size(); i++) {
    float v = snd[pos + i] * vol;
    for (uint32_t c = 0; c < channels; c++) {
      uint8_t* p = samples + (c * stride + i) * 4;
      StoreF(p, LoadF(p) + v);
    }
  }
  pos += got;
}

inline void MixSwish(uint8_t* base, uint32_t dec, uint32_t out, uint32_t got, uint32_t channels) {
  int level = REXCVAR_GET(net_sound);
  if (level <= 0 || channels != 6 || got == 0 || got > 4096)
    return;
  static std::mutex sm;
  static uint32_t seen = 0, swish_dec = 0;
  static size_t pos = SIZE_MAX;
  std::lock_guard<std::mutex> lock(sm);
  uint32_t hits = fifa08::netpes::Hits();
  if (hits != seen) {
    seen = hits;
    pos = 0;
    REXLOG_INFO("netsound: ball hit the net");
  }
  const auto& sw = Swish();
  if (pos >= sw.size())
    return;
  uint8_t* samples = base + U32(base + out + 4);
  uint32_t stride = uint32_t(base[out + 14]) << 8 | base[out + 15];
  float scale = SampleScale(samples, got);
  if (scale == 0 || (swish_dec != 0 && swish_dec != dec))
    return;
  swish_dec = dec;
  float vol = 32768.0f * scale * (level == 1 ? 0.25f : level == 2 ? 0.45f : 0.75f);
  for (uint32_t i = 0; i < got && pos + i < sw.size(); i++) {
    float v = sw[pos + i] * vol;
    for (uint32_t c = 0; c < channels; c++) {
      uint8_t* p = samples + (c * stride + i) * 4;
      StoreF(p, LoadF(p) + v);
    }
  }
  pos += got;
}

}  // namespace fifa08::crowd

extern "C" REX_FUNC(__imp__sub_82AF70D8);
extern "C" REX_FUNC(sub_82AF70D8) {
  using namespace fifa08::crowd;
  uint32_t dec = ctx.r3.u32, out = ctx.r4.u32;
  __imp__sub_82AF70D8(ctx, base);
  uint32_t got = ctx.r3.u32;
  uint32_t channels = base[dec + 46];
  if (channels == 2 && got > 0 && got <= 4096 && !REXCVAR_GET(menu_music).empty()) {
    // Music (EA Trax): the player's own song instead.
    uint8_t* samples = base + U32(base + out + 4);
    uint32_t stride = uint32_t(base[out + 14]) << 8 | base[out + 15];
    float scale = SampleScale(samples, got) * 32768.0f;
    if (scale > 0)
      fifa08::extras::FillMusic(dec, got, [&](uint32_t c, uint32_t i, float v) {
        StoreF(samples + (c * stride + i) * 4, v * scale);
      });
    return;
  }
  // The custom goal cheer goes on top of whatever the crowd swap below did.
  struct CheerAtEnd {
    uint8_t* base;
    uint32_t dec, out, got, channels;
    ~CheerAtEnd() {
      MixCheer(base, dec, out, got, channels);
      MixSwish(base, dec, out, got, channels);
      MixBonk(base, dec, out, got, channels);
      MixChicken(base, dec, out, got, channels);
      MixVuvuzela(base, dec, out, got, channels);
    }
  } cheer_at_end{base, dec, out, got, channels};
  // The ambience is the 6-channel stream (3 stereo layers); 4-channel sounds
  // are the crowd's reactions (goal cheers...), which stay FIFA's.
  if (channels != 6 || got == 0 || got > 4096)
    return;
  Pcm& pcm = Sound();
  if (pcm.lr.empty())
    return;
  static std::mutex m;
  static std::unordered_map<uint32_t, size_t> position;  // per decoder, in stereo frames
  std::lock_guard<std::mutex> lock(m);
  uint8_t* samples = base + U32(base + out + 4);
  uint32_t stride = uint32_t(base[out + 14]) << 8 | base[out + 15];
  float scale = SampleScale(samples, got);
  if (scale == 0)
    return;
  float volume = float(REXCVAR_GET(crowd_pcm_volume)) * scale;
  size_t frames = pcm.lr.size() / 2;
  size_t& pos = position[dec];
  for (uint32_t i = 0; i < got; i++) {
    size_t at = (pos + i) % frames;
    float l = pcm.lr[2 * at] * volume, r = pcm.lr[2 * at + 1] * volume;
    for (uint32_t c = 0; c < channels; c++)
      StoreF(samples + (c * stride + i) * 4, c % 2 ? r : l);
  }
  pos = (pos + got) % frames;
}

// Retro sound: the game's audio driver callback sub_82C8F100(r3 driver
// object, r4 ...) gets a buffer descriptor from sub_82C90E88 (into a stack
// struct, +8 = the frame), lets the mixer fill the frame (driver vtable +32)
// and hands it to XAudioSubmitRenderDriverFrame(driver +24, frame), which
// copies it at once. A frame is 6 channels one after another, 256 big-endian
// float samples each. Rebuilt here with the effect between filling and
// submitting: each channel held for N samples (lower sample rate) and
// rounded to few levels (fewer bits), like an old console.
REXCVAR_DEFINE_INT32(retro_sound, 0, "Game", "Old console sound: 0 = off, 1 = a little crunchy, 2 = 8-bit, 3 = very crunchy");

extern "C" REX_FUNC(__imp__sub_82C90E88);
extern "C" REX_FUNC(__imp__XAudioSubmitRenderDriverFrame);
extern "C" REX_FUNC(__imp__sub_82C8F100);
extern "C" REX_FUNC(sub_82C8F100) {
  using namespace fifa08::crowd;
  int level = REXCVAR_GET(retro_sound);
  if (level <= 0) {
    __imp__sub_82C8F100(ctx, base);
    return;
  }
  uint32_t self = ctx.r3.u32;
  uint64_t saved_sp = ctx.r1.u64;
  uint32_t sp = ctx.r1.u32 - 112;
  ctx.r1.u64 = sp;
  ctx.r3.u64 = ctx.r4.u64;
  ctx.r4.u64 = sp + 80;
  __imp__sub_82C90E88(ctx, base);
  if (int32_t(ctx.r3.u32) >= 0) {
    uint32_t fill = U32(base + U32(base + self) + 32);
    ctx.r3.u64 = self;
    ctx.r4.u64 = sp + 80;
    REX_CALL_INDIRECT_FUNC(fill);
    uint32_t frame = U32(base + sp + 88);
    // hold N samples; quantize to 2^bits levels
    static constexpr int kHold[] = {1, 2, 4, 6}, kBits[] = {16, 8, 6, 4};
    int hold = kHold[std::min(level, 3)], bits = kBits[std::min(level, 3)];
    float steps = float(1 << (bits - 1));
    for (int c = 0; c < 6; c++) {
      uint8_t* ch = base + frame + c * 256 * 4;
      float held = 0;
      for (int i = 0; i < 256; i++) {
        if (i % hold == 0)
          held = std::round(std::fmax(-1.0f, std::fmin(1.0f, LoadF(ch + i * 4))) * steps) / steps;
        StoreF(ch + i * 4, held);
      }
    }
    ctx.r3.u64 = U32(base + self + 24);
    ctx.r4.u64 = frame;
    __imp__XAudioSubmitRenderDriverFrame(ctx, base);
  }
  ctx.r1.u64 = saved_sp;
}
