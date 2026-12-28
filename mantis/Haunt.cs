using System.Numerics;
using Mantis.Game;
using static System.MathF;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>
/// The fixed half of scripts/atmos.gd: how long each tube lasts, which ones are sick, where
/// the racks stop, where cold air leaks from the floor and where the red lamps hang. Seeded
/// the same way every time, so the same tubes fail on every run.
/// </summary>
public static class Air
{
    public static readonly float[] Life, Ph;
    public static readonly bool[] Sick;
    public static readonly List<(Vector2 P, float R, float Onset)> Zones = [];
    public static readonly List<(Vector3 P, int Hall, int A, float Seed)> Steam = [];
    public static readonly List<Vector3> Reds = [];
    /// <summary>The strips of each aisle by hall (0 A, 1 B) and aisle, in order along it.</summary>
    public static readonly int[][][] ByAisle;

    public static int Count(int hall, int a) => hall == 1 && a == Aisles - 1 ? Racks - 12 : Racks;
    public static float Length(int hall, int a) => Count(hall, a) * RackW;

    static Air()
    {
        var strips = ProjectGame.World.Strips;
        Life = new float[strips.Count];
        Ph = new float[strips.Count];
        Sick = new bool[strips.Count];
        ByAisle = new int[2][][];
        var rng = new Random(7719);
        for (int h = 0; h < 2; h++)
        {
            ByAisle[h] = new int[Aisles][];
            for (int a = 0; a < Aisles; a++)
            {
                var list = new List<int>();
                bool story = Math.Abs(a - Mid) <= 1;
                float patch = 0;
                for (int i = 0; i < strips.Count; i++)
                {
                    var s = strips[i];
                    if (s.HallB != (h == 1) || s.Aisle != a) continue;
                    list.Add(i);
                    if (s.Index % 3 == 0) patch = rng.NextSingle();
                    // tubes fail in runs, so the hall is islands of light with dark between them
                    Life[i] = .62f * patch + .38f * rng.NextSingle();
                    if (story && s.Z < 13) Life[i] = .93f + .07f * rng.NextSingle();
                    Sick[i] = rng.NextSingle() < .12f;
                    Ph[i] = rng.NextSingle() * 100;
                }
                ByAisle[h][a] = list.ToArray();
            }
            // patches where the racks have stopped. The first is there from the start.
            for (int k = 0; k < 8; k++)
            {
                int a = rng.Next(Aisles);
                float z = 16 + rng.NextSingle() * (AisleLen - 5 - 16);
                if (h == 1 && a == Aisles - 1) z = Min(z, 36);
                float side = rng.NextSingle() < .5f ? -1 : 1;
                Zones.Add((new(AisleX(h == 1, a) + side * 1.09f, z), 1.5f + rng.NextSingle() * 2.1f, .02f + .1f * k));
            }
        }
        // perforated tiles that leak, a few to an aisle, and the pipework in the chiller plant
        for (int h = 0; h < 2; h++)
            for (int a = 0; a < Aisles; a++)
            {
                float top = Length(h, a);
                float z = 4 + rng.NextSingle() * 5;
                while (z < top - 2)
                {
                    if (z < GapZ0 - 1 || z > GapZ1 + 1)
                        Steam.Add((new(AisleX(h == 1, a) + (rng.NextSingle() * .4f - .2f), 0, z), h, a, rng.NextSingle() * 20));
                    z += 14 + rng.NextSingle() * 10;
                }
            }
        foreach (var p in new Vector3[] { new(28.5f + ChDx, 2.5f, 1.2f), new(28.5f + ChDx, 2.5f, 6.6f), new(32.4f + ChDx, 2.6f, 8.9f), new(33 + ChDx, .05f, 2) })
            Steam.Add((p, -1, 0, rng.NextSingle() * 20));
        // the emergency lamps: over each aisle mouth, at the cross aisle and at the far end
        for (int h = 0; h < 2; h++)
            for (int a = 0; a < Aisles; a++)
            {
                float cx = AisleX(h == 1, a), top = Length(h, a);
                foreach (var p in new Vector3[] { new(cx, 2.22f, -.14f), new(cx, 2.78f, (GapZ0 + GapZ1) / 2), new(cx, 2.22f, top + .14f) })
                {
                    if (h == 1 && a == Aisles - 1 && p.Z > 30) continue;
                    Reds.Add(p);
                }
            }
    }
}

/// <summary>
/// The air of the building, after scripts/atmos.gd: tubes that fail, sick ones that stutter,
/// runs of them going out along the aisle you walk, racks that stop, rack doors that are not
/// where you left them, relays, footsteps that are not yours and someone at the end of the
/// aisle until you look. Every choice comes from its own seeded generator, once a tick.
/// </summary>
public sealed partial class ProjectGame
{
    private Random _air = new(1);
    private float[] _life = [], _zoneT = [], _busyGain = [];
    private bool[] _out = [], _stripBusy = [];
    private readonly List<(int S, float T, bool Out)> _dying = [];
    private readonly List<int> _cascade = [];
    private float _cascadeT, _cascadeWait, _planT, _slowT, _doorT, _relaysT, _pacerWait, _echoWait, _watchT, _watchSeen;
    private Vector4 _dyn;
    private Vector3 _hEye, _hFwd, _lastEye, _moveDir;
    private float _walkT, _stillT;
    private bool _inHall;
    private string _hRoom = "";
    private (int Hall, int A, float X, float Dx, float Len) _aisle;

