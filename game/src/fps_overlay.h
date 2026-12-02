#pragma once

// FPS counter (--fps_counter=true): a small box in a corner with the game's
// frames per second (its own swaps: sub_82263AD8 calls VdSwap once per frame),
// frame time, graphics API and window size, drawn with the SDK's ImGui
// overlay. F9 shows or hides it while playing.
//   --fps_counter_corner=0..3   top left, top right, bottom left, bottom right

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cstdio>
#include <string>

#include <imgui.h>

#include <rex/cvar.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>
#include <rex/ui/imgui_dialog.h>
#include <rex/ui/imgui_drawer.h>

REXCVAR_DEFINE_BOOL(fps_counter, false, "Display", "Show an FPS counter (F9 shows or hides it)");
REXCVAR_DEFINE_INT32(fps_counter_corner, 0, "Display", "FPS counter corner: 0 top left, 1 top right, 2 bottom left, 3 bottom right");

namespace fifa08::fps {

inline std::atomic<uint32_t>& Swaps() {
  static std::atomic<uint32_t> n{0};
  return n;
}

class Overlay final : public rex::ui::ImGuiDialog {
 public:
  Overlay(rex::ui::ImGuiDrawer* drawer, std::string api) : ImGuiDialog(drawer), api_(std::move(api)) {}

 protected:
  void OnDraw(ImGuiIO& io) override {
    if (ImGui::IsKeyPressed(ImGuiKey_F9, false))
      shown_ = !shown_;
    const float w = io.DisplaySize.x, h = io.DisplaySize.y;
    if (!shown_ || w <= 0 || h <= 0)
      return;
    // The game's frames (its swaps), measured over half a second so the
    // number is readable.
    auto now = std::chrono::steady_clock::now();
    float elapsed = std::chrono::duration<float>(now - since_).count();
    if (elapsed >= 0.5f) {
      uint32_t swaps = Swaps().load();
      fps_ = (swaps - last_swaps_) / elapsed;
      last_swaps_ = swaps;
      since_ = now;
    }
    char text[256];
    std::snprintf(text, sizeof text,
                  "FPS: %.1f\nFrame: %.1f ms\nAPI: %s\nWindow: %d x %d\nF9 to hide",
                  fps_, fps_ > 0 ? 1000.0f / fps_ : 0.0f, api_.c_str(), int(w), int(h));

    ImDrawList* dl = ImGui::GetForegroundDrawList();
    const float font = std::max(14.0f, h * 0.022f);
    const float scale = font / ImGui::GetFontSize();
    ImVec2 ts = ImGui::CalcTextSize(text);
    ts.x *= scale;
    ts.y *= scale;
    const float pad = font * 0.6f, margin = h * 0.02f;
    int corner = REXCVAR_GET(fps_counter_corner);
    float x = (corner % 2 == 1) ? w - margin - ts.x - 2 * pad : margin;
    float y = (corner >= 2) ? h - margin - ts.y - 2 * pad : margin;
    dl->AddRectFilled(ImVec2(x, y), ImVec2(x + ts.x + 2 * pad, y + ts.y + 2 * pad), IM_COL32(0, 0, 0, 160),
                      font * 0.4f);
    // Green when smooth, yellow when a bit slow, red when slow.
    ImU32 colour = fps_ >= 55 ? IM_COL32(120, 255, 120, 255)
                   : fps_ >= 30 ? IM_COL32(255, 220, 80, 255)
                                : IM_COL32(255, 90, 80, 255);
    dl->AddText(nullptr, font, ImVec2(x + pad, y + pad), colour, text);
  }

 private:
  std::string api_;
  bool shown_ = true;
  uint32_t last_swaps_ = 0;
  std::chrono::steady_clock::time_point since_ = std::chrono::steady_clock::now();
  float fps_ = 0;
};

inline void Start(rex::ui::ImGuiDrawer* drawer, const std::string& backend) {
  if (!REXCVAR_GET(fps_counter) || !drawer)
    return;
#ifdef __ANDROID__
  std::string api = "Vulkan";
#else
  std::string api = backend == "vulkan" ? "Vulkan" : "Direct3D 12";
#endif
  new Overlay(drawer, api);  // owned by the drawer
}

}  // namespace fifa08::fps

// The game's present: counts its frames for the FPS counter.
extern "C" REX_FUNC(__imp__sub_82263AD8);
extern "C" REX_FUNC(sub_82263AD8) {
  fifa08::fps::Swaps()++;
  __imp__sub_82263AD8(ctx, base);
}
