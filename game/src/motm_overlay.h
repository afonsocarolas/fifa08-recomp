#pragma once

// Man of the Match (--man_of_match=true): at full time a gold trophy card
// slides in for a few seconds. Full time is the second Gameplay::EndHalf of a
// match (match_patch.h); extra time ends on the fourth. The count starts again
// when the match view was gone for a while (back in the menus).

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <mutex>

#include <imgui.h>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/ui/imgui_dialog.h>
#include <rex/ui/imgui_drawer.h>

#include "camera_patch.h"

REXCVAR_DEFINE_BOOL(man_of_match, false, "Game", "Man of the Match trophy card at full time");

namespace fifa08::motm {

inline double Now() {
  using namespace std::chrono;
  return duration<double>(steady_clock::now().time_since_epoch()).count();
}

struct State {
  std::mutex m;
  int halves = 0;
  double last_half = -100, last_match = 0, show_at = -100;
};
inline State& S() {
  static State s;
  return s;
}

/// A half ended (any thread).
inline void EndHalf() {
  if (!REXCVAR_GET(man_of_match))
    return;
  std::lock_guard lock(S().m);
  double now = Now();
  if (now - S().last_half < 30.0)
    return;  // the message can come more than once
  S().last_half = now;
  S().halves++;
  if (S().halves % 2 == 0) {
    S().show_at = now + 1.5;  // just after the whistle
    REXLOG_INFO("man of the match: full time");
  }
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
    double show_at;
    {
      std::lock_guard lock(S().m);
      if (now - seen_at_ < 0.3) {
        if (S().last_match > 0 && now - S().last_match > 20.0)
          S().halves = 0;  // a new match
        S().last_match = now;
      }
      show_at = S().show_at;
    }
    const double length = 6.0;
    float t = float(now - show_at);
    if (t < 0 || t > length)
      return;

    // Slides down with a little bounce, and fades out at the end.
    float in = std::min(t / 0.5f, 1.0f);
    float drop = 1.0f - (1.0f - in) * (1.0f - in) * (1.0f + 2.5f * in);
    float alpha = std::clamp(float(length - t) / 0.6f, 0.0f, 1.0f);
    auto A = [&](int r, int g, int b, float a = 1.0f) { return IM_COL32(r, g, b, int(255 * a * alpha)); };

    ImFont* font = ImGui::GetFont();
    ImDrawList* dl = ImGui::GetForegroundDrawList();
    const float u = h / 720.0f;
    const float cw = 380 * u, ch = 250 * u;
    const float x0 = (w - cw) * 0.5f, y0 = h * 0.2f - (1.0f - drop) * h * 0.4f;
    const float cx = x0 + cw * 0.5f;

    // Card: dark navy with a gold border and a soft shine.
    dl->AddRectFilled(ImVec2(x0 + 6 * u, y0 + 8 * u), ImVec2(x0 + cw + 6 * u, y0 + ch + 8 * u), A(0, 0, 0, 0.4f), 16 * u);
    dl->AddRectFilledMultiColor(ImVec2(x0, y0), ImVec2(x0 + cw, y0 + ch), A(25, 35, 90), A(25, 35, 90), A(8, 12, 40),
                                A(8, 12, 40));
    dl->AddRect(ImVec2(x0, y0), ImVec2(x0 + cw, y0 + ch), A(255, 200, 60), 16 * u, 0, 4 * u);
    dl->AddRect(ImVec2(x0 + 7 * u, y0 + 7 * u), ImVec2(x0 + cw - 7 * u, y0 + ch - 7 * u), A(255, 200, 60, 0.4f), 12 * u, 0,
                1.5f * u);

    // Rays behind the trophy.
    const float ty = y0 + 92 * u;
    for (int i = 0; i < 12; i++) {
      float a = float(now) * 0.4f + i * 0.5236f, r = 80 * u;
      ImVec2 p1(cx + std::cos(a - 0.1f) * r, ty + std::sin(a - 0.1f) * r * 0.8f);
      ImVec2 p2(cx + std::cos(a + 0.1f) * r, ty + std::sin(a + 0.1f) * r * 0.8f);
      dl->AddTriangleFilled(ImVec2(cx, ty), p1, p2, A(255, 220, 120, 0.12f));
    }

    // The trophy: cup, two handles, stem and base.
    const ImU32 gold = A(255, 196, 40), light = A(255, 235, 150), dark = A(190, 130, 20);
    float cupTop = ty - 48 * u, cupW = 40 * u;
    dl->AddRectFilled(ImVec2(cx - cupW, cupTop), ImVec2(cx + cupW, cupTop + 30 * u), gold, 4 * u);
    dl->PathArcTo(ImVec2(cx, cupTop + 30 * u), cupW, 0.0f, 3.1416f, 24);
    dl->PathFillConvex(gold);
    dl->AddCircle(ImVec2(cx - cupW, cupTop + 22 * u), 15 * u, gold, 20, 6 * u);
    dl->AddCircle(ImVec2(cx + cupW, cupTop + 22 * u), 15 * u, gold, 20, 6 * u);
    dl->AddRectFilled(ImVec2(cx - cupW + 8 * u, cupTop + 5 * u), ImVec2(cx - cupW + 16 * u, cupTop + 40 * u), light, 3 * u);
    dl->AddRectFilled(ImVec2(cx - 6 * u, cupTop + 66 * u), ImVec2(cx + 6 * u, cupTop + 86 * u), dark);
    dl->AddRectFilled(ImVec2(cx - 28 * u, cupTop + 86 * u), ImVec2(cx + 28 * u, cupTop + 98 * u), gold, 3 * u);
    dl->AddRectFilled(ImVec2(cx - 36 * u, cupTop + 98 * u), ImVec2(cx + 36 * u, cupTop + 110 * u), dark, 3 * u);
    // A star on the cup that twinkles.
    float tw = 6 * u + 3 * u * std::sin(float(now) * 6.0f);
    ImVec2 sc(cx + 12 * u, cupTop + 22 * u);
    dl->AddQuadFilled(ImVec2(sc.x, sc.y - tw * 2), ImVec2(sc.x + tw * 0.4f, sc.y), ImVec2(sc.x, sc.y + tw * 2),
                      ImVec2(sc.x - tw * 0.4f, sc.y), A(255, 255, 255));
    dl->AddQuadFilled(ImVec2(sc.x - tw * 2, sc.y), ImVec2(sc.x, sc.y - tw * 0.4f), ImVec2(sc.x + tw * 2, sc.y),
                      ImVec2(sc.x, sc.y + tw * 0.4f), A(255, 255, 255));

    // The words.
    auto centred = [&](const char* text, float size, float y, ImU32 col) {
      ImVec2 ts = font->CalcTextSizeA(size, FLT_MAX, 0, text);
      float x = cx - ts.x * 0.5f;
      for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
          if (dx || dy)
            dl->AddText(font, size, ImVec2(x + dx * 1.5f * u, y + dy * 1.5f * u), A(0, 0, 0, 0.8f), text);
      dl->AddText(font, size, ImVec2(x, y), col, text);
    };
    float shimmer = 0.5f + 0.5f * std::sin(float(now) * 4.0f);
    centred("MAN OF THE MATCH", 34 * u, y0 + 168 * u, A(255, int(200 + 40 * shimmer), int(60 + 120 * shimmer)));
    centred("YOU!", 30 * u, y0 + 206 * u, A(255, 255, 255));
  }

 private:
  uint64_t seen_frame_ = 0;
  double seen_at_ = -10;
};

inline void Start(rex::ui::ImGuiDrawer* drawer) {
  if (!REXCVAR_GET(man_of_match) || !drawer)
    return;
  new Overlay(drawer);  // owned by the drawer
}

}  // namespace fifa08::motm
