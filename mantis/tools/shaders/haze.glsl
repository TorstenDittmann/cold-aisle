// A soft slab of lit air under each strip light, after shaders/haze_cone.gdshader: unlit and
// added to what is behind, its edge softened where it meets anything solid (Batch.SoftDistance).
// Instance.Color: rgb the light's colour, a its strength.

void unlit(inout Unlit u, SurfaceInput i) {
    float down = 1.0 - i.uv.y;                      // 1 at the fitting, 0 at the floor
    float side = 1.0 - abs(i.uv.x - 0.5) * 2.0;
    float a = pow(down, 1.6) * smoothstep(0.0, 0.6, side);
    // thirty of these in a row add up to a white wall at the far end, so they thin out with distance
    float near = smoothstep(26.0, 7.0, length(i.position - cameraPosition()));
    u.color = i.instance.rgb * a * i.instance.a * near;
    u.alpha = 1.0;
}
