// FIFA 08 Goal Fireworks: fireworks over the stadium when you score.
// Like the Goal Snow Party, the game (with a goal party on in the launcher)
// briefly presses F24 after every goal, and this effect starts the show.
#include "ReShade.fxh"

uniform float Timer < source = "timer"; >;
uniform bool GoalKey < source = "key"; keycode = 0x87; >;  // F24, pressed by the game
uniform float Duration < ui_type = "slider"; ui_min = 2.0; ui_max = 15.0; ui_label = "Show length (seconds)"; > = 7.0;
uniform int Rockets < ui_type = "slider"; ui_min = 1; ui_max = 12; ui_label = "Rockets"; > = 8;
uniform float Brightness < ui_type = "slider"; ui_min = 0.2; ui_max = 2.0; ui_label = "Brightness"; > = 1.0;
uniform bool Test < ui_label = "Test: show the fireworks now"; > = false;

texture FireworkTimeTex { Width = 1; Height = 1; Format = R32F; };
sampler FireworkTime { Texture = FireworkTimeTex; };

float PS_Remember(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
	if (!GoalKey)
		discard;
	return Timer;
}

float Hash(float n) { return frac(sin(n * 12.9898) * 43758.5453); }

float3 Colour(float n)
{
	float h = Hash(n) * 6.0;
	float3 c = saturate(float3(abs(h - 3.0) - 1.0, 2.0 - abs(h - 2.0), 2.0 - abs(h - 4.0)));
	return lerp(c, 1.0, 0.25);  // a bit brighter
}

float3 PS_Show(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
	float3 c = tex2D(ReShade::BackBuffer, uv).rgb;
	float start = tex2Dfetch(FireworkTime, int2(0, 0)).x;
	float age = (Timer - start) * 0.001;
	if (Test)
		age = frac(Timer * 0.001 / Duration) * Duration;
	else if (start <= 0.0 || age < 0.0 || age > Duration)
		return c;

	float2 p = float2(uv.x * BUFFER_ASPECT_RATIO, uv.y);
	float3 light = 0.0;
	float flash = 0.0;
	for (int r = 0; r < 12; r++)
	{
		if (r >= Rockets)
			break;
		// Rockets go off one after another, each lives 1.6 s.
		float t0 = (Duration - 1.8) * (r + Hash(r + 0.5) * 0.6) / max(Rockets, 1);
		float a = age - t0;
		if (a < 0.0 || a > 1.6)
			continue;
		float2 centre = float2((0.15 + 0.7 * Hash(r + 1.7)) * BUFFER_ASPECT_RATIO, 0.12 + 0.3 * Hash(r + 3.1));
		float3 col = Colour(r + 7.3);
		float fade = saturate(1.0 - a / 1.6);
		fade *= fade;
		float speed = 0.22 + 0.1 * Hash(r + 9.2);
		flash += saturate(1.0 - a * 6.0) * 0.12;
		// 36 sparks flying out, slowing down and falling a little.
		for (int s = 0; s < 36; s++)
		{
			float ang = s * 0.174533 + Hash(r * 40 + s) * 0.15;
			float spd = speed * (0.75 + 0.25 * Hash(r * 40 + s + 0.3));
			float travel = spd * (1.0 - exp(-a * 3.0));
			float2 sp = centre + float2(cos(ang), sin(ang)) * travel + float2(0.0, 0.08 * a * a);
			float d = length(p - sp);
			light += col * fade * 0.00006 / (d * d + 0.00004);
		}
		// The bright core right after the bang.
		float dc = length(p - centre);
		light += lerp(col, 1.0, 0.5) * saturate(1.0 - a * 3.0) * 0.0004 / (dc * dc + 0.0004);
	}
	c += light * Brightness;
	c += flash * Brightness;
	return c;
}

technique Fifa_Fireworks < ui_label = "FIFA Goal Fireworks"; ui_tooltip = "Fireworks when you score (turn on a goal party in the launcher)."; >
{
	pass Remember { VertexShader = PostProcessVS; PixelShader = PS_Remember; RenderTarget = FireworkTimeTex; }
	pass Show { VertexShader = PostProcessVS; PixelShader = PS_Show; }
}
