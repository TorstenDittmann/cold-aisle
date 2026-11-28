// Walls and ceilings. Painted panel walls with joints, a skirting, a bumper rail at trolley
// height and years of grime; ceilings are a grid of tiles in a metal frame, some stained,
// a few missing. Everything is placed in world space, so pieces of one wall line up, and
// every line fades by how much of a pixel it covers, so nothing shimmers far away.
shader_type spatial;

uniform vec3 colour : source_color = vec3(0.3, 0.31, 0.33);
uniform float rail = 1.0;       // 1 = skirting and bumper rail (corridors and rooms), 0 = bare shell
uniform float panel = 1.2;      // metres between joints
uniform float wear = 1.0;

varying vec3 wp;
varying vec3 wn;

float h2(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

float vn(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(h2(i), h2(i + vec2(1.0, 0.0)), f.x), mix(h2(i + vec2(0.0, 1.0)), h2(i + vec2(1.0, 1.0)), f.x), f.y);
}

// a line of half-width w at 0, by coverage
float line(float d, float w, float px) {
	return clamp((w - abs(d)) / px + 0.5, 0.0, 1.0) * min(1.0, 2.0 * w / px + 0.25);
}

void vertex() {
	wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	wp.y = abs(wp.y);   // the copy in the floor is this one upside down
	wn = abs(normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz));
}

void fragment() {
	vec3 alb = colour;
	float rough = 0.9;
	float metal = 0.0;
	if (wn.y > 0.7) {
		// ceiling: 60 cm tiles in a T-bar frame
		vec2 t = wp.xz / 0.6;
		vec2 f = fract(t) - 0.5;
		vec2 id = floor(t);
		float px = max(fwidth(t.x), fwidth(t.y));
		float bar = max(line(abs(f.x) - 0.5, 0.03, px), line(abs(f.y) - 0.5, 0.03, px));
		float r = h2(id);
		alb *= 0.88 + 0.2 * r;
		// fissured tile: fine speckle close to
		alb *= 1.0 - 0.18 * step(0.72, h2(floor(wp.xz * 55.0))) * smoothstep(0.03, 0.008, px);
		float stain = smoothstep(0.55, 0.85, vn(wp.xz * 0.55 + 4.0)) * step(0.6, h2(id + 9.0));
		alb *= 1.0 - 0.4 * stain * wear;
		// a tile lifted out and never put back
		float hole = step(0.985, h2(id + 31.0)) * wear;
		alb = mix(alb, vec3(0.012), hole * (1.0 - bar));
		// a supply grille here and there
		float grille = step(0.955, h2(id + 57.0)) * (1.0 - hole);
		float slats = step(0.5, fract(f.y * 9.0)) * step(abs(f.x), 0.4) * step(abs(f.y), 0.4);
		alb = mix(alb, mix(vec3(0.3), vec3(0.03), mix(0.6, slats, smoothstep(0.08, 0.02, px))), grille);
		alb = mix(alb, vec3(0.42, 0.43, 0.45), bar * 0.85);
		rough = mix(0.95, 0.45, bar);
		metal = bar * 0.5;
	} else {
		float u = wn.x > wn.z ? wp.z : wp.x;
		float v = wp.y;
		float pu = max(fwidth(u), 0.0004);
		float pv = max(fwidth(v), 0.0004);
		// panel joints, and one seam above head height
		float ju = (fract(u / panel) - 0.5) * panel;
		float joint = line(abs(ju) - panel * 0.5, 0.006, pu);
		joint = max(joint, line(v - 2.44, 0.006, pv));
		float pid = floor(u / panel);
		alb *= 0.93 + 0.12 * h2(vec2(pid, 3.0));
		// a panel repainted in a colour that nearly matched
		alb *= 1.0 + 0.16 * step(0.9, h2(vec2(pid, 8.0))) * step(v, 2.44) * wear;
		alb *= 1.0 - 0.55 * joint;
		// grime: darker towards the floor, streaks below the seam, a tide mark of scuffs
		float low = smoothstep(1.1, 0.0, v);
		float streak = smoothstep(0.62, 0.9, vn(vec2(u * 3.2, v * 0.35 + 7.0))) * smoothstep(2.44, 1.2, v) * step(v, 2.44);
		float blot = smoothstep(0.58, 0.8, vn(vec2(u, v) * 0.8) * 0.65 + vn(vec2(u, v) * 2.7 + 5.0) * 0.35);
		alb *= 1.0 - wear * (0.3 * low * low + 0.22 * streak + 0.2 * blot);
		// skirting, and the rail the trolleys hit
		float skirt = step(v, 0.11) * rail;
		alb = mix(alb, vec3(0.045, 0.047, 0.052), skirt);
		float bump = line(v - 0.9, 0.065, pv) * rail;
		float scuff = smoothstep(0.55, 0.9, vn(vec2(u * 6.0, 2.0)));
		alb = mix(alb, vec3(0.12, 0.125, 0.135) * (1.0 - 0.45 * scuff * wear), bump);
		float lip = line(v - 0.965, 0.008, pv) * rail;
		alb = mix(alb, vec3(0.4, 0.41, 0.43), lip * 0.7);
		rough = mix(0.88, 0.5, max(bump, skirt));
	}
	ALBEDO = alb;
	ROUGHNESS = rough;
	METALLIC = metal;
	SPECULAR = 0.35;
}
