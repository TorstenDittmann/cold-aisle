// A steel cabinet drawn on a plain box: UPS strings, chillers, lockers, desk pedestals.
// Doors with seams and handles, louvred vents top and bottom, a plinth, and on the first
// door of each long side a small controller with a lit display.
shader_type spatial;

uniform vec3 colour : source_color = vec3(0.2, 0.21, 0.23);
uniform vec3 size = vec3(1.2, 2.0, 0.9);
uniform float door = 0.62;       // target door width
uniform float vents = 1.0;       // 0 = none (furniture), 1 = louvres top and bottom
uniform float panel = 1.0;       // 1 = a controller on the first door
uniform vec3 lamp : source_color = vec3(0.1, 1.0, 0.35);
uniform float seed = 0.0;

varying vec3 lp;
varying vec3 ln;

float h1(float n) { return fract(sin(n * 127.1) * 43758.5453); }
float h2(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

float line(float d, float w, float px) {
	return clamp((w - abs(d)) / px + 0.5, 0.0, 1.0) * min(1.0, 2.0 * w / px + 0.25);
}

void vertex() {
	lp = VERTEX;
	ln = abs(NORMAL);
}

void fragment() {
	vec3 alb = colour;
	vec3 em = vec3(0.0);
	float rough = 0.5;
	float metal = 0.45;
	float v = lp.y + size.y * 0.5;
	if (ln.y < 0.7) {
		bool on_x = ln.z > ln.x;             // this face runs along local x
		float w = on_x ? size.x : size.z;
		float u = (on_x ? lp.x : lp.z) + w * 0.5;
		float pu = max(fwidth(u), 0.0004);
		float pv = max(fwidth(v), 0.0004);
		float n = max(1.0, floor(w / door + 0.5));
		float dw = w / n;
		float di = floor(u / dw);
		float du = (fract(u / dw) - 0.5) * dw;
		float id = di + seed * 7.0 + (on_x ? 0.0 : 31.0);
		alb *= 0.9 + 0.2 * h1(id);
		// door seams and the gap under the top
		float seam = line(abs(du) - dw * 0.5, 0.006, pu);
		seam = max(seam, line(v - (size.y - 0.06), 0.005, pv));
		// a pressed border on each door
		float inset = max(line(abs(du) - (dw * 0.5 - 0.05), 0.004, pu) * step(0.14, v) * step(v, size.y - 0.12),
			(line(v - 0.14, 0.004, pv) + line(v - (size.y - 0.12), 0.004, pv)) * step(abs(du), dw * 0.5 - 0.05));
		alb *= 1.0 - 0.3 * inset;
		// louvres
		float fine = smoothstep(0.02, 0.006, pv);
		float in_u = step(abs(du), dw * 0.5 - 0.09);
		float top = step(size.y * 0.76, v) * step(v, size.y * 0.9);
		float low = step(0.2, v) * step(v, 0.2 + size.y * 0.1);
		float lou = smoothstep(0.2, 0.5, abs(fract(v / 0.028) - 0.5) * 2.0);
		float vent = (top + low) * in_u * vents;
		alb = mix(alb, colour * mix(0.5, mix(0.18, 0.95, lou), fine), vent);
		// handle: a short upright bar by the opening edge
		float handle = step(abs(du - (dw * 0.5 - 0.075)), 0.011) * step(abs(v - size.y * 0.52), 0.08) * step(0.9, size.y) * step(vent, 0.5);
		alb = mix(alb, vec3(0.42, 0.43, 0.45), handle * smoothstep(0.04, 0.012, pu));
		// the controller
		if (panel > 0.5 && di < 0.5 && on_x) {
			vec2 c = vec2(du, v - size.y * 0.63);
			float box = step(abs(c.x), 0.11) * step(abs(c.y), 0.075);
			alb = mix(alb, vec3(0.025), box);
			float scr = step(abs(c.x + 0.025), 0.065) * step(abs(c.y - 0.015), 0.04);
			float rows = step(0.35, fract(c.y * 55.0)) * step(h2(vec2(floor(c.x * 70.0), floor(c.y * 55.0)) + seed), 0.55);
			em += vec3(0.1, 0.75, 0.7) * scr * (0.25 + 0.75 * rows * smoothstep(0.012, 0.004, pu)) * 1.6;
			for (int k = 0; k < 3; k++) {
				vec2 q = c - vec2(-0.07 + float(k) * 0.035, -0.05);
				float dot_ = smoothstep(0.011 + pu, 0.004, length(q));
				vec3 lc = k == 2 ? lamp : vec3(0.1, 1.0, 0.35);
				em += lc * dot_ * 2.5 * (k == 1 ? step(0.5, fract(TIME * 0.7 + seed)) : 1.0);
			}
		}
		// a hazard label and a rating plate, here and there
		float tag = step(0.6, h1(id * 3.3)) * step(abs(du + dw * 0.18), 0.05) * step(abs(v - size.y * 0.36), 0.04) * step(0.9, size.y);
		alb = mix(alb, mix(vec3(0.7, 0.55, 0.05), vec3(0.03), step(0.5, fract((du + v) * 40.0)) * smoothstep(0.012, 0.004, pu)), tag);
		alb *= 1.0 - 0.6 * seam;
		// plinth, and scuffs along the bottom
		alb = mix(alb, vec3(0.02), step(v, 0.08));
		alb *= 1.0 - 0.3 * smoothstep(0.45, 0.08, v) * h2(vec2(floor(u * 30.0), 3.0));
		rough = mix(0.5, 0.75, vent);
	} else {
		// top: a lip and dust
		float edge = max(line(abs(lp.x) - (size.x * 0.5 - 0.03), 0.01, max(fwidth(lp.x), 0.0004)), line(abs(lp.z) - (size.z * 0.5 - 0.03), 0.01, max(fwidth(lp.z), 0.0004)));
		alb *= 0.85 - 0.3 * edge;
		rough = 0.8;
	}
	ALBEDO = alb;
	EMISSION = em;
	ROUGHNESS = rough;
	METALLIC = metal;
	SPECULAR = 0.45;
}
