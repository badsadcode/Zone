// Zone terrain (D14): Tom's ground materials up close, the map art's colour far away, crisp roads and rail,
// rock on slopes. Layer order (GroundMaterial.Layers, tools/groundgen/layers.json):
// 0 grass, 1 forest_floor, 2 soil, 3 marsh, 4 gravel, 5 asphalt, 6 dirt_track, 7 riverbed, 8 ballast.
// Land classes (the tracer): 0 water, 1 forest, 2 field, 3 meadow, 4 marsh, 5 orchard, 6 built.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D macro_colour : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D surface : filter_linear, repeat_disable;          // R class|road class, G road dist, B rail dist
uniform sampler2DArray layer_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray layer_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray layer_rough : filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 layer_mean[9];              // each layer's average colour (linear), for tinting and the far view
uniform float layer_tile[9];             // metres per repeat
uniform float layer_tint[9];             // how much the map's local colour tints each layer up close
uniform sampler2D rock_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rock_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rock_orm : filter_linear_mipmap_anisotropic, repeat_enable;

uniform float world_size = 8192.0;
uniform float surface_cell = 4.0;
uniform float surface_texels = 2048.0;
uniform float rock_tile = 3.0;
uniform float near_full = 60.0;          // the materials alone closer than this (m)...
uniform float near_none = 320.0;         // ...the map art alone beyond this
uniform float macro_tint_scale = 1.0;    // scales every layer's tint (0: the materials' own colours)
uniform float detail_relief = 0.8;       // how much of the materials' normal maps is used
uniform float rock_from = 0.78;          // normal.y below which rock starts...
uniform float rock_full = 0.62;          // ...and takes over
// Variety (D24): slow world-space noise shifts the materials' hue, saturation and brightness, and blends in a second,
// rotated sample of each layer so its repeat never lines up.
uniform float hue_variety = 0.22;        // radians of hue shift each way (~13°)
uniform float sat_variety = 0.20;
uniform float value_variety = 0.15;
uniform float antitile = 1.0;            // 0: one sample per layer
const int CLASS_LAYER[8] = int[8](7, 1, 2, 0, 3, 0, 0, 0);   // water riverbed, forest duff, field fallow, rest grass
// How shiny each layer is (D30), as Godot's SPECULAR (0.5 = a plain dielectric, F0 0.04): living and dry ground
// scatters light (grass, leaf litter, fallow), wet and hard ground reflects a little more. And the least roughness each
// may have: the colour-derived roughness maps ran smooth, and the low sun turned meadows into wet glare.
const float LAYER_SPEC[9] = float[9](0.12, 0.15, 0.2, 0.32, 0.3, 0.35, 0.2, 0.32, 0.28);
const float LAYER_MIN_ROUGH[9] = float[9](0.92, 0.9, 0.86, 0.7, 0.8, 0.75, 0.85, 0.72, 0.8);

varying vec3 world_pos;
varying vec3 world_normal;

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

vec3 unpack_normal(vec3 t) { return t * 2.0 - 1.0; }

// Tangent-space normal (OpenGL: green = image up = -Z in the world) onto the ground's normal.
vec3 to_world(vec3 tn, vec3 n) {
	vec3 t = normalize(vec3(1.0, 0.0, 0.0) - n * n.x);
	vec3 b = normalize(vec3(0.0, 0.0, -1.0) + n * n.z);
	return normalize(t * tn.x + b * tn.y + n * tn.z);
}

int class_at(ivec2 texel) {
	ivec2 c = clamp(texel, ivec2(0), ivec2(int(surface_texels) - 1));
	return int(texelFetch(surface, c, 0).r * 255.0 + 0.5);
}

// Hashes without sin (sin hashes band on some GPUs: D15).
float hash2(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * vec3(0.1031, 0.1030, 0.0973));
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

float vnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash2(i), hash2(i + vec2(1, 0)), f.x), mix(hash2(i + vec2(0, 1)), hash2(i + vec2(1, 1)), f.x), f.y);
}

// Turns a colour's hue by a (radians) about the grey axis (YIQ), keeping its brightness.
vec3 hue_turn(vec3 c, float a) {
	const mat3 to_yiq = mat3(vec3(0.299, 0.596, 0.211), vec3(0.587, -0.274, -0.523), vec3(0.114, -0.322, 0.312));
	const mat3 to_rgb = mat3(vec3(1.0, 1.0, 1.0), vec3(0.956, -0.272, -1.106), vec3(0.621, -0.647, 1.703));
	vec3 yiq = to_yiq * c;
	float cs = cos(a), sn = sin(a);
	yiq.yz = vec2(yiq.y * cs - yiq.z * sn, yiq.y * sn + yiq.z * cs);
	return max(to_rgb * yiq, vec3(0.0));
}