    // the pooled things that follow you round
    private readonly List<(long Key, Vector3 P, Vector2 Size, float Turn, float Edge)> _mist = [];
    private readonly int[] _steamOn = [-1, -1, -1];
    private readonly (long Key, Vector3 P, float Drop, float Ph, float Amp)[] _cables = new (long, Vector3, float, float, float)[6];
    private readonly (long Key, Vector3 P, float Side)[] _rackDoors = new (long, Vector3, float)[2];
    private readonly Dictionary<long, float> _rackDoorAngle = [];
    private readonly (long Key, Vector3 At, float Lv)[] _hums = new (long, Vector3, float)[4];
    private Vector3? _buzzAt, _hissAt;
    private float _buzzDb;

    // someone keeping pace behind the racks, and someone at the end of the aisle
    private bool _pacing;
    private float _pcX, _pcSx, _pcZ, _pcDir, _pcQuiet, _pcWait, _pcFade;
    private int _pcOwed, _pcExtra;
    private int _watch;             // 0 away, 1 standing there unseen, 2 seen
    private Vector3 _watchAt;

    private float T => _tick * Dt;

    private void ResetAir()
    {
        ResetEffects();
        _air = new Random(Seed * 6271 + 3);
        _fogD = .03f;
        _fogE = 1;
        _fillE = 0;
        _ambE = .06f;
        int n = World.Strips.Count;
        _life = (float[])Air.Life.Clone();
        _zoneT = new float[n];
        _busyGain = new float[n];
        _out = new bool[n];
        _stripBusy = new bool[n];
        _dying.Clear();
        _cascade.Clear();
        _cascadeT = 0;
        _cascadeWait = 50;
        _planT = _slowT = 0;
        _doorT = 6;
        _relaysT = 9;
        _pacerWait = 80;
        _echoWait = 30;
        _watchT = 70;
        _watchSeen = 0;
        _watch = 0;
        _dyn = new(0, 0, 1, 0);
        _hEye = _lastEye = Vector3.Zero;
        _hFwd = _moveDir = -Vector3.UnitZ;
        _walkT = _stillT = 0;
        _inHall = false;
        _hRoom = "";
        _aisle = (0, 0, 0, 1000, 0);
        _mist.Clear();
        Array.Fill(_steamOn, -1);
        for (int i = 0; i < _cables.Length; i++) _cables[i] = (-1, default, 0, 0, .012f);
        for (int i = 0; i < _rackDoors.Length; i++) _rackDoors[i] = (-1, default, 1);
        _rackDoorAngle.Clear();
        for (int i = 0; i < _hums.Length; i++) _hums[i] = (-1, default, 0);
        _buzzAt = _hissAt = null;
        _buzzDb = 0;
        _pacing = false;
        ResetUncanny();
    }

    private float RandRange(float a, float b) => a + (b - a) * _air.NextSingle();

    /// <summary>Whether the air may do something you would notice: play is on, nothing scripted is showing.</summary>
    private bool AirLive => _started && !_cine.Playing && !_ended && _lid < .5f;

    /// <summary>Once a tick, after the story has moved.</summary>
    private float _fogD = .03f, _fogE = 1, _fillE, _ambE = .06f;

    /// <summary>atmos.gd's _feel: the fog thickens with the night and in the halls, under the floor
    /// and among the chillers, and dims in a dark room; the stray light and the fill at your eye.</summary>
    private void Feel()
    {
        float lit = 1, dens = .022f + .02f * _dread;
        if (_hRoom != "" && World.Rooms.ContainsKey(_hRoom)) lit = RoomLit(_hRoom) ? 1 : .4f;
        if (_inHall) dens = .034f + .03f * _dread;
        else if (_hRoom == "plenum")
        {
            dens = .1f;
            lit = .5f;
        }
        else if (_hRoom == "chillers") dens = .04f + .02f * _dread;
        _fogD = float.Lerp(_fogD, dens, 1 - Exp(-.8f * Dt));
        _fogE = float.Lerp(_fogE, lit, 1 - Exp(-1.5f * Dt));
        _ambE = float.Lerp(_ambE, _inHall ? .15f : .06f, 1 - Exp(-1.5f * Dt));
        _fillE = float.Lerp(_fillE, _inHall || _hRoom == "plenum" ? 1.6f : 0, 1 - Exp(-1.5f * Dt));
    }

