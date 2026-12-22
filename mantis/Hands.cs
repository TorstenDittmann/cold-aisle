using System.Numerics;
using static System.MathF;
using static System.Numerics.Matrix4x4;

namespace MantisProject;

/// <summary>
/// Your hands, after scripts/hands.gd. They come up into view whenever you work on something:
/// the eye turns to the thing, leans in, and a hand reaches, presses, pulls or lifts. They hang
/// off the camera, so they are always exactly where you are looking. All of it is game state,
/// stepped once a tick, so a replay moves them the same way.
/// </summary>
public sealed partial class ProjectGame
{
    public static readonly Vector3 HandRest = new(.3f, -.62f, -.3f);
    /// <summary>The badge card, and where it sits in the closed right hand: level with the crease
    /// between thumb and first finger, its back third inside the fist.</summary>
    public static readonly Vector3 CardSize = new(.056f, .003f, .088f);
    public static readonly Vector3 CardAt = new(-.042f, -.04f, -.115f);
    public static readonly Vector3 CardTurn = new(0, -.175f, -.14f);
    /// <summary>Where the torch lens is held: low in the left fist.</summary>
    public static readonly Vector3 TorchAt = new(-.2f, -.185f, -.58f);
    public const float Wr = .04f;

    private static readonly Dictionary<string, string> HandKinds = new()
    {
        ["rack_a147"] = "swap", ["rack_b07"] = "plug", ["panel7"] = "plug",
        ["abort_a"] = "press", ["epo_b"] = "press", ["fire_panel_a"] = "press", ["chiller2"] = "press",
        ["damper"] = "press", ["damper_pull"] = "pull", ["breaker_b2"] = "press", ["cage_gate"] = "pull",
        ["console7"] = "press", ["dock_shutter"] = "pull",
        ["handheld"] = "take", ["desk_bin"] = "drop", ["note1"] = "take", ["note2"] = "take", ["note3"] = "take",
        ["handover"] = "take", ["ups_log"] = "take",
        ["job_ups"] = "press", ["job_mmr"] = "plug", ["job_plant"] = "pull",
        ["hatch_b"] = "lift", ["hatch_mmr"] = "lift", ["hatch_cage"] = "lift",
        ["hatch_m"] = "climb", ["hatch_h_up"] = "climb", ["hatch_c"] = "climb",
    };

    /// <summary>One arm: where it is held in front of the eye, how it is turned, how the wrist is
    /// bent, which of the four sculpted hands shows, and the move it is part way through.</summary>
    public sealed class Arm(float side)
    {
        public readonly float Side = side;
        public Vector3 Pos = new(side * HandRest.X, HandRest.Y, HandRest.Z);
        public Quaternion Rot = Quaternion.Identity;
        public Vector3 Wrist;
        public string Pose = "relaxed";
        public string PoseWant = "relaxed";
        public float PoseIn;
        // the move under way
        public Vector3 FromPos, ToPos;
        public Quaternion FromRot, ToRot;
        public float MoveT, MoveSecs;
        public bool EaseOut;
        public Vector3 WristFrom, WristTo;
        public float WristT, WristSecs;
    }

    private Arm _right = new(1), _left = new(-1);
    private bool _handsOn, _handsBusy, _handHold, _two;
    /// <summary>What the right hand holds: card, cable, paper, slab or drive. Left behind, it stays put.</summary>
    private string _item = "";
    private Matrix4x4? _itemLeft;
    private Vector2 _sway;
    private float _swayYaw, _swayPitch, _tk, _rise;
    private Vector3? _walkTo;

    private void ResetHands()
    {
        _right = new(1);
        _left = new(-1);
        _handsOn = _handsBusy = _handHold = _two = false;
        _item = "";
        _itemLeft = null;
        _sway = Vector2.Zero;
        _swayYaw = _swayPitch = _tk = _rise = 0;
        _walkTo = null;
    }

    private static Quaternion Euler(Vector3 r) => Quaternion.CreateFromYawPitchRoll(r.Y, r.X, r.Z);

    /// <summary>Move an arm to a place in front of the eye over secs, turned by tilt, as the tweens in hands.gd do.</summary>
    private void MoveArm(Arm arm, Vector3 to, float secs, Vector3 tilt = default) => MoveArm(arm, to, secs, Euler(tilt));

