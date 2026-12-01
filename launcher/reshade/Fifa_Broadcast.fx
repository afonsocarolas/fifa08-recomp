// FIFA 08 TV Broadcast: richer greens, a bit more contrast, warm stadium light, soft dark edges.
#include "ReShade.fxh"

uniform float Saturation < ui_type = "slider"; ui_min = 0.0; ui_max = 2.0; ui_label = "Colour"; > = 1.25;
uniform float Contrast < ui_type = "slider"; ui_min = 0.5; ui_max = 1.5; ui_label = "Contrast"; > = 1.1;
uniform float Warmth < ui_type = "slider"; ui_min = -1.0; ui_max = 1.0; ui_label = "Warm (+) / cold (-)"; > = 0.15;
uniform float Vignette < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_label = "Dark edges"; > = 0.3;

float3 PS_Broadcast(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
	float3 c = tex2D(ReShade::BackBuffer, uv).rgb;
	float luma = dot(c, float3(0.2126, 0.7152, 0.0722));
	c = lerp(luma.xxx, c, Saturation);
	c = (c - 0.5) * Contrast + 0.5;
	c *= float3(1.0 + 0.08 * Warmth, 1.0, 1.0 - 0.08 * Warmth);
	float2 d = uv - 0.5;
	c *= 1.0 - Vignette * smoothstep(0.2, 0.8, length(d));
	return saturate(c);
}

technique Fifa_Broadcast < ui_label = "FIFA TV Broadcast"; ui_tooltip = "Like a match on TV."; >
{
	pass { VertexShader = PostProcessVS; PixelShader = PS_Broadcast; }
}