    private void Haunt()
    {
        _hEye = Eye;
        _hFwd = Forward;
        _hRoom = _room;
        _inHall = _hRoom.StartsWith("hall_");
        var step = _hEye - _lastEye;
        step.Y = 0;
        float len = step.Length();
        if (len > .004f && len < .5f)
        {
            _moveDir = step / len;
            _walkT += Dt;
            _stillT = 0;
        }
        else
        {
            _stillT += Dt;
            if (_stillT > 1.2f) _walkT = 0;
        }
        _lastEye = _hEye;
        Feel();

        _slowT -= Dt;
        if (_slowT <= 0)
        {
            _slowT = .2f;
            _aisle = NearestAisle(_hEye.X);
            PlaceMist();
            PlaceSteam();
            PlaceCables();
            PlaceRackDoors();
            PlaceHums();
        }
        _planT -= Dt;
        if (_planT <= 0)
        {
            _planT = .5f;
            PlanLights();
        }
        Stutter();
        RunCascade();
        RunHums();
        if (AirLive)
        {
            RunRackDoors();
            RunRelays();
            RunPacer();
            RunWatcher();
            RunEcho();
            RunUncanny();
        }
        for (int i = 0; i < _cables.Length; i++)
            if (_cables[i].Amp > .0121f) _cables[i].Amp += (.012f - _cables[i].Amp) * (1 - Exp(-.35f * Dt));
    }

    private static (int Hall, int A, float X, float Dx, float Len) NearestAisle(float x)
    {
        (int, int, float, float, float) best = (0, 0, 0, 1000, 0);
        for (int h = 0; h < 2; h++)
            for (int a = 0; a < Aisles; a++)
            {
                float cx = AisleX(h == 1, a);
                if (Abs(x - cx) < best.Item4) best = (h, a, cx, Abs(x - cx), Air.Length(h, a));
            }
        return best;
    }

    private bool InAisle() =>
        _inHall && _aisle.Dx < 1.15f && _hEye.Z > .5f && _hEye.Z < _aisle.Len - .5f && (_hEye.Z < GapZ0 || _hEye.Z > GapZ1);

    /// <summary>Whether p is in front of the eye, within a cone (a dot product) and a distance.</summary>
    private bool Sees(Vector3 p, float cone = .5f, float far = 34)
    {
        var to = p - _hEye;
        float d = to.Length();
        return d < far && (d < .5f || Vector3.Dot(to / d, _hFwd) > cone);
    }

    /// <summary>Nothing solid between the eye and p.</summary>
    private bool ClearTo(Vector3 p)
    {
        var to = p - _hEye;
        float d = to.Length();
        return d < .05f || Cast(_hEye, to / d, d) >= d - .05f;
    }

    private static float H(float n)
    {
        float v = Sin(n * 127.1f) * 43758.5453f;
        return v - Floor(v);
    }

    private static readonly Vector4 NoZone = new(0, 0, 1, 0);

    // ---------------------------------------------------------------- strip lights

    private bool StripLive(int i) => _stripOn[i] && !World.Strips[i].Dead;

    /// <summary>A strip near enough to see: it does not just go, it dies.</summary>
    private bool StripNear(int i)
    {
        var s = World.Strips[i];
        float dx = Abs(_hEye.X - s.X), dz = Abs(_hEye.Z - s.Z);
        return dx < 1.2f && dz < 35 || dx * dx + dz * dz < 15 * 15;
    }

    private void StripOut(int i, bool o)
    {
        if (World.Strips[i].Dead || _out[i] == o) return;
        _out[i] = o;
        _version++;
    }

    /// <summary>Which tubes are out. More of them as the night goes on, in runs.</summary>
    private void PlanLights()
    {
        float dark = .42f + .44f * Smooth(0, .85f, _dread);
        float t = T;
        for (int i = 0; i < _out.Length; i++)
        {
            if (World.Strips[i].Dead || _stripBusy[i]) continue;
            bool want = _life[i] < dark || _zoneT[i] > t;
            if (want == _out[i]) continue;
            if (_stripOn[i] && StripNear(i) && _started)
            {
                _stripBusy[i] = true;
                _busyGain[i] = 1;
                _dying.Add((i, RandRange(.5f, 1.3f), want));
            }
            else StripOut(i, want);
        }
    }

    /// <summary>Failing tubes stutter on their way out, and a sick one near you buzzes.</summary>
    private void Stutter()
    {
        for (int k = _dying.Count - 1; k >= 0; k--)
        {
            var (i, left, o) = _dying[k];
            left -= Dt;
            if (left <= 0)
            {
                _stripBusy[i] = false;
                StripOut(i, o);
                var s = World.Strips[i];
                if (o)
                {
                    Sfx("tick", -3, new(s.X, 3.1f, s.Z), 5, 30);
                    Spark(i, new(s.X, 3.05f, s.Z));
                }
                _dying.RemoveAt(k);
                continue;
            }
            _dying[k] = (i, left, o);
            if (!o && _out[i]) StripOut(i, false);   // coming back: lit first, then it catches
            _busyGain[i] = _air.NextSingle() < .45f ? 1 : .08f;
        }
        int nearest = -1;
        float nd = 14;
        for (int i = 0; i < _out.Length; i++)
        {
            if (!Air.Sick[i] || _stripBusy[i] || _out[i] || !StripLive(i)) continue;
            var s = World.Strips[i];
            float d = Vector3.Distance(new(s.X, 3.2f, s.Z), _hEye);
            if (d < nd)
            {
                nd = d;
                nearest = i;
            }
        }
        _buzzAt = null;
        if (nearest >= 0 && !_silenced && _inHall)
        {
            var s = World.Strips[nearest];
            _buzzAt = new(s.X, 3.1f, s.Z);
            _buzzDb = StripGain(nearest) > .5f ? -11 : -30;
        }
    }

