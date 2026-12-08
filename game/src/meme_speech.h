#pragma once

#include <rex/filesystem.h>

// Local commentary swap: with --speech_dir=<folder>, the game reads
// audiodata\speechdata\eng_us\speech_sth.big and speech_dat.big from that
// folder instead (files made on the player's PC from their own disc; never
// shipped). The original files stay untouched.

#include <filesystem>
#include <memory>
#include <string>

#include <rex/cvar.h>
#include <rex/filesystem/devices/host_path_device.h>
#include <rex/filesystem/vfs.h>
#include <rex/logging.h>

REXCVAR_DEFINE_STRING(speech_dir, "", "Game",
                      "Folder with replacement speech_sth.big / speech_dat.big (English commentary)");

namespace fifa08::speech {

inline void Apply(rex::filesystem::VirtualFileSystem* vfs) {
  std::string dir = REXCVAR_GET(speech_dir);
  if (dir.empty() || !vfs) return;
  std::filesystem::path root(dir);
  if (!rex::filesystem::PathExists(root / "speech_sth.big") || !rex::filesystem::PathExists(root / "speech_dat.big")) {
    REXLOG_WARN("speech: {} has no speech_sth.big / speech_dat.big", dir);
    return;
  }
  const char* mount = "\\Device\\Fifa08Speech";
  auto device = std::make_unique<rex::filesystem::HostPathDevice>(mount, root, true);
  if (!device->Initialize() || !vfs->RegisterDevice(std::move(device))) {
    REXLOG_WARN("speech: cannot mount {}", dir);
    return;
  }
  const std::string game = "\\Device\\Harddisk0\\Partition1\\audiodata\\speechdata\\eng_us\\";
  for (const char* name : {"speech_sth.big", "speech_dat.big"})
    vfs->RegisterSymbolicLink(game + name, std::string(mount) + "\\" + name);
  REXLOG_INFO("speech: English commentary from {}", dir);
}

}  // namespace fifa08::speech
