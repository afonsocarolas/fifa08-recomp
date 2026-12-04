#pragma once

// Ball trail (--ball_trail=1..4): a glowing comet tail behind the ball, and
// ball glow (--ball_glow=1..8): a neon halo around the ball. Both are drawn
// with the SDK's ImGui overlay on top of the game.
//
// Where the ball is: the ball's draw uses a world matrix kept in guest memory,
// 3 rotation rows scaled by 1.1 (the model's radius 10 -> an 11 cm ball, times
// --ball_size) with w = 0, then the position row (cm, y up) with w = 1. Only
// the ball has that scale (two copies, found at 0xBA757720 / 0xBB1A4C70 in the
// practice arena). A thread looks for it (16-byte steps over the physical
// heap) when there is none, or when it has stood still for 3 seconds (an old
// copy can stay in memory, frozen), and follows the copy that moves. Where the camera
// is: camera_patch.h records the main 3D camera as it is drawn.
//   trail: 1 = fire, 2 = rainbow, 3 = ice, 4 = gold
//   glow:  1 = white, 2 = neon blue, 3 = neon green, 4 = fire, 5 = gold,
//          6 = rainbow, 7 = pulsating (neon blue), 8 = custom (--ball_glow_color)

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <deque>
#include <mutex>
#include <thread>
#include <vector>

#include <imgui.h>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/memory/utils.h>
#include <rex/system/kernel_state.h>
#include <rex/ui/imgui_dialog.h>
#include <rex/ui/imgui_drawer.h>

#include "ball_patch.h"
#include "camera_patch.h"
#include "confetti_overlay.h"

REXCVAR_DEFINE_INT32(ball_trail, 0, "Game", "Ball trail: 0 off, 1 fire, 2 rainbow, 3 ice, 4 gold");
REXCVAR_DEFINE_INT32(ball_glow, 0, "Game",
                     "Ball glow: 0 off, 1 white, 2 neon blue, 3 neon green, 4 fire, 5 gold, 6 rainbow, 7 pulsating, 8 custom");
REXCVAR_DEFINE_INT32(ball_glow_color, 0xFF30C8, "Game", "Ball glow custom colour (0xRRGGBB), for --ball_glow=8");
REXCVAR_DEFINE_INT32(ball_glow_strength, 100, "Game", "Ball glow strength in percent (0-200)");

namespace fifa08::trail {

using fifa08::camera::F;
using fifa08::camera::V;

inline std::atomic<uint32_t>& BallMatrix() {
  static std::atomic<uint32_t> a{0};
  return a;
}

/// The ball's matrix scale: 1.1 times the ball size setting.
inline float Scale() {
  int p = REXCVAR_GET(ball_size);
  return 1.1f * (p > 0 && p != 100 ? std::clamp(p, 25, 500) / 100.0f : 1.0f);
}

inline bool LooksLikeBall(const uint8_t* m, float scale) {
  for (int r = 0; r < 3; r++) {
    float x = F(m + r * 16), y = F(m + r * 16 + 4), z = F(m + r * 16 + 8), w = F(m + r * 16 + 12);
    float n = std::sqrt(x * x + y * y + z * z);
    if (!(std::fabs(n - scale) < scale * 0.02f) || w != 0.0f)
      return false;
  }
  float x = F(m + 48), y = F(m + 52), z = F(m + 56), w = F(m + 60);
  return w == 1.0f && std::fabs(x) < 8000 && y > -50 && y < 3000 && std::fabs(z) < 6000;
}

/// Every matrix in guest memory that looks like the ball. Old copies (the
/// practice arena's ball after going into a match) can stay in memory, frozen.
inline std::vector<uint32_t> FindBalls() {
  std::vector<uint32_t> found;
  if (!REX_KERNEL_STATE())
    return found;
  auto* memory = REX_KERNEL_MEMORY();
  if (!memory)
    return found;
  float scale = Scale();
  for (uint64_t addr = 0xA0000000; addr < 0xC0000000;) {
    auto* heap = memory->LookupHeap(uint32_t(addr));
    rex::memory::HeapAllocationInfo info = {};
    if (!heap || !heap->QueryRegionInfo(uint32_t(addr), &info) || !info.region_size) {
      addr += 0x10000;
      continue;
    }
    uint64_t end = uint64_t(info.base_address) + info.region_size;
    if (info.state & rex::memory::kMemoryAllocationCommit) {
      const uint8_t* p = memory->TranslateVirtual<const uint8_t*>(uint32_t(addr));
      for (uint64_t o = 0; o + 64 <= end - addr; o += 16) {
        if (p[o + 12] != 0 || p[o + 60] != 0x3F || p[o + 61] != 0x80)  // w 0 ... w 1.0
          continue;
        if (LooksLikeBall(p + o, scale) && found.size() < 64)
          found.push_back(uint32_t(addr + o));
      }
    }
    addr = std::max<uint64_t>(end, addr + 0x1000);
  }
  return found;
}

/// The ball's position in a matrix found by FindBalls.
inline V BallPos(uint32_t at) {
  const uint8_t* m = REX_KERNEL_MEMORY()->TranslateVirtual<const uint8_t*>(at);
  return V{F(m + 48), F(m + 52), F(m + 56)};
}

struct Point {
  V pos;
  double t;
};

class Overlay final : public rex::ui::ImGuiDialog {
 public:
  explicit Overlay(rex::ui::ImGuiDrawer* drawer) : ImGuiDialog(drawer) {}

