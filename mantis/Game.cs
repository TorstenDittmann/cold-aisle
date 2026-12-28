using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Mantis.Core;
using Mantis.Game;
using Mantis.Rendering;
using static Mantis.Game.PlayerButtons;
using static System.MathF;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>
/// Cold Aisle on Mantis. One technician, one night shift, five acts, three endings. Every
/// rule runs in OnCommand at 60 ticks a second from seeded state, so the night can be played
/// back, inspected at any tick and checked without a display.
/// </summary>
public sealed partial class ProjectGame : CommandGame
{
    public ProjectGame() : base(256) { }

    public override string Title => "Cold Aisle";
    public override string BindingId => "cold-aisle";
    public override bool SupportsViewSwitch => false;
    public override string ActionLabel => "Use";
    public override bool IsComplete => _ended && _endingAge > 6;
    public override Replay<PlayerCommand> CommandReplay => _route.Value;
    private static readonly Lazy<Replay<PlayerCommand>> _route = new(Route.Load, true);
    public override CommandBindings Bindings { get; } = CommandBindings.Default
        .Remap("KeyE", "KeyX", swap: true)
        .Remap("KeyQ", "Tab", swap: true)
        .Remap("Pause", "KeyO");

    public static Building World => _world.Value;
    private static readonly Lazy<Building> _world = new(() => new Building(), true);
    private const float Dt = 1f / 60;

    // ---------------------------------------------------------------- the technician
    private const float WalkSpeed = 1.9f, JogSpeed = 3.7f, CrouchSpeed = 1f, EyeStand = 1.64f, EyeCrouch = .92f, Reach = 2.3f;
    private const float BatteryLife = 150, BatteryCharge = 50, ChargeDelay = 5, ChargeDelayEmpty = 8, BatteryLow = .2f, BatteryRestart = .12f;
    private Vector3 _feet;
    private Vector2 _velocity;
    private float _fov = 66;
    private float _yaw, _pitch, _eye, _bob, _stride, _breath, _roll, _wake, _lean;
    private float _stamina, _battery, _rest, _cut, _iris, _torchFlicker, _turned, _walked;
    private bool _crouch, _jog, _winded, _torch, _batteryDead, _frozen, _hold;
    private string? _target;
    private Random _rng = new(0);
    private string _room = "";
    private PlayerButtons _held;
    private float _leanAxis;

    // ---------------------------------------------------------------- the building as it stands
    private readonly Dictionary<string, bool> _props = [];
    private readonly HashSet<string> _darkRooms = [];
    private readonly HashSet<int> _lampsOut = [];
    private bool[] _stripOn = [];
    private readonly DoorState[] _doors = new DoorState[11];
    private int _version;          // bumped whenever something the renderer caches changes
    private float _shutter, _clock = 1320, _dim = 1, _noise;
    private int _tick;

    public sealed class DoorState
    {
        public float Open, Target, Hold, Flash;
        public string State = "red";
        public bool FlashOk;
    }

    private bool Prop(string id) => _props.TryGetValue(id, out bool on) ? on : DefaultProp(id);

    private static bool DefaultProp(string id) =>
        !(id.EndsWith(":off") || id.EndsWith(":open") || id == "dawn" || id.StartsWith("fibre:lit") || id == "job_mmr_seated"
          || id == "job_ups_green" || id == "chiller_led:green" || id == "b07_led");

    private void SetProp(string id, bool on)
    {
        if (Prop(id) == on) return;
        _props[id] = on;
        _version++;
    }

    private Vector3 Forward => new(-Sin(_yaw) * Cos(_pitch), Sin(_pitch), -Cos(_yaw) * Cos(_pitch));
    private Vector3 Flat => new(-Sin(_yaw), 0, -Cos(_yaw));
    private Vector3 Right => new(Cos(_yaw), 0, -Sin(_yaw));
    private Vector3 Eye => _feet + new Vector3(0, _eye, 0) + Flat * _lean;
    private float GroundSpeed => _velocity.Length();

    /// <summary>The view at the start of this tick, which a draw blends from.</summary>
    private Vector3 _drawEye;
    private float _drawYaw, _drawPitch;

