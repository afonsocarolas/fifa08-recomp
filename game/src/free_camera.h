#pragma once

// Free camera (for replays, works anytime): F9 turns it on and off. While on,
// the main 3D camera (see camera_patch.h) is replaced by one you fly, with
// keys the game doesn't use (laptops have no numpad):
//   T / G   forward / back      F / H   left / right
//   R / V   up / down           M / N   zoom in / out
//   Move the mouse or touchpad to look around (the pointer is held in the
//   middle of the window while the free camera is on).
// It starts where the game's camera is when you press F9.

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdint>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/ui/keybinds.h>

#ifdef _WIN32
#include <windows.h>
#endif

REXCVAR_DEFINE_BOOL(free_camera_keys, true, "Game",
                    "Free camera: F9 on/off, T F G H R V to fly, M N zoom, mouse to look");

namespace fifa08::freecam {

struct State {
  bool started = false;    // pose taken from the game's camera
  float x = 0, y = 0, z = 0;  // position (cm, y up)
  float yaw = 0, pitch = 0;   // radians; yaw 0 looks along +z
  float zoom = 1;
  std::chrono::steady_clock::time_point last{};
  bool looking = false;  // the pointer is held in the middle
};

inline std::atomic<bool>& Active() {
  static std::atomic<bool> active{false};
  return active;
}
inline State& S() {
  static State s;
  return s;
}

inline void Start() {
  if (!REXCVAR_GET(free_camera_keys))
    return;
  rex::ui::RegisterBind("bind_free_camera", "F9", "Free camera on/off", [] {
    bool on = !Active();
    S().started = false;  // take the game's camera again
    Active() = on;
    REXLOG_INFO("free camera: {}", on ? "on" : "off");
  });
}

#ifdef _WIN32
inline bool GameInFront() {
  DWORD pid = 0;
  GetWindowThreadProcessId(GetForegroundWindow(), &pid);
  return pid == GetCurrentProcessId();
}
inline bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
#endif

/// Moves the free camera by the keys held since the last frame and gives its
/// pose: forward, right, up (unit vectors) and position.
/// fwd/right/up/pos are float[3]; zoom divides the field of view.
inline void Update(const float game_fwd[3], const float game_pos[3], float fwd[3], float right[3],
                   float up[3], float pos[3], float& zoom) {
  State& s = S();
  auto now = std::chrono::steady_clock::now();
  if (!s.started) {
    s.started = true;
    s.x = game_pos[0]; s.y = game_pos[1]; s.z = game_pos[2];
    s.yaw = std::atan2(game_fwd[0], game_fwd[2]);
    s.pitch = std::asin(std::clamp(game_fwd[1], -1.0f, 1.0f));
    s.zoom = 1;
    s.last = now;
    s.looking = false;
  }
  float dt = std::min(std::chrono::duration<float>(now - s.last).count(), 0.1f);
  s.last = now;

  float cy = std::cos(s.yaw), sy = std::sin(s.yaw);
  float cp = std::cos(s.pitch), sp = std::sin(s.pitch);
  float f[3] = {sy * cp, sp, cy * cp};
  float flat_right[3] = {cy, 0, -sy};  // the game's right = up x forward

#ifdef _WIN32
  if (GameInFront()) {
    const float speed = 1500.0f * dt;  // cm per second
    float move_f = float(Down('T') - Down('G'));
    float move_r = float(Down('H') - Down('F'));
    float move_u = float(Down('R') - Down('V'));
    s.x += (f[0] * move_f + flat_right[0] * move_r) * speed;
    s.y += (f[1] * move_f + move_u) * speed;
    s.z += (f[2] * move_f + flat_right[2] * move_r) * speed;
    s.y = std::max(s.y, 20.0f);  // stay above the grass
    float zoom_dir = float(Down('M') - Down('N'));
    s.zoom = std::clamp(s.zoom * std::exp(zoom_dir * 1.2f * dt), 0.5f, 8.0f);

    // Look: how far the pointer moved from the middle of the window, then
    // put it back there.
    RECT rect;
    POINT p;
    if (GetWindowRect(GetForegroundWindow(), &rect) && GetCursorPos(&p)) {
      long cx = (rect.left + rect.right) / 2, cy_ = (rect.top + rect.bottom) / 2;
      if (s.looking) {
        const float kSens = 0.003f / s.zoom;  // radians per pixel, finer when zoomed
        s.yaw += float(p.x - cx) * kSens;
        s.pitch -= float(p.y - cy_) * kSens;
        s.pitch = std::clamp(s.pitch, -1.5f, 1.5f);
      }
      SetCursorPos(cx, cy_);
      s.looking = true;
    }
  } else {
    s.looking = false;
  }
#endif

  cy = std::cos(s.yaw); sy = std::sin(s.yaw);
  cp = std::cos(s.pitch); sp = std::sin(s.pitch);
  fwd[0] = sy * cp; fwd[1] = sp; fwd[2] = cy * cp;
  right[0] = cy; right[1] = 0; right[2] = -sy;
  // up = forward x right
  up[0] = fwd[1] * right[2] - fwd[2] * right[1];
  up[1] = fwd[2] * right[0] - fwd[0] * right[2];
  up[2] = fwd[0] * right[1] - fwd[1] * right[0];
  pos[0] = s.x; pos[1] = s.y; pos[2] = s.z;
  zoom = s.zoom;
}

}  // namespace fifa08::freecam
