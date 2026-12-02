#pragma once

// Beginner difficulty: easier levels below Amateur, for the computer's team.
//
// Each team's CPU AI (sub_828D50C8 builds it) keeps one skill number, picked
// from the table at 0x820E51A0 by the difficulty: Amateur 0, Semi-Pro 0.25,
// Professional 0.5, World Class 0.75, Legendary 1. The AI turns that number
// into its tuning with sub_828F2198, which looks it up in small tables with
// one entry per level. Beginner sets the number below 0 while Amateur is
// chosen, so the tables carry on past Amateur.
//   --difficulty_beginner=1   one step below Amateur (2, 4 = more, 6 = Sleep mode: the computer's players barely move, 0 = off)
// The game's menu still says "Amateur". Both teams get a CPU AI (it also
// moves a human's teammates), so the human team's skill is put back to 0
// once the game says which team a controller plays (below). The computer's
// keeper also reacts late.

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstring>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>

REXCVAR_DEFINE_DOUBLE(difficulty_beginner, 0, "Game",
                      "Beginner difficulty: steps below Amateur while Amateur is chosen (0 = off, 1 Beginner, 2 Very easy, 4 Super easy, 6 Sleep mode)");
REXCVAR_DEFINE_INT32(difficulty_cpu_team, -1, "Game",
                     "Team the computer plays: 0 = home, 1 = away, -1 = find out from the controllers");
REXCVAR_DEFINE_DOUBLE(difficulty_keeper_late, 0, "Game",
                      "Share of each second the computer keeper keeps his last decision (0 = by level)");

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

inline bool Plausible(uint32_t a) { return a >= 0x40000000 && a < 0xF0000000; }

inline double Steps() { return std::fmin(REXCVAR_GET(difficulty_beginner), 6.0); }

inline bool amateur = false;        // Amateur picked for the current match
inline uint32_t ai_of_side[2] = {};  // CPU AI objects, home and away
inline int human_side = -1;          // found from the controllers
inline uint32_t controllers = 0;     // controller manager (sub_8271D630's r3)

inline int CpuSide() {
  int forced = REXCVAR_GET(difficulty_cpu_team);
  if (forced == 0 || forced == 1)
    return forced;
  return human_side < 0 ? -1 : 1 - human_side;
}

// AI object in `ai`: +20 team (0 home, 1 away), +32 skill object (+0 = skill).
inline void Apply(uint8_t* base, uint32_t ai) {
  if (ai == 0)
    return;
  uint32_t skill = LoadU32(base + ai + 32);
  uint32_t side = LoadU32(base + ai + 20);
  if (skill == 0 || side > 1)
    return;
  if (ai_of_side[side] != ai) {
    ai_of_side[side] = ai;
    human_side = -1;  // a new match: find the human team again
  }
  float now = Load(base + skill);
  amateur = now <= 0.0f;
  double steps = Steps();
  if (now != 0.0f || steps <= 0 || int(side) == human_side)
    return;  // only when Amateur is chosen, once, and not for the human team
  float value = float(-0.25 * steps);
  Store(base + skill, value);
  REXLOG_INFO("difficulty: Beginner for team {} (skill {})", side, value);
}

// The game's own test (sub_8271D630): does a controller play side `team`
// (0 home, 1 away)?
// Manager +40..+44 = list of controllers; each: +20 == 0 when active, +16 its
// slot; manager[30 + slot] -> +20 the side it plays.
inline bool HumanTeam(uint8_t* base, uint32_t team) {
  if (!Plausible(controllers))
    return false;
  uint32_t it = LoadU32(base + controllers + 40), end = LoadU32(base + controllers + 44);
  for (int n = 0; it != end && n < 16 && Plausible(it); it += 4, n++) {
    uint32_t c = LoadU32(base + it);
    if (!Plausible(c) || LoadU32(base + c + 20) != 0)
      continue;
    uint32_t slot = LoadU32(base + c + 16);
    if (slot > 16)
      continue;
    uint32_t t = LoadU32(base + controllers + (30 + slot) * 4);
    if (Plausible(t) && LoadU32(base + t + 20) == team)
      return true;
  }
  return false;
}

// Lower the ratings of the computer's players: their match records follow
// the keeper's, 0x178 bytes apart, with the same team id and side; ratings
// are the numbers at +0x6C..+0xFC (crossing .. gk reflexes). Records are
// reused between matches, so each one remembers the sum it was given and is
// only lowered again when it holds other numbers.
inline void WeakenTeam(uint8_t* base, uint32_t keeper_rec) {
  static uint32_t done_rec[32] = {}, done_sum[32] = {};
  // 85%, 70%, 40%; Sleep mode: 1 (almost nothing, not 0 in case something divides).
  double steps = Steps();
  double factor = steps >= 6 ? 0.0 : std::fmax(1.0 - 0.15 * steps, 0.3);
  uint32_t team_id = LoadU32(base + keeper_rec + 8), side = LoadU32(base + keeper_rec + 12);
  for (int i = 0; i < 32; i++) {
    uint32_t rec = keeper_rec + 0x178 * i;
    if (LoadU32(base + rec + 8) != team_id || LoadU32(base + rec + 12) != side)
      break;
    uint32_t sum = 0;
    for (uint32_t o = 0x6C; o <= 0xFC; o += 4)
      sum += LoadU32(base + rec + o);
    if (done_rec[i] == rec && done_sum[i] == sum)
      continue;
    sum = 0;
    for (uint32_t o = 0x6C; o <= 0xFC; o += 4) {
      uint8_t* p = base + rec + o;
      uint32_t v = LoadU32(p);
      if (v <= 99) {
        v = std::max(uint32_t(v * factor + 0.5), 1u);
        p[0] = 0; p[1] = 0; p[2] = 0; p[3] = uint8_t(v);
      }
      sum += v;
    }
    done_rec[i] = rec;
    done_sum[i] = sum;
    if (i == 0)
      REXLOG_INFO("difficulty: computer team ratings x{}", factor);
  }
}

