// A security monitor, after shaders/cctv.gdshader: grey-green, scan lines, noise, and full static
// on demand. The camera's view arrives in s.emissive, in linear light; Godot worked on display
// colours, so the picture is encoded first and decoded again at the end.
// Instance.Color.x: how much static covers this screen. monitor.x: brightness after the tone curve.

void surface(inout Surface s, SurfaceInput i) {
    vec3 c = pow(max(s.emissive, vec3(0.0)), vec3(1.0 / 2.2));
    float l = dot(c, vec3(0.3, 0.6, 0.1));
    vec2 cellp = floor(i.uv1 * vec2(192.0, 144.0));
    float n = fract(sin(dot(cellp + floor(i.time * 15.0) * 17.0, vec2(127.1, 311.7))) * 43758.5453);
    l = l * 1.5 + (n - 0.5) * 0.08;
    l = mix(l, n * 0.7, i.instance.x);
    l *= 0.85 + 0.15 * step(0.5, fract(i.uv1.y * 72.0));
    s.emissive = pow(vec3(0.8, 1.0, 0.86) * max(l, 0.0), vec3(2.2)) * monitor.x;
    s.baseColor = vec3(0.0);
    s.metallic = 0.0;
    s.roughness = 1.0;
}
