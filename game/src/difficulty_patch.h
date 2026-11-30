#pragma once

// Beginner difficulty: an easier level below Amateur.
//
// Each team's CPU AI (sub_828D50C8 builds it, net of handlers at +32..) keeps
// one skill number, picked from the table at 0x820E51A0 by the difficulty:
// Amateur 0, Semi-Pro 0.25, Professional 0.5, World Class 0.75, Legendary 1.
// The AI turns that number into its tuning with sub_828F2198, which looks it
// up in small tables with one entry per level. Beginner sets the number below
// 0 while Amateur is chosen, so the tables carry on past Amateur.
//   --difficulty_beginner=1   one step below Amateur (2 = two steps, 0 = off)
// The game's menu still says "Amateur". The computer's keeper also reacts
// slower (below); the launcher says which team the computer plays.

#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstring>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>

REXCVAR_DEFINE_DOUBLE(difficulty_beginner, 0, "Game",
                      "Beginner difficulty: steps below Amateur while Amateur is chosen (0 = off, 1 = one step, max 4)");

namespace fifa08::difficulty {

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

inline uint32_t LoadU32(const uint8_t* p) {
  return uint32_t(p[0]) << 24 | uint32_t(p[1]) << 16 | uint32_t(p[2]) << 8 | p[3];
}

inline bool amateur = false;  // Amateur picked for the current match

// AI object in `ai`: +20 team (0 home, 1 away), +32 skill object (+0 = skill).
inline void Apply(uint8_t* base, uint32_t ai) {
  double steps = std::fmin(REXCVAR_GET(difficulty_beginner), 4.0);
  if (ai == 0)
    return;
  uint32_t skill = LoadU32(base + ai + 32);
  if (skill == 0)
    return;
  float now = Load(base + skill);
  amateur = now <= 0.0f;
  if (now != 0.0f)
    return;  // only when Amateur is chosen (and not done yet)
  if (steps <= 0)
    return;
  float value = float(-0.25 * steps);
  Store(base + skill, value);
  REXLOG_INFO("difficulty: Beginner for team {} (skill {})", LoadU32(base + ai + 20), value);
}

}  // namespace fifa08::difficulty

// CPU AI setup, once per team per match.
extern "C" REX_FUNC(__imp__sub_828D50C8);
extern "C" REX_FUNC(sub_828D50C8) {
  uint32_t ai = ctx.r3.u32;
  __imp__sub_828D50C8(ctx, base);
  fifa08::difficulty::Apply(base, ai);
}

// "Set team difficulty" message: r3 the AI object, r4 the message {team, level}.
extern "C" REX_FUNC(__imp__sub_828CCA88);
extern "C" REX_FUNC(sub_828CCA88) {
  uint32_t ai = ctx.r3.u32;
  __imp__sub_828CCA88(ctx, base);
  fifa08::difficulty::Apply(base, ai);
}

// The computer's keeper reacts slower. The keeper AI has a debug switch
// "STUPID_GOALIE" (a bit per team: 1 home, 2 away) that it reads through the
// tuning lookup sub_822877A8(registry, key, 1) every frame. With the key at
// 0x820C1A54 (sub_82756AA8) set, the keeper keeps his last decision instead
// of making a new one that frame; the other key (0x820C1BB0, sub_8275C0F0)
// makes him wander the pitch and is left alone. Setting the first one for
// part of each second makes him late: 0.7 s for Beginner, 0.9 s for Very
// easy (0.6 s still saved everything; 1 s freezes him). Only for the team the launcher says the computer plays.
REXCVAR_DEFINE_INT32(difficulty_cpu_team, 1, "Game", "Team the computer plays, for the Beginner keeper: 0 = home, 1 = away");

REXCVAR_DEFINE_DOUBLE(difficulty_keeper_late, 0, "Game", "Share of each second the computer keeper keeps his last decision (0 = by level)");

extern "C" REX_FUNC(__imp__sub_822877A8);
extern "C" REX_FUNC(sub_822877A8) {
  uint32_t key = ctx.r4.u32;
  __imp__sub_822877A8(ctx, base);
  double steps = REXCVAR_GET(difficulty_beginner);
  if (key != 0x820C1A54 || steps <= 0 || !fifa08::difficulty::amateur)
    return;
  // Frames by the clock (both keepers ask every frame, so a call count would
  // land on the same keeper's turn each time).
  auto ms = std::chrono::duration_cast<std::chrono::milliseconds>(
                std::chrono::steady_clock::now().time_since_epoch()).count();
  double late = REXCVAR_GET(difficulty_keeper_late);
  if (late <= 0)
    late = steps >= 2 ? 0.9 : 0.7;
  // In one stretch per second, so a shot during it really is late (frames
  // here and there do nothing: he still decides many times a second).
  if (uint32_t(ms % 1000) < uint32_t(late * 1000))
    ctx.r3.u64 = ctx.r3.u32 | (REXCVAR_GET(difficulty_cpu_team) == 0 ? 1u : 2u);
}

// Table lookup: f1 skill 0..1, r4 table of r5 floats, one per level; returns
// the value in between. Below 0 the game's own code would read before the
// table, so carry on the line through the first two entries instead, and do
// not let it cross zero (a time or chance turning negative).
extern "C" REX_FUNC(__imp__sub_828F2198);
extern "C" REX_FUNC(sub_828F2198) {
  double skill = ctx.f1.f64;
  int count = int(ctx.r5.s32);
  if (skill >= 0 || count < 2) {
    __imp__sub_828F2198(ctx, base);
    return;
  }
  using namespace fifa08::difficulty;
  float first = Load(base + ctx.r4.u32), second = Load(base + ctx.r4.u32 + 4);
  float value = first + float(skill * (count - 1)) * (second - first);
  if ((first >= 0) != (value >= 0))
    value = 0;
  ctx.f1.f64 = value;
}
