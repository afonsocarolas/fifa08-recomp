#pragma once

// Goal replay camera (--replay_camera=1): while a replay plays, the view is
// moved behind the goal the ball last went into, a little above head height,
// and turned to wherever FIFA's own replay camera is looking (the action).
// The goal end comes from the live camera at the moment the ball hits a net
// (net_pes.h counts the hits). --replay_probe logs events and camera.
//   sub_82693468 sends Gameplay::ReplayStart, sub_826934C0 Gameplay::ReplayEnd
//   sub_82692850 Presentation::PresReplayPlaybackEnding,
//   sub_82692AC8 Presentation::PresCleanupReplay,
//   sub_8245DD00 / sub_82464AC0 use Audio::Event::ReplayStartingEvent.

#include <atomic>
#include <chrono>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>

REXCVAR_DEFINE_INT32(replay_camera, 0, "Game", "Goal replay camera: 0 = FIFA's own, 1 = behind the net");
REXCVAR_DEFINE_BOOL(replay_fix_black, false, "Game", "Swap FIFA's low replay shots (drawn half black in this port) for a high TV view");
REXCVAR_DEFINE_BOOL(replay_probe, false, "Game", "Log replay events and the replay camera (testing)");

namespace fifa08::replaycam {
inline std::atomic<bool>& InReplay() { static std::atomic<bool> b{false}; return b; }
// Half the pitch length in cm (from the pitch layout, sub_82663A00).
inline std::atomic<float>& PitchHalf() { static std::atomic<float> h{5250.0f}; return h; }
// Which end the ball last went in: -1 or +1 (0 = not known yet).
inline std::atomic<int>& GoalSide() { static std::atomic<int> s{0}; return s; }
inline double Now() {
  using namespace std::chrono;
  static const auto t0 = steady_clock::now();
  return duration<double>(steady_clock::now() - t0).count();
}
inline void Event(const char* what) {
  if (REXCVAR_GET(replay_probe)) REXLOG_INFO("replaycam: t={:.2f} {}", Now(), what);
}
}  // namespace fifa08::replaycam

#define FIFA08_REPLAY_PROBE(fn, what, set)          \
  extern "C" REX_FUNC(__imp__##fn);                 \
  extern "C" REX_FUNC(fn) {                         \
    fifa08::replaycam::Event(what);                 \
    set;                                            \
    __imp__##fn(ctx, base);                         \
  }

FIFA08_REPLAY_PROBE(sub_82693468, "Gameplay::ReplayStart", fifa08::replaycam::InReplay() = true)
FIFA08_REPLAY_PROBE(sub_826934C0, "Gameplay::ReplayEnd", fifa08::replaycam::InReplay() = false)
FIFA08_REPLAY_PROBE(sub_82692850, "PresReplayPlaybackEnding", (void)0)
FIFA08_REPLAY_PROBE(sub_82692AC8, "PresCleanupReplay", (void)0)
FIFA08_REPLAY_PROBE(sub_8245DD00, "Audio ReplayStarting (DD00)", (void)0)
FIFA08_REPLAY_PROBE(sub_82464AC0, "Audio ReplayStarting (4AC0)", (void)0)
