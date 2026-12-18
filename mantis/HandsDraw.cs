using System.Numerics;
using Mantis.Game;
using Mantis.Rendering;
using static System.MathF;
using static System.Numerics.Matrix4x4;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>
/// The hands, the torch held in the left one and the handheld, built once from the sculpted
/// models the way hands.gd sizes them: each turned so the fingers point away, palm down,
/// scaled so its sleeve is ten centimetres wide, with a fleece sleeve carried on towards the
/// shoulder so no reach can ever show the end of an arm.
/// </summary>
public sealed class HandArt
{
    public sealed record Part(Mesh Mesh, Mesh Flipped, Matrix4x4 Local);

    public const float SleeveW = .1f;
    public Dictionary<string, List<Part>> Poses { get; } = [];
    public List<Part> Torch { get; } = [];
    public Part Lens { get; }
    public List<Part> Device { get; } = [];
    public Dictionary<string, Mesh> Items { get; } = [];

    private static readonly Dictionary<string, (Vector3 Euler, float Tip, float Trim, bool Mirror)> Fix = new()
    {
        ["open"] = (new(0, 180, 90), -.15f, 1, false),
        ["relaxed"] = (new(0, 180, 0), -.13f, 1, true),
        ["point"] = (new(0, -90, 0), -.15f, 1, true),
        ["fist"] = (new(90, -90, 0), -.075f, 1, false),
    };

    private static float Rad(float deg) => deg * PI / 180;
    private static Matrix4x4 Euler(Vector3 r) => CreateRotationZ(r.Z) * CreateRotationX(r.X) * CreateRotationY(r.Y);

    public HandArt()
    {
        var assets = Assets.Load(typeof(HandArt).Assembly);
        var cloth = Mat(new(.085f, .088f, .098f), 0);
        var cone = Cone();
        foreach (var (pose, fix) in Fix)
        {
            var batches = assets.Scene("hand_" + pose).Instantiate();
            var turn = Euler(new(Rad(fix.Euler.X), Rad(fix.Euler.Y), Rad(fix.Euler.Z)));
            if (fix.Mirror) turn *= CreateScale(-1, 1, 1);
            // measure it once turned: the far end is the elbow, and the sleeve there sets the size
            var pts = Points(batches, turn);
            var lo = new Vector3(float.MaxValue);
            var hi = new Vector3(float.MinValue);
            foreach (var v in pts)
            {
                lo = Vector3.Min(lo, v);
                hi = Vector3.Max(hi, v);
            }
            float cut = hi.Z - (hi.Z - lo.Z) * .12f;
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            foreach (var v in pts)
                if (v.Z > cut)
                {
                    x0 = Min(x0, v.X);
                    x1 = Max(x1, v.X);
                    y0 = Min(y0, v.Y);
                    y1 = Max(y1, v.Y);
                }
            float k = SleeveW / Max(x1 - x0, .001f) * fix.Trim;
            var at = new Vector3(-(x0 + x1) / 2, -(y0 + y1) / 2, -lo.Z) * k + new Vector3(0, 0, fix.Tip);
            var parts = new List<Part>();
            foreach (var b in batches)
                foreach (var inst in b.Instances)
                    parts.Add(Skin(b.Mesh, inst.Model * turn * CreateScale(k) * CreateTranslation(at)));
            float len = (hi.Z - lo.Z) * k + fix.Tip;
            parts.Add(Sleeve(cone, cloth, new(0, 0, len), Vector3.Normalize(new(0, -.12f, 1)), SleeveW / 2));
            Poses[pose] = parts;
        }

        // the torch: one sculpted piece, a left hand closed round the barrel, hung from its lens
        {
            var batches = assets.Scene("hand_torch").Instantiate();
            var turn = CreateRotationY(Rad(-115)) * CreateScale(-1, 1, 1) * CreateRotationZ(Rad(-104));
            var pts = Points(batches, turn);
            var lo = new Vector3(float.MaxValue);
            var hi = new Vector3(float.MinValue);
            foreach (var v in pts)
            {
                lo = Vector3.Min(lo, v);
                hi = Vector3.Max(hi, v);
            }
            float cut = lo.Z + (hi.Z - lo.Z) * .03f;
            var a = new Vector3(float.MaxValue);
            var b2 = new Vector3(float.MinValue);
            foreach (var v in pts)
                if (v.Z < cut)
                {
                    a = Vector3.Min(a, v);
                    b2 = Vector3.Max(b2, v);
                }
            float k = .039f / Max(b2.X - a.X, .001f);
            var lens = new Vector3((a.X + b2.X) / 2, (a.Y + b2.Y) / 2, lo.Z);
            float far = 0;
            foreach (var v in pts) far = Max(far, Vector3.Distance(v, lens));
            Vector3 elbow = default, mid = default;
            int en = 0, mn = 0;
            foreach (var v in pts)
            {
                float dd = Vector3.Distance(v, lens) / far;
                if (dd > .9f)
                {
                    elbow += v;
                    en++;
                }
                else if (dd > .6f && dd < .72f)
                {
                    mid += v;
                    mn++;
                }
            }
            elbow = (elbow / Math.Max(en, 1) - lens) * k;
            mid = (mid / Math.Max(mn, 1) - lens) * k;
            foreach (var b in batches)
                foreach (var inst in b.Instances)
                    Torch.Add(Skin(b.Mesh, inst.Model * turn * CreateScale(k) * CreateTranslation(-lens * k)));
            Torch.Add(Sleeve(cone, cloth, elbow, Vector3.Normalize(elbow - mid), .05f));
            var glass = new Mesh(cone.Vertices, cone.Indices) { Material = new PbrMaterial(new(0, 0, 0, 1), 0, 1, Lin3(.86f, .93f, 1) * 1.5f) };
            Lens = new(glass, glass, CreateScale(.034f, .002f, .034f) * CreateRotationX(PI / 2) * CreateTranslation(0, 0, -.001f));
        }

        foreach (var (id, colour, metal) in new[] { ("drive", new Vector3(.5f, .51f, .53f), .5f), ("cable", new(.85f, .58f, .04f), 0),
                     ("paper", new(.72f, .7f, .62f), 0), ("slab", new(.05f, .05f, .06f), .4f), ("card", new(.8f, .8f, .76f), .2f) })
            Items[id] = Mat(colour, metal);
        BuildDevice(cone);
    }

