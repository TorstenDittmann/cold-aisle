// A soft slab of lit air under each strip light, after shaders/haze_cone.gdshader. Drawn blended
// with a small alpha, which is Godot's additive blend to within a few percent.
// Instance.Color: rgb the light's colour, a its strength. eye.xyz: where the camera is.

void surface(inout Surface s, SurfaceInput i) {
    float down = 1.0 - i.uv.y;                      // 1 at the fitting, 0 at the floor
    float side = 1.0 - abs(i.uv.x - 0.5) * 2.0;
    float a = pow(down, 1.6) * smoothstep(0.0, 0.6, side);
    // thirty of these in a row add up to a white wall at the far end, so they thin out with distance
    float far = smoothstep(26.0, 7.0, length(i.position - eye.xyz));
    s.baseColor = vec3(0.0);
    s.metallic = 0.0;
    s.roughness = 1.0;
    s.occlusion = 0.0;
    s.emissive = i.instance.rgb;
    s.alpha = clamp(a * i.instance.a * far, 0.0, 1.0);
}
