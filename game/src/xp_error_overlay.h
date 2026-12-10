#pragma once

// Silly goal pop-up (--goal_xp_error=true): after every goal a Windows XP
// style error box appears: "Goalkeeper.exe has stopped working". It shakes
// in, stays a few seconds and closes by itself.

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>

#include <imgui.h>

#include <rex/cvar.h>
#include <rex/ui/imgui_dialog.h>
#include <rex/ui/imgui_drawer.h>

REXCVAR_DEFINE_BOOL(goal_xp_error, false, "Game", "Silly XP error box after every goal: Goalkeeper.exe has stopped working");

namespace fifa08::xperror {

inline std::atomic<int>& Goals() {
  static std::atomic<int> n{0};
  return n;
}

/// Called when a goal is scored (any thread).
inline void Show() {
  if (REXCVAR_GET(goal_xp_error))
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

    ImFont* font = ImGui::GetFont();
    ImDrawList* dl = ImGui::GetForegroundDrawList();
    const float u = h / 720.0f;  // 1 at 720p
    const float bw = 420 * u, bh = 150 * u, tb = 26 * u;
    float shake = t < 0.4f ? std::sin(t * 60.0f) * 8 * u * (0.4f - t) / 0.4f : 0.0f;
    float x0 = (w - bw) * 0.5f + shake, y0 = h * 0.58f;
    float fade = std::clamp((kLength - t) / 0.3f, 0.0f, 1.0f);
    auto A = [&](uint32_t c) { return (c & 0x00FFFFFF) | (uint32_t(((c >> 24) & 0xFF) * fade) << 24); };

    // Frame, blue XP title bar, beige body.
    dl->AddRectFilled(ImVec2(x0 + 5 * u, y0 + 5 * u), ImVec2(x0 + bw + 5 * u, y0 + bh + 5 * u), A(IM_COL32(0, 0, 0, 70)), 8 * u);
    dl->AddRectFilled(ImVec2(x0, y0), ImVec2(x0 + bw, y0 + bh), A(IM_COL32(0, 84, 227, 255)), 7 * u, ImDrawFlags_RoundCornersTop);
    dl->AddRectFilledMultiColor(ImVec2(x0 + 3 * u, y0 + 3 * u), ImVec2(x0 + bw - 3 * u, y0 + tb), A(IM_COL32(60, 140, 255, 255)),
                                A(IM_COL32(40, 110, 240, 255)), A(IM_COL32(0, 70, 220, 255)), A(IM_COL32(0, 84, 227, 255)));
    dl->AddRectFilled(ImVec2(x0 + 3 * u, y0 + tb), ImVec2(x0 + bw - 3 * u, y0 + bh - 3 * u), A(IM_COL32(236, 233, 216, 255)));
    float fs = 15 * u;
    dl->AddText(font, fs, ImVec2(x0 + 10 * u, y0 + (tb - fs) * 0.5f + 1 * u), A(IM_COL32(255, 255, 255, 255)), "Goalkeeper.exe");
    // Red close button.
    float cb = 20 * u, cx = x0 + bw - 8 * u - cb, cy = y0 + (tb - cb) * 0.5f + 1 * u;
    dl->AddRectFilled(ImVec2(cx, cy), ImVec2(cx + cb, cy + cb), A(IM_COL32(220, 70, 40, 255)), 3 * u);
    dl->AddRect(ImVec2(cx, cy), ImVec2(cx + cb, cy + cb), A(IM_COL32(255, 255, 255, 255)), 3 * u, 0, 1.2f * u);
    float m = 6 * u;
    dl->AddLine(ImVec2(cx + m, cy + m), ImVec2(cx + cb - m, cy + cb - m), A(IM_COL32(255, 255, 255, 255)), 2 * u);
    dl->AddLine(ImVec2(cx + cb - m, cy + m), ImVec2(cx + m, cy + cb - m), A(IM_COL32(255, 255, 255, 255)), 2 * u);
    // Red error icon with a white X.
    float ir = 18 * u, ix = x0 + 34 * u, iy = y0 + tb + 34 * u;
    dl->AddCircleFilled(ImVec2(ix, iy), ir, A(IM_COL32(210, 30, 30, 255)), 24);
    dl->AddCircle(ImVec2(ix, iy), ir, A(IM_COL32(140, 0, 0, 255)), 24, 1.5f * u);
    float q = ir * 0.45f;
    dl->AddLine(ImVec2(ix - q, iy - q), ImVec2(ix + q, iy + q), A(IM_COL32(255, 255, 255, 255)), 3.5f * u);
    dl->AddLine(ImVec2(ix + q, iy - q), ImVec2(ix - q, iy + q), A(IM_COL32(255, 255, 255, 255)), 3.5f * u);
    // Message; the dots after "checking" count up.
    dl->AddText(font, fs, ImVec2(x0 + 64 * u, y0 + tb + 18 * u), A(IM_COL32(0, 0, 0, 255)), "Goalkeeper.exe has stopped working.");
    static const char* kDots[] = {"Windows is checking for a solution.", "Windows is checking for a solution..",
                                  "Windows is checking for a solution..."};
    dl->AddText(font, fs * 0.9f, ImVec2(x0 + 64 * u, y0 + tb + 42 * u), A(IM_COL32(60, 60, 60, 255)), kDots[int(t * 2.5f) % 3]);
    // OK button.
    float ow = 80 * u, oh = 24 * u, ox = x0 + (bw - ow) * 0.5f, oy = y0 + bh - 14 * u - oh;
    dl->AddRectFilled(ImVec2(ox, oy), ImVec2(ox + ow, oy + oh), A(IM_COL32(250, 250, 245, 255)), 3 * u);
    dl->AddRect(ImVec2(ox, oy), ImVec2(ox + ow, oy + oh), A(IM_COL32(0, 60, 116, 255)), 3 * u, 0, 1.2f * u);
    ImVec2 ok = font->CalcTextSizeA(fs, FLT_MAX, 0, "OK");
    dl->AddText(font, fs, ImVec2(ox + (ow - ok.x) * 0.5f, oy + (oh - ok.y) * 0.5f), A(IM_COL32(0, 0, 0, 255)), "OK");
  }

 private:
  static constexpr float kLength = 4.0f;
  int seen_ = 0;
  double start_ = -100;
};

inline void Start(rex::ui::ImGuiDrawer* drawer) {
  if (!REXCVAR_GET(goal_xp_error) || !drawer)
    return;
  new Overlay(drawer);  // owned by the drawer
}

}  // namespace fifa08::xperror