    private static void MoveArm(Arm arm, Vector3 to, float secs, Quaternion rot)
    {
        arm.FromPos = arm.Pos;
        arm.FromRot = arm.Rot;
        arm.ToPos = to;
        arm.ToRot = rot;
        arm.MoveT = 0;
        arm.MoveSecs = Max(secs, 1e-4f);
        arm.EaseOut = secs > .25f;
    }

    /// <summary>Roll the hand about its wrist: x nods it down (negative) or back (positive), y swings it.</summary>
    private static void Bend(Arm arm, Vector3 bend, float secs = .2f)
    {
        arm.WristFrom = arm.Wrist;
        arm.WristTo = bend * .6f;
        arm.WristT = 0;
        arm.WristSecs = Max(secs, 1e-4f);
    }

    /// <summary>Change what a hand is doing. The change lands part-way through the move, when the
    /// hand is travelling fastest and the eye does not catch it.</summary>
    private static void Shape(Arm arm, string pose, float secs = .18f)
    {
        arm.PoseWant = pose switch { "grip" or "pinch" or "torch" => "fist", _ => pose };
        arm.PoseIn = secs * .45f;
        if (secs <= 0) arm.Pose = arm.PoseWant;
    }

    private static void Place(Arm arm, Vector3 pos)
    {
        arm.Pos = arm.FromPos = arm.ToPos = pos;
        arm.Rot = arm.FromRot = arm.ToRot = Quaternion.Identity;
        arm.MoveT = arm.MoveSecs = 1;
    }

    private static void StepArm(Arm arm)
    {
        if (arm.MoveT < arm.MoveSecs)
        {
            arm.MoveT = Min(arm.MoveSecs, arm.MoveT + Dt);
            float k = arm.MoveT / arm.MoveSecs;
            // cubic: out for a long reach, in and out for a short one
            float e = arm.EaseOut ? 1 - Pow(1 - k, 3) : k < .5f ? 4 * k * k * k : 1 - Pow(-2 * k + 2, 3) / 2;
            arm.Pos = Vector3.Lerp(arm.FromPos, arm.ToPos, e);
            arm.Rot = Quaternion.Slerp(arm.FromRot, arm.ToRot, e);
        }
        if (arm.WristT < arm.WristSecs)
        {
            arm.WristT = Min(arm.WristSecs, arm.WristT + Dt);
            float k = arm.WristT / arm.WristSecs;
            arm.Wrist = Vector3.Lerp(arm.WristFrom, arm.WristTo, .5f - .5f * Cos(PI * k));
        }
        if (arm.Pose != arm.PoseWant)
        {
            arm.PoseIn -= Dt;
            if (arm.PoseIn <= 0) arm.Pose = arm.PoseWant;
        }
    }

    /// <summary>Once a tick: the moves, the lag behind the eye, the torch coming up and the handheld rising.</summary>
    private void HandsTick()
    {
        StepArm(_right);
        StepArm(_left);
        // the hands lag a little behind the eye when it turns, and settle
        float dy = (float)Math.IEEERemainder(_yaw - _swayYaw, Math.Tau), dp = _pitch - _swayPitch;
        _swayYaw = _yaw;
        _swayPitch = _pitch;
        _sway += new Vector2(dy, -dp) * .5f;
        if (_sway.Length() > .045f) _sway = Vector2.Normalize(_sway) * .045f;
        _sway = Vector2.Lerp(_sway, Vector2.Zero, 1 - Exp(-8 * Dt));
        bool on = _torch && !_two && !_terminal.Open && !_cctvOpen;
        _tk = on ? Min(1, _tk + Dt * 4.5f) : Max(0, _tk - Dt * 4.5f);
        _rise = _handheldUp ? Min(1, _rise + Dt * 5) : Max(0, _rise - Dt * 5);
    }

    /// <summary>The sway and the stride, as they move the hands and the torch in front of the eye.</summary>
    private Vector3 HandOffset(out Vector3 bob)
    {
        float speed = Math.Clamp(GroundSpeed / 4.2f, 0, 1);
        bob = new Vector3(Cos(_bob) * .007f, -Abs(Sin(_bob)) * .011f, 0) * speed;
        bob.Y += Sin(_tick * 1000 / 60f * .0016f) * .0025f;
        return new Vector3(_sway.X, _sway.Y, 0) + bob;
    }

