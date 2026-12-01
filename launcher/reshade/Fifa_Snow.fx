// FIFA 08 Christmas snow: flakes falling over the match.
#include "ReShade.fxh"

uniform float Timer < source = "timer"; >;
uniform float Amount < ui_type = "slider"; ui_min = 0.0; ui_max = 1.0; ui_label = "How much snow"; > = 0.5;
uniform float Speed < ui_type = "slider"; ui_min = 0.1; ui_max = 3.0; ui_label = "Falling speed"; > = 1.0;

float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

float Layer(float2 uv, float scale, float t, float seed)
{
	float2 p = uv * scale;
	p.y -= t * scale * 0.08;
	p.x += sin(p.y * 0.7 + seed) * 0.3;
	float2 cell = floor(p);
	float2 f = frac(p);
	float keep = step(1.0 - Amount * 0.6, Hash(cell + seed));
	float2 at = float2(Hash(cell + seed + 1.3), Hash(cell + seed + 7.1)) * 0.8 + 0.1;
	float r = 0.06 + 0.06 * Hash(cell + seed + 3.7);
	return keep * smoothstep(r, r * 0.3, length(f - at));
}

float3 PS_Snow(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
	float3 c = tex2D(ReShade::BackBuffer, uv).rgb;
	float2 p = float2(uv.x * BUFFER_ASPECT_RATIO, uv.y);
	float t = Timer * 0.001 * Speed;
	float s = Layer(p, 10.0, t, 0.0) + Layer(p, 18.0, t * 0.8, 5.0) * 0.8 + Layer(p, 30.0, t * 0.6, 11.0) * 0.6;
	return lerp(c, float3(1.0, 1.0, 1.0), saturate(s));
}

technique Fifa_Snow < ui_label = "FIFA Christmas Snow"; ui_tooltip = "Snow falling on the match."; >
{
	pass { VertexShader = PostProcessVS; PixelShader = PS_Snow; }
}