    /// <summary>A run of lights failing one after another along the aisle you are walking.</summary>
    private void RunCascade()
    {
        if (_cascade.Count > 0)
        {
            _cascadeT -= Dt;
            if (_cascadeT <= 0)
            {
                _cascadeT = RandRange(.26f, .42f);
                int i = _cascade[0];
                _cascade.RemoveAt(0);
                if (StripLive(i) && !_out[i])
                {
                    _zoneT[i] = T + RandRange(30, 80);
                    StripOut(i, true);
                    var s = World.Strips[i];
                    Sfx("tick", 0, new(s.X, 3.1f, s.Z), 6, 34);
                    Spark(i, new(s.X, 3.05f, s.Z));
                }
            }
            return;
        }
        if (!_started || _cine.Playing || !InAisle() || _walkT < 1.5f) return;
        _cascadeWait -= Dt * (.6f + 1.2f * _dread);
        if (_cascadeWait > 0) return;
        var ahead = new List<int>();
        var behind = new List<int>();
        float dir = Sign(_hFwd.Z);
        foreach (int i in Air.ByAisle[_aisle.Hall][_aisle.A])
        {
            if (!StripLive(i) || _out[i] || _stripBusy[i]) continue;
            float dz = (World.Strips[i].Z - _hEye.Z) * dir;
            if (dz > 4 && dz < 30) ahead.Add(i);
            else if (dz < -1.5f && dz > -26) behind.Add(i);
        }
        var run = ahead.Count >= behind.Count && _air.NextSingle() < .65f ? ahead : behind;
        if (run.Count < 2)
        {
            _cascadeWait = 8;
            return;
        }
        // the far end goes first and the dark walks towards you
        run.Sort((p, q) => Abs(World.Strips[q].Z - _hEye.Z).CompareTo(Abs(World.Strips[p].Z - _hEye.Z)));
        _cascade.AddRange(run);
        _cascadeT = 0;
        _cascadeWait = RandRange(55, 120);
    }

    // ---------------------------------------------------------------- dead racks

    private float ZoneStrength(float onset) => Smooth(onset, onset + .06f, _dread + .03f);

    /// <summary>0..1: how much of the hum is missing at p.</summary>
    private float Deadness(Vector2 p)
    {
        float v = 0;
        foreach (var (zp, r, onset) in Air.Zones)
        {
            float k = ZoneStrength(onset);
            if (k > 0) v = Max(v, k * Smooth(r + 2.5f, r * .5f, Vector2.Distance(zp, p)));
        }
        return Max(v, _dyn.W * Smooth(_dyn.Z + 2, _dyn.Z * .5f, Vector2.Distance(new(_dyn.X, _dyn.Y), p)));
    }

    // ---------------------------------------------------------------- mist, cold air and cable

    /// <summary>Slices of mist across the aisles and the cross aisles near you, nearest first.</summary>
    private void PlaceMist()
    {
        _mist.Clear();
        if (!_inHall) return;
        var cands = new List<(float Score, long Key, Vector3 P, Vector2 Size, float Turn, float Edge)>();
        void Add(long key, Vector3 p, Vector2 size, float turn, float edge)
        {
            var to = p - _hEye;
            cands.Add((to.Length() + (Vector3.Dot(to, _hFwd) < 0 ? 5 : 0), key, p, size, turn, edge));
        }
        for (int h = 0; h < 2; h++)
            for (int a = 0; a < Aisles; a++)
            {
                float cx = AisleX(h == 1, a);
                if (Abs(cx - _hEye.X) > 3.2f) continue;
                float top = Air.Length(h, a);
                int k0 = (int)Floor((_hEye.Z - 16) / 3.1f);
                for (int k = k0; k < k0 + 11; k++)
                {
                    float z = 1.55f + k * 3.1f;
                    if (z < .3f || z > top - .3f || z > GapZ0 - .4f && z < GapZ1 + .4f) continue;
                    Add((h * 100 + a) * 1000L + k + 500, new(cx, 1.3f, z), new(2.24f, 2.6f), 0, 0);
                }
            }
        var hallA = World.Rooms["hall_a"];
        var hallB = World.Rooms["hall_b"];
        foreach (var (cz, w) in new[] { (-EndPad / 2, EndPad), ((GapZ0 + GapZ1) / 2, GapZ1 - GapZ0), (AisleLen + SouthPad / 2, SouthPad) })
        {
            if (Abs(_hEye.Z - cz) > w / 2 + 2.5f) continue;
            int j0 = (int)Floor((_hEye.X - 15) / 2.72f);
            for (int j = j0; j < j0 + 12; j++)
            {
                float x = j * 2.72f + 1.36f;
                var at = new Vector3(x, 1.3f, cz);
                bool inside = x > hallA.X0 + .3f && x < hallB.X1 - .3f && cz > hallA.Z0 + .3f && cz < hallA.Z1 - .3f;
                if (!inside) continue;
                Add(-((long)(cz * 10) * 1000 + j + 500), at, new(w, 2.6f), PI / 2, 1);
            }
        }
        cands.Sort((p, q) => p.Score.CompareTo(q.Score));
        for (int i = 0; i < Math.Min(8, cands.Count); i++)
            _mist.Add((cands[i].Key, cands[i].P, cands[i].Size, cands[i].Turn, cands[i].Edge));
    }

