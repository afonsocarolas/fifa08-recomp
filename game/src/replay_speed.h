#pragma once

// Replay speed keys: change how fast the game runs, for watching replays in
// slow or fast motion (works anywhere, also during play).
//   F5 = slower, F6 = faster (0.25x, 0.5x, 1x, 2x, 4x), F8 = back to 1x
// The speed scales the guest clock on top of --game_speed (ball_patch.h).
// The keys can be changed in the F4 settings (Keybinds).

#include <algorithm>
#include <atomic>
#include <iterator>

#include <rex/chrono/clock.h>
#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/ui/keybinds.h>

#include "ball_patch.h"

REXCVAR_DEFINE_BOOL(replay_speed_keys, true, "Game",
                    "Replay speed keys: F5 slower, F6 faster, F8 normal");

namespace fifa08::replay {

inline constexpr float kSpeeds[] = {0.25f, 0.5f, 1.0f, 2.0f, 4.0f};
inline constexpr int kNormal = 2;

inline std::atomic<int>& SpeedIndex() {
  static std::atomic<int> index{kNormal};
  return index;
}

/// The match speed with the replay speed on top (what "normal" is now).
inline float CurrentSpeed() {
  return fifa08::ball::Percent(REXCVAR_GET(game_speed), 25, 200) * kSpeeds[SpeedIndex()];
}

inline void SetSpeedIndex(int index) {
  index = std::clamp(index, 0, int(std::size(kSpeeds)) - 1);
  SpeedIndex() = index;
  rex::chrono::Clock::set_guest_time_scalar(CurrentSpeed());
  REXLOG_INFO("replay: speed x{}", kSpeeds[index]);
}

inline void Start() {
  if (!REXCVAR_GET(replay_speed_keys))
    return;
  rex::ui::RegisterBind("bind_replay_slower", "F5", "Replay: slower",
                        [] { SetSpeedIndex(SpeedIndex() - 1); });
  rex::ui::RegisterBind("bind_replay_faster", "F6", "Replay: faster",
                        [] { SetSpeedIndex(SpeedIndex() + 1); });
  rex::ui::RegisterBind("bind_replay_normal", "F8", "Replay: normal speed",
                        [] { SetSpeedIndex(kNormal); });
}

}  // namespace fifa08::replay
