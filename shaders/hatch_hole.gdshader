// What you see when the tile is off: a square shaft down into the crawl space. It is one
// flat quad; the walls, the pedestals in the corners and the cable on the slab below are
// found by following the line of sight down into a box that is not really there.
shader_type spatial;

uniform float half_w = 0.29;
uniform float depth = 1.0;

varying vec3 wp;
varying vec3 centre;

float h2(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

float vn(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(h2(i), h2(i + vec2(1.0, 0.0)), f.x), mix(h2(i + vec2(0.0, 1.0)), h2(i + vec2(1.0, 1.0)), f.x), f.y);
}

void vertex() {
	wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	centre = MODEL_MATRIX[3].xyz;
}

void fragment() {
	vec3 o = wp - centre;
	vec3 d = normalize(wp - CAMERA_POSITION_WORLD);
	d.y = min(d.y, -0.02);
	float tf = -depth / d.y;
	float tx = ((d.x > 0.0 ? half_w : -half_w) - o.x) / (abs(d.x) > 0.0001 ? d.x : 0.0001);
	float tz = ((d.z > 0.0 ? half_w : -half_w) - o.z) / (abs(d.z) > 0.0001 ? d.z : 0.0001);
	float t = min(tf, min(tx, tz));
	vec3 hit = o + d * t;
	float down = -hit.y;
	vec3 col;
	if (t == tf) {
		// the slab: concrete, dust, and cable crossing it at angles nobody planned
		col = vec3(0.1) * (0.7 + 0.5 * vn(hit.xz * 9.0));
		float c1 = smoothstep(0.03, 0.018, abs(hit.z - 0.07 - 0.05 * sin(hit.x * 9.0)));
		float c2 = smoothstep(0.022, 0.012, abs(hit.x + 0.1 + 0.04 * sin(hit.z * 12.0 + 1.0)));
		float c3 = smoothstep(0.026, 0.014, abs(hit.z + 0.14 - hit.x * 0.35));
		col = mix(col, vec3(0.5, 0.34, 0.03), c1);
		col = mix(col, vec3(0.06, 0.16, 0.36), c3);
		col = mix(col, vec3(0.05, 0.05, 0.055), c2);
	} else {
		// a wall of the shaft: the tile edges and stringer at the top, a pedestal in each corner
		float along = (t == tx) ? hit.z : hit.x;
		col = vec3(0.045, 0.047, 0.05) * (0.7 + 0.5 * vn(vec2(along * 14.0, down * 5.0)));
		col = mix(col, vec3(0.34, 0.35, 0.37), step(down, 0.035));
		col = mix(col, vec3(0.16, 0.165, 0.17), step(0.035, down) * step(down, 0.075));
		float post = step(half_w - 0.05, abs(along));
		col = mix(col, vec3(0.24, 0.245, 0.25), post);
		col = mix(col, vec3(0.34), post * step(depth - 0.05, down));
	}
	// it gets dark quickly down there
	col *= exp(-down * 2.6) * 1.15;
	ALBEDO = col;
	ROUGHNESS = 0.8;
	SPECULAR = 0.1;
}
