#pragma once

// Windows 95 scoreboard (--win95_scoreboard=true): a little grey Windows 95
// window in the top right corner with the score.
// The score is counted here: at every goal (PresPostGoalOverlay, see
// confetti Burst) the end the ball went in (replaycam::GoalSide, from the
// net hit) says who scored. The left number is the team that starts on the
// left of the TV view; teams swap ends after each half (Gameplay::EndHalf in
// match_patch.h). It starts again at 0 - 0 after the match view was gone for
// a while (back in the menus).

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <mutex>

#include <imgui.h>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/ui/imgui_dialog.h>
#include <rex/ui/imgui_drawer.h>

#include "camera_patch.h"
#include "replay_cam.h"

REXCVAR_DEFINE_BOOL(win95_scoreboard, false, "Game", "Windows 95 style scoreboard window in the corner");

namespace fifa08::win95 {

struct State {
  std::mutex m;
  int left = 0, right = 0, halves = 0;
  double last_match = 0;  // last time the match camera was seen
};
inline State& S() {
  static State s;
  return s;
}

inline double Now() {
  using namespace std::chrono;
  return duration<double>(steady_clock::now().time_since_epoch()).count();
}

/// A half ended (any thread).
inline void EndHalf() {
  std::lock_guard lock(S().m);
  static double last = -100;  // the message can come more than once
  double now = Now();
  if (now - last < 30.0)
    return;
  last = now;
  S().halves++;
  REXLOG_INFO("win95 scoreboard: half {} over", S().halves);
}

/// A goal was scored (any thread).
inline void Goal() {
  if (!REXCVAR_GET(win95_scoreboard))
    return;
  int side = fifa08::replaycam::GoalSide();  // x sign of the goal the ball went in
  fifa08::camera::Snapshot cam;
  {
    std::lock_guard lock(fifa08::camera::SnapshotMutex());
    cam = fifa08::camera::LastCamera();
  }
  std::lock_guard lock(S().m);
  if (side == 0) {
    REXLOG_INFO("win95 scoreboard: goal, but the end is unknown");
    return;
  }
  // The camera's first row points to the screen's left, so the goal on the
  // right of the screen is at x sign -right.x.
  int screen_right = cam.right.x > 0 ? -1 : 1;
  bool into_right = side == screen_right;
  bool swapped = S().halves % 2 == 1;
  if (into_right != swapped)
    S().left++;  // the left team attacks the right goal (first half)
  else
    S().right++;
  REXLOG_INFO("win95 scoreboard: {} - {}", S().left, S().right);
}

class Overlay final : public rex::ui::ImGuiDialog {
 public:
  explicit Overlay(rex::ui::ImGuiDrawer* drawer) : ImGuiDialog(drawer) {}