    protected override void OnReset()
    {
        _rng = new Random(Seed * 7919 + 17);
        _tick = 0;
        _feet = Vector3.Zero;
        _velocity = Vector2.Zero;
        _yaw = _pitch = _bob = _stride = _breath = _roll = _wake = _lean = 0;
        ResetFront();
        _fov = Fov0;
        _eye = EyeStand;
        _stamina = _battery = _iris = 1;
        _rest = _cut = _torchFlicker = _turned = _walked = 0;
        _crouch = _jog = _winded = _torch = _batteryDead = _frozen = _hold = false;
        _target = null;
        _room = "";
        _held = 0;
        _leanAxis = 0;
        _props.Clear();
        _darkRooms.Clear();
        _lampsOut.Clear();
        _stripOn = World.Strips.Select(s => !s.Dead).ToArray();
        for (int i = 0; i < _doors.Length; i++) _doors[i] = new();
        _shutter = 0;
        _clock = 1320;
        _dim = 1;
        _noise = 0;
        _version++;
        ResetUi();
        ResetFigure();
        ResetSound();
        ResetAir();
        ResetHands();
        ResetStory();
        int act = Seed is >= 1 and <= 5 ? Seed : 0;
        if (act > 0)
        {
            _front = 0;
            StartAt(act);
        }
        else if (_front == 0) NewGame();
    }

    protected override void OnCommand(PlayerCommand command)
    {
        _tick++;
        _shake.Tick();
        HearRooms();
        (_drawEye, _drawYaw, _drawPitch) = (View().Eye, _yaw, _pitch);
        if (FrontTick(command))
        {
            _room = World.RoomAt(_feet);
            Beds();
            return;
        }
        // paused: the settings take the input, and you stand still while the building goes on
        if (PauseTick(command)) command = default;
        var pressed = command.Pressed;
        bool leanTap = command.Lean != 0 && _leanAxis == 0;
        _leanAxis = (float)command.Lean;
        _held = command.Held;

        UpdateUi(command, pressed, leanTap);
        bool control = Controllable;
        if (control)
        {
            if (!_frozen)
            {
                _yaw = (float)Math.IEEERemainder(_yaw - command.LookX * Sens, Math.Tau);
                _pitch = Math.Clamp(_pitch + (float)command.LookY * Sens * (Invert ? -1 : 1), -1.45f, 1.45f);
                _turned += Abs((float)command.LookX) + Abs((float)command.LookY);
            }
            if ((pressed & Interact) != 0 && !_frozen) ToggleTorch();
            if ((pressed & Inventory) != 0 && _haveHandheld && !_terminal.Open) ToggleHandheld();
            if (_handheldUp && ((pressed & Reload) != 0 || leanTap)) NextPage();
            if ((pressed & (Use | Fire)) != 0 && !_frozen && !_terminal.Open) UseTarget();
        }
        Move(control ? command : default);
        UpdateDoors();
        Torch();
        Atmos();
        Figure();
        Haunt();
        HandsTick();
        StoryTick();
        RunScripts();
        Cine();
        string now = World.RoomAt(_feet);
        if (now != "" && now != _room)
        {
            string before = _room;
            _room = now;
            OnRoom(now, before);
        }
        Beds();
    }

    /// <summary>Whether play input reaches the technician: not in a cutscene, a fade or an ending.</summary>
    private bool Controllable => !_cine.Playing && !_ended && !_hold && !_handHold && _lid < .5f && !_busyInput;

    // ---------------------------------------------------------------- moving

    private readonly List<PhysicsBox> _near = new(256);
    private static Dictionary<(int, int), List<int>>? _grid;

    private static Dictionary<(int, int), List<int>> Grid()
    {
        if (_grid != null) return _grid;
        var grid = new Dictionary<(int, int), List<int>>();
        var solids = World.Solids;
        for (int i = 0; i < solids.Count; i++)
        {
            var b = solids[i];
            if (b.HalfSize.X > 30 || b.HalfSize.Z > 30) continue;   // floor slabs are added by height
            for (int x = (int)Floor(b.Min.X / 4); x <= (int)Floor(b.Max.X / 4); x++)
                for (int z = (int)Floor(b.Min.Z / 4); z <= (int)Floor(b.Max.Z / 4); z++)
                {
                    if (!grid.TryGetValue((x, z), out var list)) grid[(x, z)] = list = [];
                    list.Add(i);
                }
        }
        return _grid = grid;
    }