 protected:
  void OnDraw(ImGuiIO& io) override {
    int style = REXCVAR_GET(ball_trail), glow = REXCVAR_GET(ball_glow);
    uint32_t at = BallMatrix().load();
    const float w = io.DisplaySize.x, h = io.DisplaySize.y;
    if ((style <= 0 && glow <= 0) || !at || w <= 0 || h <= 0)
      return;
    if (!REX_KERNEL_STATE())
      return;
    auto* memory = REX_KERNEL_MEMORY();
    if (!memory)
      return;
    const uint8_t* m = memory->TranslateVirtual<const uint8_t*>(at);
    if (!LooksLikeBall(m, Scale())) {
      BallMatrix() = 0;  // gone (new match): the finder looks again
      points_.clear();
      return;
    }
    double now = std::chrono::duration<double>(std::chrono::steady_clock::now().time_since_epoch()).count();
    V ball{F(m + 48), F(m + 52), F(m + 56)};
    // A jump (kick-off, replay cut) starts a new trail.
    if (!points_.empty()) {
      V last = points_.back().pos;
      float dx = ball.x - last.x, dy = ball.y - last.y, dz = ball.z - last.z;
      if (dx * dx + dy * dy + dz * dz > 400.0f * 400.0f)
        points_.clear();
    }
    points_.push_back({ball, now});
    while (!points_.empty() && now - points_.front().t > 0.45)
      points_.pop_front();

    fifa08::camera::Snapshot cam;
    {
      std::lock_guard lock(fifa08::camera::SnapshotMutex());
      cam = fifa08::camera::LastCamera();
    }
    if (cam.tx <= 0)
      return;
    // The game's picture keeps its shape in the window (black bars when the
    // window is a different shape): draw inside that picture.
    float aspect = cam.tx / cam.ty, gw = w, gh = h, gx = 0, gy = 0;
    if (w / h > aspect) {
      gw = h * aspect;
      gx = (w - gw) * 0.5f;
    } else {
      gh = w / aspect;
      gy = (h - gh) * 0.5f;
    }
    // A world point on screen; false when it is behind the camera.
    auto project = [&](const V& p, ImVec2& out, float& depth) {
      float dx = p.x - cam.pos.x, dy = p.y - cam.pos.y, dz = p.z - cam.pos.z;
      float vx = dx * cam.right.x + dy * cam.right.y + dz * cam.right.z;
      float vy = dx * cam.up.x + dy * cam.up.y + dz * cam.up.z;
      float vz = dx * cam.fwd.x + dy * cam.fwd.y + dz * cam.fwd.z;
      if (vz < 10.0f)
        return false;
      // The camera's first row points to the screen's left.
      float sx = -vx / (vz * cam.tx), sy = vy / (vz * cam.ty);
      out = ImVec2(gx + (0.5f + 0.5f * sx) * gw, gy + (0.5f - 0.5f * sy) * gh);
      depth = vz;
      return true;
    };
    ImDrawList* dl = ImGui::GetForegroundDrawList();
    if (style > 0)
      DrawTrail(dl, style, now, gh, project);
    if (glow > 0) {
      ImVec2 c;
      float vz;
      if (project(ball, c, vz)) {
        // The ball's radius on screen: 10 model units times the matrix scale, in cm.
        float r = std::max(2.0f, 10.0f * Scale() / (vz * cam.ty) * 0.5f * gh);
        DrawGlow(dl, glow, now, c, r);
      }
    }
  }

 private:
  static ImU32 Colour(int style, float k, double now) {
    switch (style) {
      case 2: {  // rainbow: hue along the trail
        float hue = std::fmod(float(now) * 0.5f + k, 1.0f);
        float r, g, b;
        ImGui::ColorConvertHSVtoRGB(hue, 0.9f, 1.0f, r, g, b);
        return IM_COL32(int(r * 255), int(g * 255), int(b * 255), 255);
      }
      case 3:  // ice
        return IM_COL32(int(150 + 100 * k), int(210 + 45 * k), 255, 255);
      case 4:  // gold
        return IM_COL32(255, int(170 + 60 * k), int(40 + 60 * k), 255);
      default:  // fire: red tail to a yellow-white head
        return IM_COL32(255, int(60 + 190 * k), int(20 + 160 * k * k), 255);
    }
  }

