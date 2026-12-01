// FIFA 08 PS1 mode: the picture of a 1990s console. The game is shown at
// about 320x240 with sharp pixels, colours cut to 15 bits (32 shades per
// channel) with the PS1's own 4x4 dither pattern, and a little wobble like
// the PS1's jumpy pixels.
#include "ReShade.fxh"

uniform int Lines < ui_type = "slider"; ui_min = 120; ui_max = 480; ui_label = "Lines (240 = PS1)"; > = 240;
uniform int Bits < ui_type = "slider"; ui_min = 3; ui_max = 8; ui_label = "Colour bits (5 = PS1)"; > = 5;
uniform float Dither < ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_label = "Dither"; > = 1.0;
uniform float Wobble < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_label = "Pixel wobble"; > = 0.3;
uniform float Timer < source = "timer"; >;

// The PS1 GPU's dither table, in 8-bit steps.
static const float kDither[16] = { -4, 0, -3, 1,  2, -2, 3, -1,  -3, 1, -4, 0,  3, -1, 2, -2 };

float3 PS_PS1(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
	// Low resolution: square cells, Lines of them from top to bottom.
	float cellPx = max(1.0, BUFFER_HEIGHT / (float)Lines);
	float2 cell = cellPx * BUFFER_PIXEL_SIZE;
	float2 grid = floor(uv / cell);
	// Wobble: whole rows of big pixels jump sideways by one now and then.
	float t = floor(Timer * 0.012);
	float jump = frac(sin(grid.y * 12.9898 + t * 78.233) * 43758.5453);
	grid.x += (jump > 1.0 - Wobble * 0.15) ? 1.0 : 0.0;
	float3 c = tex2D(ReShade::BackBuffer, (grid + 0.5) * cell).rgb;

	// Fewer colours with the PS1 dither.
	int2 d = int2(grid) & 3;
	float steps = exp2(8 - Bits);  // 8 = one step of 5-bit colour in 0..255
	float3 q = floor(clamp(c * 255.0 + kDither[d.y * 4 + d.x] * Dither * steps / 8.0, 0.0, 255.0) / steps) * steps;
	return q / (256.0 - steps);
}

technique Fifa_PS1 < ui_label = "FIFA PS1 Mode"; ui_tooltip = "Chunky 240-line pixels, 15-bit colours and dither, like a PlayStation 1."; >
{
	pass { VertexShader = PostProcessVS; PixelShader = PS_PS1; }
}
