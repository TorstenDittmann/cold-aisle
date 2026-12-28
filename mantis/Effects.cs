using System.Numerics;
using Mantis.Rendering;
using static System.MathF;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>
/// Mantis's ready-made effects, on top of what the Godot version drew: sparks when a dying tube
/// gives out, dust that hangs in the air and glints in the torch beam, and the camera taking the
/// blow of a sting or a slammed breaker.
/// </summary>
public sealed partial class ProjectGame
{
    private static readonly ImpactEffect TubeSparks = EffectLibrary.Sparks(.7f, floor: 0) with { Light = null };
    private static readonly ParticleEffect Dust = EffectLibrary.Motes(new(5, 1.4f, 5), 420) with
    {
        StartColor = new(.55f, .62f, .6f), EndColor = new(.55f, .62f, .6f)
    };

    // game state: the sparks of the last few tubes that went out, and the camera's shakes
    private readonly List<ImpactEvent> _sparks = [];
    private readonly CameraShake _shake = new();

    // presentation: rebuilt from the state above
    private readonly ImpactEffects _impacts = new(decals: 1);
    private readonly HashSet<ulong> _sparksDrawn = [];
    private ParticleEmitter? _dust;

    /// <summary>A tube that gives out spits sparks.</summary>
    private void Spark(int strip, Vector3 at)
    {
        ulong id = (ulong)_tick * 4096 + (ulong)strip;
        _sparks.Add(new ImpactEvent(id, _tick / 60f, at, -Vector3.UnitY, Seed: (uint)id));
        if (_sparks.Count > 12) _sparks.RemoveAt(0);
    }

    private void ResetEffects()
    {
        _sparks.Clear();
        _shake.Clear();
    }

    private void DrawEffects(Scene scene, Vector3 eye)
    {
        float seconds = _tick / 60f;
        foreach (var e in _sparks)
            if (_impacts.Record(e, TubeSparks)) _sparksDrawn.Add(e.Id);
        // forget sparks the game no longer holds, so a replay from the start can record them afresh
        if (_sparksDrawn.Count > _sparks.Count)
            foreach (var id in _sparksDrawn.ToArray())
                if (!_sparks.Exists(e => e.Id == id))
                {
                    _impacts.Remove(id);
                    _sparksDrawn.Remove(id);
                }
        _impacts.Advance(seconds);
        _impacts.Draw(scene);

        // dust in the air round you, wherever there is air to see it in
        if (_cctvOpen || _cine.Playing) return;
        _dust ??= new ParticleEmitter(Dust, 17, eye, seconds - 10);
        _dust.Position = new(eye.X, Math.Clamp(eye.Y, 1, 2.2f), eye.Z);
        _dust.Advance(seconds);
        _dust.Draw(scene);
    }
}