    private void PlaceSteam()
    {
        Array.Fill(_steamOn, -1);
        bool here = _inHall || _hRoom == "chillers";
        if (!here) return;
        var near = new List<(float D, int I)>();
        for (int i = 0; i < Air.Steam.Count; i++)
        {
            float d = Vector3.Distance(Air.Steam[i].P, _hEye);
            if (d < 24) near.Add((d, i));
        }
        near.Sort((p, q) => p.D.CompareTo(q.D));
        for (int k = 0; k < Math.Min(_steamOn.Length, near.Count); k++) _steamOn[k] = near[k].I;
        _hissAt = near.Count > 0 && near[0].D < 9 && !_silenced ? Air.Steam[near[0].I].P + new Vector3(0, .2f, 0) : null;
    }

    /// <summary>Where cable hangs: fixed places worked out from the aisle and how far along it you are.</summary>
    private static (Vector3 P, float Drop, float Ph)? CableSlot(int hall, int a, int k)
    {
        float n = k * 13.7f + a * 5.3f + (hall == 1 ? 100 : 0);
        if (H(n) < .45f) return null;
        float z = 3 + k * 4.6f + H(n + 1) * 2;
        float top = Air.Length(hall, a);
        if (z > top - 1 || z > GapZ0 - .5f && z < GapZ1 + .5f || Math.Abs(a - Mid) <= 1 && z < 9) return null;
        float side = H(n + 2) < .5f ? -1 : 1;
        return (new(AisleX(hall == 1, a) + side * .26f, 2.86f, z), .45f + .6f * H(n + 3), H(n + 4) * 30);
    }

    private void PlaceCables()
    {
        if (!_inHall || _aisle.Dx > 3)
        {
            for (int i = 0; i < _cables.Length; i++) _cables[i].Key = -1;
            return;
        }
        int hall = _aisle.Hall, a = _aisle.A;
        int k0 = (int)Floor((_hEye.Z - 3) / 4.6f);
        var order = new List<(float D, long Key, (Vector3 P, float Drop, float Ph) S)>();
        for (int k = Math.Max(0, k0 - 4); k < k0 + 6; k++)
            if (CableSlot(hall, a, k) is { } sl) order.Add((Abs(sl.P.Z - _hEye.Z), a * 1000 + k + (hall == 1 ? 100000 : 0), sl));
        order.Sort((p, q) => p.D.CompareTo(q.D));
        var want = new Dictionary<long, (Vector3 P, float Drop, float Ph)>();
        for (int i = 0; i < Math.Min(_cables.Length, order.Count); i++) want[order[i].Key] = order[i].S;
        var free = new List<int>();
        for (int i = 0; i < _cables.Length; i++)
        {
            if (!want.Remove(_cables[i].Key)) free.Add(i);
        }
        foreach (int i in free) _cables[i].Key = -1;
        foreach (var (key, sl) in want)
        {
            if (free.Count == 0) break;
            int i = free[^1];
            free.RemoveAt(free.Count - 1);
            _cables[i] = (key, sl.P, sl.Drop, sl.Ph, .012f);
        }
    }

    /// <summary>Something went past: the cables near p swing.</summary>
    private void Stir(Vector3 p, float reach = 6)
    {
        for (int i = 0; i < _cables.Length; i++)
            if (_cables[i].Key >= 0 && Vector3.Distance(_cables[i].P, p) < reach) _cables[i].Amp = .22f;
    }

    // ---------------------------------------------------------------- rack doors

    private static (Vector3 P, float Side)? RackDoorSlot(int hall, int a, int k)
    {
        float n = k * 7.9f + a * 3.1f + (hall == 1 ? 50 : 0);
        int i = 15 + k * 17 + (int)(H(n) * 6);
        if (i >= Air.Count(hall, a) - 2 || i >= Gap0 - 2 && i <= Gap1 + 2) return null;
        float side = H(n + 1) < .5f ? -1 : 1;
        return (new(AisleX(hall == 1, a) + side * (FrontX - .012f), 0, (i + 1) * RackW), side);
    }

