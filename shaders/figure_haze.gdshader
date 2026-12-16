// The air around the figure. An upright card that always faces the camera, standing just in
// front of it, that redraws what is behind it a little out of place: the shimmer over a
// lighter's flame. The figure is flat black, so the warp shows as its outline wavering and the
// lit aisle behind it bending. Ten looks to choose from (`variant`, 1 to 10); see haze.gd.
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled, skip_vertex_transform;

uniform int variant = 1;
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

vec2 outward(vec2 p) {
	vec2 e = vec2(0.01, 0.0);
	vec2 g = vec2(body(p + e.xy) - body(p - e.xy), body(p + e.yx) - body(p - e.yx));
	return length(g) > 1e-5 ? normalize(g) : vec2(0.0);
}

void fragment() {
	vec2 p = vec2((UV.x - 0.5) * W, Y0 + (1.0 - UV.y) * H);
	float s = body(p);
	float t = TIME;
	vec2 d = vec2(0.0);        // how far to look aside, in metres across the card
	float mask = 0.0;          // how much of this pixel is redrawn
	float dim = 0.0;           // light the air swallows (variant 9)
	float fray = 0.0;          // dark fringe at the outline (variant 7)
	float split = 0.0;         // colour separation (variant 5)
	vec2 torso = vec2(0.0, 1.2);
	float r = length(p - torso);

	if (variant == 1) {
		// over a lighter: fine ripples rising off the whole outline, more of it above the head
		float near = smoothstep(0.32, 0.0, s);
		float above = smoothstep(0.42, 0.0, abs(p.x)) * smoothstep(1.7, 2.15, p.y) * smoothstep(3.3, 2.4, p.y);
		mask = max(near, above);
		vec2 q = vec2(p.x * 9.0, p.y * 6.0 - t * 3.2);
		d = vec2(fbm(q), fbm(q + 11.0) * 0.4) * 0.045 * mask;
	} else if (variant == 2) {
		// a ring of moving water hugging the outline
		mask = smoothstep(0.16, 0.0, s) * smoothstep(-0.05, 0.0, s);
		float w = sin(s * 90.0 - t * 9.0 + noise(p * 6.0 + t) * 2.0);
		d = outward(p) * w * 0.035 * mask;
	} else if (variant == 3) {
		// a column of hot air off the head, widening as it climbs, like a candle with no flame
		float h = p.y - 1.85;
		float wide = 0.16 + max(h, 0.0) * 0.32;
		mask = smoothstep(wide, wide * 0.2, abs(p.x)) * smoothstep(-0.2, 0.15, h) * smoothstep(1.6, 0.9, h);
		mask = max(mask, smoothstep(0.1, 0.0, s) * 0.5);
		vec2 q = vec2(p.x * 5.0, p.y * 3.5 - t * 2.4);
		d = vec2(fbm(q), fbm(q * 1.3 + 5.0) * 0.5) * 0.09 * mask;
	} else if (variant == 4) {
		// space leans in toward it: the aisle behind bulges around the outline, breathing slowly
		float breathe = 0.75 + 0.25 * sin(t * 1.4);
		mask = smoothstep(0.75, 0.0, s);
		d = -outward(p) * 0.1 * smoothstep(0.75, 0.05, s) * breathe;
		d += vec2(noise(vec2(p.y * 4.0, t)), 0.0) * 0.012 * mask;
	} else if (variant == 5) {
		// heat haze that splits the light: red and blue come apart along the edge
		float near = smoothstep(0.34, 0.0, s);
		float above = smoothstep(0.4, 0.0, abs(p.x)) * smoothstep(1.7, 2.15, p.y) * smoothstep(3.2, 2.4, p.y);
		mask = max(near, above);
		vec2 q = vec2(p.x * 8.0, p.y * 5.0 - t * 2.6);
		d = vec2(fbm(q), fbm(q + 11.0) * 0.4) * 0.05 * mask;
		split = 0.035 * smoothstep(0.2, 0.0, abs(s - 0.02));
	} else if (variant == 6) {
		// a bad signal: bands of it slip sideways, in bursts
		mask = smoothstep(0.38, 0.05, s);
		float band = floor(p.y * 16.0);
		float tick = floor(t * 12.0);
		float burst = step(0.55, hash(vec2(floor(t * 2.5), 3.0)));
		float slip = hash(vec2(band, tick)) - 0.5;
		d = vec2(slip * 0.22 * burst + noise(vec2(band, t * 3.0)) * 0.015, 0.0) * mask;
	} else if (variant == 7) {
		// the outline boils: its edge frays in and out and leaves a dark fringe
		mask = smoothstep(0.12, 0.0, abs(s - 0.02));
		vec2 q = p * 22.0 + vec2(0.0, -t * 5.0);
		d = (outward(p) * fbm(q) + vec2(fbm(q + 4.0), fbm(q + 9.0)) * 0.4) * 0.06 * mask;
		fray = smoothstep(0.14, 0.0, s) * smoothstep(-0.02, 0.03, s) * (0.5 + 0.5 * noise(q * 0.6 + t * 4.0));
	} else if (variant == 8) {
		// the air turns slowly around it, like water down a drain
		float a = 0.42 * smoothstep(1.3, 0.1, r) * sin(t * 0.8);
		vec2 v = p - torso;
		vec2 turned = vec2(v.x * cos(a) - v.y * sin(a), v.x * sin(a) + v.y * cos(a));
		mask = smoothstep(1.3, 0.3, r);
		d = (turned - v) * 0.5 + vec2(noise(p * 6.0 + t), noise(p * 6.0 - t)) * 0.012 * mask;
	} else if (variant == 9) {
		// it is cold, not hot: the light near it thins and goes grey, and the air stirs slowly
		mask = smoothstep(0.85, 0.0, s);
		vec2 q = vec2(p.x * 4.0, p.y * 3.0 - t * 0.7);
		d = vec2(fbm(q), fbm(q + 3.0)) * 0.035 * mask;
		dim = 0.75 * smoothstep(0.85, 0.0, s);
	} else if (variant == 10) {
		// still, then a pulse: a ring of bent air goes out from it once a heartbeat
		float beat = fract(t / 1.7);
		float ring_r = beat * 2.4;
		float ring = exp(-pow((r - ring_r) / 0.12, 2.0)) * (1.0 - beat) * smoothstep(0.0, 0.08, beat);
		vec2 out_dir = r > 0.001 ? (p - torso) / r : vec2(0.0);
		float idle = smoothstep(0.18, 0.0, s);
		mask = max(ring, idle * 0.6);
		d = out_dir * ring * 0.13 + vec2(fbm(vec2(p.x * 9.0, p.y * 6.0 - t * 2.0)), 0.0) * 0.015 * idle;
	}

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
	vec2 dir = vec2(1.0, 0.0) * split * per_m.x * far;
	vec3 c;
	if (split > 0.0) {
		c = vec3(texture(screen_tex, SCREEN_UV + off + dir).r, texture(screen_tex, SCREEN_UV + off).g, texture(screen_tex, SCREEN_UV + off - dir).b);
	} else {
		c = texture(screen_tex, SCREEN_UV + off).rgb;
	}
	if (dim > 0.0) {
		float g = dot(c, vec3(0.3, 0.55, 0.15));
		c = mix(c, vec3(g) * 0.35, dim);
	}
	c *= 1.0 - fray * 0.9;
	ALBEDO = c;
	ALPHA = clamp(mask * 1.6, 0.0, 1.0);
}
