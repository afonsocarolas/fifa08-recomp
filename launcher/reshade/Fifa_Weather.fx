// FIFA 08 Weather: rain, a thunderstorm, fog or a grey cloudy day over the
// match. The launcher ("Weather" in Extras) turns this on and picks the kind;
// snow uses "FIFA Snow" (Fifa_Snow.fx) instead.
#include "ReShade.fxh"

uniform float Timer < source = "timer"; >;
uniform int Kind < ui_type = "combo"; ui_items = "Rain\0Thunderstorm\0Fog\0Cloudy\0"; ui_label = "Weather"; > = 0;
uniform float Amount < ui_type = "slider"; ui_min = 0.1; ui_max = 1.5; ui_label = "How much"; > = 1.0;
uniform float Wind < ui_type = "slider"; ui_min = -1.0; ui_max = 1.0; ui_label = "Wind (rain slant)"; > = 0.25;

float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

// One layer of falling streaks: cells of the screen, each with maybe one drop.
float Rain(float2 uv, float scale, float speed, float t, float seed, float density)
{
	float2 p = uv * float2(scale * BUFFER_ASPECT_RATIO, scale * 0.25);
	p.x += p.y * Wind * 0.8;  // slant
	p.y -= t * speed;
	float2 cell = floor(p);
	float2 f = frac(p);
	float keep = step(1.0 - density, Hash(cell + seed));
	float x = Hash(cell + seed + 4.1) * 0.8 + 0.1;
	float head = Hash(cell + seed + 8.3);
	float streak = smoothstep(0.06, 0.0, abs(f.x - x)) * smoothstep(0.0, 0.7, frac(f.y - head)) *
	               step(frac(f.y - head), 0.9);
	return keep * streak;
}

float3 Grey(float3 c, float k) { return lerp(c, dot(c, float3(0.3, 0.59, 0.11)), k); }

float3 PS_Weather(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
	float3 c = tex2D(ReShade::BackBuffer, uv).rgb;
	float t = Timer * 0.001;
	float a = saturate(Amount);

	if (Kind == 3)  // cloudy: flat grey light
		return Grey(c, 0.35 * a) * (1.0 - 0.15 * a) + 0.03 * a;

	if (Kind == 2)  // fog: thicker towards the top of the screen (further away)
	{
		float fog = saturate((1.0 - uv.y) * 1.1 - 0.05) * 0.75 * Amount;
		fog = saturate(fog + 0.12 * Amount);
		return lerp(Grey(c, 0.3), float3(0.78, 0.8, 0.83), fog);
	}

	// Rain and thunderstorm: darker, a bit grey and blue, with streaks.
	bool storm = Kind == 1;
	float dark = storm ? 0.4 : 0.22;
	c = Grey(c, storm ? 0.45 : 0.3) * (1.0 - dark * a) + float3(0.0, 0.01, 0.03) * a;
	float density = (storm ? 0.55 : 0.3) * Amount;
	float r = Rain(uv, 18.0, 9.0, t, 0.0, density) * 0.35 +
	          Rain(uv, 30.0, 12.0, t, 7.0, density) * 0.25 +
	          Rain(uv, 48.0, 15.0, t, 13.0, density) * 0.15;
	c = lerp(c, float3(0.75, 0.8, 0.88), saturate(r));
	if (storm)
	{
		// Lightning: every few seconds a double flash.
		float slot = floor(t / 4.0);
		float at = frac(t / 4.0) * 4.0 - Hash(float2(slot, 1.7)) * 2.5;
		float flash = (exp(-max(at, 0.0) * 18.0) + 0.6 * exp(-max(at - 0.18, 0.0) * 14.0) * step(0.18, at)) *
		              step(0.0, at) * step(0.35, Hash(float2(slot, 5.3)));
		c += flash * 0.55 * Amount;
	}
	return c;
}

technique Fifa_Weather < ui_label = "FIFA Weather"; ui_tooltip = "Rain, thunderstorm, fog or clouds (pick it in the launcher)."; >
{
	pass { VertexShader = PostProcessVS; PixelShader = PS_Weather; }
}