    private void Gather(Vector3 at, float reach)
    {
        _near.Clear();
        var solids = World.Solids;
        foreach (var s in solids)
            if (s.HalfSize.X > 30 || s.HalfSize.Z > 30) _near.Add(s);
        var grid = Grid();
        var seen = new HashSet<int>();
        for (int x = (int)Floor((at.X - reach) / 4); x <= (int)Floor((at.X + reach) / 4); x++)
            for (int z = (int)Floor((at.Z - reach) / 4); z <= (int)Floor((at.Z + reach) / 4); z++)
                if (grid.TryGetValue((x, z), out var list))
                    foreach (int i in list)
                        if (seen.Add(i)) _near.Add(solids[i]);
        foreach (var (id, box) in World.PropSolids)
            if (Prop(id)) _near.Add(box);
        for (int i = 0; i < _doors.Length; i++)
        {
            var d = World.Doors[i];
            if (Vector3.DistanceSquared(d.Position, at) > (reach + 2) * (reach + 2)) continue;
            if (_doors[i].Open >= 1) continue;
            _near.Add(DoorLeaf(i));
        }
    }

    private PhysicsBox DoorLeaf(int i)
    {
        var d = World.Doors[i];
        var centre = d.Position + new Vector3(0, 1.05f, 0) - d.Slide * (_doors[i].Open * 1.14f);
        var half = d.AlongX ? new Vector3(.58f, 1.05f, .035f) : new Vector3(.035f, 1.05f, .58f);
        return new(centre, half);
    }

    private void Move(PlayerCommand command)
    {
        bool low = _room == "plenum";
        _crouch = low || (command.Held & Crouch) != 0 && !_frozen;
        if (_winded && _stamina > .4f) _winded = false;
        _jog = (command.Held & Sprint) != 0 && !_crouch && !_frozen && !_winded;
        float speed = _crouch ? CrouchSpeed : _jog ? float.Lerp(3, JogSpeed, Math.Clamp(_stamina / .3f, 0, 1)) : WalkSpeed;
        var input = _frozen ? Vector2.Zero : new Vector2((float)command.MoveX, (float)command.MoveY);
        if (input.LengthSquared() > 1) input = Vector2.Normalize(input);
        var dir3 = Right * input.X + Flat * input.Y;
        if (_walkTo is { } walkTo)
        {
            // stepping up to something at arm's length
            var gap = new Vector3(walkTo.X - _feet.X, 0, walkTo.Z - _feet.Z);
            if (gap.Length() < .06f)
            {
                _walkTo = null;
                dir3 = Vector3.Zero;
            }
            else
            {
                dir3 = Vector3.Normalize(gap) * Min(1, gap.Length() / .25f + .25f);
                speed = Min(speed, WalkSpeed);
            }
        }
        var want = new Vector2(dir3.X, dir3.Z) * speed;
        var delta = want - _velocity;
        float change = 14 * Dt;
        _velocity += delta.LengthSquared() > change * change ? Vector2.Normalize(delta) * change : delta;

        float height = _crouch ? 1.05f : 1.8f;
        var centre = _feet + new Vector3(0, height / 2 + .02f, 0);
        Gather(centre, 3);
        var before = _feet;
        if (_velocity != Vector2.Zero)
        {
            var p = Slide(new Vector2(_feet.X, _feet.Z), _velocity * Dt, _feet.Y + .12f, _feet.Y + height);
            _feet = new(p.X, _feet.Y, p.Y);
            _velocity = (p - new Vector2(before.X, before.Z)) / Dt;
        }
        float moved = new Vector2(_feet.X - before.X, _feet.Z - before.Z).Length();
        _walked += moved;
        float ground = moved / Dt;
        _eye = float.Lerp(_eye, _crouch ? EyeCrouch : EyeStand, 1 - Exp(-10 * Dt));
        _bob += Dt * ground * 3.4f;
        // the view widens a little at a jog, easing there as player.gd's camera does
        _fov = float.Lerp(_fov, Fov0 + (_jog && GroundSpeed > 2.4f ? 5 : 0), 1 - Exp(-4 * Dt));
        _breath += Dt * (1.5f + 1.2f * Math.Clamp(ground / JogSpeed, 0, 1));
        float side = Vector2.Dot(_velocity, new Vector2(Right.X, Right.Z));
        _roll = float.Lerp(_roll, -side / JogSpeed * .022f, 1 - Exp(-7 * Dt));
        _wake = Max(0, _wake - Dt / 4.5f);
        _stride += Dt * ground;
        if (_stride > (_crouch ? .62f : .78f))
        {
            _stride = 0;
            Footstep();
        }
        _jog = _jog && ground > 2.4f;
        _stamina = Math.Clamp(_stamina + (_jog ? -Dt / 15 : Dt / (ground > .5f ? 10 : 6.5f)), 0, 1);
        if (_stamina <= 0) _winded = true;
        _target = _frozen || _cine.Playing ? null : Aim();
    }

