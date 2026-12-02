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

varying float up;

void vertex() {
	up = NORMAL.y;
}

void fragment() {
	vec3 c = mix(colour, colour2, smoothstep(0.1, 0.4, up) * split);
	// surfaces turning away from the eye darken, which is what gives a finger its roundness
	float facing = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
	c *= mix(0.45, 1.0, pow(facing, 0.8));
	ALBEDO = c;
	ROUGHNESS = rough;
	SPECULAR = 0.15;
	AO = 0.4;
	EMISSION = c * glow;
}

void light() {
	vec3 l = LIGHT_COLOR * ATTENUATION * max(dot(NORMAL, LIGHT) * 0.75 + 0.25, 0.0) / PI;
	DIFFUSE_LIGHT += l / (1.0 + dot(l, vec3(0.6)));
}