void sample_layer(int layer, vec2 xz, float dist, out vec3 alb, out vec3 nrm, out float rough) {
	vec3 uv = vec3(xz / layer_tile[layer], float(layer));
	alb = texture(layer_albedo, uv).rgb;
	nrm = unpack_normal(texture(layer_normal, uv).rgb);
	rough = texture(layer_rough, uv).r;
	if (antitile > 0.0) {
		// The same material turned 37°, shifted and a little smaller, faded in and out by slow noise (D24).
		const float c = 0.7986, s = 0.6018;
		vec2 r = vec2(c * xz.x - s * xz.y, s * xz.x + c * xz.y) / (layer_tile[layer] * 0.87) + vec2(0.37, 0.71);
		float w = smoothstep(0.3, 0.7, vnoise(xz / (layer_tile[layer] * 3.1) + 11.0)) * antitile;
		vec3 uv2 = vec3(r, float(layer));
		vec3 n2 = unpack_normal(texture(layer_normal, uv2).rgb);
		n2.xy = vec2(c * n2.x + s * n2.y, -s * n2.x + c * n2.y);   // back into the ground's axes
		alb = mix(alb, texture(layer_albedo, uv2).rgb, w);
		nrm = normalize(mix(nrm, n2, w));
		rough = mix(rough, texture(layer_rough, uv2).r, w);
	}
	// Further out (D30): the same material six times larger fades in, so the 1-2 m repeat doesn't line up into rows
	// toward the horizon; its colour keeps the small tile's average, its relief flattens.
	float far = smoothstep(8.0, 50.0, dist);
	if (far > 0.0) {
		vec3 uv3 = vec3(xz / (layer_tile[layer] * 6.3) + vec2(0.31, 0.57), float(layer));
		vec3 big = texture(layer_albedo, uv3).rgb;
		alb = mix(alb, big * dot(alb, vec3(0.333)) / max(dot(big, vec3(0.333)), 0.02) * 0.5 + big * 0.5, far * 0.85);
		nrm = normalize(mix(nrm, vec3(0.0, 0.0, 1.0), far * 0.5));
	}
}

