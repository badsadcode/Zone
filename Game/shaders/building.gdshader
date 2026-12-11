// BadBuilding's buildings, merged per cell (D19). Each vertex carries its material: sRGB colour, and in alpha the
// roughness (low 7 bits) and metallic (top bit). A little weathering on top: patchy tone and streaks down the walls.
// Surfaces (D30): UV.x is the material's texture layer + 1 (0: none): plaster, brick, wood… (BuildingTextures). The
// texture brings pattern and relief; the colour stays the building's own.
shader_type spatial;
render_mode cull_back;

// One building of the cell can be hidden (D28: the game draws it live, with its interior): its slot rides in UV2.x.
instance uniform float hidden_slot = -1.0;
// Indoors (D28): the light that fills a room from its windows, set from the sky each frame; 0 outside.
uniform vec3 indoor_fill = vec3(0.0);
uniform sampler2DArray surf_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray surf_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray surf_rough : filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 surf_mean[16];
uniform float surf_tile[16];
uniform int surf_count = 0;
uniform float surf_colour = 0.3;    // how much of the texture's own colour comes through (0: its light and shade only)
uniform float surf_relief = 0.8;

varying vec3 world_pos;
varying vec3 world_normal;
varying flat float surf_layer;

float hash(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yxz + 33.33);
	return fract((p.x + p.y) * p.z);
}

float value_noise(vec3 p) {
	vec3 i = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = mix(mix(hash(i), hash(i + vec3(1, 0, 0)), f.x), mix(hash(i + vec3(0, 1, 0)), hash(i + vec3(1, 1, 0)), f.x), f.y);
	float b = mix(mix(hash(i + vec3(0, 0, 1)), hash(i + vec3(1, 0, 1)), f.x), mix(hash(i + vec3(0, 1, 1)), hash(i + vec3(1, 1, 1)), f.x), f.y);
	return mix(a, b, f.z);
}

vec3 srgb_to_linear(vec3 c) {
	return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(0.04045, c));
}

void vertex() {
	if (abs(UV2.x - hidden_slot) < 0.5) VERTEX = vec3(0.0);   // collapsed: nothing drawn
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_normal = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
	surf_layer = UV.x - 1.0;
}

void fragment() {
	float packed = floor(COLOR.a * 255.0 + 0.5);
	float metal = step(128.0, packed);
	float rough = mod(packed, 128.0) / 127.0;
	vec3 base = srgb_to_linear(COLOR.rgb);

	// Weathering: broad patches of tone, finer streaks running down the walls.
	float patches = value_noise(world_pos * 0.35);
	float streaks = value_noise(world_pos * vec3(1.7, 0.18, 1.7));
	base *= 0.86 + 0.22 * patches;
	base *= 1.0 - 0.12 * smoothstep(0.55, 0.9, streaks) * (1.0 - abs(normalize(world_normal).y));
	rough = clamp(rough + 0.08 * (patches - 0.5), 0.02, 1.0);

	// The surface texture, mapped on the face's own plane: walls along the wall (v up), slopes along the eave, flat
	// faces in world XZ. Building faces are flat (one normal per polygon), so the mapping doesn't swim.
	int layer = int(surf_layer + 0.5);
	if (surf_count > 0 && layer >= 0 && layer < surf_count) {
		vec3 n = normalize(world_normal);
		vec3 t = abs(n.y) > 0.97 ? vec3(1.0, 0.0, 0.0) : normalize(cross(vec3(0.0, 1.0, 0.0), n));
		vec3 b = abs(n.y) > 0.97 ? vec3(0.0, 0.0, -sign(n.y)) : cross(n, t);   // up the wall or the slope
		vec3 uv = vec3(vec2(dot(world_pos, t), -dot(world_pos, b)) / surf_tile[layer], float(layer));
		vec3 tex = texture(surf_albedo, uv).rgb;
		vec3 ratio = tex / max(surf_mean[layer], vec3(0.01));
		float shade = dot(tex, vec3(0.2126, 0.7152, 0.0722)) / max(dot(surf_mean[layer], vec3(0.2126, 0.7152, 0.0722)), 0.01);
		base *= clamp(mix(vec3(shade), ratio, surf_colour), vec3(0.25), vec3(2.0));
		vec3 nt = texture(surf_normal, uv).rgb * 2.0 - 1.0;
		vec3 nw = normalize(t * nt.x * surf_relief + b * nt.y * surf_relief + n * nt.z);
		NORMAL = normalize((VIEW_MATRIX * vec4(nw, 0.0)).xyz);
		rough = clamp(rough + (texture(surf_rough, uv).r - 0.82) * 0.6, 0.02, 1.0);
	}
	ALBEDO = base;
	EMISSION = base * indoor_fill;
	ROUGHNESS = rough;
	METALLIC = metal;
}
