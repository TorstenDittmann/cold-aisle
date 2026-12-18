using System.Numerics;
using static System.MathF;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>
/// Things that should not be there, after scripts/uncanny.gd. Never a jump: nothing moves at
/// you and nothing makes a noise. Something is in the view that was not a moment ago, and
/// when the lights catch, or when you look away and back, it is not. One at a time, minutes
/// apart, more often and nearer as the night goes on.
///
///   chair     an office chair standing in the cold aisle ahead, turned to face you
///   below     someone standing in the reflection in the floor, and nobody above it
///   corridor  a figure at the far end of the corridor, between two flickers of the lamps
///   prints    bare wet footprints that cross the aisle in front of you and stop at a rack
///   screen    on the camera wall, one feed has someone standing in it until it next redraws
///   desk      the chair at the security desk has turned to face the door while you were out
/// </summary>
public sealed partial class ProjectGame
{
    private static readonly string[] Moments = ["chair", "below", "corridor", "prints"];
    /// <summary>Where someone can stand in front of a camera: the corridor, the UPS room, the dock.</summary>
    private static readonly Vector3[] OnCamera = [new(-2.5f, 0, -4.3f), new(22.6f, 0, -8.6f), new(-5.4f, 0, -8.6f)];
    private static readonly Vector3 DeskChair = new(5.5f, 0, -10.05f);
    private const float DeskChairYaw = PI + .25f;

    private string _unc = "", _uncLast = "";
    private float _uncWait, _uncAge, _uncSeen, _screenT, _awayT;
    private bool _uncGoing, _screened, _uncForceScreen;
    private readonly Dictionary<string, int> _uncCount = [];
    private int _uncHall, _uncAisle;

    // what is showing: the chair, the reflection, the figure and the prints
    private bool _chairOn, _belowOn, _uncFigOn, _printsOn;
    private Vector3 _chairAt, _belowAt, _uncFigAt, _printsAt;
    private float _chairYaw, _uncFigYaw, _printFade;
    private readonly (Vector3 P, float Yaw, float Mirror)[] _prints = new (Vector3, float, float)[9];
    private float _deskYaw = DeskChairYaw;

    private void ResetUncanny()
    {
        _unc = _uncLast = "";
        _uncWait = 70;
        _uncAge = _uncSeen = _screenT = _awayT = 0;
        _uncGoing = _screened = _uncForceScreen = false;
        _uncCount.Clear();
        _chairOn = _belowOn = _uncFigOn = _printsOn = false;
        _printFade = 1;
        _deskYaw = DeskChairYaw;
    }

