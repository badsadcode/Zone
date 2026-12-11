// Zone plants (D17): Tom's Polish_Landscapes trees, shrubs and reeds. Wind sway and leaf flutter, light through the
// leaves, and autumn colour: each plant looks up the map's colour where it stands (orange patches in the art become
// orange trees) and turns as much as its species does (pines stay green).
shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D macro_colour : source_color, filter_linear_mipmap, repeat_disable;
uniform float world_size = 8192.0;
uniform float alpha_cut = 0.39;
uniform bool is_foliage = true;
uniform float autumn = 0.5;          // the species: 0 evergreen .. 1 turns strongly
uniform float wind = 1.0;
uniform float height = 15.0;         // the plant's height, to scale the sway

varying vec3 tint;

float hash(float n) { return fract(n * 0.1031 * (n * 0.1031 + 33.33)); }

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;   // the instance's position (MultiMesh)
	float ph = origin.x * 0.137 + origin.z * 0.173;
	float r = hash(abs(ph) * 7.13 + 1.0);

	// Sway: the whole plant leans with the wind, more toward the top; leaves flutter on their own.
	float up = clamp(VERTEX.y / max(height, 0.5), 0.0, 1.0);
	vec2 sway = vec2(sin(TIME * 0.9 + ph), cos(TIME * 0.7 + ph * 1.3)) * 0.035 * height * up * up * wind;
	VERTEX.xz += sway;
	if (is_foliage)
		VERTEX += NORMAL * sin(TIME * 5.5 + dot(VERTEX, vec3(3.1, 2.3, 1.7)) + ph) * 0.025 * wind * up;

	// Autumn: warm where the map is warm, a little per-plant chance on top; species decides how much.
	vec3 m = textureLod(macro_colour, origin.xz / world_size + 0.5, 0.0).rgb;
	float warm = clamp((m.r - m.g) * 5.0 + 0.35, 0.0, 1.0);
	vec3 yellow = vec3(1.3, 1.05, 0.45), orange = vec3(1.45, 0.72, 0.32);
	vec3 autumn_col = mix(yellow, orange, r);
	float amount = is_foliage ? autumn * clamp(warm * 0.75 + r * 0.45 - 0.15, 0.0, 1.0) : 0.0;
	tint = mix(vec3(1.0), autumn_col, amount) * mix(0.85, 1.1, hash(r * 91.7));
}

void fragment() {
	vec4 c = texture(albedo_tex, UV);
	ALBEDO = c.rgb * COLOR.rgb * tint;
	ALPHA = c.a;
	ALPHA_SCISSOR_THRESHOLD = alpha_cut;
	ROUGHNESS = is_foliage ? 0.8 : 0.9;
	// Light through the leaves when the sun is behind them.
	if (is_foliage) BACKLIGHT = ALBEDO * 0.45;
}
