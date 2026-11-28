// A shipping crate on a plain box: boards with gaps between them, battens round every
// edge, nail heads, a stencil and a paper label.
shader_type spatial;

uniform vec3 colour : source_color = vec3(0.36, 0.28, 0.17);
uniform vec3 size = vec3(1.0, 1.0, 1.0);
uniform float seed = 0.0;

varying vec3 lp;
varying vec3 ln;

float h2(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

float vn(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(h2(i), h2(i + vec2(1.0, 0.0)), f.x), mix(h2(i + vec2(0.0, 1.0)), h2(i + vec2(1.0, 1.0)), f.x), f.y);
}

float line(float d, float w, float px) {
	return clamp((w - abs(d)) / px + 0.5, 0.0, 1.0) * min(1.0, 2.0 * w / px + 0.25);
}

void vertex() {
	lp = VERTEX;
	ln = abs(NORMAL);
}

void fragment() {
	vec2 uv;
	vec2 sz;
	float face;
	if (ln.y > 0.7) { uv = lp.xz; sz = size.xz; face = 2.0; }
	else if (ln.z > ln.x) { uv = lp.xy; sz = size.xy; face = 0.0; }
	else { uv = lp.zy; sz = size.zy; face = 1.0; }
	vec2 p = uv + sz * 0.5;
	float px = max(max(fwidth(p.x), fwidth(p.y)), 0.0004);
	// boards run the long way; each a slightly different brown, with grain
	float board = 0.14;
	float bi = floor(p.y / board);
	float by = (fract(p.y / board) - 0.5) * board;
	vec3 alb = colour * (0.8 + 0.4 * h2(vec2(bi, face + seed)));
	alb *= 0.88 + 0.24 * vn(vec2(p.x * 3.0 + bi * 7.0, p.y * 60.0)) * smoothstep(0.02, 0.005, px);
	alb *= 1.0 - 0.75 * line(abs(by) - board * 0.5, 0.005, px);
	// battens round the edge of every face, and one across the middle of the big ones
	float bw = 0.07;
	float edge = max(step(sz.x * 0.5 - bw, abs(uv.x)), step(sz.y * 0.5 - bw, abs(uv.y)));
	float mid = step(abs(uv.x), bw * 0.5) * step(0.9, sz.x);
	float batten = max(edge, mid);
	vec3 bcol = colour * 1.25 * (0.9 + 0.2 * vn(p * vec2(40.0, 3.0)));
	alb = mix(alb, bcol, batten);
	float lipe = max(line(abs(uv.x) - (sz.x * 0.5 - bw), 0.004, px) * step(abs(uv.y), sz.y * 0.5 - bw), line(abs(uv.y) - (sz.y * 0.5 - bw), 0.004, px) * step(abs(uv.x), sz.x * 0.5 - bw));
	alb *= 1.0 - 0.5 * lipe;
	// nails in the battens
	vec2 nq = fract(p / 0.14) - 0.5;
	alb = mix(alb, vec3(0.05), batten * smoothstep(0.1, 0.04, length(nq)) * smoothstep(0.012, 0.003, px) * 0.8);
	// stencil: a block of unreadable letters and an arrow, on the sides
	if (face < 1.5) {
		vec2 s = uv - vec2(-sz.x * 0.12, sz.y * 0.1);
		float txt = step(abs(s.x), sz.x * 0.2) * step(abs(s.y), 0.045) * step(0.3, h2(vec2(floor(s.x * 38.0), face + seed)));
		alb = mix(alb, vec3(0.04), txt * (1.0 - batten) * 0.8);
		vec2 l = uv - vec2(sz.x * 0.22, -sz.y * 0.16);
		float label = step(abs(l.x), 0.085) * step(abs(l.y), 0.06) * (1.0 - batten);
		float rows = step(0.45, fract(l.y * 45.0)) * step(abs(l.x), 0.07) * smoothstep(0.01, 0.003, px);
		alb = mix(alb, mix(vec3(0.6, 0.59, 0.54), vec3(0.12), rows * 0.8), label);
	}
	// worn pale at the corners, dark at the floor
	alb *= 1.0 - 0.35 * smoothstep(0.25, 0.0, lp.y + size.y * 0.5) * step(ln.y, 0.7);
	ALBEDO = alb;
	ROUGHNESS = 0.9;
	SPECULAR = 0.2;
}
