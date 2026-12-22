// The air around the figure, after shaders/figure_haze.gdshader: a card that faces you, standing
// just in front of it, that redraws what is behind it a little out of place, like the shimmer over
// a lighter's flame. The game places the card; its uv spans 2.4 m by 3.8 m from 0.4 m below the
// floor. proj: x and y the projection's scale (P00, P11), z the strength.

float hn(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

float vnoise(vec2 p) {
    vec2 c = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hn(c), hn(c + vec2(1.0, 0.0)), f.x), mix(hn(c + vec2(0.0, 1.0)), hn(c + vec2(1.0, 1.0)), f.x), f.y) * 2.0 - 1.0;
}

float fbm(vec2 p) {
    return vnoise(p) * 0.6 + vnoise(p * 2.13 + 7.1) * 0.3 + vnoise(p * 4.37 + 3.3) * 0.1;
}

float seg(vec2 p, vec2 a, vec2 b, float r) {
    vec2 pa = p - a;
    vec2 ba = b - a;
    return length(pa - ba * clamp(dot(pa, ba) / dot(ba, ba), 0.0, 1.0)) - r;
}

// distance in metres from the figure's outline, seen from the front: body, head, two arms
float outline(vec2 p) {
    float d = seg(p, vec2(0.0, 0.19), vec2(0.0, 1.67), 0.19);
    d = min(d, length(p - vec2(0.0, 2.0)) - 0.13);
    d = min(d, seg(p, vec2(-0.26, 0.75), vec2(-0.26, 1.65), 0.055));
    d = min(d, seg(p, vec2(0.26, 0.75), vec2(0.26, 1.65), 0.055));
    return d;
}

void unlit(inout Unlit u, SurfaceInput i) {
    vec2 p = vec2((i.uv.x - 0.5) * 2.4, -0.4 + (1.0 - i.uv.y) * 3.8);
    float s = outline(p);
    // fine ripples rising off the whole outline, more of it above the head
    float near = smoothstep(0.32, 0.0, s);
    float above = smoothstep(0.42, 0.0, abs(p.x)) * smoothstep(1.7, 2.15, p.y) * smoothstep(3.3, 2.4, p.y);
    float mask = max(near, above);
    vec2 q = vec2(p.x * 9.0, p.y * 6.0 - i.time * 3.2);
    vec2 d = vec2(fbm(q), fbm(q + 11.0) * 0.4) * 0.045 * mask;
    // never cut a hard line at the edge of the card
    mask *= smoothstep(0.0, 0.08, i.uv.x) * smoothstep(1.0, 0.92, i.uv.x) * smoothstep(0.0, 0.05, i.uv.y) * smoothstep(1.0, 0.95, i.uv.y);
    float depth = length(i.position - cameraPosition());
    // at a distance a few centimetres is less than a pixel, so it is allowed to grow with distance
    float far = clamp(depth / 6.0, 1.0, 2.6) * proj.z;
    vec2 perM = proj.xy * 0.5 / max(depth, 0.1);
    // screen y counts down here, where Godot's counts up
    vec2 off = vec2(d.x, d.y) * perM * far;
    u.color = sceneColor(i.screen + off);
    u.alpha = clamp(mask * 1.6, 0.0, 1.0);
}
