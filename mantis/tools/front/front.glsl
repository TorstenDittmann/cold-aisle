// Front face of a 42U rack behind a perforated door, after shaders/rack_front.gdshader. Every LED
// is drawn here, procedurally, so a hall of racks costs no lights at all. UV spans one rack face:
// 0.62 m wide, 2.12 m tall.
//
// Per rack, Instance.Color: x the rack's number (from where it stands, plus the aisle's seed),
// y the teal light bar down the door edge (Hall B), z 1 for Cage 7 equipment, w the hall's power.
// dead0..2: patches of the hall where the racks have gone dark (x, z, radius, strength).
// hall: x how unwell the hall is, y the world z of the travelling pulse, z its gain, w LED gain.

float rh1(float n) { return fract(sin(n * 127.1) * 43758.5453); }

float gone(vec4 zone, vec2 at) {
    return zone.w * smoothstep(zone.z, zone.z * 0.55, length(at - zone.xy));
}

void surface(inout Surface s, SurfaceInput i) {
    float rid = i.instance.x;
    float bar = i.instance.y;
    float cage = i.instance.z;
    float power = i.instance.w;
    float unrest = hall.x;
    float time = i.time;
    float u = (i.uv.x - 0.5) * 0.62;
    float v = (1.0 - i.uv.y) * 2.12;
    // metres per pixel: the lens shows one block for every three screen pixels, and Godot drew
    // 360 rows, so a pixel here covers what a block does
    float px = 3.0 * max(fwidth(v), fwidth(u));
    // no two racks are quite alike: some are dark, some have lost their door, some stand empty
    float rk = rh1(rid * 3.17 + 0.5);
    float dead = step(0.955, rk);
    float opened = step(rk, 0.05);
    float empty = step(0.9, rh1(rid * 9.7 + 2.0));
    float tint = 0.75 + 0.5 * rh1(rid * 5.1 + 7.0);
    vec3 alb = vec3(0.03);
    vec3 em = vec3(0.0);
    float rough = 0.7;

    if (abs(u) > 0.265 || v < 0.07 || v > 2.05) {
        // door frame
        alb = vec3(0.12, 0.125, 0.135) * tint;
        rough = 0.45;
    } else {
        float row = (v - 0.08) / 0.0445;
        float iu = floor(row);
        float fv = fract(row);
        float hr = rh1(iu * 7.3 + rid * 13.1) * (1.0 - empty);
        float gap = smoothstep(0.0, 0.08, fv) * smoothstep(1.0, 0.92, fv);
        float kk = 0.0035 / (0.0035 + px);
        float y = (fv - 0.5) * 0.0445;
        if (iu >= 42.0) {
            // patch panel: a row of link lights
            alb = vec3(0.02);
            float cx = (u + 0.25) / 0.5 * 24.0;
            float col = floor(cx);
            float fu = fract(cx);
            float on = step(0.3, rh1(col + iu * 31.0 + rid))
                * step(0.3, rh1(col * 1.7 + iu + rid + floor(time * (4.0 + 8.0 * rh1(col + rid)))));
            float dt = smoothstep(0.4, 0.15, abs(fu - 0.5)) * smoothstep(0.34, 0.12, abs(fv - 0.5));
            vec3 c = mix(vec3(0.1, 1.0, 0.3), vec3(1.0, 0.6, 0.1), step(0.85, rh1(col * 3.3 + rid)));
            // far off, a light is smaller than a pixel: show the row's average glow instead
            float farPx = smoothstep(0.003, 0.009, px);
            em = c * mix(on * dt, 0.07, farPx) * 2.6 * mix(0.3, 1.0, kk);
        } else if (hr > 0.2) {
            // a server: green status, blue activity, sometimes a bank of port lights
            alb = vec3(0.06) * (0.5 + 0.5 * gap);
            float vent = smoothstep(0.3, 0.5, abs(fract(u * 90.0) - 0.5)) * step(abs(fv - 0.5), 0.3) * step(abs(u), 0.19);
            alb *= 1.0 - 0.6 * vent * smoothstep(0.004, 0.001, px);
            em += vec3(0.1, 1.0, 0.35) * smoothstep(0.0038 + px, 0.001, length(vec2(u + 0.24, y))) * 1.8 * kk * kk;
            float act = step(0.5, rh1(iu + rid * 3.0 + floor(time * (3.0 + 9.0 * hr))));
            em += vec3(0.15, 0.45, 1.0) * smoothstep(0.0034 + px, 0.001, length(vec2(u + 0.226, y))) * act * 2.6 * kk * kk;
            if (u > 0.05 && u < 0.226 && hr > 0.72) {
                float dc = floor((u - 0.05) / 0.022);
                float du = fract((u - 0.05) / 0.022);
                float a2 = step(0.6, rh1(dc * 5.0 + iu * 3.0 + rid + floor(time * 12.0 * rh1(dc + iu))));
                float bay = smoothstep(0.34, 0.1, abs(du - 0.5)) * smoothstep(0.14, 0.04, abs(fv - 0.22)) * a2;
                em += vec3(0.1, 1.0, 0.3) * mix(bay, 0.03, smoothstep(0.003, 0.009, px)) * 1.8 * kk;
            }
            // the odd amber fault light; as the night goes wrong there are more, and they are red
            float fault = step(0.985 - 0.13 * unrest, rh1(iu * 3.7 + rid * 5.3));
            float beat = mix(1.0, step(0.5, fract(time * 0.9 + rh1(rid))), unrest);
            em += mix(vec3(1.0, 0.55, 0.1), vec3(1.0, 0.1, 0.04), unrest) * smoothstep(0.0045 + px, 0.001, length(vec2(u + 0.21, y))) * fault * beat * (2.4 + 2.0 * unrest) * kk * kk;
        } else {
            // blanking panel
            alb = vec3(0.035) * (0.7 + 0.3 * gap);
        }
        // perforated door in front of everything
        vec2 hq = vec2(u, v) / 0.0045;
        hq.x += 0.5 * floor(hq.y);
        float hole = smoothstep(0.36, 0.26, length(fract(hq) - 0.5));
        float close = smoothstep(0.003, 0.0008, px);
        vec3 behind = alb * 1.5;
        alb = mix(alb * 0.6 + vec3(0.045), mix(vec3(0.11), alb * 0.8, hole), close) * tint;
        alb = mix(alb, behind, opened);
        em *= mix(mix(0.75, 0.6 + 0.4 * hole, close), 1.0, opened);
        // a strip of tape and a paper tag, on about one door in eight
        float tv = 1.1 + 0.6 * rh1(rid * 2.3);
        float tag = step(0.875, rh1(rid * 6.1 + 4.0)) * (1.0 - opened)
            * clamp((0.055 - abs(u + 0.1 + 0.2 * rh1(rid))) / px + 0.5, 0.0, 1.0)
            * clamp((0.04 - abs(v - tv)) / px + 0.5, 0.0, 1.0);
        alb = mix(alb, vec3(0.5, 0.47, 0.3) * (0.7 + 0.5 * rh1(rid * 8.0)), tag);
        em *= 1.0 - tag;
        rough = 0.6;
    }
    em *= 1.0 - dead * (1.0 - cage);
    // a rack now and then loses its lights for a moment and gets them back
    float drop = step(1.0 - 0.012 - 0.05 * unrest, rh1(rid * 1.9 + floor(time * 2.5) * 0.37));
    em *= 1.0 - 0.85 * drop * (1.0 - cage);
    vec2 at = i.position.xz;
    em *= 1.0 - clamp(max(gone(dead0, at), max(gone(dead1, at), gone(dead2, at))), 0.0, 1.0);
    em = mix(em, vec3(0.1, 0.9, 0.78) * dot(em, vec3(0.4)), cage);
    // teal light bar on the door edge, with a slow idle wave and the story pulse
    float pu = max(3.0 * fwidth(u), 0.0002);
    float inbar = clamp((0.013 - abs(u - 0.285)) / pu + 0.5, 0.0, 1.0) * min(1.0, 0.026 / pu) * step(0.1, v) * step(v, 2.02);
    float wz = i.position.z;
    float wave = 0.25 + 0.2 * sin(wz * 0.9 - time * 1.3);
    float d = wz - hall.y;
    float pulse = hall.z * exp(-d * d * 1.6);
    em += vec3(0.1, 0.9, 0.78) * inbar * bar * (wave + pulse * 4.0);
    em += vec3(0.1, 0.9, 0.78) * pulse * 0.05 * bar;
    s.baseColor = alb;
    s.roughness = rough;
    s.metallic = 0.0;
    s.emissive = em * power * hall.w;
}