// Keeper AI object: +12 -> +4 player -> +28 match record: +8 team id,
// +12 side. Both keepers come by every frame: that is where the human team
// is found (and its skill put back to Amateur) and the computer's players
// get their lower ratings.
inline void CheckKeeper(uint8_t* base, uint32_t keeper_ai) {
  if (Steps() <= 0 || !amateur || !Plausible(keeper_ai))
    return;
  uint32_t a = LoadU32(base + keeper_ai + 12);
  uint32_t player = Plausible(a) ? LoadU32(base + a + 4) : 0;
  uint32_t rec = Plausible(player) ? LoadU32(base + player + 28) : 0;
  if (!Plausible(rec))
    return;
  uint32_t side = LoadU32(base + rec + 12);
  if (side > 1)
    return;
  if (human_side < 0 && HumanTeam(base, side)) {
    human_side = int(side);
    if (uint32_t ai = ai_of_side[side]; Plausible(ai)) {
      uint32_t skill = LoadU32(base + ai + 32);
      if (Plausible(skill) && Load(base + skill) < 0.0f)
        Store(base + skill, 0.0f);
    }
    REXLOG_INFO("difficulty: you play team {}, the computer team {}", side, 1 - side);
  }
  if (int(side) == CpuSide())
    WeakenTeam(base, rec);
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

// "Does a controller play this team" (r3 controller manager, r4 team id).
extern "C" REX_FUNC(__imp__sub_8271D630);
extern "C" REX_FUNC(sub_8271D630) {
  fifa08::difficulty::controllers = ctx.r3.u32;
  __imp__sub_8271D630(ctx, base);
}

// Player AI number per difficulty (sub_82727258, r3 player AI, r4 level; its
// caller passes level 4 for a human's team). m = (Amateur 0.33, Semi-Pro
// 0.66, else 1) x player+400; the result runs from 10 (m = 0) down to 2
// (m >= 1): computer players on low levels get a big number, so a bigger one
// is easier. On Amateur with Beginner it is made bigger still: x1.5, x2, x3.
extern "C" REX_FUNC(__imp__sub_82727258);
extern "C" REX_FUNC(sub_82727258) {
  using namespace fifa08::difficulty;
  int level = ctx.r4.s32;
  __imp__sub_82727258(ctx, base);
  double steps = Steps();
  if (level == 0 && steps > 0 && amateur)
    ctx.f1.f64 = double(float(ctx.f1.f64 * (1.0 + 0.5 * steps)));
}

// Keeper AI, every frame for each keeper.
extern "C" REX_FUNC(__imp__sub_8275C0F0);
extern "C" REX_FUNC(sub_8275C0F0) {
  fifa08::difficulty::CheckKeeper(base, ctx.r3.u32);
  __imp__sub_8275C0F0(ctx, base);
}

// The computer's keeper reacts late. The keeper AI has a debug switch
// "STUPID_GOALIE" (a bit per team: 1 home, 2 away) that it reads through the
// tuning lookup sub_822877A8(registry, key, 1) every frame. With the key at
// 0x820C1A54 (sub_82756AA8) set, the keeper keeps his last decision instead
// of making a new one that frame; the other key (0x820C1BB0, sub_8275C0F0)
// makes him wander the pitch and is left alone. Setting the first one for
// part of each second makes him late: 0.7 s for Beginner, 0.9 s for Very
// easy (0.6 s still saved everything; 1 s freezes him).
//
// Training mode+ (--no_goalkeeper): 1 sets the first key for both teams
// (bits 1 and 2), so the keepers freeze and never dive; 2 sets the second, so
// they wander out after the ball like field players and leave the goal open.
REXCVAR_DEFINE_INT32(no_goalkeeper, 0, "Game", "Training keepers: 0 normal, 1 frozen (no saves), 2 wandering (open goal)");

extern "C" REX_FUNC(__imp__sub_822877A8);
extern "C" REX_FUNC(sub_822877A8) {
  using namespace fifa08::difficulty;
  uint32_t key = ctx.r4.u32;
  __imp__sub_822877A8(ctx, base);
  if (int gk = REXCVAR_GET(no_goalkeeper); (gk == 1 && key == 0x820C1A54) || (gk == 2 && key == 0x820C1BB0)) {
    ctx.r3.u64 = ctx.r3.u32 | 3u;
    return;
  }
  double steps = Steps();
  int cpu = CpuSide();
  if (key != 0x820C1A54 || steps <= 0 || !amateur || cpu < 0)
    return;
  // By the clock (both keepers ask every frame, so a call count would land
  // on the same keeper's turn each time), in one stretch per second so a
  // shot during it really is late.
  auto ms = std::chrono::duration_cast<std::chrono::milliseconds>(
                std::chrono::steady_clock::now().time_since_epoch()).count();
  double late = REXCVAR_GET(difficulty_keeper_late);
  if (late <= 0)
    late = steps >= 6 ? 1.0 : steps >= 2 ? 0.9 : 0.7;
  if (late >= 1.0 || uint32_t(ms % 1000) < uint32_t(late * 1000))
    ctx.r3.u64 = ctx.r3.u32 | (cpu == 0 ? 1u : 2u);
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
