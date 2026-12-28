using System.Numerics;
using Mantis.Rendering;
using static System.MathF;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>
/// The air of the building, through the engine's volumetric fog. Godot's exponential fog filled the
/// halls with a lit teal murk; here the same density and colour are marched through the room, so
/// every strip, lamp and the torch beam stand in a halo of their own light, and cold mist pools on
/// the floor of the aisle you are in.
/// </summary>
public sealed partial class ProjectGame
{
    private readonly FogVolume[] _pools = new FogVolume[5];

    /// <summary>
    /// Rooms with air of their own, filled to their walls: the plenum's old dust, the warm haze over
    /// the battery strings and the damp of the chiller plant. The engine draws the ones that matter
    /// most in each frame.
    /// </summary>
    private static FogVolume[] RoomAir => _roomAir ??= [
        RoomBox("plenum", PlenumY, PlenumY + PlenumH, .18f, new(.8f, .74f, .62f)),
        RoomBox("ups", 0, CeilY, .06f, new(.95f, .88f, .76f)),
        RoomBox("chillers", 0, HallCeil, .07f, new(.86f, .94f, .98f)),
    ];
    private static FogVolume[]? _roomAir;

    private static FogVolume RoomBox(string id, float y0, float y1, float density, Vector3 albedo)
    {
        var r = World.Rooms[id];
        var center = new Vector3((r.X0 + r.X1) / 2, (y0 + y1) / 2, (r.Z0 + r.Z1) / 2);
        // a face pushed past each wall by the softness keeps the air thick right up to it
        var half = new Vector3((r.X1 - r.X0) / 2 + .3f, (y1 - y0) / 2 + .3f, (r.Z1 - r.Z0) / 2 + .3f);
        return FogVolume.Box(center, half, density, albedo, softness: .3f) with { Billows = .5f, Drift = new(.04f, .06f, .03f) };
    }

    private Atmosphere Atmos(Vector3 eye, Vector3 fog)
    {
        // the fog throws back nearly all it catches, a little teal of its own on top of atmos.gd's colour
        var albedo = new Vector3(.85f, .95f, .97f);
        int mist = 0;
        if (_inHall)
        {
            // the cold aisle breathes: soft banks of mist that sit low and drift up out of the floor tiles
            float baseX = eye.X > HallBX / 2 ? HallBX : 0;
            float ax = baseX + Round((eye.X - baseX) / AislePitch) * AislePitch;
            float z0 = Floor(eye.Z / 6) * 6;
            for (int i = 0; i < _pools.Length; i++)
            {
                float z = z0 + (i - 2) * 6;
                float wobble = Sin(z * 1.7f) * .4f;
                _pools[i] = new FogVolume(new(ax + wobble, .15f, z + 3), 2.6f, .12f * (.6f + .4f * _fogE), albedo)
                {
                    Drift = new(.05f, .12f, .08f)
                };
            }
            mist = _pools.Length;
        }
        // under the emergency lamps the hall goes dark but for the red, and the fog carries that instead
        float red = RedLevel();
        return new Atmosphere
        {
            Density = _fogD * (1 - .3f * red),
            Height = .4f,
            Falloff = .1f,
            Albedo = albedo,
            Anisotropy = .4f,
            SunIntensity = 0,
            Ambient = fog * (.4f - .3f * red),
            LocalLights = .45f,
            Distance = 48,
            Volumes = mist == 0 ? RoomAir : [.. _pools, .. RoomAir],
            // one ray for each 2 x 2 pixels: the fog is soft, and the lens is coarser than that anyway
            HalfResolution = true,
        };
    }
}