    /// <summary>Where the torch beam leaves from, and the way it points: from the lens in your left hand.</summary>
    private (Vector3 From, Vector3 Dir) TorchBeam()
    {
        var off = HandOffset(out var bob);
        var cam = CameraMatrix();
        var from = Vector3.Transform(TorchAt + off, cam);
        var turn = Euler(new(-_sway.Y * .8f + bob.Y * .6f, _sway.X * .8f + bob.X * .5f, 0));
        var dir = Vector3.TransformNormal(Vector3.Transform(-Vector3.UnitZ, turn), cam);
        return (from, Vector3.Normalize(dir));
    }

    /// <summary>The player's camera: its axes and where it is, so camera space maps to the world.</summary>
    private Matrix4x4 CameraMatrix()
    {
        var e = Eye + new Vector3(0, Sin(_bob) * .025f, 0);
        return CreateRotationZ(_roll) * CreateRotationX(_pitch) * CreateRotationY(_yaw) * CreateTranslation(e);
    }

    // ---------------------------------------------------------------- what the hands do

    private bool HandsWant(string id) =>
        HandKinds.ContainsKey(id) && !_handsBusy && !(id == "damper_pull" && !_flags.Contains("fibre"));

    private IEnumerator<W> LeanTo(float lean, float secs)
    {
        float l0 = _lean;
        for (float t = 0; t < secs; t += Dt)
        {
            _lean = float.Lerp(l0, lean, t / secs);
            yield return W.Frame;
        }
        _lean = lean;
    }

    /// <summary>Walk up to a point at arm's length, for a second or so at most.</summary>
    private IEnumerator<W> StepUp(Vector3 to, float most)
    {
        _walkTo = to;
        for (float t = 0; _walkTo != null && t < most; t += Dt) yield return W.Frame;
        _walkTo = null;
    }

    private void HoldItem(string id)
    {
        _item = id;
        _itemLeft = null;
    }

    /// <summary>Where the held thing sits, in the space of the arm.</summary>
    public static Matrix4x4 ItemLocal(string id)
    {
        if (id == "card") return CreateFromQuaternion(Euler(CardTurn)) * CreateTranslation(CardAt - new Vector3(0, 0, Wr) + new Vector3(0, 0, Wr));
        var size = ItemSize(id);
        return CreateTranslation(new Vector3(0, -.026f, -.1f - Wr - size.Z * .3f) + new Vector3(0, 0, Wr));
    }

    public static Vector3 ItemSize(string id) => id switch
    {
        "drive" => new(.11f, .028f, .16f),
        "cable" => new(.022f, .022f, .5f),
        "paper" => new(.15f, .004f, .2f),
        "slab" => new(.075f, .012f, .15f),
        _ => CardSize
    };

    public static Matrix4x4 ArmMatrix(Arm arm) => CreateFromQuaternion(arm.Rot) * CreateTranslation(arm.Pos);

