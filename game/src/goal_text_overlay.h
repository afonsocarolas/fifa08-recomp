#pragma once

// Goal text (--goal_text=1): a big "GOOOOL!" pops up across the screen
// after every goal, bounces in, wobbles a little and fades away.

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>

#include <imgui.h>

#include <rex/cvar.h>
#include <rex/ui/imgui_dialog.h>
#include <rex/ui/imgui_drawer.h>

REXCVAR_DEFINE_BOOL(goal_text, false, "Game", "Big GOOOOL! text on the screen after every goal");

namespace fifa08::goaltext {

inline std::atomic<int>& Goals() {
  static std::atomic<int> n{0};
  return n;
}

/// Called when a goal is scored (any thread).
inline void Show() {
  if (REXCVAR_GET(goal_text))
    Goals()++;
}

class Overlay final : public rex::ui::ImGuiDialog {
 public:
  explicit Overlay(rex::ui::ImGuiDrawer* drawer) : ImGuiDialog(drawer) {}

 protected:
  void OnDraw(ImGuiIO& io) override {
    const float w = io.DisplaySize.x, h = io.DisplaySize.y;
    if (w <= 0 || h <= 0)
      return;
    double now = std::chrono::duration<double>(std::chrono::steady_clock::now().time_since_epoch()).count();
    int goals = Goals().load();
    if (goals != seen_) {
      seen_ = goals;
      start_ = now;
    }
    float t = float(now - start_);
    if (t < 0 || t > kLength)
      return;
    // Bounce in (overshoot), hold with a gentle wobble, fade out.
    float in = std::min(t / 0.35f, 1.0f);
    float pop = 1.0f + 0.3f * std::sin(in * 3.1416f) * (1.0f - in) + (in < 1 ? (in - 1.0f) * 0.6f : 0.0f);
    float fade = std::clamp((kLength - t) / 0.5f, 0.0f, 1.0f);
    float size = h * 0.16f * pop * (1.0f + 0.03f * std::sin(t * 9.0f));
    ImFont* font = ImGui::GetFont();
    ImDrawList* dl = ImGui::GetForegroundDrawList();
    const char* text = "GOOOOL!";
    ImVec2 ts = font->CalcTextSizeA(size, FLT_MAX, 0, text);
    float x = (w - ts.x) * 0.5f, y = h * 0.32f - ts.y * 0.5f;
    uint32_t a = uint32_t(255 * fade);
    float o = std::max(2.0f, size * 0.05f);
    for (int i = 0; i < 8; i++) {  // dark outline
      float ang = i * 0.785f;
      dl->AddText(font, size, ImVec2(x + std::cos(ang) * o, y + std::sin(ang) * o), IM_COL32(20, 30, 60, a), text);
    }
    // Letters shimmer between gold and white.
    float s = 0.5f + 0.5f * std::sin(t * 6.0f);
    dl->AddText(font, size, ImVec2(x, y), IM_COL32(255, uint32_t(200 + 55 * s), uint32_t(40 + 200 * s), a), text);
  }

 private:
  static constexpr float kLength = 2.6f;
  int seen_ = 0;
  double start_ = -100;
};

inline void Start(rex::ui::ImGuiDrawer* drawer) {
  if (!REXCVAR_GET(goal_text) || !drawer)
    return;
  new Overlay(drawer);  // owned by the drawer
}

}  // namespace fifa08::goaltext
