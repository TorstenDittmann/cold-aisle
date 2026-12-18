using System.Numerics;
using static System.MathF;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>
/// The figure in Zone B, from scripts/figure.gd. It is never lit: drawn in flat black, so all
/// you see of it is the rack LEDs it blocks. It walks the cold aisles and the two cross
/// corridors, and is drawn to torchlight and to jogging. It cannot follow you into a hot aisle.
/// </summary>
public sealed partial class ProjectGame
{
    private const float FigZN = -1.3f, FigZS = AisleLen + 1.3f, FigAisle2End = CageZ0 - 1.6f;
    private const int FigLast = Aisles - 1;

    private bool _figActive, _seizing;
    private Vector3 _figPos, _figGoal, _figPatrol, _figLastSeen;
    private float _figYaw, _figRoll, _figRest, _hunting, _figSway, _figStop, _figGo = 2, _figLurch;
    // the body: a stride that follows the ground covered, a hunch, arms that reach, a turned head
    private float _figWalk, _figPhase, _figHunch, _figReach, _figLook;
    private float _seizeT = -1;
    private Vector3 _seizeFrom, _seizeDir;
    private float _fear, _duck;

    private static float FigAx(int a) => HallBX + (a - Mid) * AislePitch;

    private void ResetFigure()
    {
        _figActive = _seizing = false;
        _figRest = _figSway = _figStop = _figLurch = 0;
        _figGo = 2;
        _figWalk = _figPhase = _figHunch = _figReach = _figLook = _figRoll = 0;
        _figYaw = 0;
        _seizeT = -1;
        _fear = _duck = 0;
        FigureReset();
    }

    private void FigureReset()
    {
        _figPos = new(FigAx(Mid), 0, FigZS);
        _figPatrol = _figGoal = _figPos;
        _hunting = 0;
    }

    /// <summary>Move away from the doors, so that walking in is never an instant catch.</summary>
    private void FigureBackOff()
    {
        if (_figPos.Z >= 8) return;
        _figPos = new(FigAx(Mid - 1 + _rng.Next(2)), 0, _rng.NextSingle() < .5f ? AisleLen * .5f : FigZS);
        _figPatrol = _figPos;
        _hunting = 0;
    }

    private static int FigNearest(float x, int limit = FigLast)
    {
        int best = 0;
        for (int a = 0; a <= limit; a++)
            if (Abs(x - FigAx(a)) < Abs(x - FigAx(best))) best = a;
        return best;
    }

    private static float FigEnd(int a) => a == FigLast ? FigAisle2End : FigZS;

    /// <summary>The next straight leg toward t, keeping to aisles and cross corridors.</summary>
    private Vector3 FigRoute(Vector3 t)
    {
        var p = _figPos;
        int ta = FigNearest(t.X);
        bool tNorth = t.Z <= 0, tSouth = t.Z >= AisleLen && ta < FigLast;
        bool onN = Abs(p.Z - FigZN) < .06f, onS = Abs(p.Z - FigZS) < .06f;
        if (onN || onS)
        {
            float zc = onN ? FigZN : FigZS;
            if (onN && tNorth || onS && tSouth)
                return new(Math.Clamp(t.X, FigAx(0), FigAx(onN ? FigLast : FigLast - 1)), 0, zc);
            int via = ta;
            if (onS && (ta == FigLast || tNorth)) via = FigNearest(p.X, FigLast - 1);
            else if (onN && tSouth) via = FigNearest(p.X, FigLast - 1);
            if (Abs(p.X - FigAx(via)) > .06f) return new(FigAx(via), 0, zc);
            if (tNorth) return new(p.X, 0, FigZN);
            if (tSouth) return new(p.X, 0, FigZS);
            return new(p.X, 0, Math.Clamp(t.Z, FigZN, FigEnd(via)));
        }
        int a = FigNearest(p.X);
        if (ta == a && !tNorth && !tSouth) return new(FigAx(a), 0, Math.Clamp(t.Z, FigZN, FigEnd(a)));
        if (tSouth && a < FigLast) return new(FigAx(a), 0, FigZS);
        if (tNorth || a == FigLast || ta == FigLast) return new(FigAx(a), 0, FigZN);
        float byS = FigZS - p.Z + (FigZS - t.Z), byN = p.Z - FigZN + (t.Z - FigZN);
        return new(FigAx(a), 0, byS < byN ? FigZS : FigZN);
    }

    private static float Toward(float from, float to, float step) =>
        Abs(to - from) <= step ? to : from + Sign(to - from) * step;

    private static float Wrap(float a) => (float)Math.IEEERemainder(a, Math.Tau);

