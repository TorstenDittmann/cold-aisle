// The air around the figure. An upright card that always faces the camera, standing just in
// front of it, that redraws what is behind it a little out of place: the shimmer over a
// lighter's flame. The figure is flat black, so the warp shows as its outline wavering and the
// lit aisle behind it bending.
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled, skip_vertex_transform;

uniform float strength = 1.0;
uniform sampler2D screen_tex : hint_screen_texture, filter_linear, repeat_disable;

const float W = 2.4;      // card width, metres
const float H = 3.8;      // card height
const float Y0 = -0.4;    // card bottom, below the floor so the feet are inside it
const float PUSH = 0.45;  // towards the camera, so the figure's own edges are behind it

varying float depth;

void vertex() {
	vec3 centre = MODEL_MATRIX[3].xyz;
	vec3 to_cam = CAMERA_POSITION_WORLD - centre;
	to_cam.y = 0.0;
	vec3 fwd = length(to_cam) > 0.001 ? normalize(to_cam) : vec3(0.0, 0.0, 1.0);
	vec3 right = normalize(cross(vec3(0.0, 1.0, 0.0), fwd));
	vec3 world = centre + right * (UV.x - 0.5) * W + vec3(0.0, Y0 + (1.0 - UV.y) * H, 0.0) + fwd * PUSH;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	depth = -VERTEX.z;
}

float hash(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y) * 2.0 - 1.0;
}

float fbm(vec2 p) {
	return noise(p) * 0.6 + noise(p * 2.13 + 7.1) * 0.3 + noise(p * 4.37 + 3.3) * 0.1;
}

float seg(vec2 p, vec2 a, vec2 b, float r) {
	vec2 pa = p - a;
	vec2 ba = b - a;
	return length(pa - ba * clamp(dot(pa, ba) / dot(ba, ba), 0.0, 1.0)) - r;
}

// distance in metres from the figure's outline, seen from the front: body, head, two arms
float body(vec2 p) {
	float d = seg(p, vec2(0.0, 0.19), vec2(0.0, 1.67), 0.19);
	d = min(d, length(p - vec2(0.0, 2.0)) - 0.13);
	d = min(d, seg(p, vec2(-0.26, 0.75), vec2(-0.26, 1.65), 0.055));
	d = min(d, seg(p, vec2(0.26, 0.75), vec2(0.26, 1.65), 0.055));
	return d;
}


void fragment() {
	vec2 p = vec2((UV.x - 0.5) * W, Y0 + (1.0 - UV.y) * H);
	float s = body(p);
	// fine ripples rising off the whole outline, more of it above the head
	float near = smoothstep(0.32, 0.0, s);
	float above = smoothstep(0.42, 0.0, abs(p.x)) * smoothstep(1.7, 2.15, p.y) * smoothstep(3.3, 2.4, p.y);
	float mask = max(near, above);
	vec2 q = vec2(p.x * 9.0, p.y * 6.0 - TIME * 3.2);
	vec2 d = vec2(fbm(q), fbm(q + 11.0) * 0.4) * 0.045 * mask;

	// never cut a hard line at the edge of the card
	float edge = smoothstep(0.0, 0.08, UV.x) * smoothstep(1.0, 0.92, UV.x) * smoothstep(0.0, 0.05, UV.y) * smoothstep(1.0, 0.95, UV.y);
	mask *= edge;
	if (mask < 0.003) {
		discard;
	}
	// at a distance a few centimetres is less than a pixel, so it is allowed to grow with distance
	float far = clamp(depth / 6.0, 1.0, 2.6) * strength;
	vec2 per_m = vec2(PROJECTION_MATRIX[0][0], PROJECTION_MATRIX[1][1]) * 0.5 / max(depth, 0.1);
	vec2 off = vec2(d.x, -d.y) * per_m * far;
	vec3 c = texture(screen_tex, SCREEN_UV + off).rgb;
	ALBEDO = c;
	ALPHA = clamp(mask * 1.6, 0.0, 1.0);
}
