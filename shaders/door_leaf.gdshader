// A badge door: steel leaf with pressed panels, a kick plate, a narrow wired-glass window
// and a push plate. Drawn on a plain box, in the box's own space so it slides with the door.
shader_type spatial;

uniform vec3 colour : source_color = vec3(0.1, 0.105, 0.115);
uniform float along_x = 1.0;
uniform float glow = 0.25;     // light showing through the window

varying vec3 lp;
varying vec3 ln;

float line(float d, float w, float px) {
	return clamp((w - abs(d)) / px + 0.5, 0.0, 1.0) * min(1.0, 2.0 * w / px + 0.25);
}

float h2(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

void vertex() {
	lp = VERTEX;
	ln = abs(NORMAL);
}

void fragment() {
	float u = mix(lp.z, lp.x, along_x);
	float face = mix(ln.x, ln.z, along_x);
	float v = lp.y + 1.05;
	float pu = max(fwidth(u), 0.0004);
	float pv = max(fwidth(v), 0.0004);
	vec3 alb = colour;
	vec3 em = vec3(0.0);
	float rough = 0.45;
	float metal = 0.6;
	if (face > 0.7) {
		// two pressed panels, an edge all round
		float px = max(pu, pv);
		float edge = max(line(abs(u) - 0.5, 0.02, pu), max(line(v - 0.03, 0.03, pv), line(v - 2.07, 0.03, pv)));
		vec2 q = vec2(abs(u), abs(v - 1.38) - 0.0);
		float upper = max(line(abs(u) - 0.4, 0.007, pu) * step(abs(v - 1.5), 0.42), line(abs(v - 1.5) - 0.42, 0.007, pv) * step(abs(u), 0.4));
		float lower = max(line(abs(u) - 0.4, 0.007, pu) * step(abs(v - 0.62), 0.3), line(abs(v - 0.62) - 0.3, 0.007, pv) * step(abs(u), 0.4));
		alb *= 1.0 - 0.5 * max(upper, lower);
		alb = mix(alb, colour * 1.9, edge * 0.5);
		// kick plate: brushed, scuffed
		float kick = step(v, 0.24) * step(abs(u), 0.52);
		alb = mix(alb, vec3(0.2, 0.205, 0.21) * (0.75 + 0.35 * h2(vec2(floor(u * 140.0), floor(v * 9.0)))), kick);
		// window: a tall slit of wired glass
		float win = step(abs(u - 0.3), 0.055) * step(abs(v - 1.5), 0.3);
		float wire = max(line(fract((u + v) * 22.0) - 0.5, 0.06, px * 22.0), line(fract((u - v) * 22.0) - 0.5, 0.06, px * 22.0));
		alb = mix(alb, vec3(0.02, 0.03, 0.035), win);
		em = vec3(0.35, 0.6, 0.62) * win * glow * (1.0 - 0.6 * wire * smoothstep(0.02, 0.006, px));
		float frame = max(line(abs(u - 0.3) - 0.055, 0.01, pu) * step(abs(v - 1.5), 0.31), line(abs(v - 1.5) - 0.3, 0.01, pv) * step(abs(u - 0.3), 0.065));
		alb = mix(alb, vec3(0.03), frame);
		// push plate
		float plate = step(abs(u + 0.4), 0.05) * step(abs(v - 1.1), 0.13);
		alb = mix(alb, vec3(0.34, 0.35, 0.36), plate);
		rough = mix(0.45, 0.3, max(kick, plate));
		rough = mix(rough, 0.1, win);
	}
	ALBEDO = alb;
	EMISSION = em;
	ROUGHNESS = rough;
	METALLIC = metal;
	SPECULAR = 0.5;
}
