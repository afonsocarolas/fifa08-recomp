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
#include "sunset_overlay.h"
#include "bonk_overlay.h"
#include "chicken_overlay.h"
#include "motm_overlay.h"

REXCVAR_DEFINE_INT32(ball_trail, 0, "Game", "Ball trail: 0 off, 1 fire, 2 rainbow, 3 ice, 4 gold");
REXCVAR_DEFINE_INT32(ball_glow, 0, "Game",
                     "Ball glow: 0 off, 1 white, 2 neon blue, 3 neon green, 4 fire, 5 gold, 6 rainbow, 7 pulsating, 8 custom");
REXCVAR_DEFINE_INT32(ball_glow_color, 0xFF30C8, "Game", "Ball glow custom colour (0xRRGGBB), for --ball_glow=8");
REXCVAR_DEFINE_INT32(ball_glow_strength, 100, "Game", "Ball glow strength in percent (0-200)");
REXCVAR_DEFINE_BOOL(ball_sparkles, false, "Game", "Ball sparkles: little stars fly off the ball after a really hard shot");
REXCVAR_DEFINE_BOOL(power_shot, false, "Game", "Power shot look: the ball catches fire after a really hard shot, with POWER SHOT! on the screen");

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
    bool sparkles = REXCVAR_GET(ball_sparkles), power = REXCVAR_GET(power_shot);
    uint32_t at = BallMatrix().load();
    const float w = io.DisplaySize.x, h = io.DisplaySize.y;
    if ((style <= 0 && glow <= 0 && !sparkles && !power) || !at || w <= 0 || h <= 0)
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
      sparks_.clear();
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
    last_ty_ = cam.ty;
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
    if (power)
      DrawPowerShot(dl, now, ball, w, h, gh, project);
    if (sparkles)
      DrawSparkles(dl, now, ball, gh, project);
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

  // ---- Sparkles: after a really hard shot, little stars fly off the ball ----

  struct Spark {
    ImVec2 pos, vel;
    double born;
    float size, life, spin;
    ImU32 rgb;
  };

  /// A really hard shot right now: the ball's speed over the last tenth of a
  /// second is about 90 km/h or more (passes are slower; a jump is no shot).
  bool HardShot(double now, const V& ball) const {
    for (auto it = points_.rbegin(); it != points_.rend(); ++it)
      if (now - it->t >= 0.1) {
        float dx = ball.x - it->pos.x, dy = ball.y - it->pos.y, dz = ball.z - it->pos.z;
        float speed = std::sqrt(dx * dx + dy * dy + dz * dz) / float(now - it->t);
        return speed > 2500.0f && speed < 8000.0f;
      }
    return false;
  }

  // ---- Power shot: the ball on fire and POWER SHOT! for a moment ----

  template <typename Project>
  void DrawPowerShot(ImDrawList* dl, double now, const V& ball, float w, float h, float gh, Project& project) {
    if (HardShot(now, ball)) {
      if (now > power_until_ + 0.5)
        power_start_ = now;  // a new shot: the words pop in again
      power_until_ = now + 1.2;
    }
    if (now > power_until_)
      return;
    float left = float(power_until_ - now), fade = std::clamp(left / 0.4f, 0.0f, 1.0f);
    // Flames along the ball's last quarter second, red at the tail, yellow at the ball.
    std::vector<ImVec2> pts;
    float vz = 1;
    for (const Point& p : points_)
      if (now - p.t < 0.25) {
        ImVec2 sp;
        if (project(p.pos, sp, vz))
          pts.push_back(sp);
      }
    ImVec2 c;
    if (!project(ball, c, vz))
      return;
    float r = std::max(3.0f, 10.0f * Scale() / (vz * LastTy()) * 0.5f * gh);
    for (size_t i = 0; i < pts.size(); i++) {
      float k = pts.size() > 1 ? float(i) / float(pts.size() - 1) : 1.0f;  // 0 tail, 1 ball
      float flick = 0.8f + 0.2f * std::sin(float(now) * 40.0f + i * 1.7f);
      float rr = r * (0.6f + 1.6f * k) * flick;
      dl->AddCircleFilled(pts[i], rr * 1.5f, IM_COL32(255, int(60 + 80 * k), 0, uint32_t(50 * k * fade)), 16);
      dl->AddCircleFilled(pts[i], rr, IM_COL32(255, int(90 + 140 * k), int(20 + 60 * k), uint32_t(150 * k * fade)), 16);
    }
    // Fire around the ball: tongues that lick backwards, and a hot core.
    for (int i = 0; i < 10; i++) {
      float ang = i * 0.628f + float(now) * 3.0f, len = r * (1.6f + 0.6f * std::sin(float(now) * 23.0f + i * 2.1f));
      ImVec2 tip(c.x + std::cos(ang) * len, c.y + std::sin(ang) * len - r * 0.6f);
      ImVec2 b1(c.x + std::cos(ang + 0.5f) * r, c.y + std::sin(ang + 0.5f) * r);
      ImVec2 b2(c.x + std::cos(ang - 0.5f) * r, c.y + std::sin(ang - 0.5f) * r);
      dl->AddTriangleFilled(tip, b1, b2, IM_COL32(255, 120 + (i % 3) * 40, 0, uint32_t(170 * fade)));
    }
    dl->AddCircleFilled(c, r * 1.25f, IM_COL32(255, 200, 40, uint32_t(120 * fade)), 24);
    dl->AddCircle(c, r * 1.05f, IM_COL32(255, 250, 200, uint32_t(220 * fade)), 24, std::max(1.5f, r * 0.25f));

    // POWER SHOT! across the top, popping in, fire coloured with a dark edge.
    float t = float(now - power_start_);
    float pop = std::min(t / 0.15f, 1.0f), size = h * 0.085f * (0.6f + 0.4f * pop + 0.15f * std::sin(pop * 3.1416f));
    ImFont* font = ImGui::GetFont();
    const char* text = "POWER SHOT!";
    ImVec2 ts = font->CalcTextSizeA(size, FLT_MAX, 0, text);
    float x = (w - ts.x) * 0.5f + std::sin(float(now) * 50.0f) * h * 0.003f * (1.0f - pop), y = h * 0.14f;
    uint32_t a = uint32_t(255 * fade);
    float o = std::max(2.0f, size * 0.06f);
    for (int k = 0; k < 8; k++) {
      float ang = k * 0.785f;
      dl->AddText(font, size, ImVec2(x + std::cos(ang) * o, y + std::sin(ang) * o), IM_COL32(60, 10, 0, a), text);
    }
    // Two layers: orange, then yellow on the top half (a fire gradient).
    dl->AddText(font, size, ImVec2(x, y), IM_COL32(255, 110, 10, a), text);
    dl->PushClipRect(ImVec2(0, y), ImVec2(w, y + ts.y * 0.55f), true);
    dl->AddText(font, size, ImVec2(x, y), IM_COL32(255, 230, 60, a), text);
    dl->PopClipRect();
  }

  template <typename Project>
  void DrawSparkles(ImDrawList* dl, double now, const V& ball, float gh, Project& project) {
    if (HardShot(now, ball))
      sparkle_until_ = now + 1.0;
    ImVec2 c;
    float vz;
    if (now < sparkle_until_ && project(ball, c, vz)) {
      static const ImU32 colours[] = {IM_COL32(255, 230, 120, 0), IM_COL32(255, 255, 255, 0),
                                      IM_COL32(255, 200, 60, 0), IM_COL32(190, 230, 255, 0)};
      float dt = std::clamp(float(now - last_spawn_), 0.0f, 0.05f);
      spawn_ += dt * 90.0f;  // stars a second
      for (; spawn_ >= 1.0f; spawn_ -= 1.0f) {
        rng_ = rng_ * 1664525u + 1013904223u;
        float a = (rng_ >> 8 & 1023) / 1023.0f * 6.2832f, r = 0.3f + (rng_ >> 18 & 63) / 63.0f;
        Spark s;
        s.pos = ImVec2(c.x + std::cos(a) * gh * 0.008f, c.y + std::sin(a) * gh * 0.008f);
        s.vel = ImVec2(std::cos(a) * r * gh * 0.12f, std::sin(a) * r * gh * 0.12f - gh * 0.03f);
        s.born = now;
        s.size = gh * (0.007f + 0.008f * ((rng_ >> 4) & 15) / 15.0f);
        s.life = 0.45f + 0.35f * ((rng_ >> 12) & 15) / 15.0f;
        s.spin = ((rng_ >> 2) & 1) ? 3.0f : -3.0f;
        s.rgb = colours[rng_ >> 28 & 3];
        sparks_.push_back(s);
      }
    }
    last_spawn_ = now;
    while (!sparks_.empty() && now - sparks_.front().born > sparks_.front().life)
      sparks_.pop_front();
    for (const Spark& s : sparks_) {
      float age = float(now - s.born), k = age / s.life;
      ImVec2 p(s.pos.x + s.vel.x * age, s.pos.y + s.vel.y * age + gh * 0.05f * age * age);
      float size = s.size * (1.0f - 0.6f * k), turn = s.spin * age;
      ImU32 col = s.rgb | uint32_t(255 * (1.0f - k) * (1.0f - k)) << 24;
      // A four-pointed star: two thin crossed diamonds, and a soft dot behind.
      dl->AddCircleFilled(p, size * 0.6f, s.rgb | uint32_t(70 * (1.0f - k)) << 24, 12);
      for (int arm = 0; arm < 2; arm++) {
        float ang = turn + arm * 1.5708f, ca = std::cos(ang), sa = std::sin(ang);
        ImVec2 tip1(p.x + ca * size, p.y + sa * size), tip2(p.x - ca * size, p.y - sa * size);
        ImVec2 side1(p.x - sa * size * 0.18f, p.y + ca * size * 0.18f), side2(p.x + sa * size * 0.18f, p.y - ca * size * 0.18f);
        dl->AddQuadFilled(tip1, side1, tip2, side2, col);
      }
    }
  }

  std::deque<Point> points_;
  std::deque<Spark> sparks_;
  double sparkle_until_ = 0, last_spawn_ = 0, power_until_ = 0, power_start_ = 0;
  float last_ty_ = 1;
  float LastTy() const { return last_ty_; }
  float spawn_ = 0;
  uint32_t rng_ = 12345;
};

inline void Start(rex::ui::ImGuiDrawer* drawer) {
  fifa08::confetti::Start(drawer);  // the other overlay on the game
  fifa08::goaltext::Start(drawer);
  fifa08::xperror::Start(drawer);
  fifa08::sunset::Start(drawer);
  fifa08::bonk::Start(drawer);
  fifa08::chicken::Start(drawer);
  fifa08::win95::Start(drawer);
  fifa08::motm::Start(drawer);
  if ((REXCVAR_GET(ball_trail) <= 0 && REXCVAR_GET(ball_glow) <= 0 && !REXCVAR_GET(ball_sparkles) &&
       !REXCVAR_GET(power_shot)) || !drawer)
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
