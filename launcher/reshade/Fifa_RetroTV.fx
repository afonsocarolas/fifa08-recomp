// FIFA 08 Retro TV: chunky pixels, few colours and old TV lines (goes with Retro sound).
#include "ReShade.fxh"

uniform int PixelSize < ui_type = "slider"; ui_min = 1; ui_max = 8; ui_label = "Pixel size"; > = 3;
uniform int Levels < ui_type = "slider"; ui_min = 2; ui_max = 16; ui_label = "Colour levels"; > = 5;
uniform float Scanlines < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_label = "TV lines"; > = 0.35;
uniform float Curve < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_label = "Dark corners"; > = 0.5;

float3 PS_RetroTV(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
	float2 cell = PixelSize * BUFFER_PIXEL_SIZE;
	float2 snapped = (floor(uv / cell) + 0.5) * cell;
	float3 c = tex2D(ReShade::BackBuffer, snapped).rgb;
	float n = Levels - 1.0;
	c = floor(c * n + 0.5) / n;
	float scan = frac(pos.y / (PixelSize * 2.0)) < 0.5 ? 1.0 : 1.0 - Scanlines;
	c *= scan;
	float2 d = uv - 0.5;
	c *= saturate(1.0 - dot(d, d) * 1.6 * Curve);
	return c;
}

technique Fifa_RetroTV < ui_label = "FIFA Retro TV"; ui_tooltip = "8-bit pixels and old TV lines."; >
{
	pass { VertexShader = PostProcessVS; PixelShader = PS_RetroTV; }
}
