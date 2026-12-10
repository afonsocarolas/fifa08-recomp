#pragma once

// Goal confetti (--goal_confetti=1..3): when a goal is scored, confetti
// shoots up from the two bottom corners and rains down from the top for a few
// seconds, drawn with the SDK's ImGui overlay on top of the game.
//   1 = colourful, 2 = gold, 3 = Olympic colours
// The goal comes from the same hook as the goal snow party (extras_patch.h).

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <random>
#include <vector>

#include <imgui.h>

#include <rex/cvar.h>
#include <rex/ui/imgui_dialog.h>
#include <rex/ui/imgui_drawer.h>

REXCVAR_DEFINE_INT32(goal_confetti, 0, "Game", "Goal confetti: 0 off, 1 colourful, 2 gold, 3 Olympic colours");
REXCVAR_DEFINE_BOOL(goal_confetti_test, false, "Game", "Goal confetti: a burst every 10 seconds, for trying it out");

#include "goal_text_overlay.h"
#include "xp_error_overlay.h"
#include "win95_scoreboard.h"
#include "ad_anim.h"

namespace fifa08::confetti {

inline std::atomic<int>& Goals() {
  static std::atomic<int> n{0};
  return n;
}

/// Called when a goal is scored (any thread).
inline void Burst() {
  fifa08::goaltext::Show();
  fifa08::xperror::Show();
  fifa08::win95::Goal();
  fifa08::adanim::Goal();
  if (REXCVAR_GET(goal_confetti) > 0)
    Goals()++;
}

class Overlay final : public rex::ui::ImGuiDialog {
 public:
  explicit Overlay(rex::ui::ImGuiDrawer* drawer) : ImGuiDialog(drawer), rng_(std::random_device{}()) {}

 protected:
  void OnDraw(ImGuiIO& io) override {
    const float w = io.DisplaySize.x, h = io.DisplaySize.y;
    if (w <= 0 || h <= 0)
      return;
    double now = std::chrono::duration<double>(std::chrono::steady_clock::now().time_since_epoch()).count();
    float dt = last_ > 0 ? float(std::clamp(now - last_, 0.0, 0.1)) : 0.0f;
    last_ = now;
    int goals = Goals().load();
    if (goals != seen_) {
      seen_ = goals;
      Spawn(w, h, now);
    }
    if (REXCVAR_GET(goal_confetti_test) && now - test_ > 10.0) {
      test_ = now;
      Spawn(w, h, now);
    }
    if (pieces_.empty())
      return;
    ImDrawList* dl = ImGui::GetForegroundDrawList();
    const float g = h * 0.9f, fall = h * 0.16f, size = std::max(4.0f, h * 0.011f);
    for (Piece& p : pieces_) {
      if (now < p.start)
        continue;
      // Fly, slow down in the air, then flutter down with a little sway.
      float drag = std::exp(-1.8f * dt);
      p.vx *= drag;
      p.vy = std::min(p.vy * drag + g * dt, fall);
      p.x += (p.vx + std::sin(float(now) * p.sway + p.phase) * h * 0.04f) * dt;
      p.y += p.vy * dt;
      p.angle += p.spin * dt;
      float age = float(now - p.start), alpha = std::clamp((p.life - age) / 1.0f, 0.0f, 1.0f);
      if (alpha <= 0 || p.y > h + size * 2)
        continue;
      // A small paper rectangle that turns over (its height swings with the flip).
      float flip = std::cos(float(now) * p.flipSpeed + p.phase);
      float hw = size * p.scale, hh = size * 0.5f * p.scale * std::max(0.15f, std::fabs(flip));
      float c = std::cos(p.angle), s = std::sin(p.angle);
      auto at = [&](float dx, float dy) { return ImVec2(p.x + dx * c - dy * s, p.y + dx * s + dy * c); };
      ImU32 col = (p.colour & 0x00FFFFFF) | (uint32_t(255 * alpha) << 24);
      dl->AddQuadFilled(at(-hw, -hh), at(hw, -hh), at(hw, hh), at(-hw, hh), col);
    }
    pieces_.erase(std::remove_if(pieces_.begin(), pieces_.end(),
                                 [&](const Piece& p) { return now - p.start > p.life || p.y > h * 1.1f; }),
                  pieces_.end());
  }