    private void PlaceRackDoors()
    {
        if (!_inHall || _aisle.Dx > 3)
        {
            for (int i = 0; i < _rackDoors.Length; i++) _rackDoors[i].Key = -1;
            return;
        }
        int hall = _aisle.Hall, a = _aisle.A;
        var order = new List<(float D, long Key, (Vector3 P, float Side) S)>();
        for (int k = 0; k < 4; k++)
            if (RackDoorSlot(hall, a, k) is { } sl) order.Add((Abs(sl.P.Z - _hEye.Z), a * 100 + k + (hall == 1 ? 10000 : 0), sl));
        order.Sort((p, q) => p.D.CompareTo(q.D));
        var want = new Dictionary<long, (Vector3 P, float Side)>();
        for (int i = 0; i < Math.Min(_rackDoors.Length, order.Count); i++) want[order[i].Key] = order[i].S;
        var free = new List<int>();
        for (int i = 0; i < _rackDoors.Length; i++)
            if (!want.Remove(_rackDoors[i].Key)) free.Add(i);
        foreach (var (key, sl) in want)
        {
            if (free.Count == 0) break;
            int i = free[^1];
            free.RemoveAt(free.Count - 1);
            // only ever swapped in where you are not looking
            if (Sees(sl.P + new Vector3(0, 1.2f, 0), .3f, 22) && _started)
            {
                free.Add(i);
                continue;
            }
            _rackDoors[i] = (key, sl.P, sl.Side);
            if (!_rackDoorAngle.ContainsKey(key)) _rackDoorAngle[key] = .12f + .3f * H(key);
        }
        foreach (int i in free) _rackDoors[i].Key = -1;
    }

    /// <summary>A door you are not looking at is somewhere else when you look again.</summary>
    private void RunRackDoors()
    {
        _doorT -= Dt * (.5f + _dread);
        if (_doorT > 0) return;
        _doorT = RandRange(5, 14);
        foreach (var d in _rackDoors)
        {
            if (d.Key < 0) continue;
            var at = d.P + new Vector3(0, 1.2f, 0);
            if (Sees(at, .2f, 40) || Vector3.Distance(at, _hEye) < 1.6f) continue;
            float ang = RandRange(.1f, 1.45f);
            if (Abs(ang - _rackDoorAngle[d.Key]) < .3f) continue;
            _rackDoorAngle[d.Key] = ang;
            if (Vector3.Distance(at, _hEye) < 12) Sfx("creak", -9, at, 3, 20);
            return;
        }
    }

    // ---------------------------------------------------------------- emergency red

    /// <summary>How bright the red lamps are: full in a hall with its power gone, creeping in late in the night.</summary>
    private float RedLevel()
    {
        if (!_inHall) return 0;
        float k = RoomLit(_hRoom) ? Smooth(.5f, .8f, _dread) * .6f : 1;
        return k * (.55f + .45f * Sin(T * 1.6f));
    }

    // ---------------------------------------------------------------- sound with a place

    /// <summary>The four banks of fans nearest you. One that stands among dead racks is silent.</summary>
    private void PlaceHums()
    {
        if (!_inHall)
        {
            for (int i = 0; i < _hums.Length; i++) _hums[i].Key = -1;
            return;
        }
        var order = new List<(float D, long Key, Vector3 P)>();
        for (int h = 0; h < 2; h++)
            for (int a = 0; a < Aisles; a++)
            {
                float cx = AisleX(h == 1, a);
                if (Abs(cx - _hEye.X) > 7) continue;
                foreach (float side in new[] { -1f, 1f })
                    for (int k = 0; k < 8; k++)
                    {
                        float z = 3.1f + k * 6.2f;
                        if (z > Air.Length(h, a) || z > GapZ0 && z < GapZ1) continue;
                        var p = new Vector3(cx + side * RowX, 1.3f, z);
                        order.Add((Vector3.Distance(p, _hEye), (a * 2 + (side > 0 ? 1 : 0)) * 10 + k + (h == 1 ? 1000 : 0), p));
                    }
            }
        order.Sort((p, q) => p.D.CompareTo(q.D));
        var want = new Dictionary<long, Vector3>();
        for (int i = 0; i < Math.Min(_hums.Length, order.Count); i++) want[order[i].Key] = order[i].P;
        var free = new List<int>();
        for (int i = 0; i < _hums.Length; i++)
            if (!want.Remove(_hums[i].Key)) free.Add(i);
        foreach (int i in free) _hums[i].Key = -1;
        foreach (var (key, p) in want)
        {
            if (free.Count == 0) break;
            int i = free[^1];
            free.RemoveAt(free.Count - 1);
            // a new bank starts part way into its loop, so the four never beat together
            _hums[i] = (key, p, 0);
        }
    }

    private void RunHums()
    {
        float power = _silenced ? 0 : 1 - _duck;
        for (int i = 0; i < _hums.Length; i++)
        {
            var (key, at, lv) = _hums[i];
            float want = key >= 0 && _inHall ? power * (1 - Deadness(new(at.X, at.Z))) : 0;
            _hums[i].Lv = Toward(lv, want, Dt * 1.5f);
        }
    }

