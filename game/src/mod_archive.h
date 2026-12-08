#pragma once

// Makes the mod archive (data7.big + data7.bh) win over the game's own
// archives for every file it holds.
//
// FIFA 08 loads each archive's .bh index on its own and, to open a file,
// asks the archives one by one (sub_82645410: hash the name, binary search
// that archive's index). data7 is asked after data1-6, so a file that is also
// in one of those (the goal net textures are in data3) was never taken from
// data7. The wrapper below answers "not here" for any file listed in
// data7.bh when data1-6 are asked, so the search reaches data7.

#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <mutex>
#include <string>
#include <unordered_set>
#include <vector>

#include <rex/filesystem.h>
#include <rex/logging.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>

namespace fifa08::mods {

constexpr const char* kModArchive = "data7.big";
constexpr uint32_t kArchiveNameOffset = 0x14;  // archive object: +4 index, +0x14 file name

inline std::filesystem::path& DataRoot() {
  static std::filesystem::path root;
  return root;
}

/// Name hashes of the files in data7.bh (empty when there is no mod archive).
inline const std::unordered_set<uint64_t>& ModHashes() {
  static std::unordered_set<uint64_t> hashes;
  static std::once_flag once;
  std::call_once(once, [] {
    // rex::filesystem::OpenFile also reaches a USB drive on the Xbox.
    FILE* f = rex::filesystem::OpenFile(DataRoot() / "data7.bh", "rb");
    if (!f)
      return;
    std::vector<uint8_t> d;
    uint8_t buf[65536];
    for (size_t n; (n = std::fread(buf, 1, sizeof(buf), f)) > 0;)
      d.insert(d.end(), buf, buf + n);
    std::fclose(f);
    auto be32 = [&](size_t at) {
      return uint32_t(d[at]) << 24 | uint32_t(d[at + 1]) << 16 | uint32_t(d[at + 2]) << 8 | d[at + 3];
    };
    if (d.size() < 16 || std::string(d.begin(), d.begin() + 4) != "ViV4")
      return;
    uint32_t count = be32(8);
    for (uint32_t i = 0; i < count && 16 + (i + 1) * 20 <= d.size(); i++) {
      size_t e = 16 + i * 20;
      hashes.insert(uint64_t(be32(e + 12)) << 32 | be32(e + 16));
    }
    REXLOG_INFO("mods: {} files in data7 replace the game's own", hashes.size());
  });
  return hashes;
}

/// The game's file-name hash: djb2 (h * 33 + c) in 64 bits.
inline uint64_t NameHash(const uint8_t* name) {
  uint64_t h = 5381;
  for (; *name; name++)
    h = h * 33 + uint64_t(int64_t(int8_t(*name)));
  return h;
}

}  // namespace fifa08::mods

extern "C" REX_FUNC(__imp__sub_82645410);
extern "C" REX_FUNC(sub_82645410) {
  using namespace fifa08::mods;
  const auto& mods = ModHashes();
  if (!mods.empty() && ctx.r3.u32 && ctx.r4.u32) {
    const char* archive = reinterpret_cast<const char*>(base + ctx.r3.u32 + kArchiveNameOffset);
    // Only data1-6 step aside. The first archive asked has no name (it holds
    // data0's boot files such as the database) and is left alone.
    bool other_data = std::strncmp(archive, "data", 4) == 0 && std::strncmp(archive, kModArchive, 16) != 0;
    if (other_data && mods.count(NameHash(base + ctx.r4.u32))) {
      ctx.r3.u64 = 0;  // not in this archive: keep looking, data7 has it
      return;
    }
  }
  __imp__sub_82645410(ctx, base);
}