  template <typename Project>
  void DrawTrail(ImDrawList* dl, int style, double now, float gh, Project& project) {
    // Screen positions of the trail, oldest first.
    std::vector<ImVec2> pts;
    for (const Point& p : points_) {
      ImVec2 s;
      float vz;
      if (project(p.pos, s, vz))
        pts.push_back(s);
    }
    if (pts.size() < 2)
      return;
    // Hardly moving: no trail.
    float travelled = 0;
    for (size_t i = 1; i < pts.size(); i++)
      travelled += std::hypot(pts[i].x - pts[i - 1].x, pts[i].y - pts[i - 1].y);
    if (travelled < gh * 0.02f)
      return;
    const float width = std::max(3.0f, gh * 0.012f);
    for (size_t i = 1; i < pts.size(); i++) {
      float k = float(i) / float(pts.size() - 1);  // 0 = oldest, 1 = at the ball
      ImU32 c = Colour(style, k, now);
      dl->AddLine(pts[i - 1], pts[i], c & 0x00FFFFFF | (uint32_t(40 * k) << 24), width * (0.6f + 1.6f * k));  // glow
      dl->AddLine(pts[i - 1], pts[i], c & 0x00FFFFFF | (uint32_t(220 * k) << 24), width * (0.3f + 0.7f * k));
    }
  }

  static ImU32 GlowColour(int glow, double now) {
    switch (glow) {
      case 1:
        return IM_COL32(255, 255, 255, 255);
      case 2:
      case 7:  // pulsating neon blue
        return IM_COL32(40, 170, 255, 255);
      case 3:
        return IM_COL32(60, 255, 100, 255);
      case 4: {  // fire: flickers between orange and yellow
        float f = 0.5f + 0.5f * std::sin(float(now) * 17.0f) * std::sin(float(now) * 5.3f);
        return IM_COL32(255, int(90 + 90 * f), 20, 255);
      }
      case 5:
        return IM_COL32(255, 200, 50, 255);
      case 6: {
        float r, g, b;
        ImGui::ColorConvertHSVtoRGB(std::fmod(float(now) * 0.4f, 1.0f), 0.9f, 1.0f, r, g, b);
        return IM_COL32(int(r * 255), int(g * 255), int(b * 255), 255);
      }
      default: {  // custom 0xRRGGBB
        uint32_t v = uint32_t(REXCVAR_GET(ball_glow_color));
        return IM_COL32((v >> 16) & 255, (v >> 8) & 255, v & 255, 255);
      }
    }
  }

  // A neon light: a bright rim on the ball, a soft tint over it and a halo
  // that fades out to three times the ball's size.
  static void DrawGlow(ImDrawList* dl, int glow, double now, ImVec2 c, float r) {
    float s = std::clamp(REXCVAR_GET(ball_glow_strength), 0, 200) / 100.0f;
    if (glow == 7)
      s *= 0.55f + 0.45f * std::sin(float(now) * 7.5f);
    if (s <= 0.0f)
      return;
    ImU32 rgb = GlowColour(glow, now) & 0x00FFFFFF;
    auto a = [&](float v) { return rgb | (uint32_t(std::clamp(v * s, 0.0f, 255.0f)) << 24); };
    const int rings = 16;
    const float spread = 2.0f * r, step = spread / rings;
    for (int i = 0; i < rings; i++) {
      float k = (i + 0.5f) / rings;  // 0 at the ball's edge, 1 far out
      dl->AddCircle(c, r + k * spread, a(70.0f * (1 - k) * (1 - k)), 48, step + 1.0f);
    }
    dl->AddCircleFilled(c, r, a(45.0f), 32);
    dl->AddCircle(c, r, a(200.0f), 48, std::max(1.5f, r * 0.18f));
  }

  std::deque<Point> points_;
};

inline void Start(rex::ui::ImGuiDrawer* drawer) {
  fifa08::confetti::Start(drawer);  // the other overlay on the game
  if ((REXCVAR_GET(ball_trail) <= 0 && REXCVAR_GET(ball_glow) <= 0) || !drawer)
    return;
  new Overlay(drawer);  // owned by the drawer
  std::thread([] {
    // Look for the ball when there is none or it has stood still for a while
    // (it may be a frozen old copy), and follow the copy that moves.
    std::vector<std::pair<uint32_t, V>> seen;  // the last look's balls
    V last{};
    auto still = std::chrono::steady_clock::now();
    for (;;) {
      std::this_thread::sleep_for(std::chrono::seconds(1));  // first: the guest is set up after the dialogs
      auto now = std::chrono::steady_clock::now();
      uint32_t current = BallMatrix().load();
      if (current) {
        V p = BallPos(current);
        if (p.x != last.x || p.y != last.y || p.z != last.z) {
          last = p;
          still = now;
        }
        if (now - still < std::chrono::seconds(3))
          continue;
      }
      std::vector<std::pair<uint32_t, V>> balls;
      for (uint32_t a : FindBalls())
        balls.push_back({a, BallPos(a)});
      uint32_t pick = 0;
      for (auto& [a, p] : balls)
        for (auto& [b, q] : seen)
          if (a == b && (p.x != q.x || p.y != q.y || p.z != q.z) && !pick)
            pick = a;  // moved since the last look
      if (!pick && !current && !balls.empty())
        pick = balls.front().first;
      seen = std::move(balls);
      if (pick && pick != current) {
        BallMatrix() = pick;
        last = BallPos(pick);
        still = now;
        REXLOG_INFO("trail: ball matrix at {:08X}", pick);
      }
    }
  }).detach();
}

}  // namespace fifa08::trail