    /// <summary>The air's loops: the fan banks near you, a dying strip's buzz and the steam's hiss.</summary>
    private void AirLoops(AudioLoops loops)
    {
        for (int i = 0; i < _hums.Length; i++)
        {
            var (key, at, lv) = _hums[i];
            if (key < 0 || lv <= .002f || Sounds.Clip($"fan{i % 2}") is not { } fan) continue;
            Keep(loops, HumKeys[i], new(fan, at, Amp(-8) * lv, 2.6f, 15, AudioGroup.Ambience, .9f + .2f * H(key)));
        }
        if (_buzzAt is { } b && Sounds.Clip("buzz") is { } buzz)
            Keep(loops, "buzz", new(buzz, b, Amp(_buzzDb), 2, 14, AudioGroup.Ambience));
        if (_hissAt is { } h && Sounds.Clip("hiss") is { } hiss)
            Keep(loops, "hiss", new(hiss, h, Amp(-15), 1.6f, 9, AudioGroup.Ambience));
    }

    private static readonly string[] HumKeys = ["hum0", "hum1", "hum2", "hum3"];

    /// <summary>Relays, a long way off, in ones and threes.</summary>
    private void RunRelays()
    {
        if (!_inHall || _silenced) return;
        _relaysT -= Dt;
        if (_relaysT > 0) return;
        _relaysT = RandRange(5, 16) / (.7f + _dread);
        float ang = _air.NextSingle() * Tau;
        var at = _hEye + new Vector3(Cos(ang), 0, Sin(ang)) * RandRange(11, 32);
        var a = World.Rooms["hall_a"];
        var b = World.Rooms["hall_b"];
        at.X = Math.Clamp(at.X, a.X0 + 1, b.X1 - 1);
        at.Z = Math.Clamp(at.Z, a.Z0 + 1, a.Z1 - 1);
        at.Y = RandRange(.4f, 2.2f);
        int n = 1 + _air.Next(4);
        Run(Relays(at, n), false);
    }

    private IEnumerator<W> Relays(Vector3 at, int n)
    {
        for (int i = 0; i < n; i++)
        {
            Sfx("relay", -5, at, 9, 60, AudioGroup.Ambience);
            yield return W.Real(RandRange(.07f, .22f));
        }
    }

    // ---------------------------------------------------------------- footsteps that are not yours

    /// <summary>Called on each of your footsteps.</summary>
    private void OnStep()
    {
        if (!_pacing) return;
        _pcOwed++;
        _pcQuiet = 0;
    }

    /// <summary>Someone keeps pace with you behind the racks. The LEDs go out where it is.</summary>
    private void RunPacer()
    {
        if (!_pacing)
        {
            _pacerWait -= Dt * (.4f + 1.3f * _dread);
            if (_pacerWait <= 0 && InAisle() && _walkT > 3 && _watch == 0)
            {
                float dir = Abs(_moveDir.Z) > .5f ? Sign(_moveDir.Z) : 0;
                if (dir != 0)
                {
                    float side = _air.NextSingle() < .5f ? -1 : 1;
                    _pacing = true;
                    _pcX = _aisle.X + side * 1.09f;
                    _pcSx = _aisle.X + side * AislePitch * .5f;
                    _pcZ = _hEye.Z - dir * 8;
                    _pcDir = dir;
                    _pcOwed = 0;
                    _pcQuiet = _pcWait = 0;
                    _pcExtra = 1 + _air.Next(2);
                    _pcFade = 1;
                    _pacerWait = RandRange(70, 150);
                }
            }
            return;
        }
        _pcQuiet += Dt;
        _pcWait -= Dt;
        bool gone = !_inHall || Abs(_hEye.X - _pcSx) > 4.5f;
        if (_pcQuiet > .95f && _pcExtra > 0 && _pcOwed == 0 && !gone)
        {
            // you stopped. It takes one more.
            _pcOwed = 1;
            _pcExtra--;
            _pcWait = RandRange(0, .25f);
            _pcQuiet = .3f;
        }
        if (_pcOwed > 0 && _pcWait <= 0)
        {
            _pcOwed--;
            _pcWait = .16f;
            float ahead = (_pcZ - _hEye.Z) * _pcDir;
            if (ahead < .4f) _pcZ += _pcDir * .92f;
            Sfx($"step_p{_air.Next(3)}", -7, new(_pcSx, .1f, _pcZ), 3.5f, 25);
        }
        if (gone || _pcQuiet > 2.6f && _pcExtra <= 0) _pcFade -= Dt * .7f;
        _dyn = new(_pcX, _pcZ, 1.25f, Math.Clamp(_pcFade, 0, 1));
        if (_pcFade <= 0)
        {
            _dyn = NoZone;
            _pacing = false;
        }
    }

