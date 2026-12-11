// BadBuilding's buildings, merged per cell (D19). Each vertex carries its material: sRGB colour, and in alpha the
// roughness (low 7 bits) and metallic (top bit). A little weathering on top: patchy tone and streaks down the walls.
shader_type spatial;
render_mode cull_back;

// One building of the cell can be hidden (D28: the game draws it live, with its interior): its slot rides in UV2.x.
instance uniform float hidden_slot = -1.0;
// Indoors (D28): the light that fills a room from its windows, set from the sky each frame; 0 outside.
uniform vec3 indoor_fill = vec3(0.0);

varying vec3 world_pos;
varying vec3 world_normal;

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
	ALBEDO = base;
	EMISSION = base * indoor_fill;
	ROUGHNESS = clamp(rough + 0.08 * (patches - 0.5), 0.02, 1.0);
	METALLIC = metal;
}
