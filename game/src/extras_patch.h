#pragma once

// Fun extras: your own menu music and a snow party when a goal is scored.
//
// Menu music (--menu_music=<song file>): FIFA's EA Trax songs are 44.1 kHz
// stereo EALayer3 streams (audiodata/musicdata/N.sns), decoded by the same
// sub_82AF70D8 as the crowd. Every 2-channel stream gets the player's song
// instead, decoded with Windows Media Foundation (mp3, wav, m4a, wma...),
// turned into 44.1 kHz stereo and looped. Short stereo sound effects use the
// same decoder, so only one stream at a time (the music, which never
// stops) gets the song; another takes over after the old one has been quiet
// for a second (FIFA's next track). The song keeps going across tracks.
//
// Goal snow party (--goal_party=true): after a goal the game posts a
// Presentation::PresPostGoalOverlay message (sub_82692278 sends it). Then a
// short F24 key press is sent to the game window, which the ReShade effect
// "FIFA Goal Snow Party" (Fifa_GoalSnow.fx) watches to start a burst of snow.

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>

#include "ball_patch.h"
#include "bighead_patch.h"
#include "camera_patch.h"
#include "match_patch.h"

#ifdef _WIN32
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#pragma comment(lib, "mfplat.lib")
#pragma comment(lib, "mfreadwrite.lib")
#pragma comment(lib, "mfuuid.lib")
#pragma comment(lib, "ole32.lib")
#endif

REXCVAR_DEFINE_STRING(menu_music, "", "Game", "Play this song (mp3, wav, m4a, wma...) instead of FIFA's menu music, looped");
REXCVAR_DEFINE_DOUBLE(menu_music_volume, 0.8, "Game", "Volume of your menu song (1 = as recorded)");
#include "confetti_overlay.h"

REXCVAR_DEFINE_INT32(goal_slowmo, 0, "Game", "Slow-motion goals: game speed in percent for a few seconds after a goal (0 = off)");
REXCVAR_DEFINE_DOUBLE(goal_slowmo_seconds, 4.0, "Game", "Slow-motion goals: how long, in real seconds");
REXCVAR_DEFINE_BOOL(goal_party, false, "Game", "Goal snow party: tell the ReShade effect Fifa_GoalSnow.fx when a goal is scored");

namespace fifa08::extras {

constexpr int kMusicRate = 44100;

struct Song {
  std::vector<float> lr;  // interleaved stereo, 44.1 kHz, -1..1
  std::atomic<bool> ready{false};
  std::once_flag started;
  std::mutex m;
  size_t pos = 0;  // in stereo frames, shared by all music streams
  uint32_t lead = 0;                                  // the decoder playing the song
  std::chrono::steady_clock::time_point lead_seen{};  // its last call
};

inline Song& TheSong() {
  static Song song;
  return song;
}

#ifdef _WIN32
// Decodes any file Media Foundation can read into interleaved float stereo at 44.1 kHz.
inline std::vector<float> DecodeSong(const std::string& path) {
  std::vector<float> out;
  int wlen = MultiByteToWideChar(CP_UTF8, 0, path.c_str(), -1, nullptr, 0);
  std::wstring wpath(size_t(wlen > 0 ? wlen : 1), L'\0');
  MultiByteToWideChar(CP_UTF8, 0, path.c_str(), -1, wpath.data(), wlen);
  bool com = SUCCEEDED(CoInitializeEx(nullptr, COINIT_MULTITHREADED));
  if (FAILED(MFStartup(MF_VERSION))) {
    if (com) CoUninitialize();
    return out;
  }
  IMFSourceReader* reader = nullptr;
  std::vector<float> src;
  UINT32 channels = 0, rate = 0;
  if (SUCCEEDED(MFCreateSourceReaderFromURL(wpath.c_str(), nullptr, &reader))) {
    const DWORD audio = DWORD(MF_SOURCE_READER_FIRST_AUDIO_STREAM);
    reader->SetStreamSelection(DWORD(MF_SOURCE_READER_ALL_STREAMS), FALSE);
    reader->SetStreamSelection(audio, TRUE);
    IMFMediaType* want = nullptr;
    if (SUCCEEDED(MFCreateMediaType(&want))) {
      want->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
      want->SetGUID(MF_MT_SUBTYPE, MFAudioFormat_Float);
      reader->SetCurrentMediaType(audio, nullptr, want);
      want->Release();
    }
    IMFMediaType* got = nullptr;
    if (SUCCEEDED(reader->GetCurrentMediaType(audio, &got))) {
      got->GetUINT32(MF_MT_AUDIO_NUM_CHANNELS, &channels);
      got->GetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, &rate);
      got->Release();
    }
    while (channels > 0 && rate > 0) {
      DWORD flags = 0;
      IMFSample* sample = nullptr;
      if (FAILED(reader->ReadSample(audio, 0, nullptr, &flags, nullptr, &sample)))
        break;
      if (sample) {
        IMFMediaBuffer* buffer = nullptr;
        if (SUCCEEDED(sample->ConvertToContiguousBuffer(&buffer))) {
          BYTE* data = nullptr;
          DWORD len = 0;
          if (SUCCEEDED(buffer->Lock(&data, nullptr, &len))) {
            const float* f = reinterpret_cast<const float*>(data);
            src.insert(src.end(), f, f + len / sizeof(float));
            buffer->Unlock();
          }
          buffer->Release();
        }
        sample->Release();
      }
      if (flags & MF_SOURCE_READERF_ENDOFSTREAM)
        break;
    }
    reader->Release();
  }
  MFShutdown();
  if (com) CoUninitialize();
  if (channels == 0 || rate == 0 || src.size() < channels)
    return out;
  // To stereo at 44.1 kHz (linear interpolation).
  size_t frames = src.size() / channels;
  size_t outFrames = size_t(double(frames) * kMusicRate / rate);
  out.resize(outFrames * 2);
  for (size_t i = 0; i < outFrames; i++) {
    double at = double(i) * rate / kMusicRate;
    size_t a = std::min(size_t(at), frames - 1), b = std::min(a + 1, frames - 1);
    float t = float(at - double(a));
    for (int c = 0; c < 2; c++) {
      UINT32 sc = channels == 1 ? 0 : UINT32(c);
      float va = src[a * channels + sc], vb = src[b * channels + sc];
      out[i * 2 + c] = va + (vb - va) * t;
    }
  }
  return out;
}
#else
inline std::vector<float> DecodeSong(const std::string&) { return {}; }
#endif

