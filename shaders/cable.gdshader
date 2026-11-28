// A loose run of cable hanging off the tray. It is never quite still, and sometimes it
// swings as if something has just gone past.
shader_type spatial;

uniform vec3 colour : source_color = vec3(0.05, 0.05, 0.055);
uniform float amp = 0.012;    // sideways metres per metre of drop
uniform float phase = 0.0;
uniform float drop = 1.0;     // length of the cable

void vertex() {
	float hang = drop * 0.5 - VERTEX.y;
	float k = hang * hang / max(drop, 0.1);
	VERTEX.x += sin(TIME * 1.9 + phase) * amp * k;
	VERTEX.z += sin(TIME * 1.3 + phase * 2.3) * amp * 1.6 * k;
}

void fragment() {
	ALBEDO = colour;
	ROUGHNESS = 0.6;
	SPECULAR = 0.3;
}
