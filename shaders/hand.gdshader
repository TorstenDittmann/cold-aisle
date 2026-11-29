// The player's own arms, gloves and the things they hold. They are a hand's width from
// the torch, so plain lighting burns them white: here bright light is rolled off, and a
// little of the colour always shows so a hand is never quite lost in the dark.
shader_type spatial;

uniform vec3 colour : source_color = vec3(0.3);
uniform float rough = 0.8;

void fragment() {
	ALBEDO = colour;
	ROUGHNESS = rough;
	SPECULAR = 0.15;
	EMISSION = colour * 0.1;
}

void light() {
	vec3 l = LIGHT_COLOR * ATTENUATION * max(dot(NORMAL, LIGHT) * 0.75 + 0.25, 0.0) / PI;
	DIFFUSE_LIGHT += l / (1.0 + dot(l, vec3(0.6)));
}