    /// <summary>
    /// The body is a capsule: a circle 0.28 m across in plan, so it slides round the corners of
    /// crates and racks the way it did in Godot, instead of catching on them as a box would.
    /// </summary>
    private Vector2 Slide(Vector2 p, Vector2 step, float y0, float y1)
    {
        const float R = .28f;
        int parts = Math.Max(1, (int)Ceiling(step.Length() / .1f));
        for (int k = 0; k < parts; k++)
        {
            p += step / parts;
            for (int iter = 0; iter < 4; iter++)
            {
                bool hit = false;
                foreach (var b in _near)
                {
                    if (b.Max.Y <= y0 || b.Min.Y >= y1) continue;
                    var min = new Vector2(b.Min.X, b.Min.Z);
                    var max = new Vector2(b.Max.X, b.Max.Z);
                    var closest = Vector2.Clamp(p, min, max);
                    var diff = p - closest;
                    float d2 = diff.LengthSquared();
                    if (d2 >= R * R) continue;
                    hit = true;
                    if (d2 > 1e-10f)
                    {
                        float d = Sqrt(d2);
                        p += diff / d * (R - d + 1e-4f);
                    }
                    else
                    {
                        // inside: leave by the nearest face
                        float l = p.X - min.X, r = max.X - p.X, n = p.Y - min.Y, f = max.Y - p.Y;
                        float m = Min(Min(l, r), Min(n, f));
                        if (m == l) p.X = min.X - R;
                        else if (m == r) p.X = max.X + R;
                        else if (m == n) p.Y = min.Y - R;
                        else p.Y = max.Y + R;
                    }
                }
                if (!hit) break;
            }
        }
        return p;
    }

    private void Footstep()
    {
        bool perforated = _room.StartsWith("hall_");
        string name = perforated ? $"step_p{_rng.Next(3)}" : $"step_s{_rng.Next(5)}";
        Sfx(name, _jog ? -4 : _crouch ? -22 : -12, pitch: .94f + _ear.NextSingle() * .12f);
        OnStep();
    }

    /// <summary>Put the technician somewhere, facing yaw, as build.gd's spots do.</summary>
    private void Place(Vector3 at, float yaw)
    {
        _feet = at with { Y = at.Y < -10 ? PlenumY : 0 };
        _yaw = yaw;
        _pitch = 0;
        _velocity = Vector2.Zero;
        _stamina = 1;
        _winded = false;
        _lean = 0;
        if (at.Y < -10) _eye = EyeCrouch;
        string now = World.RoomAt(_feet);
        if (now != "") _room = now;
    }

    private void Teleport(string spot)
    {
        var (at, yaw) = World.Spots[spot];
        Place(at, yaw);
    }

    /// <summary>Turn the eye to a point over secs, and lean in towards it.</summary>
    private IEnumerator<W> Face(Vector3 at, float secs, float lean = 0)
    {
        var to = at - Eye;
        float yaw = Atan2(-to.X, -to.Z);
        float pitch = Math.Clamp(Atan2(to.Y, new Vector2(to.X, to.Z).Length()), -1.3f, 1.3f);
        float y0 = _yaw, p0 = _pitch, l0 = _lean;
        float dy = (float)Math.IEEERemainder(yaw - y0, Math.Tau);
        for (float t = 0; t < secs; t += Dt)
        {
            float k = t / secs, e = .5f - .5f * Cos(PI * k);
            _yaw = y0 + dy * e;
            _pitch = float.Lerp(p0, pitch, e);
            _lean = float.Lerp(l0, lean, e);
            yield return W.Frame;
        }
        _yaw = y0 + dy;
        _pitch = pitch;
        _lean = lean;
    }

    // ---------------------------------------------------------------- what the dot is on

    private static bool Ray(Vector3 from, Vector3 dir, PhysicsBox box, float range, out float hit)
    {
        float enter = 0, exit = range;
        Vector3 lo = box.Min - from, hi = box.Max - from;
        for (int i = 0; i < 3; i++)
        {
            if (Abs(dir[i]) < 1e-7f)
            {
                if (lo[i] > 0 || hi[i] < 0) { hit = 0; return false; }
                continue;
            }
            float a = lo[i] / dir[i], b = hi[i] / dir[i];
            enter = Max(enter, Min(a, b));
            exit = Min(exit, Max(a, b));
        }
        hit = enter;
        return enter <= exit;
    }

