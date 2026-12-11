// Zone sky (D15): a gradient that follows the sun, a warm glow toward a low sun, the sun disc, drifting procedural
// clouds lit from the sun's side, and stars and a moon at night. Driven by AtmosphereController.
shader_type sky;

uniform vec3 sun_dir = vec3(0.0, 0.5, 0.8);
uniform vec3 moon_dir = vec3(0.0, 0.5, -0.8);
uniform vec3 zenith_day : source_color = vec3(0.26, 0.42, 0.66);
uniform vec3 horizon_day : source_color = vec3(0.70, 0.76, 0.80);
uniform vec3 zenith_night : source_color = vec3(0.012, 0.018, 0.04);
uniform vec3 horizon_night : source_color = vec3(0.04, 0.05, 0.08);
uniform vec3 sunset : source_color = vec3(1.0, 0.48, 0.22);
uniform vec3 sun_colour : source_color = vec3(1.0, 0.92, 0.82);
uniform float haze = 0.35;           // milkier horizon, wider sun glow
uniform float cloud_cover = 0.3;
uniform float cloud_darkness = 0.15;
uniform float cloud_scale = 0.9;
uniform vec2 cloud_offset = vec2(0.0);   // drift, advanced by the controller (wind)
uniform float exposure = 1.0;
uniform float flash = 0.0;                          // lightning: clouds lit from within (D16)
uniform vec3 flash_dir = vec3(0.0, 0.3, -1.0);      // toward the strike: the flash lights the clouds around it
uniform float surge = 0.0;                          // the surge's strength 0..1 (D16)
uniform vec3 surge_vein : source_color = vec3(1.0, 0.69, 0.44);

// Sin-free hashes (Dave Hoskins): sin() loses precision on GPUs at large inputs, which drew wedges into the clouds.
float hash(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

float hash3(vec3 p3) {
	p3 = fract(p3 * 0.1031);
	p3 += dot(p3, p3.zyx + 31.32);
	return fract((p3.x + p3.y) * p3.z);
}

float vnoise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), u.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), u.x), u.y);
}

float fbm(vec2 p) {
	float s = 0.0, a = 0.5;
	for (int i = 0; i < 6; i++) { s += a * vnoise(p); p = p * 2.03 + vec2(17.3, 9.1); a *= 0.5; }
	return s;
}