    /// <summary>You stop, and there is one step more from where you came.</summary>
    private void RunEcho()
    {
        _echoWait -= Dt;
        if (_echoWait > 0 || _pacing || _hRoom is "" or "security" or "mantrap" or "dock") return;
        if (_walkT > 5 && _stillT > 0 && _stillT < .1f)
        {
            _echoWait = RandRange(35, 90);
            if (_air.NextSingle() < .15f + .45f * _dread)
            {
                var at = _hEye - _moveDir * RandRange(5, 7.5f);
                at.Y = _hEye.Y - 1.5f;
                Run(Echo(at, _moveDir), false);
            }
        }
    }

    private IEnumerator<W> Echo(Vector3 at, Vector3 dir)
    {
        yield return W.Real(.42f);
        Sfx($"step_s{_air.Next(5)}", -9, at, 3.5f, 25);
        if (_air.NextSingle() < .4f)
        {
            yield return W.Real(.5f);
            Sfx($"step_s{_air.Next(5)}", -12, at + dir * .7f, 3.5f, 25);
        }
    }

    // ---------------------------------------------------------------- someone at the end of the aisle

    private static bool InHalls(Vector3 p) =>
        p.X > World.Rooms["hall_a"].X0 + 1 && p.X < World.Rooms["hall_b"].X1 - 1 && p.Z > -EndPad + 1 && p.Z < HallZ1 - 1;

    private void ShowWatcher(Vector3 at)
    {
        _watchAt = at;
        _watch = 1;
        _watchSeen = 0;
        _watchT = 30;
    }

    private void HideWatcher(bool noticed)
    {
        if (noticed) Stir(_watchAt + new Vector3(0, 2.5f, 0), 9);
        _watch = 0;
        _watchT = RandRange(80, 200) / (.5f + 1.2f * _dread);
    }

    /// <summary>It stands where you are not looking. Once you have seen it, looking away is enough.</summary>
    private void RunWatcher()
    {
        bool allowed = _inHall && _act >= 1 && _dread > .12f && !(_act >= 4 && _hRoom == "hall_b");
        if (_watch == 0)
        {
            _watchT -= Dt;
            if (_watchT > 0 || !allowed || _pacing) return;
            // the far mouth of this aisle, or the cross aisle, whichever is behind you
            var spots = new List<Vector3>();
            if (InAisle())
                foreach (float z in new[] { -1.2f, (GapZ0 + GapZ1) / 2, _aisle.Len + 1.2f })
                    spots.Add(new(_aisle.X, 0, z));
            else
                foreach (float k in new[] { -4f, -3f, 3f, 4f })
                    spots.Add(new(_hEye.X + k * AislePitch, 0, _hEye.Z));
            for (int i = spots.Count - 1; i > 0; i--)
            {
                int j = _air.Next(i + 1);
                (spots[i], spots[j]) = (spots[j], spots[i]);
            }
            foreach (var p in spots)
            {
                float d = Vector3.Distance(p, _hEye with { Y = 0 });
                if (d < 13 || d > 30 || Sees(p + new Vector3(0, 1.4f, 0), .15f, 60) || !InHalls(p)) continue;
                if (_act >= 4 && World.Rooms["hall_b"].Contains(p)) continue;
                ShowWatcher(p);
                return;
            }
            _watchT = 6;
            return;
        }
        var at = _watchAt + new Vector3(0, 1.4f, 0);
        float dist = Vector3.Distance(at, _hEye);
        _watchT -= Dt;
        bool inView = Sees(at, .72f, 40);
        if (_watch == 1)
        {
            if (inView && ClearTo(at))
            {
                _watchSeen += Dt;
                if (_watchSeen > .3f)
                {
                    _watch = 2;
                    Sfx("stall", -16);
                    Sting("reveal");
                }
            }
            if (_watchT <= 0 && !Sees(at, .3f, 60)) HideWatcher(false);
            else if (dist < 8 || !allowed)
            {
                if (inView) BlinkAway();
                else HideWatcher(false);
            }
        }
        else if (!Sees(at, .45f, 60) || !allowed) HideWatcher(true);
        else if (dist < 9.5f) BlinkAway();
    }

    /// <summary>Too close to stay: every light near it drops for a moment, and it is not there after.</summary>
    private void BlinkAway()
    {
        var at = _watchAt;
        HideWatcher(true);
        _dyn = new(at.X, at.Z, 4, 1);
        Sfx("tick", -2, at + new Vector3(0, 2.8f, 0), 6, 40);
        for (int i = 0; i < _out.Length; i++)
        {
            var s = World.Strips[i];
            if (StripLive(i) && !_out[i] && !_stripBusy[i] && Abs(s.X - at.X) < 3 && Abs(s.Z - at.Z) < 7)
            {
                _zoneT[i] = T + RandRange(4, 9);
                StripOut(i, true);
                Spark(i, new(s.X, 3.05f, s.Z));
            }
        }
        Run(AfterBlink(), false);
    }

    private IEnumerator<W> AfterBlink()
    {
        yield return W.Real(2.5f);
        if (!_pacing) _dyn = NoZone;
    }
}
