// FIFA 08 Goal Snow Party: a burst of snow and confetti when you score.
// The game (with "Goal snow party" on in the launcher) briefly presses F24
// after every goal; this effect remembers when and shows the party.
#include "ReShade.fxh"

uniform float Timer < source = "timer"; >;
uniform bool GoalKey < source = "key"; keycode = 0x87; >;  // F24, pressed by the game
uniform float Duration < ui_type = "slider"; ui_min = 2.0; ui_max = 15.0; ui_label = "Party length (seconds)"; > = 6.0;
uniform float Amount < ui_type = "slider"; ui_min = 0.2; ui_max = 1.0; ui_label = "How much snow"; > = 0.8;
uniform bool Confetti < ui_label = "Colourful confetti too"; > = true;
uniform bool Test < ui_label = "Test: show the party now"; > = false;

texture GoalTimeTex { Width = 1; Height = 1; Format = R32F; };
sampler GoalTime { Texture = GoalTimeTex; };

float PS_Remember(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
	if (!GoalKey)
		discard;
	return Timer;
}

float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

float4 Layer(float2 uv, float scale, float t, float seed, float amount)
{
	float2 p = uv * scale;
	p.y -= t * scale * 0.25;
	p.x += sin(p.y * 0.9 + seed + t) * 0.35;
	float2 cell = floor(p);
	float2 f = frac(p);
	float keep = step(1.0 - amount, Hash(cell + seed));
	float2 at = float2(Hash(cell + seed + 1.3), Hash(cell + seed + 7.1)) * 0.8 + 0.1;
	float r = 0.08 + 0.08 * Hash(cell + seed + 3.7);
	float flake = keep * smoothstep(r, r * 0.3, length(f - at));
	float pick = Hash(cell + seed + 9.9);
	float3 colour = float3(1.0, 1.0, 1.0);
	if (Confetti && pick < 0.35)
		colour = pick < 0.07 ? float3(1.0, 0.25, 0.25) : pick < 0.14 ? float3(1.0, 0.85, 0.2) :
		         pick < 0.21 ? float3(0.3, 0.9, 0.4) : pick < 0.28 ? float3(0.35, 0.6, 1.0) : float3(1.0, 0.45, 0.85);
	return float4(colour, flake);
}

float3 PS_Party(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
	float3 c = tex2D(ReShade::BackBuffer, uv).rgb;
	float start = tex2Dfetch(GoalTime, int2(0, 0)).x;
	float age = (Timer - start) * 0.001;
	if (Test)
		age = frac(Timer * 0.001 / Duration) * Duration;
	else if (start <= 0.0 || age < 0.0 || age > Duration)
		return c;
	// Quick start, fade out over the last two seconds.
	float strength = saturate(age / 0.3) * saturate((Duration - age) / 2.0);
	float2 p = float2(uv.x * BUFFER_ASPECT_RATIO, uv.y);
	float t = age;
	float4 a = Layer(p, 8.0, t, 0.0, Amount * 0.7);
	float4 b = Layer(p, 14.0, t * 0.85, 5.0, Amount * 0.7);
	float4 d = Layer(p, 24.0, t * 0.7, 11.0, Amount * 0.7);
	c = lerp(c, d.rgb, saturate(d.a * 0.7 * strength));
	c = lerp(c, b.rgb, saturate(b.a * 0.85 * strength));
	c = lerp(c, a.rgb, saturate(a.a * strength));
	return c;
}

technique Fifa_GoalSnow < ui_label = "FIFA Goal Snow Party"; ui_tooltip = "Snow and confetti when you score (turn on Goal snow party in the launcher)."; >
{
	pass Remember { VertexShader = PostProcessVS; PixelShader = PS_Remember; RenderTarget = GoalTimeTex; }
	pass Party { VertexShader = PostProcessVS; PixelShader = PS_Party; }
}
