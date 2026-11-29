// The floor tile that lifts: an ordinary tile with hazard tape round its edge, two rings
// worn clean where the suction lifter goes, and a stencilled reference.
shader_type spatial;

varying vec3 lp;
varying vec3 ln;

float h2(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

void vertex() {
	lp = VERTEX;
	ln = abs(NORMAL);
}

void fragment() {
	vec3 alb = vec3(0.13, 0.135, 0.14);
	float rough = 0.45;
	float metal = 0.0;
	if (ln.y > 0.7) {
		vec2 p = lp.xz;
		float px = max(fwidth(p.x), fwidth(p.y));
		float m = max(abs(p.x), abs(p.y));
		alb *= 0.9 + 0.2 * h2(floor(p * 90.0)) * smoothstep(0.01, 0.003, px);
		// tape: yellow and black, scuffed through in places
		float tape = step(0.235, m) * step(m, 0.285);
		float stripe = step(0.5, fract((p.x + p.y) * 9.0));
		float worn = step(0.82, h2(floor(p * 26.0)));
		vec3 tcol = mix(vec3(0.03), vec3(0.72, 0.55, 0.04), mix(0.5, stripe, smoothstep(0.03, 0.01, px)));
		alb = mix(alb, tcol, tape * (1.0 - 0.7 * worn));
		// where the lifter's cups have been
		for (int i = 0; i < 2; i++) {
			float d = length(p - vec2(i == 0 ? -0.1 : 0.1, 0.0));
			float ring = smoothstep(0.012 + px, 0.0, abs(d - 0.055));
			alb = mix(alb, vec3(0.3, 0.31, 0.32), ring * 0.6);
		}
		// stencil
		float txt = step(abs(p.y - 0.16), 0.022) * step(abs(p.x), 0.13) * step(0.35, h2(vec2(floor(p.x * 60.0), 4.0)));
		alb = mix(alb, vec3(0.6, 0.6, 0.56), txt * 0.8 * smoothstep(0.012, 0.004, px));
	} else {
		// the edge of the tile: steel pan round a dense core
		alb = mix(vec3(0.3, 0.31, 0.33), vec3(0.42, 0.38, 0.3), step(abs(lp.y), 0.008));
		metal = 0.6;
	}
	ALBEDO = alb;
	ROUGHNESS = rough;
	METALLIC = metal;
}
