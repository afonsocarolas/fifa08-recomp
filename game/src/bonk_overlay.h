#pragma once

// The BONK! on the screen (see bonk.h): comic letters that pop in with a
// few little stars circling, then fade away.

#include <algorithm>
#include <cmath>

#include <imgui.h>

#include <rex/ui/imgui_dialog.h>
#include <rex/ui/imgui_drawer.h>

#include "bonk.h"

namespace fifa08::bonk {

class Overlay final : public rex::ui::ImGuiDialog {
 public:
  explicit Overlay(rex::ui::ImGuiDrawer* drawer) : ImGuiDialog(drawer) {}

 protected:
  void OnDraw(ImGuiIO& io) override {
    const float w = io.DisplaySize.x, h = io.DisplaySize.y;
    if (w <= 0 || h <= 0)
      return;
    double now = Now();
    int hits = Hits().load();
    if (hits != seen_) {
      seen_ = hits;
      start_ = now;
    }
    float t = float(now - start_);
    if (t < 0 || t > kLength)
      return;
    float in = std::min(t / 0.15f, 1.0f);
    float pop = 0.5f + 0.5f * in + 0.25f * std::sin(in * 3.1416f);
    float fade = std::clamp((kLength - t) / 0.4f, 0.0f, 1.0f);
    uint32_t a = uint32_t(255 * fade);
    ImFont* font = ImGui::GetFont();
    ImDrawList* dl = ImGui::GetForegroundDrawList();
    float size = h * 0.11f * pop;
    const char* text = "BONK!";
    ImVec2 ts = font->CalcTextSizeA(size, FLT_MAX, 0, text);
    float cx = w * 0.5f, cy = h * 0.22f;
    float x = cx - ts.x * 0.5f, y = cy - ts.y * 0.5f;
    // Yellow comic burst behind the letters.
    const int n = 14;
    ImVec2 pts[n * 2];
    for (int i = 0; i < n * 2; i++) {
      float ang = i * 3.1416f / n + 0.2f;
      float r = (i % 2 ? 0.55f : 0.8f) * ts.x * 0.75f;
      pts[i] = ImVec2(cx + std::cos(ang) * r, cy + std::sin(ang) * r * 0.55f);
    }
    for (int i = 0; i < n * 2; i++)  // a fan from the middle (the burst is not convex)
      dl->AddTriangleFilled(ImVec2(cx, cy), pts[i], pts[(i + 1) % (n * 2)], IM_COL32(255, 220, 40, uint32_t(230 * fade)));
    for (int i = 0; i < n * 2; i++)
      dl->AddLine(pts[i], pts[(i + 1) % (n * 2)], IM_COL32(40, 20, 0, a), std::max(1.5f, h * 0.003f));
    float o = std::max(2.0f, size * 0.05f);
    for (int i = 0; i < 8; i++) {
      float ang = i * 0.785f;
      dl->AddText(font, size, ImVec2(x + std::cos(ang) * o, y + std::sin(ang) * o), IM_COL32(40, 20, 0, a), text);
    }
    dl->AddText(font, size, ImVec2(x, y), IM_COL32(230, 40, 30, a), text);
    // Little stars going round, like a cartoon bump on the head.
    for (int i = 0; i < 4; i++) {
      float ang = t * 5.0f + i * 1.5708f;
      ImVec2 c(cx + std::cos(ang) * ts.x * 0.7f, cy - ts.y * 0.75f + std::sin(ang) * ts.y * 0.15f);
      Star(dl, c, h * 0.018f, IM_COL32(255, 240, 120, a), IM_COL32(120, 80, 0, a));
    }
  }

 private:
  static void Star(ImDrawList* dl, ImVec2 c, float r, ImU32 fill, ImU32 line) {
    ImVec2 p[10];
    for (int i = 0; i < 10; i++) {
      float ang = -1.5708f + i * 0.62832f;
      float rr = i % 2 ? r * 0.45f : r;
      p[i] = ImVec2(c.x + std::cos(ang) * rr, c.y + std::sin(ang) * rr);
    }
    for (int i = 0; i < 10; i += 2)  // five points as triangles to the middle
      dl->AddTriangleFilled(c, p[(i + 9) % 10], p[i], fill), dl->AddTriangleFilled(c, p[i], p[i + 1], fill);
    dl->AddPolyline(p, 10, line, ImDrawFlags_Closed, 1.2f);
  }

  static constexpr float kLength = 1.6f;
  int seen_ = 0;
  double start_ = -100;
};

inline void Start(rex::ui::ImGuiDrawer* drawer) {
  if (REXCVAR_GET(post_bonk) <= 0 || !drawer)
    return;
  new Overlay(drawer);  // owned by the drawer
}

}  // namespace fifa08::bonk
