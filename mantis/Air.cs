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
    private readonly FogVolume[] _pools = new FogVolume[6];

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
                _pools[i] = new FogVolume(new(ax + wobble, .15f, z + 3), 2.6f, .22f * (.6f + .4f * _fogE), albedo)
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
            Density = _fogD * (1.15f - .35f * red),
            Height = .4f,
            Falloff = .1f,
            Albedo = albedo,
            Anisotropy = .4f,
            SunIntensity = 0,
            Ambient = fog * (1.1f - .8f * red),
            LocalLights = 1.2f,
            Distance = 48,
            Volumes = mist == 0 ? [] : [.. _pools],
        };
    }
}
