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

REXCVAR_DEFINE_STRING(crowd_pcm, "", "Game",
                      "Replace the crowd ambience with this file (48 kHz stereo s16le, looped)");
REXCVAR_DEFINE_DOUBLE(crowd_pcm_volume, 1.0, "Game", "Volume of the replacement crowd (1 = as recorded)");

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

}  // namespace fifa08::crowd

extern "C" REX_FUNC(__imp__sub_82AF70D8);
extern "C" REX_FUNC(sub_82AF70D8) {
  using namespace fifa08::crowd;
  uint32_t dec = ctx.r3.u32, out = ctx.r4.u32;
  __imp__sub_82AF70D8(ctx, base);
  uint32_t got = ctx.r3.u32;
  uint32_t channels = base[dec + 46];
  // The ambience is the 6-channel stream (3 stereo layers); 4-channel sounds
  // are the crowd's reactions (goal cheers...), which stay FIFA's.
  if (channels != 6 || got == 0 || got > 4096)
    return;
  Pcm& pcm = Sound();
  if (pcm.lr.empty())
    return;
  static std::mutex m;
  static std::unordered_map<uint32_t, size_t> position;  // per decoder, in stereo frames
  static float scale = 0;
  std::lock_guard<std::mutex> lock(m);
  uint8_t* samples = base + U32(base + out + 4);
  uint32_t stride = uint32_t(base[out + 14]) << 8 | base[out + 15];
  if (scale == 0) {  // FIFA's own range: floats around +-1 or +-32768?
    float peak = 0;
    for (uint32_t i = 0; i < got; i++)
      peak = std::fmax(peak, std::fabs(LoadF(samples + i * 4)));
    if (peak > 0) {  // wait for real sound, not the silent start
      scale = peak > 4.0f ? 1.0f : 1.0f / 32768.0f;
      REXLOG_INFO("crowd: FIFA's crowd peak {} -> sample scale {}", peak, scale);
    }
  }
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
