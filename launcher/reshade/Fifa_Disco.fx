// FIFA 08 Disco Stadium: coloured spotlights sweeping over the pitch, the
// whole picture pulsing to a beat, and an optional strobe.
#include "ReShade.fxh"

uniform float Timer < source = "timer"; >;
uniform int Lights < ui_type = "slider"; ui_min = 1; ui_max = 8; ui_label = "Spotlights"; > = 5;
uniform float Strength < ui_type = "slider"; ui_min = 0.0; ui_max = 1.5; ui_label = "Light strength"; > = 0.8;
uniform float Size < ui_type = "slider"; ui_min = 0.05; ui_max = 0.5; ui_label = "Spotlight size"; > = 0.22;
uniform float BPM < ui_type = "slider"; ui_min = 60.0; ui_max = 180.0; ui_label = "Beat (per minute)"; > = 120.0;
uniform float Pulse < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_label = "Beat pulse"; > = 0.35;
uniform float Darken < ui_type = "slider"; ui_min = 0.0; ui_max = 0.8; ui_label = "Darker stadium"; > = 0.35;
uniform bool Strobe < ui_label = "Strobe flashes"; > = false;

static const float3 kColours[8] = {
	float3(1.0, 0.15, 0.6), float3(0.2, 0.5, 1.0), float3(0.2, 1.0, 0.35), float3(1.0, 0.85, 0.1),
	float3(0.7, 0.2, 1.0), float3(1.0, 0.4, 0.1), float3(0.1, 1.0, 1.0), float3(1.0, 1.0, 1.0)
};

float3 PS_Disco(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
	float3 c = tex2D(ReShade::BackBuffer, uv).rgb;
	float t = Timer * 0.001;
	float beat = frac(t * BPM / 60.0);
	float kick = exp(-beat * 6.0);  // strong on the beat, then fades

	float2 p = float2(uv.x * BUFFER_ASPECT_RATIO, uv.y);
	float3 light = 0.0;
	for (int i = 0; i < 8; i++)
	{
		if (i >= Lights)
			break;
		// Each spotlight sweeps on its own path.
		float fi = i;
		float2 centre = float2((0.5 + 0.45 * sin(t * (0.37 + fi * 0.11) + fi * 1.9)) * BUFFER_ASPECT_RATIO,
		                       0.5 + 0.42 * sin(t * (0.29 + fi * 0.07) + fi * 2.7));
		float d = length(p - centre) / Size;
		float spot = saturate(1.0 - d * d);
		spot *= spot;
		// Colours change on every fourth beat.
		int k = (i + int(t * BPM / 60.0 / 4.0)) % 8;
		light += kColours[k] * spot;
	}
	float3 lit = c * (1.0 - Darken) + c * light * 1.6 * Strength + light * 0.08 * Strength;
	lit *= 1.0 + Pulse * kick * 0.5;
	if (Strobe && frac(t * BPM / 60.0 / 2.0) < 0.04)
		lit = lerp(lit, 1.0, 0.7);
	return lit;
}

technique Fifa_Disco < ui_label = "FIFA Disco Stadium"; ui_tooltip = "Coloured spotlights and a beat over the whole match."; >
{
	pass { VertexShader = PostProcessVS; PixelShader = PS_Disco; }
}