    private void RunUncanny()
    {
        RunDesk();
        if (_unc != "")
        {
            _uncAge += Dt;
            switch (_unc)
            {
                case "chair": RunChair(); break;
                case "below": RunBelow(); break;
                case "corridor": RunCorridor(); break;
                case "prints": RunPrints(); break;
                case "screen": RunScreen(); break;
            }
            return;
        }
        _uncWait -= Dt;
        if (_cctvOpen)
        {
            // at the camera wall: a few seconds in, never twice in one sitting
            _screenT += Dt;
            if (_screenT > 3.5f && _act >= 2 && _uncCount.GetValueOrDefault("screen") < 3 && !_screened)
            {
                _screened = true;
                _uncForceScreen = true;
            }
        }
        else
        {
            _screenT = 0;
            _screened = false;
            _uncForceScreen = false;
        }
        if (_uncWait > 0 && !_uncForceScreen) return;
        var order = (string[])Moments.Clone();
        for (int i = order.Length - 1; i > 0; i--)
        {
            int j = _air.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        if (_uncForceScreen) order = ["screen"];
        foreach (string m in order)
        {
            if (m == _uncLast && !_uncForceScreen) continue;
            bool started = m switch
            {
                "chair" => StartChair(),
                "below" => StartBelow(),
                "corridor" => StartCorridor(),
                "prints" => StartPrints(),
                _ => StartScreen()
            };
            if (!started) continue;
            _unc = _uncLast = m;
            _uncAge = _uncSeen = 0;
            _uncGoing = false;
            _uncCount[m] = _uncCount.GetValueOrDefault(m) + 1;
            _uncForceScreen = false;
            return;
        }
        _uncWait = 4;
    }

    private void EndUncanny()
    {
        _chairOn = _belowOn = _uncFigOn = _printsOn = false;
        _unc = "";
        _uncWait = RandRange(75, 150) / (.55f + 1.3f * _dread);
    }

    /// <summary>The spot ahead metres down the aisle you stand in, the way you face, or null
    /// if that is past the end of the row or in the cross aisle.</summary>
    private Vector3? DownAisle(float ahead)
    {
        if (!InAisle() || Abs(_hFwd.Z) < .75f) return null;
        float z = _hEye.Z + Sign(_hFwd.Z) * ahead;
        if (z < 1.5f || z > _aisle.Len - 1.5f || z > GapZ0 - 1 && z < GapZ1 + 1) return null;
        _uncHall = _aisle.Hall;
        _uncAisle = _aisle.A;
        return new(_aisle.X, 0, z);
    }

    /// <summary>A spot between near and far metres down the aisle with a working tube over it, so that
    /// what stands there can be seen.</summary>
    private Vector3? LitSpot(float near, float far)
    {
        if (DownAisle(near) == null) return null;
        float dir = Sign(_hFwd.Z);
        var found = new List<float>();
        foreach (int i in Air.ByAisle[_aisle.Hall][_aisle.A])
        {
            float ahead = (World.Strips[i].Z - _hEye.Z) * dir;
            if (StripLive(i) && !_out[i] && !_stripBusy[i] && ahead >= near && ahead <= far) found.Add(ahead);
        }
        if (found.Count == 0) return null;
        return DownAisle(found[_air.Next(found.Count)] + RandRange(-.6f, .6f));
    }

    /// <summary>The tubes over at go out together, stutter, and catch again a second or so later.</summary>
    private void Flick(Vector3 at, float secs = .9f)
    {
        Sfx("tick", -6, at + new Vector3(0, 2.8f, 0), 6, 34);
        for (int i = 0; i < _out.Length; i++)
        {
            var s = World.Strips[i];
            if (StripLive(i) && !_out[i] && !_stripBusy[i] && Abs(s.X - at.X) < 3 && Abs(s.Z - at.Z) < 8)
            {
                _zoneT[i] = T + secs;
                StripOut(i, true);
            }
        }
    }

    /// <summary>Swap what is there while the lights are down.</summary>
    private void InTheDark(Vector3 at, Action change)
    {
        _uncGoing = true;
        Flick(at);
        Run(After(.14f, change), false);
    }

    private static IEnumerator<W> After(float secs, Action change)
    {
        yield return W.Real(secs);
        change();
    }

    private static float FaceYaw(Vector3 from, Vector3 to) => Atan2(to.X - from.X, to.Z - from.Z);

    // ---------------------------------------------------------------- the chair in the aisle

    private bool StartChair()
    {
        if (_act < 2 || _uncCount.GetValueOrDefault("chair") >= 3) return false;
        var spot = LitSpot(9, 17);
        bool relit = false;
        Vector3 at;
        if (spot is { } lit) at = lit;
        else
        {
            // nothing is lit down there: then one tube comes back on, and the chair is under it
            if (DownAisle(RandRange(10, 15)) is not { } dark) return false;
            at = dark;
            int best = -1;
            foreach (int i in Air.ByAisle[_uncHall][_uncAisle])
                if (StripLive(i) && !_stripBusy[i] && Abs(World.Strips[i].Z - at.Z) < 1.6f) best = i;
            if (best < 0) return false;
            _life[best] = 1;
            _zoneT[best] = 0;
            at.Z = World.Strips[best].Z;
            relit = true;
        }
        _chairAt = at + new Vector3(RandRange(-.2f, .2f), 0, 0);
        _chairYaw = FaceYaw(at, _hEye) + RandRange(-.15f, .15f);
        if (relit) _chairOn = true;
        else InTheDark(at, () =>
        {
            _chairOn = true;
            _uncGoing = false;
        });
        return true;
    }

    private void RunChair()
    {
        if (_uncGoing) return;
        var at = _chairAt + new Vector3(0, .7f, 0);
        float d = Vector3.Distance(at, _hEye);
        if (Sees(at, .9f, 30)) _uncSeen += Dt;
        else if (_uncSeen > .5f && !Sees(at, .2f, 60))
        {
            EndUncanny();   // you looked away
            return;
        }
        if (d < 7 || _uncSeen > 4 || _uncAge > 45 || !_inHall)
        {
            if (Sees(at, .3f, 60)) InTheDark(_chairAt, EndUncanny);
            else EndUncanny();
        }
    }

    // ---------------------------------------------------------------- someone in the floor

    private bool StartBelow()
    {
        if (_act < 2 || _dread < .2f) return false;
        if (LitSpot(3.5f, 8) is not { } at) return false;   // a reflection needs light to be seen in
        _belowAt = at + new Vector3(.55f * (_air.NextSingle() < .5f ? 1 : -1), 0, 0);
        _belowOn = true;
        return true;
    }

    private void RunBelow()
    {
        if (_uncGoing) return;
        var feet = _belowAt;
        float d = Vector3.Distance(feet, _hEye with { Y = 0 });
        if (Sees(feet, .86f, 14)) _uncSeen += Dt;
        else if (_uncSeen > .3f && !Sees(feet, .3f, 60))
        {
            EndUncanny();
            return;
        }
        if (_uncSeen > 1.6f || d < 2.2f || d > 16 || _uncAge > 30 || !_inHall)
        {
            if (_uncSeen > .2f) InTheDark(feet, EndUncanny);
            else EndUncanny();
        }
    }

    // ---------------------------------------------------------------- the far end of the corridor

    private bool StartCorridor()
    {
        if (_hRoom != "corridor" || !RoomLit("corridor") || _act < 2 || _uncCount.GetValueOrDefault("corridor") >= 2) return false;
        if (Abs(_hFwd.X) < .8f) return false;
        float x = _hEye.X + Sign(_hFwd.X) * RandRange(19, 26);
        if (x < CorrX0 + 1 || x > CorrX1 - 1) return false;
        var at = new Vector3(x, 0, (CorrZ0 + CorrZ1) / 2 + RandRange(-.5f, .5f));
        if (!ClearTo(at + new Vector3(0, 1.4f, 0))) return false;
        _uncFigAt = at;
        _uncFigYaw = FaceYaw(at, _hEye);
        Run(CorridorLamps([.12f, .07f, .1f], () =>
        {
            _uncFigOn = true;
            _uncGoing = false;
        }), false);
        return true;
    }

    private void RunCorridor()
    {
        if (_uncGoing) return;
        var at = _uncFigAt + new Vector3(0, 1.4f, 0);
        if (Sees(at, .9f, 40))
        {
            if (_uncSeen < .3f && _uncSeen + Dt >= .3f) Sting("reveal");
            _uncSeen += Dt;
        }
        else if (_uncSeen > .3f && !Sees(at, .3f, 60))
        {
            EndUncanny();
            return;
        }
        if (_uncSeen > 1.4f || Vector3.Distance(at, _hEye) < 12 || _uncAge > 20 || _hRoom != "corridor")
        {
            if (_hRoom == "corridor" && Sees(at, .3f, 60)) Run(CorridorLamps([.1f, .06f, .22f], EndUncanny), false);
            else EndUncanny();
        }
    }

    /// <summary>The corridor's lamps drop, catch, and drop again; change happens in the second dark.</summary>
    private IEnumerator<W> CorridorLamps(float[] pattern, Action change)
    {
        _uncGoing = true;
        var lamps = World.Rooms["corridor"].Lamps;
        bool on = false;
        for (int i = 0; i < pattern.Length; i++)
        {
            foreach (int l in lamps) SetLamp(l, on);
            if (i == pattern.Length - 1) change();
            yield return W.Real(pattern[i]);
            on = !on;
        }
        foreach (int l in lamps) SetLamp(l, true);
    }

    // ---------------------------------------------------------------- on the camera wall

    private bool StartScreen()
    {
        if (!_cctvOpen) return false;
        _uncFigAt = OnCamera[_air.Next(OnCamera.Length)];
        // it stands facing the nearest camera on the wall
        var eye = World.Cameras.MinBy(c => Vector3.DistanceSquared(c.Eye, _uncFigAt)).Eye;
        _uncFigYaw = FaceYaw(_uncFigAt, eye);
        _uncFigOn = true;
        return true;
    }

    private void RunScreen()
    {
        if (_uncAge > 3.2f || !_cctvOpen)
        {
            EndUncanny();
            _uncWait = Min(_uncWait, 60);
        }
    }

    // ---------------------------------------------------------------- footprints

    private bool StartPrints()
    {
        if (_dread < .1f) return false;
        if (LitSpot(2.2f, 5) is not { } at) return false;
        // they come out from under one row, cross, and stop facing the other
        float side = _air.NextSingle() < .5f ? 1 : -1;
        var from = at + new Vector3(-side * .95f, .004f, 0);
        var to = at + new Vector3(side * .92f, .004f, Sign(_hFwd.Z) * .9f);
        var dir = Vector3.Normalize(to - from);
        var across = new Vector3(dir.Z, 0, -dir.X);
        int n = _prints.Length;
        for (int i = 0; i < n; i++)
        {
            float k = (float)i / (n - 1), foot = i % 2 == 0 ? 1 : -1;
            _prints[i] = (Vector3.Lerp(from, to, k) + across * foot * .085f, Atan2(-dir.X, -dir.Z) + foot * .1f + RandRange(-.05f, .05f), -foot);
        }
        _printFade = 1;
        _printsAt = at;
        _printsOn = true;
        return true;
    }

    private void RunPrints()
    {
        if (_uncGoing)
        {
            _uncSeen -= Dt * 1.6f;
            _printFade = Math.Clamp(_uncSeen, 0, 1);
            if (_uncSeen <= 0) EndUncanny();
            return;
        }
        if (Sees(_printsAt, .8f, 9)) _uncSeen += Dt;
        // looked at, then not: they dry while your back is turned. Or they have been there too long.
        if (_uncSeen > .6f && !Sees(_printsAt, .35f, 60) || !_inHall) EndUncanny();
        else if (_uncAge > 40 || _uncSeen > 6)
        {
            _uncGoing = true;
            _uncSeen = 1;
        }
    }

    // ---------------------------------------------------------------- the desk chair

    /// <summary>Not a moment of its own: every time you have been out of the security office a while,
    /// the chair is facing the door you will come back through.</summary>
    private void RunDesk()
    {
        if (_hRoom == "security")
        {
            _awayT = 0;
            return;
        }
        _awayT += Dt;
        if (_awayT > 25 && _act >= 1 && _haveHandheld)
        {
            _awayT = -1e9f;   // once per absence
            var door = new Vector3(5, 0, RoomZ1);
            _deskYaw = FaceYaw(DeskChair, door) + PI;
            _version++;
        }
    }
}
