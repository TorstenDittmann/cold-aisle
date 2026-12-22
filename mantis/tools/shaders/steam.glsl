// Cold air coming up through a floor tile, or off a pipe, after shaders/steam.gdshader: one
// upright card that faces you, with noise climbing through it. Unlit and added, softened where
// it meets anything solid (Batch.SoftDistance).
// Instance.Color: x how much light reaches it, y its seed, z how thick the night has made it.
// eye: w 1 while the torch is on. look: xyz where the camera faces.

float vn(vec2 p) {
    vec2 c = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(c), hash21(c + vec2(1.0, 0.0)), f.x),
               mix(hash21(c + vec2(0.0, 1.0)), hash21(c + vec2(1.0, 1.0)), f.x), f.y);
}

void unlit(inout Unlit u, SurfaceInput i) {
    float lit = i.instance.x;
    float seed = i.instance.y;
    float up = 1.0 - i.uv.y;                       // 0 at the tile, 1 at the top
    float x = (i.uv.x - 0.5) * 2.0;
    float t = i.time * 0.55 + seed;
    // it leans and spreads as it climbs
    x += (vn(vec2(up * 2.2 - t * 0.7, seed)) - 0.5) * 0.9 * up;
    float width = mix(0.22, 0.95, sqrt(up));
    float body = smoothstep(width, width * 0.25, abs(x));
    float n = vn(vec2(x * 2.4 + seed, up * 3.6 - t * 1.6)) * 0.6 + vn(vec2(x * 5.0, up * 8.0 - t * 2.6)) * 0.4;
    float a = body * smoothstep(0.28, 0.72, n) * smoothstep(0.9, 0.2, up) * smoothstep(0.0, 0.22, up);
    // it comes in breaths
    a *= 0.35 + 0.65 * smoothstep(-0.2, 0.6, sin(i.time * 0.42 + seed * 6.0));
    vec3 to = i.position - cameraPosition();
    float dist = length(to);
    a *= smoothstep(0.5, 1.8, dist) * smoothstep(20.0, 12.0, dist);
    float c = dot(to / max(dist, 0.001), look.xyz);
    float beam = eye.w * smoothstep(0.84, 0.975, c) / (1.0 + dist * dist * 0.02);
    // colour (0.55, 0.82, 0.85) in linear light
    u.color = vec3(0.262, 0.638, 0.694) * a * i.instance.z * (lit * 0.1 + beam * 0.4);
    u.alpha = 1.0;
}
