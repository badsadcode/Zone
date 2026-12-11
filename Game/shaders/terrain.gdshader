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
uniform float rock_tile = 6.0;
uniform float near_full = 60.0;          // the materials alone closer than this (m)...
uniform float near_none = 320.0;         // ...the map art alone beyond this
uniform float macro_tint_scale = 1.0;    // scales every layer's tint (0: the materials' own colours)
uniform float detail_relief = 0.8;       // how much of the materials' normal maps is used
uniform float rock_from = 0.78;          // normal.y below which rock starts...
uniform float rock_full = 0.62;          // ...and takes over
const int CLASS_LAYER[8] = int[8](7, 1, 2, 0, 3, 0, 0, 0);   // water riverbed, forest duff, field fallow, rest grass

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

void sample_layer(int layer, vec2 xz, out vec3 alb, out vec3 nrm, out float rough) {
	vec3 uv = vec3(xz / layer_tile[layer], float(layer));
	alb = texture(layer_albedo, uv).rgb;
	nrm = unpack_normal(texture(layer_normal, uv).rgb);
	rough = texture(layer_rough, uv).r;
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
	float g_rough = 0.0, g_tint = 0.0;
	for (int k = 0; k < 4; k++) {
		ivec2 o = ivec2(k & 1, k >> 1);
		float w = (o.x == 1 ? f.x : 1.0 - f.x) * (o.y == 1 ? f.y : 1.0 - f.y);
		int layer = CLASS_LAYER[class_at(base + o) & 15];
		vec3 a; vec3 nm; float r;
		sample_layer(layer, xz, a, nm, r);
		g_alb += w * a; g_nrm += w * nm; g_rough += w * r; g_mean += w * layer_mean[layer]; g_tint += w * layer_tint[layer];
	}
	// Up close: the material, tinted toward the map's local colour (the basin's autumn patchwork survives) as much
	// as the layer allows (not under forest: there the map shows the canopy, not the ground).
	vec3 tint = clamp(macro / max(g_mean, vec3(0.03)), vec3(0.6), vec3(1.6));
	vec3 ground = mix(macro, g_alb * mix(vec3(1.0), tint, g_tint * macro_tint_scale), near);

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
		sample_layer(layer, xz, a, nm, r);
		albedo = mix(albedo, mix(layer_mean[layer], a, near), line);
		nrm = mix(nrm, nm, line);
		rough = mix(rough, r, line);
	}
	rough = mix(0.9, rough, near);
	vec3 nw = to_world(normalize(mix(vec3(0.0, 0.0, 1.0), normalize(nrm), near * detail_relief)), n);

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