void sky() {
	vec3 d = normalize(EYEDIR);
	float day = smoothstep(-0.12, 0.25, sun_dir.y);
	float low = 1.0 - smoothstep(0.0, 0.35, abs(sun_dir.y + 0.03));   // the sun near the horizon

	// Base gradient, day blended to night.
	float up = clamp(d.y, 0.0, 1.0);
	float grad = pow(up, mix(0.45, 0.65, haze));
	vec3 col = mix(mix(horizon_night, zenith_night, grad), mix(horizon_day, zenith_day, grad), day);

	// Warm glow toward a low sun, strongest along the horizon.
	vec3 sun_flat = normalize(vec3(sun_dir.x, 0.0001, sun_dir.z));
	float toward = max(dot(normalize(vec3(d.x, 0.0, d.z)), sun_flat), 0.0);
	float horizon_band = exp(-max(d.y, 0.0) * 6.0);
	col = mix(col, sunset * mix(0.8, 1.2, day), low * horizon_band * pow(toward, 3.0) * 0.85);

	// Sun: disc and glow (wider in haze).
	float cs = dot(d, normalize(sun_dir));
	float disc = smoothstep(0.99955, 0.99975, cs);
	float glow = pow(max(cs, 0.0), mix(400.0, 60.0, haze)) * 0.6 + pow(max(cs, 0.0), 6.0) * 0.12 * haze;
	vec3 sun = sun_colour * (disc * 30.0 + glow) * smoothstep(-0.05, 0.02, sun_dir.y);

	// Moon and stars at night.
	float cm = dot(d, normalize(moon_dir));
	vec3 moon = vec3(0.75, 0.8, 0.9) * (smoothstep(0.99935, 0.9995, cm) * 3.0 + pow(max(cm, 0.0), 300.0) * 0.15);
	float night = 1.0 - smoothstep(-0.22, -0.06, sun_dir.y);   // stars only once the sun is well down
	vec3 stars = vec3(0.0);
	if (!AT_CUBEMAP_PASS && night > 0.0 && d.y > 0.0) {
		// Hash cells of the direction itself (a flat projection lined the stars up).
		vec3 cell = floor(d * 260.0);
		float h = hash3(cell);
		float twinkle = 0.7 + 0.3 * hash3(cell + 7.0);
		stars = vec3(smoothstep(0.9975, 1.0, h)) * twinkle * night * smoothstep(0.0, 0.2, d.y);
	}

	// Clouds: a layer seen through the dome, lit on the sun's side and dark underneath.
	float cover = 0.0;
	vec3 cloud = vec3(0.0);
	if (d.y > 0.0 && cloud_cover > 0.0) {
		vec2 p = d.xz / (d.y + 0.18) * cloud_scale + cloud_offset;
		float n = fbm(p);
		float threshold = 1.0 - cloud_cover;
		cover = smoothstep(threshold - 0.05, threshold + 0.25, n) * smoothstep(0.0, 0.12, d.y);
		float lit = clamp(n - fbm(p + sun_dir.xz * 0.35) + 0.5, 0.0, 1.0);   // brighter facing the sun
		// Lit side: sunlit by day (warm when the sun is low), faintly moonlit grey-blue at night.
		vec3 sunlit = mix(sun_colour * 1.05, sunset, low * 0.6);
		vec3 bright = mix(vec3(0.09, 0.1, 0.14), sunlit, day);
		vec3 dark = mix(col * 0.55, vec3(0.08, 0.085, 0.1), cloud_darkness);
		cloud = mix(dark, bright, lit * (1.0 - cloud_darkness * 0.8));
		cloud = mix(cloud, col, haze * 0.25);   // distant clouds melt into the haze
	}

	// Lightning lights the clouds from inside, blue-white, and brightens the whole sky a little.
	float around = pow(max(dot(d, normalize(flash_dir)), 0.0), 6.0) * 1.6 + 0.12;   // brightest near the strike
	cloud += vec3(0.75, 0.82, 1.0) * flash * around;
	col += vec3(0.5, 0.55, 0.7) * flash * around * 0.2;

	// The surge: glowing veins crawling through the clouds, pulsing with its strength.
	if (surge > 0.0 && d.y > 0.0) {
		// Two layers of fine, thin veins (the zero-crossings of noise), crawling at different speeds.
		vec2 q = d.xz / (d.y + 0.18) * 2.2 + cloud_offset * 0.5;
		float v1 = abs(fbm(q * 2.3 + vec2(TIME * 0.03, 0.0)) - 0.5);
		float v2 = abs(fbm(q * 4.1 - vec2(0.0, TIME * 0.05) + 9.7) - 0.5);
		float vein = (smoothstep(0.012, 0.0, v1) + 0.6 * smoothstep(0.008, 0.0, v2)) * smoothstep(0.0, 0.25, d.y);
		float throb = 0.75 + 0.25 * sin(TIME * 2.7 + q.x * 3.0);
		cloud += surge_vein * vein * surge * throb * 1.3;
		col += surge_vein * vein * surge * throb * 0.3;
	}

	vec3 sky = col + (sun + moon) * (1.0 - cover) + stars * (1.0 - cover);
	COLOR = mix(sky, cloud, cover) * exposure;

	// Below the horizon: the haze colour (fog covers the ground there anyway).
	if (d.y < 0.0) COLOR = mix(col, horizon_day * 0.5 * day + horizon_night * (1.0 - day), clamp(-d.y * 3.0, 0.0, 1.0)) * exposure;
}
