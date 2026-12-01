// FIFA 08 Classic: an old black and white (or sepia) match film with grain.
#include "ReShade.fxh"

uniform float Timer < source = "timer"; >;
uniform bool Sepia < ui_label = "Sepia (brown) instead of grey"; > = false;
uniform float Grain < ui_type = "slider"; ui_min = 0.0; ui_max = 0.3; ui_label = "Film grain"; > = 0.08;

float3 PS_Classic(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
	float3 c = tex2D(ReShade::BackBuffer, uv).rgb;
	float g = dot(c, float3(0.299, 0.587, 0.114));
	float noise = frac(sin(dot(uv + frac(Timer * 0.001), float2(12.9898, 78.233))) * 43758.5453) - 0.5;
	g = saturate(g + noise * Grain);
	float3 tone = Sepia ? float3(1.07, 0.92, 0.72) : float3(1.0, 1.0, 1.0);
	float2 d = uv - 0.5;
	return saturate(g * tone * (1.0 - 0.5 * dot(d, d) * 2.0));
}

technique Fifa_Classic < ui_label = "FIFA Classic Film"; ui_tooltip = "Old black and white match."; >
{
	pass { VertexShader = PostProcessVS; PixelShader = PS_Classic; }
}