    /// <summary>Badge a door. You step up to the reader and the card goes into its slot: once started
    /// it is carried through, and the door answers when the card is home.</summary>
    private IEnumerator<W> Swipe(string id)
    {
        int index = DoorIndex(id);
        var plan = World.Doors[index];
        if (_doors[index].Open >= 1 && _doors[index].Target >= 1)
        {
            Badge(index);
            yield break;
        }
        _handsBusy = _handHold = true;
        if (_handheldUp) ToggleHandheld();
        // the reader on your side of the door, and the way it faces
        float s = Vector3.Dot(_feet - plan.Position, plan.Normal) >= 0 ? 1 : -1;
        var n = plan.Normal * s;
        var at = plan.Position + plan.Slide * .82f + n * .15f + new Vector3(0, 1.2f, 0);
        // square on to the reader, at arm's length
        var stand = new Vector3(at.X, _feet.Y, at.Z) + n * .72f;
        var walk = StepUp(stand, 1);
        while (walk.MoveNext()) yield return walk.Current;
        Run(Face(at + new Vector3(0, .16f, 0), .3f, _lean), false);
        _handsOn = true;
        Place(_right, HandRest + new Vector3(-.1f, .25f, 0));
        Place(_left, HandRest * new Vector3(-1, 1, 1));
        Shape(_right, "grip", 0);
        HoldItem("card");
        Sfx($"cloth{_air.Next(2)}", -16);
        yield return W.Real(.32f);
        // the card goes in level and square to the slot, and the hand follows from how it holds the card
        var zAxis = n;
        var xAxis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, zAxis));
        var yAxis = Vector3.Cross(zAxis, xAxis);
        var look = new Matrix4x4(xAxis.X, xAxis.Y, xAxis.Z, 0, yAxis.X, yAxis.Y, yAxis.Z, 0, zAxis.X, zAxis.Y, zAxis.Z, 0, 0, 0, 0, 1);
        var item = CreateFromQuaternion(Euler(CardTurn));
        Invert(item, out var itemInv);
        var into = itemInv * look;
        var tip = new Vector3(0, 0, Wr) + (CardAt - new Vector3(0, 0, Wr)) + Vector3.Transform(new Vector3(0, 0, -CardSize.Z * .5f), item);
        var home = into * CreateTranslation(at - n * .03f - Vector3.Transform(tip, into));
        var before = into * CreateTranslation(at + n * .07f - Vector3.Transform(tip, into));
        Invert(CameraMatrix(), out var camInv);
        var a = before * camInv;
        var b = home * camInv;
        MoveArm(_right, a.Translation, .3f, Quaternion.CreateFromRotationMatrix(a));
        yield return W.Real(.3f);
        MoveArm(_right, b.Translation, .16f, Quaternion.CreateFromRotationMatrix(b));
        yield return W.Real(.16f);
        Sfx("click_m", -10, at);
        yield return W.Real(.16f);
        Badge(index);
        yield return W.Real(.3f);
        MoveArm(_right, a.Translation, .14f, Quaternion.CreateFromRotationMatrix(a));
        yield return W.Real(.14f);
        _handHold = false;
        Run(LeanTo(0, .3f), false);
        MoveArm(_right, HandRest, .3f);
        yield return W.Real(.3f);
        HoldItem("");
        Shape(_right, "relaxed", 0);
        _handsOn = false;
        _handsBusy = false;
    }

    /// <summary>Turn to the thing, reach for it, then let the story do what happens, then finish.</summary>
    private IEnumerator<W> HandAct(string id, Vector3 at)
    {
        string kind = HandKinds[id];
        _handsBusy = _handHold = true;
        _two = kind is "lift" or "climb" or "swap";
        if (_handheldUp) ToggleHandheld();   // it goes back on the belt: this takes both hands
        _handsOn = true;
        var side = new Vector3(-1, 1, 1);
        Place(_right, HandRest);
        Place(_left, HandRest * side);
        HoldItem(kind switch { "plug" => "cable", "drop" => "drive", _ => "" });
        // step up to it first: square on, at arm's length
        var flat = new Vector3(_feet.X - at.X, 0, _feet.Z - at.Z);
        float reachD = kind is "lift" or "climb" ? .95f : .78f;
        if (flat.Length() > reachD + .12f)
        {
            var walk = StepUp(new Vector3(at.X, _feet.Y, at.Z) + Vector3.Normalize(flat) * reachD, 1.2f);
            while (walk.MoveNext()) yield return walk.Current;
        }
        Shape(_right, kind switch { "press" => "point", "plug" => "pinch", "drop" => "grip", _ => "open" });
        Shape(_left, kind is "lift" or "climb" or "swap" ? "open" : "relaxed");
        Run(Face(at, .4f, kind is "lift" or "climb" ? 0 : .22f), false);
        Sfx($"cloth{_air.Next(2)}", -16);
        var reach = new Vector3(.1f, -.1f, -.42f);
        var tilt = new Vector3(.38f, .36f, 0);
        if (kind == "lift")
        {
            reach = new(.17f, -.19f, -.48f);
            tilt = new(-.1f, .22f, 0);
        }
        else if (kind == "climb")
        {
            reach = new(.2f, .12f, -.46f);
            tilt = new(.7f, .1f, 0);
        }
        var mirror = tilt * new Vector3(1, -1, 1);
        MoveArm(_right, reach, .42f, tilt);
        Bend(_right, kind switch { "press" => new(-.15f, 0, 0), "take" => new(-.35f, 0, 0), "pull" => new(-.2f, 0, 0), "lift" => new(.2f, 0, 0), _ => Vector3.Zero }, .4f);
        if (_two) Bend(_left, kind == "lift" ? new(.2f, 0, 0) : Vector3.Zero, .4f);
        if (_two) MoveArm(_left, reach * side + new Vector3(0, 0, .04f), .46f, mirror);
        yield return W.Real(.45f);
        _handHold = kind == "take";   // a thing being picked up keeps you there until it is in the hand
        var (sound, db) = kind switch
        {
            "press" => ("switch", -6f), "plug" => ("click_m", -4f), "pull" => ("latch", -8f), "take" => ("paper", -10f),
            "drop" => ("click_m", -8f), "swap" => ("click_m", -6f), "lift" => ("hatch", -5f), _ => ("cloth0", -10f)
        };
        if (!(kind == "take" && id == "handheld")) Sfx(sound, db, at);
        if (kind is "pull" or "take" or "swap" or "lift" or "climb")
        {
            Shape(_right, "grip", .12f);
            if (_two) Shape(_left, "grip", .12f);
        }
        if (kind == "lift" && (id != "hatch_b" || _haveLifter))
        {
            // the tile comes away, and there is a moment to look down the hole
            OpenHatch(id, true);
            MoveArm(_right, reach + new Vector3(.16f, .05f, .1f), .5f, tilt);
            MoveArm(_left, reach * side + new Vector3(.16f, .05f, .14f), .5f, mirror);
            yield return W.Real(.8f);
        }
        if (kind != "take") OnUse(id);
        switch (kind)
        {
            case "press":
                Bend(_right, new(.12f, 0, 0), .08f);
                MoveArm(_right, reach + new Vector3(0, .01f, -.09f), .09f, tilt);
                yield return W.Real(.09f);
                yield return W.Real(.07f);
                Bend(_right, Vector3.Zero, .2f);
                MoveArm(_right, reach + new Vector3(0, 0, .02f), .18f, tilt);
                yield return W.Real(.18f);
                break;
            case "plug":
                MoveArm(_right, reach + new Vector3(0, 0, -.12f), .16f, tilt);
                yield return W.Real(.16f);
                _itemLeft = ItemLocal(_item) * ArmMatrix(_right);   // the cable stays in its socket
                MoveArm(_right, reach + new Vector3(0, -.02f, .05f), .2f, tilt);
                yield return W.Real(.2f);
                break;
            case "pull":
                MoveArm(_right, reach + new Vector3(0, -.14f, .12f), .3f, tilt + new Vector3(-.3f, 0, 0));
                yield return W.Real(.3f);
                break;
            case "take":
                // it comes away in the hand: the thing itself is gone from where it lay, and is
                // lifted to the eye before anything is read
                if (World.Pieces.Any(p => p.Prop == id)) SetProp(id, false);
                HoldItem(id == "handheld" ? "slab" : "paper");
                Bend(_right, new(.25f, .1f, 0), .35f);
                MoveArm(_right, new(.07f, -.17f, -.34f), .38f, new Vector3(.75f, .3f, 0));
                yield return W.Real(.38f);
                yield return W.Real(.12f);
                _handHold = false;
                OnUse(id);
                break;
            case "drop":
                MoveArm(_right, reach + new Vector3(0, -.1f, -.05f), .2f, tilt);
                yield return W.Real(.2f);
                HoldItem("");
                break;
            case "swap":
                // the dead drive comes out, the spare goes in
                HoldItem("drive");
                MoveArm(_right, reach + new Vector3(0, 0, .2f), .45f, tilt);
                yield return W.Real(.45f);
                MoveArm(_right, new(.34f, -.3f, -.34f), .3f, tilt);
                yield return W.Real(.3f);
                MoveArm(_right, reach + new Vector3(0, 0, .2f), .3f, tilt);
                yield return W.Real(.3f);
                MoveArm(_right, reach + new Vector3(0, 0, -.04f), .4f, tilt);
                yield return W.Real(.4f);
                HoldItem("");
                MoveArm(_right, reach + new Vector3(0, 0, -.08f), .1f, tilt);
                yield return W.Real(.1f);
                break;
            case "lift":
                MoveArm(_left, reach * side + new Vector3(0, .16f, .06f), .4f, new Vector3(-.2f, -.15f, 0));
                MoveArm(_right, reach + new Vector3(0, .16f, .06f), .4f, new Vector3(-.2f, .15f, 0));
                yield return W.Real(.4f);
                break;
            case "climb":
                MoveArm(_left, reach * side + new Vector3(0, -.2f, .1f), .35f, mirror);
                MoveArm(_right, reach + new Vector3(0, .08f, -.05f), .35f, tilt);
                yield return W.Real(.35f);
                break;
        }
        _handHold = false;
        Run(LeanTo(0, .35f), false);
        Bend(_right, Vector3.Zero, .25f);
        Bend(_left, Vector3.Zero, .25f);
        Shape(_right, "relaxed", .25f);
        Shape(_left, "relaxed", .25f);
        MoveArm(_left, HandRest * side, .3f);
        MoveArm(_right, HandRest, .3f);
        yield return W.Real(.3f);
        HoldItem("");
        _handsOn = false;
        _two = false;
        _handsBusy = false;
    }
}