    // ---------------------------------------------------------------- the handheld

    public static readonly Vector2 Screen = new(.194f, .291f);

    private void BuildDevice(Mesh cone)
    {
        var rubber = Mat(new(.12f, .125f, .14f), 0, .3f);
        var bumper = Mat(new(.2f, .205f, .22f), 0, .3f);
        var gloss = Mat(new(.02f, .022f, .026f), .8f);
        var accent = Mat(new(.4f, .3f, .12f), 0);
        var metal = Mat(new(.32f, .33f, .35f), .6f);
        var glass = new Mesh(Geometry.Cube.Vertices, Geometry.Cube.Indices) { Material = new PbrMaterial(new(0, 0, 0, 1), 0, 1, Lin3(.03f, .036f, .044f)) };
        var red = Mat(new(.1f, .03f, .03f), .8f);
        var led = new Mesh(Geometry.Cube.Vertices, Geometry.Cube.Indices) { Material = new PbrMaterial(new(0, 0, 0, 1), 0, 1, Lin3(.1f, .5f, .2f) * 2) };
        var blob = Sphere();
        float bw = Screen.X + .046f, bh = Screen.Y + .066f;
        var mid = new Vector3(0, -.004f, -.011f);
        var deep = CreateRotationX(PI / 2);     // a cylinder pointing at the eye: the round corners
        void Box(Vector3 pos, Vector3 size, Mesh m) => Device.Add(new(m, m, CreateScale(size) * CreateTranslation(pos)));
        void Round(Vector3 pos, float r, float length, Mesh m, Matrix4x4 turn) =>
            Device.Add(new(Tinted(cone, m), Tinted(cone, m), CreateScale(r * 2, length, r * 2) * turn * CreateTranslation(pos)));
        Box(mid, new(bw - .03f, bh, .018f), rubber);
        Box(mid, new(bw, bh - .03f, .018f), rubber);
        foreach (float sx in new[] { -1f, 1f })
        {
            foreach (float sy in new[] { -1f, 1f })
                Round(mid + new Vector3(sx * (bw / 2 - .015f), sy * (bh / 2 - .015f), 0), .019f, .022f, bumper, deep);
            Round(mid + new Vector3(sx * bw / 2, 0, 0), .008f, bh - .09f, bumper, Identity);   // grip rails
        }
        Box(new(0, 0, -.0025f), new(Screen.X + .012f, Screen.Y + .012f, .003f), gloss);
        Box(new(0, 0, -.001f), new(Screen.X, Screen.Y, .004f), glass);
        Box(new(0, Screen.Y / 2 + .016f, -.001f), new(.034f, .004f, .003f), gloss);
        Round(new(.036f, Screen.Y / 2 + .016f, -.002f), .004f, .004f, gloss, deep);
        Box(new(0, bh / 2 - .003f, -.011f), new(.07f, .008f, .014f), red);
        Box(new(-.07f, Screen.Y / 2 + .016f, -.001f), new(.004f, .004f, .003f), led);
        Box(new(0, -Screen.Y / 2 - .02f, -.001f), new(.05f, .003f, .003f), accent);
        Box(new(0, -bh / 2 - .006f, -.012f), new(.03f, .006f, .006f), metal);
        Box(new(-bw / 2 - .008f, .07f, -.011f), new(.004f, .04f, .008f), metal);
        Box(new(-bw / 2 - .008f, .02f, -.011f), new(.004f, .022f, .008f), metal);
        // the hand that holds it: palm flat behind, the forearm running down and out, and the
        // thumb wrapped round the edge on to the bezel
        var x = Vector3.Normalize(new(-.95f, -.31f, 0));
        var y = new Vector3(0, 0, -1);
        var z = Vector3.Normalize(Vector3.Cross(x, y));
        var arm = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, Screen.X / 2 - .022f, -Screen.Y / 2 + .075f, -.04f, 1);
        var skin = CreateTranslation(0, .025f, -.045f);
        foreach (var p in Poses["open"]) Device.Add(p with { Local = p.Local * skin * arm });
        var glove = Mat(new(.6f, .47f, .29f), 0);
        var up = Vector3.Normalize(new(-.2f, .98f, 0));
        var t1x = Vector3.Cross(Vector3.UnitZ, -up);
        var t1 = new Matrix4x4(t1x.X, t1x.Y, t1x.Z, 0, 0, 0, 1, 0, -up.X, -up.Y, -up.Z, 0, bw / 2 - .004f, -Screen.Y / 2 + .012f, .009f, 1);
        void Cap(Matrix4x4 parent, float r, float len) => Device.Add(new(Tinted(blob, glove), Tinted(blob, glove), CreateScale(r * 2, r * 2, len + r * 2) * CreateTranslation(0, 0, -len / 2) * parent));
        Cap(t1, .0125f, .04f);
        var t2 = Euler(new(-.12f, .3f, 0)) * CreateTranslation(0, 0, -.04f) * t1;
        Cap(t2, .0112f, .03f);
        Device.Add(new(Tinted(blob, glove), Tinted(blob, glove), CreateScale(.04f, .06f, .036f) * CreateTranslation(bw / 2 + .006f, -Screen.Y / 2, -.006f)));
    }

    // ---------------------------------------------------------------- pieces

    private static List<Vector3> Points(Batch[] batches, Matrix4x4 turn)
    {
        var pts = new List<Vector3>();
        foreach (var b in batches)
            foreach (var inst in b.Instances)
                foreach (var v in b.Mesh.Vertices)
                    pts.Add(Vector3.Transform(v.Position, inst.Model * turn));
        return pts;
    }

    /// <summary>A sculpted hand, with a little light of its own so it never goes wholly black, and its mirror image.</summary>
    private static Part Skin(Mesh source, Matrix4x4 local)
    {
        var m = source.Material ?? new PbrMaterial(Vector4.One, 0, .7f, default);
        var material = new PbrMaterial(m.BaseColor * new Vector4(1.25f, 1.2f, 1.15f, 1), m.Metallic, m.Roughness, new Vector3(.07f));
        var maps = source.Maps is { } s ? s with { Emissive = s.BaseColor } : null;
        var mesh = new Mesh(source.Vertices, source.Indices) { Material = material, Maps = maps, Uv1 = source.Uv1 };
        // a mapped surface keeps its own winding under a mirror: the renderer turns it per instance
        return new(mesh, maps != null ? mesh : Flip(mesh), local);
    }

    /// <summary>The same surface wound the other way, for a mirrored placement.</summary>
    private static Mesh Flip(Mesh m)
    {
        var idx = (uint[])m.Indices.Clone();
        for (int i = 0; i + 2 < idx.Length; i += 3) (idx[i + 1], idx[i + 2]) = (idx[i + 2], idx[i + 1]);
        return new Mesh(m.Vertices, idx) { Material = m.Material, Maps = m.Maps, Uv1 = m.Uv1 };
    }

    /// <summary>A sleeve: a cone from radius r at the wrist to a wider one towards the shoulder.</summary>
    private static Part Sleeve(Mesh cone, Mesh cloth, Vector3 from, Vector3 along, float r)
    {
        var up = Abs(along.Y) < .9f ? Vector3.UnitY : Vector3.UnitX;
        // a local frame whose y runs along the arm
        var y = along;
        var x = Vector3.Normalize(Vector3.Cross(up, y));
        var z = Vector3.Cross(x, y);
        var frame = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        var centre = from + along * .38f;
        var mesh = Tinted(cone, cloth, .97f, 1.25f);
        return new(mesh, Flip(mesh), CreateScale(r, .86f, r) * frame * CreateTranslation(centre));
    }

    private static Mesh Mat(Vector3 colour, float metal, float glow = 0) =>
        new(Geometry.Cube.Vertices, Geometry.Cube.Indices) { Material = new PbrMaterial(new(Lin3(colour.X, colour.Y, colour.Z), 1), metal, .8f - metal * .6f, Lin3(colour.X, colour.Y, colour.Z) * glow * .2f) };

    private static Mesh Tinted(Mesh shape, Mesh look) => new(shape.Vertices, shape.Indices) { Material = look.Material };

    private static readonly Dictionary<(float, float), Mesh> Cones = [];

    /// <summary>A shape with the look of another, and for a cone, its own two radii.</summary>
    private static Mesh Tinted(Mesh shape, Mesh look, float near, float far)
    {
        if (!Cones.TryGetValue((near, far), out var c)) Cones[(near, far)] = c = Cone(near, far);
        return new(c.Vertices, c.Indices) { Material = look.Material };
    }

    /// <summary>A cylinder one unit long with ends of radius near (at -y) and far (at +y).</summary>
    private static Mesh Cone(float near = .5f, float far = .5f)
    {
        const int Sides = 12;
        var v = new List<Vertex>();
        var idx = new List<uint>();
        for (int i = 0; i <= Sides; i++)
        {
            float a = i * Tau / Sides;
            var n = new Vector3(Cos(a), 0, Sin(a));
            v.Add(new(n * far + new Vector3(0, .5f, 0), n, Vector4.One, default));
            v.Add(new(n * near - new Vector3(0, .5f, 0), n, Vector4.One, default));
        }
        for (uint i = 0; i < Sides; i++)
        {
            uint t0 = i * 2, b0 = t0 + 1, t1 = t0 + 2, b1 = t0 + 3;
            idx.AddRange([t0, t1, b0, b0, t1, b1]);
        }
        foreach (float y in new[] { .5f, -.5f })
        {
            float r = y > 0 ? far : near;
            uint c = (uint)v.Count;
            var n = new Vector3(0, Sign(y), 0);
            v.Add(new(new(0, y, 0), n, Vector4.One, default));
            for (int i = 0; i <= Sides; i++)
            {
                float a = i * Tau / Sides;
                v.Add(new(new(Cos(a) * r, y, Sin(a) * r), n, Vector4.One, default));
            }
            for (uint i = 0; i < Sides; i++) idx.AddRange(y > 0 ? [c, c + i + 2, c + i + 1] : [c, c + i + 1, c + i + 2]);
        }
        return new Mesh(v.ToArray(), idx.ToArray());
    }

    /// <summary>A sphere one unit across.</summary>
    private static Mesh Sphere()
    {
        const int Seg = 12, Rings = 6;
        var v = new List<Vertex>();
        var idx = new List<uint>();
        for (int r = 0; r <= Rings; r++)
        {
            float phi = PI * r / Rings;
            for (int s = 0; s <= Seg; s++)
            {
                float th = Tau * s / Seg;
                var n = new Vector3(Sin(phi) * Cos(th), Cos(phi), Sin(phi) * Sin(th));
                v.Add(new(n * .5f, n, Vector4.One, default));
            }
        }
        for (int r = 0; r < Rings; r++)
            for (int s = 0; s < Seg; s++)
            {
                uint a = (uint)(r * (Seg + 1) + s), b = a + Seg + 1;
                idx.AddRange([a, a + 1, b, b, a + 1, b + 1]);
            }
        return new Mesh(v.ToArray(), idx.ToArray());
    }
}