/// Starts decoding the song (once, in the background); true when it is ready.
inline bool SongReady() {
  Song& song = TheSong();
  std::string path = REXCVAR_GET(menu_music);
  if (path.empty())
    return false;
  std::call_once(song.started, [path] {
    std::thread([path] {
      Song& s = TheSong();
      std::vector<float> lr = DecodeSong(path);
      if (lr.empty()) {
        REXLOG_WARN("music: cannot play {}", path);
        return;
      }
      REXLOG_INFO("music: {:.0f} s of your song from {}", lr.size() / 2.0 / kMusicRate, path);
      std::lock_guard<std::mutex> lock(s.m);
      s.lr = std::move(lr);
      s.ready = true;
    }).detach();
  });
  return song.ready;
}

/// Fills `got` samples of a 2-channel music stream with the song. `store`
/// writes one guest sample (channel, index, value in -1..1).
template <typename Store>
inline bool FillMusic(uint32_t decoder, uint32_t got, Store store) {
  if (!SongReady())
    return false;
  Song& song = TheSong();
  std::lock_guard<std::mutex> lock(song.m);
  auto now = std::chrono::steady_clock::now();
  if (song.lead != decoder) {
    if (song.lead != 0 && now - song.lead_seen < std::chrono::seconds(1))
      return false;  // a sound effect while the music plays: leave it FIFA's
    song.lead = decoder;
  }
  song.lead_seen = now;
  size_t frames = song.lr.size() / 2;
  if (frames == 0)
    return false;
  float volume = float(REXCVAR_GET(menu_music_volume));
  for (uint32_t i = 0; i < got; i++) {
    size_t at = (song.pos + i) % frames;
    store(0, i, song.lr[2 * at] * volume);
    store(1, i, song.lr[2 * at + 1] * volume);
  }
  song.pos = (song.pos + got) % frames;
  return true;
}

/// Goal snow party: a short F24 press for ReShade, only while the game is in front.
inline void CelebrateGoal() {
  REXLOG_INFO("goal: snow party!");
#ifdef _WIN32
  std::thread([] {
    HWND front = GetForegroundWindow();
    DWORD pid = 0;
    GetWindowThreadProcessId(front, &pid);
    if (!front || pid != GetCurrentProcessId())
      return;
    INPUT key{};
    key.type = INPUT_KEYBOARD;
    key.ki.wVk = VK_F24;
    SendInput(1, &key, sizeof key);
    Sleep(150);
    key.ki.dwFlags = KEYEVENTF_KEYUP;
    SendInput(1, &key, sizeof key);
  }).detach();
#endif
}

}  // namespace fifa08::extras

namespace fifa08::extras {

/// Slow-motion goal: the game clock runs at goal_slowmo percent for
/// goal_slowmo_seconds (real time), then goes back to the match speed
/// (--game_speed, ball_patch.h). A second goal during it starts it again.
inline void SlowMotionGoal() {
  int pct = REXCVAR_GET(goal_slowmo);
  if (pct <= 0 || pct >= 100)
    return;
  static std::atomic<uint32_t> generation{0};
  uint32_t mine = ++generation;
  float normal = fifa08::ball::Percent(REXCVAR_GET(game_speed), 25, 200);
  float slow = std::clamp(pct, 10, 90) / 100.0f * normal;
  double seconds = std::clamp(REXCVAR_GET(goal_slowmo_seconds), 1.0, 15.0);
  rex::chrono::Clock::set_guest_time_scalar(slow);
  REXLOG_INFO("goal: slow motion x{} for {} s", slow, seconds);
  std::thread([mine, normal, seconds] {
    std::this_thread::sleep_for(std::chrono::milliseconds(int(seconds * 1000)));
    if (generation == mine)
      rex::chrono::Clock::set_guest_time_scalar(normal);
  }).detach();
}

}  // namespace fifa08::extras

namespace fifa08::extras {
/// Goals scored since the game started (the custom goal cheer watches it).
inline std::atomic<uint32_t>& GoalCount() {
  static std::atomic<uint32_t> count{0};
  return count;
}
}  // namespace fifa08::extras

// Sends Presentation::PresPostGoalOverlay (the overlay after a goal).
extern "C" REX_FUNC(__imp__sub_82692278);
extern "C" REX_FUNC(sub_82692278) {
  __imp__sub_82692278(ctx, base);
  ++fifa08::extras::GoalCount();
  if (REXCVAR_GET(goal_party))
    fifa08::extras::CelebrateGoal();
  fifa08::confetti::Burst();
  fifa08::extras::SlowMotionGoal();
}
