#pragma once

// Sunset match (--sunset_match=true): a soft, warm golden-evening glow over
// the match. A still tint (nothing moves), only while the 3D match camera is
// in use, so menus look normal.

#include <chrono>
#include <cstdint>
#include <mutex>

#include <imgui.h>

#include <rex/cvar.h>
#include <rex/ui/imgui_dialog.h>
#include <rex/ui/imgui_drawer.h>

#include "camera_patch.h"

REXCVAR_DEFINE_BOOL(sunset_match, false, "Game", "Sunset match: a soft warm golden-evening glow over the match");

namespace fifa08::sunset {

class Overlay final : public rex::ui::ImGuiDialog {
 public:
  explicit Overlay(rex::ui::ImGuiDrawer* drawer) : ImGuiDialog(drawer) {}

 protected:
  void OnDraw(ImGuiIO& io) override {
    const float w = io.DisplaySize.x, h = io.DisplaySize.y;
    if (w <= 0 || h <= 0)
      return;
    double now = std::chrono::duration<double>(std::chrono::steady_clock::now().time_since_epoch()).count();
    uint64_t frame;
    {
      std::lock_guard lock(fifa08::camera::SnapshotMutex());
      frame = fifa08::camera::LastCamera().frame;
    }
    if (frame != seen_frame_) {
      seen_frame_ = frame;
      seen_at_ = now;
    }
    // Ease in and out over half a second when the match view starts or stops.
    float target = now - seen_at_ < 0.3 ? 1.0f : 0.0f;
    float dt = last_ > 0 ? float(now - last_) : 0.0f;
    last_ = now;
    amount_ += (target - amount_) * (dt > 0.1f ? 1.0f : dt * 4.0f);
    if (amount_ < 0.01f)
      return;
    auto C = [&](int r, int g, int b, float a) { return IM_COL32(r, g, b, int(a * amount_)); };
    ImDrawList* dl = ImGui::GetBackgroundDrawList();
    // Warm orange sky light at the top, soft gold lower down.
    dl->AddRectFilledMultiColor(ImVec2(0, 0), ImVec2(w, h), C(255, 140, 60, 52), C(255, 140, 60, 52), C(255, 190, 90, 30),
                                C(255, 190, 90, 30));
    // Gentle darker edges, like the light of a late evening.
    const float e = h * 0.18f;
    const ImU32 dark = C(60, 25, 40, 60), clear = C(60, 25, 40, 0);
    dl->AddRectFilledMultiColor(ImVec2(0, 0), ImVec2(w, e), dark, dark, clear, clear);
    dl->AddRectFilledMultiColor(ImVec2(0, h - e), ImVec2(w, h), clear, clear, dark, dark);
    dl->AddRectFilledMultiColor(ImVec2(0, 0), ImVec2(e, h), dark, clear, clear, dark);
    dl->AddRectFilledMultiColor(ImVec2(w - e, 0), ImVec2(w, h), clear, dark, dark, clear);
  }

 private:
  uint64_t seen_frame_ = 0;
  double seen_at_ = -10, last_ = 0;
  float amount_ = 0;
};

inline void Start(rex::ui::ImGuiDrawer* drawer) {
  if (!REXCVAR_GET(sunset_match) || !drawer)
    return;
  new Overlay(drawer);  // owned by the drawer
}

}  // namespace fifa08::sunset