    /// <summary>The distance to the first solid thing along a ray, or range.</summary>
    private float Cast(Vector3 from, Vector3 dir, float range)
    {
        Gather(from + dir * (range / 2), range / 2 + 1);
        float best = range;
        foreach (var s in _near)
            if (Ray(from, dir, s, best, out float t) && t > 0 && t < best) best = t;
        return best;
    }

    private string? Aim()
    {
        var eye = Eye;
        var dir = Forward;
        float wall = Cast(eye, dir, Reach);
        string? best = null;
        float bestT = wall + .05f;
        foreach (var (id, use) in World.Uses)
        {
            if (Vector3.DistanceSquared(use.Centre, eye) > 16) continue;
            if (Ray(eye, dir, use.Box, Reach, out float t) && t < bestT && PromptFor(id) != "")
            {
                bestT = t;
                best = id;
            }
        }
        for (int i = 0; i < _doors.Length; i++)
        {
            var d = World.Doors[i];
            if (Vector3.DistanceSquared(d.Position, eye) > 16) continue;
            foreach (float s in new[] { -1f, 1f })
            {
                var at = d.Position + d.Slide * .82f + d.Normal * (s * .2f) + new Vector3(0, 1.2f, 0);
                var half = d.AlongX ? new Vector3(.18f, .25f, .15f) : new Vector3(.15f, .25f, .18f);
                if (Ray(eye, dir, new(at, half), Reach, out float t) && t < bestT)
                {
                    bestT = t;
                    best = "door:" + d.Id;
                }
            }
            if (_doors[i].Open < 1 && Ray(eye, dir, DoorLeaf(i), Reach, out float tp) && tp < bestT + .1f)
            {
                bestT = tp;
                best = "door:" + d.Id;
            }
        }
        return best;
    }

    private void UseTarget()
    {
        if (_target == null || _busy) return;
        if (_target.StartsWith("door:"))
        {
            if (_handsBusy) return;
            Run(Swipe(_target[5..]), false);
            return;
        }
        if (_handsBusy) return;
        if (HandsWant(_target)) Run(HandAct(_target, World.Uses[_target].Centre), false);
        else OnUse(_target);
    }

    // ---------------------------------------------------------------- doors

    private int DoorIndex(string id) => World.Doors.FindIndex(d => d.Id == id);
    private DoorState DoorOf(string id) => _doors[DoorIndex(id)];

    private void UpdateDoors()
    {
        for (int i = 0; i < _doors.Length; i++)
        {
            var d = _doors[i];
            float before = d.Open;
            if (d.Target > d.Open) d.Open = Min(1, d.Open + Dt * 1.7f);
            else if (d.Target < d.Open) d.Open = Max(0, d.Open - Dt * 1.3f);
            if (d.Open >= 1 && d.Target >= 1)
            {
                d.Hold -= Dt;
                if (d.Hold <= 0 && Vector3.Distance(_feet, World.Doors[i].Position) > 1.5f)
                {
                    d.Target = 0;
                    Sfx("door_close", -9, World.Doors[i].Position);
                }
            }
            if (d.Flash > 0) d.Flash -= Dt;
            if (before != d.Open) _version++;
        }
    }

    private void SetDoorState(string id, string state) => DoorOf(id).State = state;

    private void Badge(int i)
    {
        if (i < 0) return;
        var d = _doors[i];
        var plan = World.Doors[i];
        if (d.Target >= 1)
        {
            d.Hold = 3;
            return;
        }
        bool ok = OnBadge(plan);
        d.Flash = .6f;
        d.FlashOk = ok;
        if (ok)
        {
            Sfx("beep", 0, plan.Position);
            OpenNow(i);
        }
        else Sfx("deny", 0, plan.Position);
    }

    private void OpenNow(int i, float hold = 3.5f)
    {
        var d = _doors[i];
        if (d.Target < 1) Sfx("door", -7, World.Doors[i].Position);
        d.Target = 1;
        d.Hold = hold;
    }

    private void Shut(string id)
    {
        var d = DoorOf(id);
        d.Target = 0;
        d.Open = 0;
        _version++;
    }

    // ---------------------------------------------------------------- the torch

    private void ToggleTorch()
    {
        if (!_torch && _batteryDead)
        {
            Sfx("tick", -9);
            return;
        }
        _torch = !_torch;
        Sfx("tick", -6);
        _cellsShown = 3;
    }

