// The player's own arms, gloves and the things they hold. They are a hand's width from
// the torch, so plain lighting burns them white: here bright light is rolled off, and a
// little of the colour always shows so a hand is never quite lost in the dark.
// A part can carry two colours: `colour` underneath (the leather palm) and `colour2` on
// top (the fabric back), split by which way the surface faces.
shader_type spatial;

uniform vec3 colour : source_color = vec3(0.3);
uniform vec3 colour2 : source_color = vec3(0.3);
uniform float split = 0.0;
uniform float rough = 0.8;
uniform float glow = 0.04;
uniform sampler2D tex : source_color, filter_linear_mipmap;
uniform float use_tex = 0.0;

varying float up;
varying vec3 at;

float grain(vec3 p) {
	vec3 i = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float n = dot(i, vec3(1.0, 57.0, 113.0));
	vec4 a = fract(sin(vec4(n, n + 1.0, n + 57.0, n + 58.0)) * 43758.5453);
	vec4 b = fract(sin(vec4(n + 113.0, n + 114.0, n + 170.0, n + 171.0)) * 43758.5453);
	return mix(mix(mix(a.x, a.y, f.x), mix(a.z, a.w, f.x), f.y), mix(mix(b.x, b.y, f.x), mix(b.z, b.w, f.x), f.y), f.z);
}

void vertex() {
	up = NORMAL.y;
	at = VERTEX;
}

void fragment() {
	vec3 c = mix(colour, colour2, smoothstep(0.1, 0.4, up) * split);
	if (use_tex > 0.5) {
		c = texture(tex, UV).rgb * colour;
	}
	// surfaces turning away from the eye darken, which is what gives a finger its roundness
	float facing = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
	c *= mix(0.62, 1.0, pow(facing, 0.8));
	// worn leather and fleece are never one flat colour
	c *= 0.9 + 0.2 * grain(at * 140.0) * split + 0.08 * grain(at * 60.0);
	ALBEDO = c;
	ROUGHNESS = rough;
	SPECULAR = 0.15;
	AO = 0.7;
	EMISSION = c * glow;
}

void light() {
	vec3 l = LIGHT_COLOR * ATTENUATION * max(dot(NORMAL, LIGHT) * 0.75 + 0.25, 0.0) / PI;
	DIFFUSE_LIGHT += l / (1.0 + dot(l, vec3(0.6)));
}
