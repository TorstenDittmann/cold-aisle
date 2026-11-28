// The body of a rack: sides, top and back. A plinth, a top cap, a seam where each cabinet
// meets the next, and on the back a full-height door of louvres with a latch.
shader_type spatial;

uniform vec3 colour : source_color = vec3(0.06, 0.06, 0.065);
uniform float pitch = 0.62;     // one cabinet
uniform float along_x = 0.0;    // 1 when the row runs east-west

varying vec3 wp;
varying vec3 wn;

float h1(float n) { return fract(sin(n * 127.1) * 43758.5453); }

float line(float d, float w, float px) {
	return clamp((w - abs(d)) / px + 0.5, 0.0, 1.0) * min(1.0, 2.0 * w / px + 0.25);
}

void vertex() {
	wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	wp.y = abs(wp.y);
	wn = abs(normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz));
}

void fragment() {
	float run = mix(wp.z, wp.x, along_x);          // along the row
	float face = mix(wn.x, wn.z, along_x);         // 1 on the long faces (front and back)
	float v = wp.y;
	float pv = max(fwidth(v), 0.0004);
	float pr = max(fwidth(run), 0.0004);
	float cab = floor(run / pitch);
	float fr = (fract(run / pitch) - 0.5) * pitch;
	vec3 alb = colour * (0.8 + 0.4 * h1(cab * 3.1 + 2.0));
	float rough = 0.55;
	float metal = 0.3;
	if (wn.y < 0.7 && face > 0.7) {
		// back door: frame, louvres, a latch
		float inside = step(abs(fr), pitch * 0.5 - 0.035) * step(0.1, v) * step(v, 2.04);
		float lou = smoothstep(0.25, 0.5, abs(fract(v / 0.032) - 0.5) * 2.0);
		float fine = smoothstep(0.02, 0.006, pv);
		alb = mix(alb * 1.5, alb * mix(0.62, mix(0.3, 1.0, lou), fine), inside);
		float latch = step(abs(fr - pitch * 0.36), 0.012) * step(abs(v - 1.05), 0.09);
		alb = mix(alb, vec3(0.3, 0.31, 0.33), latch * smoothstep(0.03, 0.01, pr));
		// the odd cabinet with a label or a strip of tape on the back
		float tag = step(0.86, h1(cab * 7.7)) * step(abs(fr + 0.1), 0.07) * step(abs(v - 1.62), 0.035);
		alb = mix(alb, vec3(0.5, 0.47, 0.3), tag);
		rough = mix(0.5, 0.7, inside);
	}
	// where one cabinet ends and the next begins
	float seam = line(abs(fr) - pitch * 0.5, 0.005, pr) * step(wn.y, 0.7) * step(0.7, face);
	seam = max(seam, line(abs(fr) - pitch * 0.5, 0.005, pr) * step(0.7, wn.y));
	alb *= 1.0 - 0.7 * seam;
	// plinth and top cap
	float plinth = step(v, 0.07) * step(wn.y, 0.7);
	alb = mix(alb, vec3(0.018), plinth);
	float cap = line(v - 2.1, 0.02, pv) * step(wn.y, 0.7);
	alb = mix(alb, colour * 2.2, cap * 0.6);
	ALBEDO = alb;
	ROUGHNESS = rough;
	METALLIC = metal;
	SPECULAR = 0.4;
}
