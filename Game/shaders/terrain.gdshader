// Zone terrain (D14): the map art's colour, per-class ground detail up close, crisp roads and rail, rock on slopes.
// Layer order of the detail arrays: grass, forest_floor, soil, marsh, gravel, asphalt, dirt_track, riverbed
// (tools/groundgen/groundgen.py). Land classes: water, forest, field, meadow, marsh, orchard, built (the tracer).
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D macro_colour : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D surface : filter_linear, repeat_disable;          // R class|road class, G road dist, B rail dist
uniform sampler2DArray detail_albedo : filter_linear_mipmap_anisotropic, repeat_enable;  // greyscale detail, 0.5 = neutral
uniform sampler2DArray detail_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray detail_rough : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rock_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rock_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rock_orm : filter_linear_mipmap_anisotropic, repeat_enable;

uniform float world_size = 8192.0;
uniform float surface_cell = 4.0;
uniform float surface_texels = 2048.0;
uniform float detail_tile = 4.0;          // metres per detail texture repeat
uniform float rock_tile = 6.0;
uniform float detail_strength = 1.0;      // 0: the map art alone
uniform float detail_near = 25.0;         // full detail closer than this (m)...
uniform float detail_far = 220.0;         // ...none beyond this
uniform float rock_from = 0.78;           // normal.y below which rock starts...
uniform float rock_full = 0.62;           // ...and takes over
uniform vec3 asphalt_colour : source_color = vec3(0.30, 0.30, 0.29);
uniform vec3 track_colour : source_color = vec3(0.45, 0.39, 0.31);
uniform vec3 ballast_colour : source_color = vec3(0.33, 0.31, 0.29);
// Land class → detail layer: water→riverbed, forest→forest floor, field→soil, meadow→grass, marsh→marsh,
// orchard→grass, built→grass (villages are mostly gardens and yards; paths are roads).
const int CLASS_LAYER[8] = int[8](7, 1, 2, 0, 3, 0, 0, 0);
uniform float detail_contrast = 0.55;     // how much the detail changes the colour's brightness
uniform float detail_relief = 0.5;        // how much of the detail normal is used

varying vec3 world_pos;
varying vec3 world_normal;

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

vec3 unpack_normal(vec3 t) { return t * 2.0 - 1.0; }

// Tangent-space detail normal (OpenGL: green = image up = -Z in the world) onto the ground's normal.
vec3 detail_to_world(vec3 tn, vec3 n) {
	vec3 t = normalize(vec3(1.0, 0.0, 0.0) - n * n.x);
	vec3 b = normalize(vec3(0.0, 0.0, -1.0) + n * n.z);
	return normalize(t * tn.x + b * tn.y + n * tn.z);
}

int class_at(ivec2 texel) {
	ivec2 c = clamp(texel, ivec2(0), ivec2(int(surface_texels) - 1));
	return int(texelFetch(surface, c, 0).r * 255.0 + 0.5);
}

void fragment() {
	vec3 n = normalize(world_normal);
	vec2 xz = world_pos.xz;
	vec3 macro = texture(macro_colour, xz / world_size + 0.5).rgb;

	// Surface map: distances filtered, classes blended over the four nearest cells.
	vec2 st = (xz + world_size * 0.5) / surface_cell;
	vec3 surf = texture(surface, (st + 0.5) / surface_texels).rgb;
	float road_d = (surf.g * 255.0 - 128.0) / 4.0;
	float rail_d = (surf.b * 255.0 - 128.0) / 4.0;
	ivec2 base = ivec2(floor(st));
	vec2 f = fract(st);
	vec2 duv = xz / detail_tile;
	vec3 d_alb = vec3(0.0);
	vec3 d_nrm = vec3(0.0);
	float d_rough = 0.0;
	for (int k = 0; k < 4; k++) {
		ivec2 o = ivec2(k & 1, k >> 1);
		float w = (o.x == 1 ? f.x : 1.0 - f.x) * (o.y == 1 ? f.y : 1.0 - f.y);
		float layer = float(CLASS_LAYER[class_at(base + o) & 15]);
		d_alb += w * texture(detail_albedo, vec3(duv, layer)).rgb;
		d_nrm += w * unpack_normal(texture(detail_normal, vec3(duv, layer)).rgb);
		d_rough += w * texture(detail_rough, vec3(duv, layer)).r;
	}

	// Ground colour: the map art, its brightness modulated by the detail.
	vec3 albedo = macro;
	float rough = 0.9;

	// Roads (asphalt or a dirt track) and the rail's ballast, with soft edges a few decimetres wide.
	int road_class = class_at(base) >> 4;
	float road = 1.0 - smoothstep(-0.4, 0.4, road_d);
	if (road > 0.0) {
		float layer = road_class == 3 ? 6.0 : 5.0;
		vec3 col = road_class == 3 ? track_colour : asphalt_colour;
		albedo = mix(albedo, col, road);
		d_alb = mix(d_alb, texture(detail_albedo, vec3(duv, layer)).rgb, road);
		d_nrm = mix(d_nrm, unpack_normal(texture(detail_normal, vec3(duv, layer)).rgb), road);
		d_rough = mix(d_rough, texture(detail_rough, vec3(duv, layer)).r, road);
	}
	float rail = 1.0 - smoothstep(-0.3, 0.3, rail_d);
	if (rail > 0.0) {
		albedo = mix(albedo, ballast_colour, rail);
		d_alb = mix(d_alb, texture(detail_albedo, vec3(duv, 4.0)).rgb, rail);
		d_nrm = mix(d_nrm, unpack_normal(texture(detail_normal, vec3(duv, 4.0)).rgb), rail);
	}

	// Detail fades with distance (no tiling from afar; the map art carries the far view).
	float near = (1.0 - smoothstep(detail_near, detail_far, length(VERTEX))) * detail_strength;
	albedo *= mix(vec3(1.0), d_alb * 2.0, near * detail_contrast);
	rough = mix(rough, d_rough, near);
	vec3 nw = detail_to_world(normalize(mix(vec3(0.0, 0.0, 1.0), normalize(d_nrm), near * detail_relief)), n);

	// Rock on steep ground: triplanar (whiteout blend), tinted a little toward the map's colour.
	float rock = 1.0 - smoothstep(rock_full, rock_from, n.y);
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
		AO = mix(1.0, ro.r, rock);
	}

	ALBEDO = albedo;
	ROUGHNESS = rough;
	NORMAL = normalize((VIEW_MATRIX * vec4(nw, 0.0)).xyz);
}
