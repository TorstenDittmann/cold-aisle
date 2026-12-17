// The lens. The picture leans towards two short ramps, cold steel blue for almost everything
// and emergency red for whatever is warm, but most of the colour that was there stays, then dithered on the big-pixel grid, with fringing
// at the edges, a vignette, film grain and the eyelid.
shader_type canvas_item;

uniform sampler2D screen_tex : hint_screen_texture, filter_linear;
uniform float fringe = 0.0018;
uniform float vignette = 0.42;
uniform float grain = 0.05;
uniform float contrast = 1.08;
uniform float pixel_rows = 240.0;   // grain and dither are locked to the big pixels
uniform float steps = 13.0;         // shades in each ramp
uniform float keep = 0.6;           // how much of the original colour survives the grade
uniform float dread = 0.0;          // 0..1: the night getting worse
uniform float lid = 0.0;            // 0 = eye open, 1 = eye closed
uniform float noise = 0.0;          // 0..1 signal loss, used when you are caught
uniform float gamma = 1.0;          // the player's brightness setting: above 1 lifts the dark

float h2(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

// 4 x 4 ordered dither, 0..1
float bayer4(vec2 p) {
	vec2 q = mod(p, 4.0);
	float x = q.x;
	float y = q.y;
	float v = mod(x, 2.0) * 8.0 + mod(y + x, 2.0) * 4.0;       // 2 x 2 pattern, coarse bits
	float x2 = floor(x * 0.5);
	float y2 = floor(y * 0.5);
	v += mod(x2, 2.0) * 2.0 + mod(y2 + x2, 2.0);               // and the fine bits
	return (v + 0.5) / 16.0;
}

vec3 ramp(float t, vec3 a, vec3 b, vec3 c, vec3 d, vec3 e) {
	t = clamp(t, 0.0, 1.0) * 4.0;
	vec3 lo = mix(a, b, clamp(t, 0.0, 1.0));
	lo = mix(lo, c, clamp(t - 1.0, 0.0, 1.0));
	lo = mix(lo, d, clamp(t - 2.0, 0.0, 1.0));
	return mix(lo, e, clamp(t - 3.0, 0.0, 1.0));
}

void fragment() {
	vec2 uv = SCREEN_UV;
	vec2 d = uv - 0.5;
	float aspect = SCREEN_PIXEL_SIZE.y / SCREEN_PIXEL_SIZE.x;
	vec2 cell = floor(uv * vec2(pixel_rows * aspect, pixel_rows));
	vec2 k = d * dot(d, d) * fringe * 4.0;
	vec3 c = vec3(texture(screen_tex, uv - k).r, texture(screen_tex, uv).g, texture(screen_tex, uv + k).b);
	c = max((c - 0.5) * contrast + 0.5, vec3(0.0));
	c = pow(c, vec3(1.0 / gamma));
	c *= 1.0 - (vignette + 0.2 * dread) * smoothstep(0.3, 1.1, length(d * vec2(aspect, 1.0)) * 1.15);
	float n = h2(cell + floor(TIME * 12.0) * 31.7);
	float l = dot(c, vec3(0.2126, 0.7152, 0.0722));
	c += (n - 0.5) * (grain + 0.05 * dread) * (1.0 - abs(l - 0.5));
	c = mix(c, vec3(h2(cell * 1.3 + TIME * 91.0)) * 0.5, noise * step(h2(vec2(cell.y, floor(TIME * 20.0))), noise + 0.3));

	// how warm the pixel is decides which ramp it lands on
	float hi = max(c.r, max(c.g, c.b));
	float warm = smoothstep(0.1, 0.42, (c.r - max(c.g, c.b)) / (hi + 0.03));
	// brightness, bent so the dark end gets most of the shades, then cut to a few with dither
	float t = pow(clamp(max(l, hi * 0.72), 0.0, 1.0), 0.62);
	float b = bayer4(cell);
	t = floor(t * steps + b) / steps;
	warm = floor(warm * 3.0 + b) / 3.0;
	vec3 teal = ramp(t, vec3(0.01, 0.014, 0.02), vec3(0.05, 0.085, 0.11), vec3(0.17, 0.27, 0.32), vec3(0.5, 0.64, 0.68), vec3(0.92, 0.97, 0.98));
	vec3 red = ramp(t, vec3(0.022, 0.008, 0.008), vec3(0.24, 0.022, 0.02), vec3(0.7, 0.085, 0.045), vec3(1.0, 0.36, 0.14), vec3(1.0, 0.86, 0.68));
	vec3 g = mix(teal, red, warm);
	// a little of what was there, cut to the same number of shades
	vec3 orig = floor(c * steps * 2.0 + b) / (steps * 2.0);
	c = mix(g, orig, keep);

	// eyelid: the frame closes to a line
	float open = 1.0 - lid;
	float h = open * open * (3.0 - 2.0 * open) * 0.5;
	float bow = 0.12 * lid * (1.0 - pow(abs(d.x) * 2.0, 2.0));
	float e = abs(d.y) - (h + bow * h * 2.0);
	c *= mix(1.0, smoothstep(0.012, -0.012, e), step(0.001, lid));
	COLOR = vec4(clamp(c, 0.0, 1.0), 1.0);
}
