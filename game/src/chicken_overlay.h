#pragma once

// The BAWK! on the screen (see chicken.h): wobbly letters that bounce one by
// one while a few feathers float down, then fade away.

#include <algorithm>
#include <cmath>

#include <imgui.h>

#include <rex/ui/imgui_dialog.h>
#include <rex/ui/imgui_drawer.h>

#include "chicken.h"

namespace fifa08::chicken {

class Overlay final : public rex::ui::ImGuiDialog {
 public:
  explicit Overlay(rex::ui::ImGuiDrawer* drawer) : ImGuiDialog(drawer) {}

 protected:
  void OnDraw(ImGuiIO& io) override {
    const float w = io.DisplaySize.x, h = io.DisplaySize.y;
    if (w <= 0 || h <= 0)
      return;
    double now = Now();
    int saves = Saves().load();
    if (saves != seen_) {
      seen_ = saves;
      start_ = now;
    }
    float t = float(now - start_);
    if (t < 0 || t > kLength)
      return;
    float fade = std::clamp((kLength - t) / 0.4f, 0.0f, 1.0f);
    uint32_t a = uint32_t(255 * fade);
    ImFont* font = ImGui::GetFont();
    ImDrawList* dl = ImGui::GetForegroundDrawList();
    const float cx = w * 0.5f, cy = h * 0.3f;

    // Feathers: soft white ovals that rock side to side as they fall.
    for (int i = 0; i < 7; i++) {
      float fx = cx + (i - 3) * h * 0.07f + std::sin(t * 4.0f + i) * h * 0.02f;
      float fy = cy - h * 0.08f + t * h * (0.12f + 0.02f * (i % 3));
      float tilt = std::sin(t * 4.0f + i) * 0.6f, len = h * 0.022f, wid = h * 0.008f;
      ImVec2 d(std::sin(tilt) * len, std::cos(tilt) * len), n(std::cos(tilt) * wid, -std::sin(tilt) * wid);
      ImVec2 p0(fx - d.x, fy - d.y), p1(fx + n.x, fy + n.y), p2(fx + d.x, fy + d.y), p3(fx - n.x, fy - n.y);
      dl->AddQuadFilled(p0, p1, p2, p3, IM_COL32(255, 255, 250, uint32_t(220 * fade)));
      dl->AddLine(p0, p2, IM_COL32(200, 190, 170, a), 1.0f);
    }

    // The letters, each bouncing a little after the one before.
    const char* letters = "BAWK!";
    float size = h * 0.1f;
    float total = font->CalcTextSizeA(size, FLT_MAX, 0, letters).x;
    float x = cx - total * 0.5f;
    for (int i = 0; letters[i]; i++) {
      char one[2] = {letters[i], 0};
      float lt = std::max(0.0f, t - i * 0.06f);
      float pop = std::min(lt / 0.12f, 1.0f);
      float y = cy - size * 0.5f - std::fabs(std::sin(lt * 9.0f)) * size * 0.18f * std::exp(-lt * 2.0f);
      float s = size * (0.4f + 0.6f * pop);
      float cw = font->CalcTextSizeA(size, FLT_MAX, 0, one).x;
      float lx = x + (cw - font->CalcTextSizeA(s, FLT_MAX, 0, one).x) * 0.5f;
      if (pop > 0) {
        float o = std::max(2.0f, s * 0.05f);
        for (int k = 0; k < 8; k++) {
          float ang = k * 0.785f;
          dl->AddText(font, s, ImVec2(lx + std::cos(ang) * o, y + std::sin(ang) * o), IM_COL32(200, 70, 0, a), one);
        }
        dl->AddText(font, s, ImVec2(lx, y), IM_COL32(255, 235, 60, a), one);
      }
      x += cw;
    }
  }

 private:
  static constexpr float kLength = 1.8f;
  int seen_ = 0;
  double start_ = -100;
};

inline void Start(rex::ui::ImGuiDrawer* drawer) {
  if (REXCVAR_GET(save_chicken) <= 0 || !drawer)
    return;
  new Overlay(drawer);  // owned by the drawer
}

}  // namespace fifa08::chicken