 protected:
  void OnDraw(ImGuiIO& io) override {
    const float w = io.DisplaySize.x, h = io.DisplaySize.y;
    if (w <= 0 || h <= 0)
      return;
    double now = Now();
    uint64_t frame;
    {
      std::lock_guard lock(fifa08::camera::SnapshotMutex());
      frame = fifa08::camera::LastCamera().frame;
    }
    if (frame != seen_frame_) {
      seen_frame_ = frame;
      seen_at_ = now;
    }
    int left, right;
    {
      std::lock_guard lock(S().m);
      bool in_match = now - seen_at_ < 0.3;
      if (in_match) {
        if (S().last_match > 0 && now - S().last_match > 20.0) {  // a new match
          S().left = S().right = S().halves = 0;
        }
        S().last_match = now;
      } else {
        return;
      }
      left = S().left;
      right = S().right;
    }

    ImFont* font = ImGui::GetFont();
    ImDrawList* dl = ImGui::GetForegroundDrawList();
    const float u = h / 720.0f;
    const float bw = 170 * u, bh = 78 * u, tb = 20 * u;
    const float x0 = w - bw - 24 * u, y0 = 24 * u;
    const ImU32 grey = IM_COL32(192, 192, 192, 255), white = IM_COL32(255, 255, 255, 255),
                dark = IM_COL32(128, 128, 128, 255), black = IM_COL32(0, 0, 0, 255), navy = IM_COL32(0, 0, 128, 255);
    auto bevel = [&](float ax, float ay, float bx, float by, bool raised) {
      ImU32 tl = raised ? white : dark, br = raised ? black : white;
      dl->AddLine(ImVec2(ax, ay), ImVec2(bx, ay), tl, u);
      dl->AddLine(ImVec2(ax, ay), ImVec2(ax, by), tl, u);
      dl->AddLine(ImVec2(ax, by), ImVec2(bx, by), br, u);
      dl->AddLine(ImVec2(bx, ay), ImVec2(bx, by + u), br, u);
    };
    // Window body and raised edge.
    dl->AddRectFilled(ImVec2(x0, y0), ImVec2(x0 + bw, y0 + bh), grey);
    bevel(x0, y0, x0 + bw, y0 + bh, true);
    // Navy title bar with the title and the three little buttons.
    float tx0 = x0 + 3 * u, ty0 = y0 + 3 * u, tx1 = x0 + bw - 3 * u, ty1 = y0 + 3 * u + tb;
    dl->AddRectFilled(ImVec2(tx0, ty0), ImVec2(tx1, ty1), navy);
    float fs = 13 * u;
    dl->AddText(font, fs, ImVec2(tx0 + 5 * u, ty0 + (tb - fs) * 0.5f), white, "Score.exe");
    float bs = tb - 5 * u;
    for (int i = 0; i < 3; i++) {
      float bx = tx1 - 3 * u - (3 - i) * (bs + 2 * u) + (i == 2 ? 2 * u : 0), by = ty0 + 2.5f * u;
      dl->AddRectFilled(ImVec2(bx, by), ImVec2(bx + bs, by + bs), grey);
      bevel(bx, by, bx + bs, by + bs, true);
      float cx = bx + bs * 0.5f, cy = by + bs * 0.5f, q = bs * 0.25f;
      if (i == 0)
        dl->AddLine(ImVec2(cx - q, cy + q), ImVec2(cx + q, cy + q), black, 1.5f * u);
      else if (i == 1)
        dl->AddRect(ImVec2(cx - q, cy - q), ImVec2(cx + q, cy + q), black, 0, 0, 1.2f * u);
      else {
        dl->AddLine(ImVec2(cx - q, cy - q), ImVec2(cx + q, cy + q), black, 1.5f * u);
        dl->AddLine(ImVec2(cx + q, cy - q), ImVec2(cx - q, cy + q), black, 1.5f * u);
      }
    }
    // Sunken white box with the score.
    float sx0 = x0 + 10 * u, sy0 = ty1 + 8 * u, sx1 = x0 + bw - 10 * u, sy1 = y0 + bh - 10 * u;
    dl->AddRectFilled(ImVec2(sx0, sy0), ImVec2(sx1, sy1), white);
    bevel(sx0, sy0, sx1, sy1, false);
    char text[32];
    std::snprintf(text, sizeof(text), "%d  -  %d", left, right);
    float ss = (sy1 - sy0) * 0.8f;
    ImVec2 ts = font->CalcTextSizeA(ss, FLT_MAX, 0, text);
    dl->AddText(font, ss, ImVec2((sx0 + sx1 - ts.x) * 0.5f, (sy0 + sy1 - ts.y) * 0.5f), black, text);
  }

 private:
  uint64_t seen_frame_ = 0;
  double seen_at_ = -10;
};

inline void Start(rex::ui::ImGuiDrawer* drawer) {
  if (!REXCVAR_GET(win95_scoreboard) || !drawer)
    return;
  new Overlay(drawer);  // owned by the drawer
}

}  // namespace fifa08::win95
