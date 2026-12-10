#pragma once

// Training mode+.
//   --endless_match=true   the clock runs on, but halves (and the match) never end
//
// When time is up the referee code (sub_827FD8B8, sub_827FD9D0, sub_827FDB40,
// sub_827FE9F0) builds a Gameplay::EndHalf message (sub_8264D358) and posts
// it with sub_8278E538(r3 queue, r4 sender, r5 message type, r6 message,
// r7 size). The type is the static record sub_82281CE8 returns (0x82FAE640).
// Endless drops just that post, so play goes on.
//
// No goalkeeper (--no_goalkeeper) is in difficulty_patch.h, which already
// hooks the keeper's debug switch lookup.

#include <cstdint>

#include <rex/cvar.h>
#include <rex/logging.h>
#include <rex/ppc/context.h>
#include <rex/ppc/func.h>

#include "win95_scoreboard.h"
#include "motm_overlay.h"

REXCVAR_DEFINE_BOOL(endless_match, false, "Game", "Endless match: the clock runs on but the half never ends");

namespace fifa08::match {
constexpr uint32_t kEndHalfType = 0x82FAE640;
}  // namespace fifa08::match

extern "C" REX_FUNC(__imp__sub_8278E538);
extern "C" REX_FUNC(sub_8278E538) {
  if (REXCVAR_GET(endless_match) && ctx.r5.u32 == fifa08::match::kEndHalfType) {
    static int logged = 0;
    if (logged++ < 3)
      REXLOG_INFO("match: end of half skipped (endless match)");
    ctx.r3.u64 = 0;
    return;
  }
  if (ctx.r5.u32 == fifa08::match::kEndHalfType)
    { fifa08::win95::EndHalf(); fifa08::motm::EndHalf(); }  // teams swap ends
  __imp__sub_8278E538(ctx, base);
}