    private void Figure()
    {
        if (!_figActive)
        {
            _fear = 0;
            _duck = 0;
            return;
        }
        if (_seizing)
        {
            _fear = 1;
            _duck = .85f;
            if (_seizeT >= 0)
            {
                _seizeT += Dt;
                float r = Math.Clamp(_seizeT / .9f, 0, 1), h = Math.Clamp(_seizeT / 1.4f, 0, 1);
                _figReach = 1 - Pow(2, -10 * r);
                _figHunch = .6f + .4f * h;
                _figPos = _seizeFrom - _seizeDir * (.15f * (.5f - .5f * Cos(PI * h)));
            }
            return;
        }
        var pp = _feet;
        bool here = _room == "hall_b" && !InCage(pp);
        float k = 1 + .15f * _defy;
        var flat = new Vector2(pp.X - _figPos.X, pp.Z - _figPos.Z);
        float dist = flat.Length();
        _figRest = Max(0, _figRest - Dt);
        if (here && _figRest <= 0 && !_ended && !_busy)
        {
            bool sameLane = Abs(pp.X - _figPos.X) < 1.4f || pp.Z < 0 && _figPos.Z < 0 || pp.Z > AisleLen && _figPos.Z > AisleLen;
            bool heard = _jog && dist < 16 * k || _winded && dist < 7 * k;
            bool seen = _torch && (dist < 6 || sameLane && dist < 14 * k);
            bool close = dist < (_crouch ? 1.6f : 2.7f);
            if (heard || seen || close)
            {
                if (_hunting <= 0)
                {
                    Sfx("stall", -4);
                    Sting("hunt");
                }
                _hunting = 5;
                _figLastSeen = pp;
            }
            if (dist < 1)
            {
                _figRest = 15;
                _hunting = 0;
                Run(Caught("figure"), false);
                return;
            }
        }
        _hunting = Max(0, _hunting - Dt);
        float speed = _hunting > 0 ? 2.5f + .15f * _defy : 1;
        // it does not walk like a person: on patrol it stops dead for no reason you can see;
        // hunting it does not stop, but the pace comes in surges
        if (_hunting > 0)
        {
            _figStop = 0;
            _figLurch += Dt * 3.1f;
            speed *= .8f + .4f * Max(0, Sin(_figLurch)) + .15f * Sin(_figLurch * 2.7f);
        }
        else if (_figStop > 0)
        {
            _figStop -= Dt;
            speed = 0;
        }
        else
        {
            _figGo -= Dt;
            if (_figGo <= 0)
            {
                _figGo = 1.2f + _rng.NextSingle() * 2.8f;
                _figStop = .6f + _rng.NextSingle() * 1.8f;
            }
        }
        var want = _hunting > 0 ? _figLastSeen : _figPatrol;
        _figGoal = FigRoute(want);
        var step = _figGoal - _figPos;
        step.Y = 0;
        float moved = 0;
        if (step.Length() < .05f)
        {
            if (_hunting <= 0)
            {
                // it keeps to the part of the hall you have business in
                int a = Mid - 2 + _rng.Next(4);
                float[] ends = [FigZN, FigEnd(a), AisleLen * .5f];
                _figPatrol = new(FigAx(a), 0, ends[_rng.Next(3)]);
            }
        }
        else if (speed > 0)
        {
            moved = Min(step.Length(), speed * Dt);
            _figPos += Vector3.Normalize(step) * moved;
            float target = Atan2(step.X, step.Z);
            _figYaw += Wrap(target - _figYaw) * (1 - Exp(-(_hunting > 0 ? 9 : 4) * Dt));
        }
        _figSway += Dt * speed * 2.2f;
        _figRoll = Sin(_figSway) * .03f * (speed > 0 ? 1 : .2f);

        // the body
        float pace = moved / Dt;
        _figWalk = Toward(_figWalk, Math.Clamp(pace / 1.2f, 0, 1), Dt * 4);
        _figPhase += moved / .62f * PI;
        _figHunch = Toward(_figHunch, _hunting > 0 ? 1 : 0, Dt * 1.5f);
        _figReach = Toward(_figReach, 0, Dt * 2);
        float turn = 0;
        if (here && moved < .001f)
        {
            var to = pp - _figPos;
            turn = Math.Clamp(Wrap(Atan2(to.X, to.Z) - _figYaw), -1.3f, 1.3f);
        }
        _figLook += Wrap(turn - _figLook) * (1 - Exp(-3 * Dt));

        // your own pulse knows it is near before you do, and the fans stall around it
        _fear = here ? Math.Clamp(1 - dist / 15, 0, 1) * (_hunting > 0 ? 1 : .6f) : 0;
        _duck = here ? Math.Clamp(1 - dist / 9, 0, .85f) : 0;
    }

    /// <summary>The moment it has you: it stands in front of your face, and its arms come up.</summary>
    private void FigureGrab()
    {
        _seizing = true;
        var eye = Eye;
        var fwd = Flat;
        var to = _figPos - new Vector3(eye.X, 0, eye.Z);
        to.Y = 0;
        var dir = to.Length() > .2f && Vector3.Dot(Vector3.Normalize(to), fwd) > -.2f ? Vector3.Normalize(to) : Vector3.Normalize(fwd);
        _figPos = new Vector3(eye.X, 0, eye.Z) + dir * .85f;
        _figYaw = Atan2(-dir.X, -dir.Z);
        _figWalk = 0;
        _figHunch = .6f;
        _figLook = 0;
        _seizeFrom = _figPos;
        _seizeDir = dir;
        _seizeT = 0;
    }

    /// <summary>After: it does not wait where it found you, so the way back in is clear.</summary>
    private void FigureRelease()
    {
        _seizing = false;
        _seizeT = -1;
        _figPos = new(FigAx(0), 0, AisleLen * .5f);
        _figPatrol = _figPos;
        _hunting = 0;
        _figRest = 15;
        _figReach = _figHunch = 0;
    }
}
