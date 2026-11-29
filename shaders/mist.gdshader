// A slice of the air. A few of these stand across the aisle ahead of you, and together they
// are the haze: faint where a strip light is on, bright inside the cone of the torch.
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;

uniform vec3 colour : source_color = vec3(0.45, 0.78, 0.8);
uniform vec2 size = vec2(2.2, 2.6);
uniform float lit = 1.0;      // how much ordinary light reaches this slice
uniform float torch = 0.0;    // 1 while the torch is on
uniform float amount = 1.0;   // thicker as the night goes on
uniform float seed = 0.0;
uniform float edge = 0.0;     // 1 = soft sides

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;

varying vec3 vp;

// 0 where something solid stands just behind this bit of air, so it never shows a cut edge
float soft(vec2 suv, mat4 inv_proj, float reach) {
	float d = texture(depth_tex, suv).r;
	vec4 v = inv_proj * vec4(vec3(suv, d) * 2.0 - 1.0, 1.0);
	return clamp((-v.z / v.w + vp.z) / reach, 0.0, 1.0);
}

float h2(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

float vn(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(h2(i), h2(i + vec2(1.0, 0.0)), f.x), mix(h2(i + vec2(0.0, 1.0)), h2(i + vec2(1.0, 1.0)), f.x), f.y);
}

void vertex() {
	vp = (MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	float dist = length(vp);
	vec2 p = UV * size;
	float n = vn(p * 0.8 + vec2(TIME * 0.045 + seed, seed * 1.7)) * 0.62 + vn(p * 2.1 - vec2(TIME * 0.07, seed * 3.1 - TIME * 0.02)) * 0.38;
	float a = smoothstep(0.4, 0.82, n);
	// between two rows of racks the slice has no sides to hide; in the open it fades out
	a *= mix(1.0, smoothstep(0.0, 0.3, UV.x) * smoothstep(1.0, 0.7, UV.x), edge) * smoothstep(0.0, 0.45, UV.y) * smoothstep(1.0, 0.55, UV.y);
	a *= mix(0.5, 1.0, UV.y);                                   // it lies thicker near the floor
	a *= smoothstep(0.7, 2.6, dist) * smoothstep(17.0, 10.0, dist);  // never a wall in your face, never a pop far off
	float c = -normalize(vp).z;
	float beam = torch * smoothstep(0.84, 0.975, c) / (1.0 + dist * dist * 0.02);
	a *= soft(SCREEN_UV, INV_PROJECTION_MATRIX, 0.7);
	ALBEDO = colour * a * amount * (lit * 0.012 + beam * 0.4);
}
