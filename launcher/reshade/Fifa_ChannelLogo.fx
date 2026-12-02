// FIFA 08 Channel Logo: your own TV channel logo in a corner, like a real
// broadcast. The launcher ("Channel logo" in Extras) puts your picture in
// reshade-shaders\Textures\FIFA08_ChannelLogo.png (fitted into 256 x 256,
// see-through around it), sets LogoShape to its width / height and turns
// this effect on.
#include "ReShade.fxh"

uniform int Corner < ui_type = "combo"; ui_items = "Top left\0Top right\0Bottom left\0Bottom right\0"; ui_label = "Corner"; > = 1;
uniform float Size < ui_type = "slider"; ui_min = 0.05; ui_max = 0.4; ui_label = "Size"; > = 0.13;
uniform float Opacity < ui_type = "slider"; ui_min = 0.1; ui_max = 1.0; ui_label = "Opacity"; > = 0.85;
uniform float Margin < ui_type = "slider"; ui_min = 0.0; ui_max = 0.15; ui_label = "Distance from the edge"; > = 0.04;
uniform int Box < ui_type = "combo"; ui_items = "None\0Dark\0Light\0"; ui_label = "Background box"; > = 0;
uniform float BoxOpacity < ui_type = "slider"; ui_min = 0.1; ui_max = 1.0; ui_label = "Box opacity"; > = 0.6;
uniform float LogoShape < ui_type = "slider"; ui_min = 0.1; ui_max = 10.0; ui_label = "Logo width / height (set by the launcher)"; > = 1.0;

texture LogoTex < source = "FIFA08_ChannelLogo.png"; > { Width = 256; Height = 256; Format = RGBA8; };
sampler Logo { Texture = LogoTex; AddressU = BORDER; AddressV = BORDER; };

float3 PS_Logo(float4 pos : SV_Position, float2 uv : TEXCOORD) : SV_Target
{
	float3 c = tex2D(ReShade::BackBuffer, uv).rgb;
	// The square the picture was fitted into: Size tall (in screen heights).
	float2 box = float2(Size / BUFFER_ASPECT_RATIO, Size);
	float2 m = float2(Margin / BUFFER_ASPECT_RATIO, Margin);
	// The picture itself inside that square (centred), so a wide logo sits
	// right against the corner instead of floating in the middle.
	float2 content = LogoShape >= 1.0 ? float2(1.0, 1.0 / LogoShape) : float2(LogoShape, 1.0);
	float2 shift = (1.0 - content) * 0.5;  // empty part on each side, in square units
	float2 origin = float2(Corner % 2 == 1 ? 1.0 - m.x - box.x * (1.0 - shift.x) : m.x - box.x * shift.x,
	                       Corner >= 2 ? 1.0 - m.y - box.y * (1.0 - shift.y) : m.y - box.y * shift.y);
	float2 t = (uv - origin) / box;

	if (Box > 0)
	{
		// A rounded box a little bigger than the picture.
		float pad = 0.08 * min(content.x, content.y) + 0.04;
		float2 halfSize = content * 0.5 + pad;
		float2 d = abs(t - 0.5) - halfSize;  // t is square in pixels
		float r = pad;
		float dist = length(max(d + r, 0.0)) - r;
		float inside = saturate(-dist * 200.0);
		float3 boxColour = Box == 1 ? float3(0.03, 0.03, 0.05) : float3(0.95, 0.95, 0.95);
		c = lerp(c, boxColour, inside * BoxOpacity);
	}
	if (any(t < 0.0) || any(t > 1.0))
		return c;
	float4 l = tex2D(Logo, t);
	return lerp(c, l.rgb, l.a * Opacity);
}

technique Fifa_ChannelLogo < ui_label = "FIFA Channel Logo"; ui_tooltip = "Your own TV channel logo in a corner (pick it in the launcher)."; >
{
	pass { VertexShader = PostProcessVS; PixelShader = PS_Logo; }
}