public sealed partial class ProjectGame
{
    private static HandArt? _handArt;
    private static HandArt TheHands
    {
        get
        {
            lock (ArtGate) return _handArt ??= new HandArt();
        }
    }

    private readonly Dictionary<Mesh, List<Instance>> _handBatches = [];

    private void HandPart(HandArt.Part p, Matrix4x4 world)
    {
        var mesh = (p.Local * world).GetDeterminant() < 0 ? p.Flipped : p.Mesh;
        if (!_handBatches.TryGetValue(mesh, out var list)) _handBatches[mesh] = list = [];
        list.Add(new(p.Local * world, Vector4.One));
    }

    /// <summary>The hands, the torch and the handheld, hung off the camera.</summary>
    private void DrawHands(Scene scene, float aspect)
    {
        if (_cine.Playing || _cctvOpen || _ended) return;
        bool torch = _tk > 0;
        if (!_handsOn && !torch && _rise <= 0) return;
        var art = TheHands;
        foreach (var list in _handBatches.Values) list.Clear();
        var cam = CameraMatrix();
        var off = HandOffset(out var bob);
        var root = CreateTranslation(_sway.X * .5f, _sway.Y * .5f, 0) * cam;

        if (_handsOn)
        {
            foreach (var arm in new[] { _right, _left })
            {
                var armM = ArmMatrix(arm);
                var skin = CreateScale(arm.Side, 1, 1) * CreateFromQuaternion(Quaternion.CreateFromYawPitchRoll(arm.Wrist.Y, arm.Wrist.X, arm.Wrist.Z))
                    * CreateTranslation(0, .025f, -.045f);
                foreach (var p in art.Poses[arm.Pose]) HandPart(p, skin * armM * root);
            }
            if (_item != "")
            {
                var size = ItemSize(_item);
                var local = _itemLeft ?? ItemLocal(_item) * ArmMatrix(_right);
                var world = CreateScale(size) * local * root;
                if (!_handBatches.TryGetValue(art.Items[_item], out var list)) _handBatches[art.Items[_item]] = list = [];
                list.Add(new(world, Vector4.One));
            }
        }

        if (torch)
        {
            float k = 1 - Pow(1 - _tk, 3);
            var rig = Matrix4x4.CreateFromQuaternion(Quaternion.CreateFromYawPitchRoll(_sway.X * 1.5f, -_sway.Y * 1.5f + (1 - k) * .5f, bob.X * 2))
                * CreateTranslation(TorchAt + off + new Vector3(-.05f, -.3f, .04f) * (1 - k)) * cam;
            foreach (var p in art.Torch) HandPart(p, rig);
            if (_torch) HandPart(art.Lens, rig);
        }

        if (_rise > 0)
        {
            var (device, _) = DevicePlace(aspect);
            foreach (var p in art.Device) HandPart(p, device * cam);
        }

        foreach (var (mesh, list) in _handBatches)
            if (list.Count > 0) scene.Batches.Add(new(mesh, list.ToArray()) { Passes = RenderPass.Color });
    }

