// A bare footprint on the floor tiles: heel, the outer edge, the ball, five toes. The
// floor is dark and polished, so the print is the dull pale mark a damp foot leaves on it.
shader_type spatial;
render_mode blend_mix, cull_disabled, depth_draw_never;

uniform float fade = 1.0;

float blob(vec2 p, vec2 c, vec2 r) {
	vec2 d = (p - c) / r;
	return 1.0 - smoothstep(0.7, 1.0, dot(d, d));
}

void fragment() {
	vec2 p = UV;   // toes at v = 0, heel at v = 1; the big toe is on the u = 0 side
	float a = blob(p, vec2(0.5, 0.82), vec2(0.3, 0.15));               // heel
	a = max(a, blob(p, vec2(0.64, 0.56), vec2(0.2, 0.2)) * 0.8);       // outer edge
	a = max(a, blob(p, vec2(0.48, 0.33), vec2(0.4, 0.13)));            // ball
	a = max(a, blob(p, vec2(0.2, 0.13), vec2(0.15, 0.09)));            // big toe
	a = max(a, blob(p, vec2(0.42, 0.1), vec2(0.09, 0.06)));
	a = max(a, blob(p, vec2(0.58, 0.12), vec2(0.08, 0.055)));
	a = max(a, blob(p, vec2(0.72, 0.16), vec2(0.075, 0.05)));
	a = max(a, blob(p, vec2(0.85, 0.22), vec2(0.07, 0.05)));
	ALBEDO = vec3(0.42, 0.47, 0.48);
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	ALPHA = a * 0.6 * fade;
}
