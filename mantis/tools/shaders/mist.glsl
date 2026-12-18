// A slice of the air, after shaders/mist.gdshader. A few of these stand across the aisle ahead of
// you, and together they are the haze: faint where a strip light is on, bright inside the cone of
// the torch. Godot adds them; here they blend with a small alpha over a bright emissive, which
// comes to the same within a few percent.
// Instance.Color: x how much strip light reaches the slice, y its seed, z its width (negative for
// a slice in the open, which fades at the sides), w its thickness.
// eye: xyz the camera, w 1 while the torch is on. look: xyz where the camera faces.

float vn(vec2 p) {
    vec2 c = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(c), hash21(c + vec2(1.0, 0.0)), f.x),
               mix(hash21(c + vec2(0.0, 1.0)), hash21(c + vec2(1.0, 1.0)), f.x), f.y);
}

void surface(inout Surface s, SurfaceInput i) {
    float lit = i.instance.x;
    float seed = i.instance.y;
    float edge = i.instance.z < 0.0 ? 1.0 : 0.0;
    vec2 size = vec2(abs(i.instance.z), 2.6);
    vec3 to = i.position - eye.xyz;
    float dist = length(to);
    vec2 p = i.uv * size;
    float t = i.time;
    float n = vn(p * 0.8 + vec2(t * 0.045 + seed, seed * 1.7)) * 0.62
            + vn(p * 2.1 - vec2(t * 0.07, seed * 3.1 - t * 0.02)) * 0.38;
    float a = smoothstep(0.4, 0.82, n);
    // between two rows of racks the slice has no sides to hide; in the open it fades out
    a *= mix(1.0, smoothstep(0.0, 0.3, i.uv.x) * smoothstep(1.0, 0.7, i.uv.x), edge)
       * smoothstep(0.0, 0.45, i.uv.y) * smoothstep(1.0, 0.55, i.uv.y);
    a *= mix(0.5, 1.0, i.uv.y);                                     // it lies thicker near the floor
    a *= smoothstep(0.7, 2.6, dist) * smoothstep(17.0, 10.0, dist); // never a wall in your face, never a pop far off
    float c = dot(to / max(dist, 0.001), look.xyz);
    float beam = eye.w * smoothstep(0.84, 0.975, c) / (1.0 + dist * dist * 0.02);
    float k = a * i.instance.w * (lit * 0.012 + beam * 0.4);
    // colour (0.45, 0.78, 0.8) in linear light, four times over so the alpha stays small
    s.baseColor = vec3(0.0);
    s.metallic = 0.0;
    s.roughness = 1.0;
    s.occlusion = 0.0;
    s.emissive = vec3(0.171, 0.571, 0.604) * 4.0;
    s.alpha = clamp(k * 0.25, 0.0, 1.0);
}