 private:
  struct Piece {
    float x, y, vx, vy, angle, spin, flipSpeed, sway, phase, scale, life;
    double start;
    ImU32 colour;
  };

  ImU32 Colour(int style) {
    static const ImU32 party[] = {IM_COL32(255, 60, 80, 255),  IM_COL32(255, 200, 40, 255), IM_COL32(60, 200, 90, 255),
                                  IM_COL32(50, 140, 255, 255), IM_COL32(200, 80, 255, 255), IM_COL32(255, 130, 30, 255),
                                  IM_COL32(255, 255, 255, 255)};
    static const ImU32 gold[] = {IM_COL32(255, 205, 50, 255), IM_COL32(240, 180, 30, 255), IM_COL32(255, 230, 120, 255),
                                 IM_COL32(255, 250, 220, 255)};
    static const ImU32 olympic[] = {IM_COL32(0, 129, 200, 255), IM_COL32(252, 177, 49, 255), IM_COL32(30, 30, 30, 255),
                                    IM_COL32(0, 166, 81, 255), IM_COL32(238, 51, 78, 255)};
    switch (style) {
      case 2:
        return gold[rng_() % 4];
      case 3:
        return olympic[rng_() % 5];
      default:
        return party[rng_() % 7];
    }
  }

  void Spawn(float w, float h, double now) {
    int style = REXCVAR_GET(goal_confetti);
    if (style <= 0)
      return;
    std::uniform_real_distribution<float> u(0.0f, 1.0f);
    auto piece = [&](float x, float y, float vx, float vy, double start) {
      Piece p{};
      p.x = x;
      p.y = y;
      p.vx = vx;
      p.vy = vy;
      p.angle = u(rng_) * 6.283f;
      p.spin = (u(rng_) - 0.5f) * 8.0f;
      p.flipSpeed = 4.0f + u(rng_) * 8.0f;
      p.sway = 1.5f + u(rng_) * 2.5f;
      p.phase = u(rng_) * 6.283f;
      p.scale = 0.7f + u(rng_) * 0.6f;
      p.life = 5.5f + u(rng_) * 2.0f;
      p.start = start;
      p.colour = Colour(style);
      pieces_.push_back(p);
    };
    // Two party cannons in the bottom corners, shooting up and inwards.
    for (int side = 0; side < 2; side++)
      for (int i = 0; i < 110; i++) {
        float speed = h * (1.0f + u(rng_) * 0.9f), a = 0.35f + u(rng_) * 0.5f;  // angle from straight up
        float dir = side == 0 ? 1.0f : -1.0f;
        piece(side == 0 ? 0.0f : w, h, dir * std::sin(a) * speed, -std::cos(a) * speed, now + u(rng_) * 0.25);
      }
    // A rain of confetti from the top that keeps coming for a few seconds.
    for (int i = 0; i < 260; i++)
      piece(u(rng_) * w, -h * 0.05f, (u(rng_) - 0.5f) * h * 0.1f, h * 0.05f, now + 0.3 + u(rng_) * 3.0);
    if (pieces_.size() > 3000)
      pieces_.erase(pieces_.begin(), pieces_.begin() + (pieces_.size() - 3000));
  }

  std::mt19937 rng_;
  std::vector<Piece> pieces_;
  int seen_ = 0;
  double last_ = 0, test_ = 0;
};

inline void Start(rex::ui::ImGuiDrawer* drawer) {
  if (REXCVAR_GET(goal_confetti) <= 0 || !drawer)
    return;
  new Overlay(drawer);  // owned by the drawer
}

}  // namespace fifa08::confetti
