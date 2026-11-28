// Cold air coming up through a floor tile, or off a pipe: one upright card that always
// faces you, with noise climbing through it.
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;

uniform vec3 colour : source_color = vec3(0.55, 0.82, 0.85);
uniform float lit = 1.0;
uniform float torch = 0.0;
uniform float amount = 1.0;
uniform float seed = 0.0;

varying vec3 vp;

float h2(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

float vn(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(h2(i), h2(i + vec2(1.0, 0.0)), f.x), mix(h2(i + vec2(0.0, 1.0)), h2(i + vec2(1.0, 1.0)), f.x), f.y);
}

void vertex() {
	// turn about the upright axis only
	MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
		vec4(normalize(cross(vec3(0.0, 1.0, 0.0), INV_VIEW_MATRIX[2].xyz)), 0.0),
		vec4(0.0, 1.0, 0.0, 0.0),
		vec4(normalize(cross(INV_VIEW_MATRIX[0].xyz, vec3(0.0, 1.0, 0.0))), 0.0),
		MODEL_MATRIX[3]);
	vp = (MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	float up = 1.0 - UV.y;                       // 0 at the tile, 1 at the top
	float x = (UV.x - 0.5) * 2.0;
	float t = TIME * 0.55 + seed;
	// it leans and spreads as it climbs
	x += (vn(vec2(up * 2.2 - t * 0.7, seed)) - 0.5) * 0.9 * up;
	float width = mix(0.22, 0.95, sqrt(up));
	float body = smoothstep(width, width * 0.25, abs(x));
	float n = vn(vec2(x * 2.4 + seed, up * 3.6 - t * 1.6)) * 0.6 + vn(vec2(x * 5.0, up * 8.0 - t * 2.6)) * 0.4;
	float a = body * smoothstep(0.28, 0.72, n) * smoothstep(1.0, 0.25, up) * smoothstep(0.0, 0.06, up);
	// it comes in breaths
	a *= 0.35 + 0.65 * smoothstep(-0.2, 0.6, sin(TIME * 0.42 + seed * 6.0));
	float dist = length(vp);
	a *= smoothstep(0.5, 1.8, dist) * smoothstep(20.0, 12.0, dist);
	float c = -normalize(vp).z;
	float beam = torch * smoothstep(0.84, 0.975, c) / (1.0 + dist * dist * 0.02);
	ALBEDO = colour * a * amount * (lit * 0.3 + beam * 0.9);
}
