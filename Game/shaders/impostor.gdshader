// Far trees (D18): one card per tree, turned toward the camera around the vertical, from a baked side view of its
// specimen (texture array). Lit as if the crown were round, autumn colour from the map like the 3D trees, and
// dithered in where the 3D trees end. Per instance (INSTANCE_CUSTOM): x card layer, y autumn, z card size (m).
shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, diffuse_burley;

uniform sampler2DArray cards : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D macro_colour : source_color, filter_linear_mipmap, repeat_disable;
uniform float world_size = 8192.0;
uniform float fade_start = 680.0;     // cards appear from here...
uniform float fade_end = 760.0;       // ...fully from here (the 3D trees end at 750 m)

varying vec3 tint;
varying float fade;
varying flat float layer;

float hash(float n) { return fract(n * 0.1031 * (n * 0.1031 + 33.33)); }

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;
	vec3 cam = INV_VIEW_MATRIX[3].xyz;
	float d = distance(cam.xz, origin.xz);
	fade = smoothstep(fade_start, fade_end, d);
	layer = INSTANCE_CUSTOM.x;
	float size = INSTANCE_CUSTOM.z;

	vec3 to = cam - origin; to.y = 0.0;
	to = normalize(to + vec3(0.0001, 0.0, 0.0));
	vec3 right = normalize(cross(vec3(0.0, 1.0, 0.0), to));
	// Cards nearer than the fade collapse to nothing (cheaper than discarding their pixels).
	float show = step(fade_start - 1.0, d);
	vec3 world = origin + (right * VERTEX.x + vec3(0.0, VERTEX.y, 0.0)) * size * show;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	// A round crown: the normal leans out to the card's sides and up.
	vec3 n = normalize(to * 0.75 + right * (UV.x - 0.5) * 1.3 + vec3(0.0, 0.45, 0.0));
	NORMAL = (VIEW_MATRIX * vec4(n, 0.0)).xyz;

	// Autumn: the same rule as the 3D trees (foliage.gdshader).
	float ph = origin.x * 0.137 + origin.z * 0.173;
	float r = hash(abs(ph) * 7.13 + 1.0);
	vec3 m = textureLod(macro_colour, origin.xz / world_size + 0.5, 0.0).rgb;
	float warm = clamp((m.r - m.g) * 5.0 + 0.35, 0.0, 1.0);
	vec3 autumn_col = mix(vec3(1.3, 1.05, 0.45), vec3(1.45, 0.72, 0.32), r);
	float amount = INSTANCE_CUSTOM.y * clamp(warm * 0.75 + r * 0.45 - 0.15, 0.0, 1.0);
	tint = mix(vec3(1.0), autumn_col, amount) * mix(0.85, 1.1, hash(r * 91.7));
}

void fragment() {
	vec4 c = texture(cards, vec3(UV, layer));
	// Dither in over the fade (a stable screen pattern).
	float dither = fract(dot(floor(FRAGCOORD.xy), vec2(0.7548777, 0.5698403)));
	if (c.a < 0.5 || dither > fade) discard;
	ALBEDO = c.rgb * tint;
	ROUGHNESS = 0.85;
	BACKLIGHT = ALBEDO * 0.3;
}
