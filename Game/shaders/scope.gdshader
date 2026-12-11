// The view through a magnifying scope (D27): black outside the lens, a soft ring, a fine crosshair.
shader_type canvas_item;

uniform float aspect = 1.777;
uniform float radius = 0.42;     // of the screen's height

void fragment() {
	vec2 p = (UV - 0.5) * vec2(aspect, 1.0);
	float r = length(p);
	float lens = 1.0 - smoothstep(radius - 0.01, radius, r);
	float ring = smoothstep(radius - 0.06, radius, r) * lens;
	float cross = (1.0 - smoothstep(0.0, 0.0012, abs(p.x))) + (1.0 - smoothstep(0.0, 0.0012, abs(p.y)));
	cross *= step(0.01, r) * lens;
	COLOR = vec4(0.0, 0.0, 0.0, max(max(1.0 - lens, ring * 0.7), clamp(cross, 0.0, 1.0) * 0.9));
}