void fragment() {
	vec3 n = normalize(world_normal);
	vec2 xz = world_pos.xz;
	vec3 macro = texture(macro_colour, xz / world_size + 0.5).rgb;
	float near = 1.0 - smoothstep(near_full, near_none, length(VERTEX));

	// Ground: the land class's material, blended over the four nearest surface cells.
	vec2 st = (xz + world_size * 0.5) / surface_cell;
	vec3 surf = texture(surface, (st + 0.5) / surface_texels).rgb;
	ivec2 base = ivec2(floor(st));
	vec2 f = fract(st);
	vec3 g_alb = vec3(0.0), g_mean = vec3(0.0), g_nrm = vec3(0.0);
	float g_rough = 0.0, g_tint = 0.0, g_spec = 0.0, g_cavity = 0.0;
	float dist = length(VERTEX);
	// Where materials meet, the raised parts of one (its lighter texels: pebbles, tufts, leaves) poke through the
	// other instead of the two smearing into each other (D30: height blending, the texture's brightness as height).
	vec3 la[4]; vec3 ln[4]; float lr[4]; float lw[4]; int ll[4];
	float top = -1.0;
	for (int k = 0; k < 4; k++) {
		ivec2 o = ivec2(k & 1, k >> 1);
		float w = (o.x == 1 ? f.x : 1.0 - f.x) * (o.y == 1 ? f.y : 1.0 - f.y);
		int layer = CLASS_LAYER[class_at(base + o) & 15];
		sample_layer(layer, xz, dist, la[k], ln[k], lr[k]);
		ll[k] = layer;
		float h = dot(la[k], vec3(0.333)) / max(dot(layer_mean[layer], vec3(0.333)), 0.02);
		lw[k] = w + h * 0.35 * w * (1.0 - w) * 4.0;
		top = max(top, lw[k]);
	}
	float wsum = 0.0;
	for (int k = 0; k < 4; k++) { lw[k] = max(lw[k] - (top - 0.25), 0.0); wsum += lw[k]; }
	for (int k = 0; k < 4; k++) {
		float w = lw[k] / max(wsum, 1e-4);
		int layer = ll[k];
		g_alb += w * la[k]; g_nrm += w * ln[k]; g_rough += w * max(lr[k], LAYER_MIN_ROUGH[layer]); g_mean += w * layer_mean[layer];
		g_tint += w * layer_tint[layer]; g_spec += w * LAYER_SPEC[layer];
		g_cavity += w * clamp(dot(la[k], vec3(0.333)) / max(dot(layer_mean[layer], vec3(0.333)), 0.02), 0.0, 1.5);
	}
	// Up close: the material, tinted toward the map's local colour (the basin's autumn patchwork survives) as much
	// as the layer allows (not under forest: there the map shows the canopy, not the ground).
	vec3 tint = clamp(macro / max(g_mean, vec3(0.03)), vec3(0.6), vec3(1.6));
	// Variety (D24): broad patches (~45 m) and smaller ones (~11 m) turn the hue a little, and change saturation and
	// brightness, so a field is never one flat colour. Up close only: far away the map art carries the variety.
	float v1 = vnoise(xz / 45.0), v2 = vnoise(xz / 11.0 + 5.3), v3 = vnoise(xz / 23.0 - 7.1);
	vec3 near_ground = g_alb * mix(vec3(1.0), tint, g_tint * macro_tint_scale);
	near_ground = hue_turn(near_ground, (v1 * 0.7 + v2 * 0.3 - 0.5) * 2.0 * hue_variety);
	float luma = dot(near_ground, vec3(0.299, 0.587, 0.114));
	near_ground = mix(vec3(luma), near_ground, 1.0 + (v3 - 0.5) * 2.0 * sat_variety);
	near_ground *= 1.0 + (v2 * 0.6 + v1 * 0.4 - 0.5) * 2.0 * value_variety;
	vec3 ground = mix(macro, near_ground, near);

	// Roads (broken asphalt, or a rutted track) and the rail's ballast: crisp edges a few decimetres wide.
	float road_d = (surf.g * 255.0 - 128.0) / 4.0;
	float rail_d = (surf.b * 255.0 - 128.0) / 4.0;
	float road = 1.0 - smoothstep(-0.4, 0.4, road_d);
	float rail = 1.0 - smoothstep(-0.3, 0.3, rail_d);
	float line = max(road, rail);
	vec3 albedo = ground;
	vec3 nrm = g_nrm;
	float rough = g_rough;
	if (line > 0.0) {
		int layer = rail > road ? 8 : ((class_at(base) >> 4) == 3 ? 6 : 5);
		vec3 a; vec3 nm; float r;
		sample_layer(layer, xz, dist, a, nm, r);
		albedo = mix(albedo, mix(layer_mean[layer], a, near), line);
		g_spec = mix(g_spec, LAYER_SPEC[layer], line);
		r = max(r, LAYER_MIN_ROUGH[layer]);
		nrm = mix(nrm, nm, line);
		rough = mix(rough, r, line);
	}
	rough = mix(0.95, rough, near);
	// The texture's own dark crevices shade a little (cavity occlusion, near only).
	float cavity = mix(1.0, clamp(0.55 + 0.45 * g_cavity, 0.6, 1.0), near * 0.8);
	vec3 nw = to_world(normalize(mix(vec3(0.0, 0.0, 1.0), normalize(nrm), near * detail_relief)), n);

	// Rock on steep ground: triplanar (whiteout blend), tinted a little toward the map's colour.
	float rock = 1.0 - smoothstep(rock_full, rock_from, n.y);
	float ao_rock = 1.0;
	if (rock > 0.0) {
		vec3 bw = pow(abs(n), vec3(4.0));
		bw /= (bw.x + bw.y + bw.z);
		vec3 p = world_pos / rock_tile;
		vec3 ra = texture(rock_albedo, p.zy).rgb * bw.x + texture(rock_albedo, p.xz).rgb * bw.y + texture(rock_albedo, p.xy).rgb * bw.z;
		vec3 ro = texture(rock_orm, p.zy).rgb * bw.x + texture(rock_orm, p.xz).rgb * bw.y + texture(rock_orm, p.xy).rgb * bw.z;
		vec3 tx = unpack_normal(texture(rock_normal, p.zy).rgb);
		vec3 ty = unpack_normal(texture(rock_normal, p.xz).rgb);
		vec3 tz = unpack_normal(texture(rock_normal, p.xy).rgb);
		tx = vec3(tx.xy + n.zy, abs(tx.z) * n.x);
		ty = vec3(ty.xy + n.xz, abs(ty.z) * n.y);
		tz = vec3(tz.xy + n.xy, abs(tz.z) * n.z);
		vec3 rn = normalize(tx.zyx * bw.x + ty.xzy * bw.y + tz.xyz * bw.z);
		albedo = mix(albedo, mix(ra, ra * macro * 2.2, 0.35), rock);
		rough = mix(rough, ro.g, rock);
		nw = normalize(mix(nw, rn, rock));
		ao_rock = mix(1.0, ro.r, rock);
	}

	ALBEDO = albedo;
	ROUGHNESS = rough;
	SPECULAR = mix(mix(0.15, g_spec, near), 0.4, rock);
	AO = min(ao_rock, cavity);
	AO_LIGHT_AFFECT = 0.25;
	NORMAL = normalize((VIEW_MATRIX * vec4(nw, 0.0)).xyz);
}
