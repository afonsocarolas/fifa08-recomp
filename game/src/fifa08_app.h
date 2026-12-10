// fifa08 - ReXGlue Recompiled Project
//
// Customize your app by overriding virtual hooks from rex::ReXApp.

#pragma once

#include <rex/rex_app.h>
#include <rex/system/gpu_plugin.h>

REXCVAR_DEFINE_STRING(gpu_backend, "", "GPU", "Backend inside the GPU plugin: d3d12 or vulkan (empty = any)");

#include "ball_patch.h"
#include "crowd_patch.h"
#include "crash_trace.h"
#include "debug_hooks.h"
#include "difficulty_patch.h"
#include "fps_overlay.h"
#include "trail_overlay.h"
#include "goalnet_patch.h"
#include "keyboard_layout.h"
#include "meme_speech.h"
#include "mod_archive.h"
#include "rdoc_capture.h"
#include "replay_speed.h"
#include "touch_controls.h"
#include "write_watch.h"

class Fifa08App : public rex::ReXApp {
 public:
  using rex::ReXApp::ReXApp;

  static std::unique_ptr<rex::ui::WindowedApp> Create(
      rex::ui::WindowedAppContext& ctx) {
    return std::unique_ptr<Fifa08App>(new Fifa08App(ctx, "fifa08",
        PPCImageConfig));
  }

  // Override virtual hooks for customization:
  // void OnPostInitLogging() override {}
  // --gpu_backend=d3d12|vulkan picks the backend inside the GPU plugin (the SDK
  // always asks for "any", which is D3D12 on Windows).
  void OnPreSetup(rex::RuntimeConfig& config) override {
    std::string backend = REXCVAR_GET(gpu_backend);
    if (!backend.empty() && !config.gpu_plugin.empty())
      config.graphics = rex::system::LoadGpuPlugin(config.gpu_plugin, backend);
    // Before the input system is created, so the keyboard driver starts with it.
    fifa08::keyboard::Apply();
  }
  // void OnLoadXexImage(std::string& xex_image) override {}
  void OnPostLoadXexImage() override {
    fifa08::goalnet::Apply();
    fifa08::ball::PatchNetConstant();
  }
  void OnPostSetup() override {
    fifa08::speech::Apply(runtime()->file_system());
    fifa08::replay::Start();
    fifa08::freecam::Start();
    fifa08::StartTimedRenderDocCaptures();
    fifa08::watch::Start();
    fifa08::crash_trace::Start();
    fifa08::ball::StartIceWatch();
  }
  // On-screen gamepad on touch screens (Android only; a no-op elsewhere), FPS counter.
  void OnCreateDialogs(rex::ui::ImGuiDrawer* drawer) override {
    fifa08::touch::Start(drawer);
    fifa08::fps::Start(drawer, REXCVAR_GET(gpu_backend));
    fifa08::trail::Start(drawer);
  }
  // std::unique_ptr<rex::ui::ImGuiDialog> CreateAchievementsOverlay() override;
  // std::unique_ptr<rex::ui::AchievementNotificationDialog>
  // CreateAchievementNotificationDialog() override;
  // void OnShutdown() override {}
  void OnConfigurePaths(rex::PathConfig& paths) override {
    fifa08::mods::DataRoot() = paths.game_data_root;  // to find data7.bh
#ifdef __ANDROID__
    // The default config path is next to libmain.so, which is read-only on
    // Android; keep it with the user data instead.
    if (!paths.user_data_root.empty()) paths.config_path = paths.user_data_root / "fifa08.toml";
#endif
  }
};