    private void Torch()
    {
        bool running = !_cine.Playing;
        if (_torch && running)
        {
            _rest = 0;
            _battery = Max(0, _battery - Dt / BatteryLife);
            if (_battery <= 0)
            {
                _torch = false;
                _batteryDead = true;
                Sfx("tick", -8);
            }
        }
        else if (running)
        {
            _rest += Dt;
            if (_rest > (_batteryDead ? ChargeDelayEmpty : ChargeDelay)) _battery = Min(1, _battery + Dt / BatteryCharge);
        }
        if (_batteryDead && _battery >= BatteryRestart) _batteryDead = false;
        if (_battery < BatteryLow)
        {
            float low = 1 - _battery / BatteryLow;
            _cut -= Dt;
            if (_cut <= 0 && _rng.NextSingle() < Dt * (.15f + 2.6f * low * low))
                _cut = .04f + _rng.NextSingle() * (.05f + .25f * low);
        }
        else _cut = 0;
        if (_torch)
        {
            // the eye closes down when the lamp is on something near
            float reach = Cast(Eye, Forward, 14);
            float open = Math.Clamp(Pow(reach / 5.5f, 1.1f), .1f, 1);
            _iris = float.Lerp(_iris, open, 1 - Exp(-Dt * (open < _iris ? 9 : 3.5f)));
        }
        _torchK = TorchLevel();
    }

    private float _torchK;

    /// <summary>How much light the lamp gives this tick, 0 when it is off.</summary>
    private float TorchLevel()
    {
        if (!_torch) return 0;
        float k = 1;
        if (_battery < BatteryLow)
        {
            float low = 1 - _battery / BatteryLow;
            k = float.Lerp(1, .45f, low) * (1 - .18f * low * (.5f + .5f * Sin(_tick * .1f) * Sin(_tick * .39f)));
            if (_cut > 0) k *= low > .6f ? .04f : .25f;
        }
        if (_torchFlicker > 0)
        {
            float n = Sin(_tick * .52f) * Sin(_tick * .29f);
            k *= 1 - _torchFlicker * (.5f + .5f * n) * (_rng.NextSingle() > .08f ? 1 : 1.6f);
        }
        return Max(0, k) * _iris;
    }

    // ---------------------------------------------------------------- state for inspection

    private static float Q(float n) => Round(n, 3);

    public override JsonObject State => new()
    {
        ["player"] = new JsonObject
        {
            ["x"] = Q(_feet.X), ["y"] = Q(_feet.Y), ["z"] = Q(_feet.Z), ["yaw"] = Q(_yaw), ["pitch"] = Q(_pitch),
            ["room"] = _room, ["crouch"] = _crouch, ["jog"] = _jog, ["torch"] = _torch, ["battery"] = Q(_battery),
            ["stamina"] = Q(_stamina), ["target"] = _target, ["frozen"] = _frozen
        },
        ["story"] = new JsonObject
        {
            ["act"] = _act, ["step"] = _step, ["clock"] = Clock(_clock), ["defy"] = _defy, ["caught"] = _caughtN,
            ["notes"] = new JsonArray(_notes.Select(n => (JsonNode)n).ToArray()),
            ["flags"] = new JsonArray(_flags.Order().Select(n => (JsonNode)n).ToArray()),
            ["jobs"] = new JsonArray(_jobs.Select(n => (JsonNode)n).ToArray()),
            ["queue"] = _queue.Count, ["ended"] = _ended, ["ending"] = _endingKind, ["objective"] = Objective()
        },
        ["air"] = new JsonObject
        {
            ["dread"] = Q(_dread), ["out"] = _out.Count(o => o), ["dying"] = _dying.Count, ["watch"] = _watch, ["pacing"] = _pacing,
            ["moment"] = _unc, ["seen"] = new JsonArray(_uncCount.OrderBy(k => k.Key).Select(k => (JsonNode)$"{k.Key}:{k.Value}").ToArray()),
            ["desk"] = Q(_deskYaw), ["hands"] = _handsBusy ? _right.Pose : ""
        },
        ["figure"] = new JsonObject
        {
            ["active"] = _figActive, ["x"] = Q(_figPos.X), ["z"] = Q(_figPos.Z), ["hunting"] = Q(_hunting), ["seizing"] = _seizing
        },
        ["screen"] = new JsonObject
        {
            ["cutscene"] = _cine.Playing, ["caption"] = _cine.Caption, ["toast"] = _toastT > 0 ? _toast : "",
            ["terminal"] = _terminal.Open ? _terminal.Title : "", ["handheld"] = _handheldUp ? Pages[_page] : "",
            ["cctv"] = _cctvOpen
        }
    };
}