    private const float DevD = .3f;

    /// <summary>Where the handheld is held in front of the eye, as hands.gd's hold_device does, and how
    /// far up it has come. Its screen is the panel the glass draws, laid exactly over it.</summary>
    private (Matrix4x4 Local, float Ease) DevicePlace(float aspect)
    {
        float ease = 1 - Pow(1 - _rise, 3);
        float fov = (66 + (_jog && GroundSpeed > 2.4f ? 5 : 0)) * PI / 180;
        float halfH = DevD * Tan(fov / 2), halfW = halfH * aspect;
        float edge = 84f / (Glass.Height * aspect);
        float x = halfW * (1 - 2 * edge) - HandArt.Screen.X / 2 - .014f;
        var pos = new Vector3(x + .03f * (1 - ease), .012f - (halfH * 2 + .1f) * (1 - ease), -DevD);
        return (CreateRotationZ(-.012f + (1 - ease) * .14f) * CreateTranslation(pos), ease);
    }

    /// <summary>The handheld's screen on the glass: its top-left corner, its width and how clear it is.</summary>
    private (float X, float Y, float W, float Alpha) DeviceScreen(float aspect)
    {
        var (local, ease) = DevicePlace(aspect);
        float fov = (66 + (_jog && GroundSpeed > 2.4f ? 5 : 0)) * PI / 180;
        float halfH = DevD * Tan(fov / 2) / DevD;
        Vector2 Project(Vector3 p)
        {
            var c = Vector3.Transform(p, local);
            float nx = c.X / -c.Z / (halfH * aspect), ny = c.Y / -c.Z / halfH;
            return new((nx + 1) / 2 * Glass.Height * aspect, (1 - ny) / 2 * Glass.Height);
        }
        var tl = Project(new(-HandArt.Screen.X / 2, HandArt.Screen.Y / 2, 0));
        var tr = Project(new(HandArt.Screen.X / 2, HandArt.Screen.Y / 2, 0));
        return (tl.X, tl.Y, Vector2.Distance(tl, tr), Math.Clamp(ease * 4 - 2.4f, 0, 1));
    }
}
