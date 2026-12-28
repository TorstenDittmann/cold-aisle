using System.Numerics;
using Mantis.Game;
using Mantis.Rendering;
using static System.MathF;
using static System.Numerics.Matrix4x4;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>
/// The building as the renderer sees it, made once: every fixed piece merged by material into
/// world-space meshes a few metres square, so the camera can drop what it cannot see; the pieces
/// the story shows and hides kept apart by prop; and the few things that move.
/// </summary>
public sealed class Art
{
    public const float Chunk = 28;
    public StaticGeometry Static { get; }
    public Dictionary<string, List<Batch>> Props { get; } = [];
    public Atlas Font { get; }
    public EnvironmentMap Ambient { get; }
    public Mesh Box { get; }
    public Mesh Black { get; }
    public Mesh Steel { get; }
    public Mesh TubeOn { get; }
    public Mesh TubeOff { get; }
    public Mesh Pulse { get; }
    public Dictionary<string, Mesh> Leds { get; } = [];

    private readonly record struct Key(string? Prop, float Rough, float Metal, Vector3 Emit, Tex Tex, string? Image, int Cx, int Cz);

    private sealed class Part
    {
        public readonly List<Vertex> V = [];
        public readonly List<uint> I = [];
        public readonly List<Vector2> U = [];
    }

    public Art()
    {
        using (var s = typeof(Art).Assembly.GetManifestResourceStream("Assets/ui/font.png")!) Font = Assets.ReadPng(s);
        var sky = new Vector3[8 * 4];
        Array.Fill(sky, Lin3(.32f, .42f, .46f));
        Ambient = EnvironmentMap.Bake(8, 4, sky, 4, 16);
        Box = Plain(Vector4.One, .7f, 0, default);
        Black = Plain(new(0, 0, 0, 1), 1, 0, default);
        Steel = Plain(Lin(.2f, .21f, .23f), .45f, .6f, default);
        TubeOn = Plain(new(.9f, .9f, .9f, 1), .5f, 0, Cool * 6);
        TubeOff = Plain(Lin(.3f, .31f, .32f), .5f, .2f, default);
        Pulse = Plain(new(0, 0, 0, 1), .5f, 0, Teal * 14);
        Leds["red"] = Plain(new(0, 0, 0, 1), .5f, 0, Red * 6);
        Leds["green"] = Plain(new(0, 0, 0, 1), .5f, 0, Green * 5);
        Leds["amber"] = Plain(new(0, 0, 0, 1), .5f, 0, Amber * 5);
        Leds["dead"] = Plain(new(.02f, .02f, .02f, 1), .5f, 0, default);

        var world = ProjectGame.World;
        var parts = new Dictionary<Key, Part>();
        var models = new Dictionary<(string?, Mesh), List<Instance>>();
        var passes = new Dictionary<Mesh, RenderPass>();
        Assets? assets = null;
        foreach (var p in world.Pieces)
        {
            if (p.Shape == Shape.Model)
            {
                assets ??= Assets.Load(typeof(Art).Assembly);
                foreach (var b in assets.Scene(p.Model!).Instantiate(p.World))
                {
                    if (!models.TryGetValue((p.Prop, b.Mesh), out var list)) models[(p.Prop, b.Mesh)] = list = [];
                    list.AddRange(b.Instances);
                    passes[b.Mesh] = b.Passes;
                }
                continue;
            }
            var l = p.Look;
            bool chunked = p.Prop == null;
            var key = new Key(p.Prop, l.Rough, l.Metal, l.Emit, l.Tex, l.Image,
                chunked ? (int)Floor(p.World.M41 / Chunk) : 0, chunked ? (int)Floor(p.World.M43 / Chunk) : 0);
            if (!parts.TryGetValue(key, out var part)) parts[key] = part = new();
            Emit(part, p);
        }
        foreach (var label in world.Labels)
        {
            var key = new Key(label.Prop, -1, 0, label.Colour, Tex.None, "label", 0, 0);
            if (!parts.TryGetValue(key, out var part)) parts[key] = part = new();
            Text(part, label);
        }

        var fixedBatches = new List<Batch>();
        foreach (var (key, part) in parts)
        {
            var batch = new Batch(Make(key, part), [new Instance(Identity, Vector4.One)]) { Passes = RenderPass.Color };
            if (key.Prop == null) fixedBatches.Add(batch);
            else Add(key.Prop, batch);
        }
        foreach (var ((prop, mesh), list) in models)
        {
            var batch = new Batch(mesh, list.ToArray()) { Passes = RenderPass.Color };
            if (prop == null) fixedBatches.Add(batch);
            else Add(prop, batch);
        }
        Static = new StaticGeometry(fixedBatches, 64);
    }

    private void Add(string prop, Batch batch)
    {
        if (!Props.TryGetValue(prop, out var list)) Props[prop] = list = [];
        list.Add(batch);
    }

    private static Mesh Plain(Vector4 colour, float rough, float metal, Vector3 emit)
    {
        var cube = Geometry.Cube;
        return new Mesh(cube.Vertices, cube.Indices) { Material = new PbrMaterial(colour, metal, rough, emit) };
    }

    private Mesh Make(Key key, Part part)
    {
        var vertices = part.V.ToArray();
        var indices = part.I.ToArray();
        if (key.Image == "label")
        {
            var map = new TextureMap(Font, 0, 33071, 33071, 9729, 9729);
            return new Mesh(vertices, indices)
            {
                Material = new PbrMaterial(new(0, 0, 0, 1), 0, 1, key.Emit),
                Maps = new SurfaceMaps(BaseColor: map, Alpha: AlphaMode.Mask, Cutoff: .4f),
                Uv1 = part.U.ToArray()
            };
        }
        var material = new PbrMaterial(Vector4.One, key.Metal, key.Rough, key.Emit);
        if (key.Tex == Tex.None) return new Mesh(vertices, indices) { Material = material };
        var look = Textures.For(key.Tex, key.Image);
        return new Mesh(vertices, indices)
        {
            Material = material,
            Maps = new SurfaceMaps(BaseColor: look.Base, Emissive: look.Glow, Alpha: look.Alpha, DoubleSided: look.TwoSided),
            Uv1 = part.U.ToArray()
        };
    }

    // ---------------------------------------------------------------- pieces into vertices

    private static readonly (Vector3 N, Vector3 U, Vector3 V)[] Faces =
    [
        (Vector3.UnitX, -Vector3.UnitZ, -Vector3.UnitY), (-Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitY),
        (Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ), (-Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ),
        (Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitY), (-Vector3.UnitZ, -Vector3.UnitX, -Vector3.UnitY),
    ];

    private static Vector3 Size(in Matrix4x4 m) =>
        new(new Vector3(m.M11, m.M12, m.M13).Length(), new Vector3(m.M21, m.M22, m.M23).Length(), new Vector3(m.M31, m.M32, m.M33).Length());

    private static float Along(Vector3 axis, Vector3 size) => Abs(axis.X) * size.X + Abs(axis.Y) * size.Y + Abs(axis.Z) * size.Z;

    private static void Emit(Part part, Piece p)
    {
        var m = p.World;
        var colour = p.Look.Color;
        var size = Size(m);
        bool tiled = p.Look.Tex != Tex.None && p.Tile != default;
        void Vert(Vector3 local, Vector3 normal, Vector2 uv)
        {
            var world = Vector3.Transform(local, m);
            var n = Vector3.Normalize(Vector3.TransformNormal(normal, m) is var t && t.LengthSquared() > 0 ? t : normal);
            part.V.Add(new(world, n, colour, uv));
            part.U.Add(uv);
        }
        switch (p.Shape)
        {
            case Shape.Cube:
                foreach (var (n, u, v) in Faces)
                {
                    uint b = (uint)part.V.Count;
                    float su = tiled ? Along(u, size) / p.Tile.X : 1, sv = tiled ? Along(v, size) / p.Tile.Y : 1;
                    for (int k = 0; k < 4; k++)
                    {
                        float a = k is 1 or 2 ? .5f : -.5f, c = k >= 2 ? .5f : -.5f;
                        Vert(n * .5f + u * a + v * c, n, new((a + .5f) * su, (c + .5f) * sv));
                    }
                    part.I.AddRange([b, b + 2, b + 1, b, b + 3, b + 2]);
                }
                break;
            case Shape.Quad:
            case Shape.Plate:
            {
                uint b = (uint)part.V.Count;
                Vert(new(-.5f, .5f, 0), Vector3.UnitZ, new(0, 0));
                Vert(new(.5f, .5f, 0), Vector3.UnitZ, new(1, 0));
                Vert(new(.5f, -.5f, 0), Vector3.UnitZ, new(1, 1));
                Vert(new(-.5f, -.5f, 0), Vector3.UnitZ, new(0, 1));
                part.I.AddRange([b, b + 2, b + 1, b, b + 3, b + 2]);
                break;
            }
            case Shape.Cylinder:
            {
                const int Sides = 14;
                uint b = (uint)part.V.Count;
                for (int i = 0; i <= Sides; i++)
                {
                    float a = i * Tau / Sides;
                    var n = new Vector3(Cos(a), 0, Sin(a));
                    Vert(n * .5f + new Vector3(0, .5f, 0), n, new((float)i / Sides, 0));
                    Vert(n * .5f - new Vector3(0, .5f, 0), n, new((float)i / Sides, 1));
                }
                for (uint i = 0; i < Sides; i++)
                {
                    uint t0 = b + i * 2, b0 = t0 + 1, t1 = t0 + 2, b1 = t0 + 3;
                    part.I.AddRange([t0, t1, b0, b0, t1, b1]);
                }
                foreach (float y in new[] { .5f, -.5f })
                {
                    uint c = (uint)part.V.Count;
                    var n = new Vector3(0, Sign(y), 0);
                    Vert(new(0, y, 0), n, new(.5f, .5f));
                    for (int i = 0; i <= Sides; i++)
                    {
                        float a = i * Tau / Sides;
                        Vert(new(Cos(a) * .5f, y, Sin(a) * .5f), n, new(.5f + .5f * Cos(a), .5f + .5f * Sin(a)));
                    }
                    for (uint i = 0; i < Sides; i++)
                        part.I.AddRange(y > 0 ? [c, c + i + 2, c + i + 1] : [c, c + i + 1, c + i + 2]);
                }
                break;
            }
        }
        // the order of the corners above winds counter-clockwise seen from outside
        _ = size;
    }

    /// <summary>A label: glyph quads from the font atlas, centred on the label's origin, facing +Z.</summary>
    private void Text(Part part, Label label)
    {
        var lines = label.Text.Split('\n');
        float ch = label.Height * Glass.CellH / Glass.Em, cw = ch * Glass.CellW / Glass.CellH;
        float top = lines.Length * ch / 2;
        for (int r = 0; r < lines.Length; r++)
        {
            string line = lines[r];
            float left = -line.Length * cw / 2;
            for (int i = 0; i < line.Length; i++)
            {
                if (line[i] == ' ') continue;
                var (u0, v0, u1, v1) = Glass.Glyph(line[i]);
                float x0 = left + i * cw, y0 = top - r * ch;
                uint b = (uint)part.V.Count;
                void V(float x, float y, float u, float v)
                {
                    var world = Vector3.Transform(new Vector3(x, y, 0), label.World);
                    var n = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, label.World));
                    part.V.Add(new(world, n, Vector4.One, new(u, v)));
                    part.U.Add(new(u, v));
                }
                V(x0, y0, u0, v0);
                V(x0 + cw, y0, u1, v0);
                V(x0 + cw, y0 - ch, u1, v1);
                V(x0, y0 - ch, u0, v1);
                part.I.AddRange([b, b + 2, b + 1, b, b + 3, b + 2]);
            }
        }
    }
}

public sealed partial class ProjectGame
{
    private const float Pi = MathF.PI;
    private static Art? _art;
    private static readonly Lock ArtGate = new();
    private static Art TheArt
    {
        get
        {
            lock (ArtGate) return _art ??= new Art();
        }
    }

    private readonly Scene _scene = new() { ClearColor = new(0, 0, 0, 1), HdrExposure = 0 };
    private readonly List<(float Score, LocalLight Light)> _lightPick = [];
    private readonly Dictionary<string, List<Instance>> _ledNow = [];
    private readonly List<Instance> _tubesOn = [], _tubesOff = [], _misc = [];
    private Instance[] _tubesOnArr = [], _tubesOffArr = [];

    /// <summary>Where the picture is taken from: a cutscene, a security camera or your own eyes.</summary>
    private (Vector3 Eye, Vector3 At, float Fov) View()
    {
        if (_cine.Playing) return (_cine.Eye, _cine.At, _cine.Fov * PI / 180);
        var e = Eye + new Vector3(0, Sin(_bob) * .025f, 0);
        return (e, e + Forward, _fov * PI / 180);
    }

    /// <summary>
    /// Your eyes part of the way from the last tick to this one, so the view moves smoothly on a fast
    /// display. A jump (a checkpoint, a cut) is never blended.
    /// </summary>
    private (Vector3 Eye, Vector3 At, float Fov) View(float blend)
    {
        var (eye, at, fov) = View();
        if (blend >= 1 || _cine.Playing || Vector3.DistanceSquared(eye, _drawEye) > 1) return (eye, at, fov);
        var from = Vector3.Lerp(_drawEye, eye, blend);
        float turn = _yaw - _drawYaw;
        turn -= 2 * PI * Round(turn / (2 * PI));
        float y = _drawYaw + turn * blend, p = float.Lerp(_drawPitch, _pitch, blend);
        return (from, from + new Vector3(-Sin(y) * Cos(p), Sin(p), -Cos(y) * Cos(p)), fov);
    }

    public override Scene Draw(bool is3D, float aspect, float yaw, float blend)
    {
        var art = TheArt;
        var scene = _scene;
        scene.Batches.Clear();
        scene.Views.Clear();
        var (eye, at, fov) = View(blend);
        float roll = _cine.Playing || _cctvOpen ? 0 : _roll;
        // a vertical field of view, as Godot's cameras keep their height
        var pose = new CameraPose(eye, at, fov, roll);
        if (!_cctvOpen && !_cine.Playing) pose = _shake.Apply(pose, blend, _opt["shake"]);
        (eye, at) = (pose.Eye, pose.Target);
        scene.ViewProjection = pose.ViewProjection(aspect, .05f, 140);
        // atmos.gd's fog: its density and how much light it holds follow the room and the night
        var fog = new Vector3(.062f, .125f, .135f) * (.42f + .78f * _fogE);
        // the engine's volumetric fog carries it in your own view, so the lamps stand in halos; the
        // security cameras draw no volumetrics and keep the flat haze
        bool marched = !_cctvOpen;
        // no sun indoors
        scene.Lighting = new(Identity, new(eye, _tick / 60f), new(0, 0, 0, 1), default, new(fog, marched ? 0 : _fogD));
        scene.Atmosphere = marched ? Atmos(eye, fog) : null;
        // contact shadow where racks meet the floor and cable trays meet the ceiling. Screen reflections
        // were tried on the floor tiles: they doubled the frame for a sheen the fog all but hides.
        scene.AmbientOcclusion = new(.7f, 1.6f);
        scene.LocalShadowBudget = 1;
        scene.Lens = Lens();
        // Godot's glow: anything above an HDR threshold of one spills into the dark
        scene.Bloom = new Bloom(Threshold: 1, Intensity: .9f);
        string room = _cine.Playing ? World.RoomAt(eye) : _room;
        // the stray light: atmos.gd's ambient energy, .06 and .15 in the halls, on the engine's scale
        scene.Environment = new(art.Ambient, 0, _ambE * .583f);
        // story.gd dims the exposure to a quarter while the lights are out at the UPS (main.gd dim)
        scene.HdrExposure = .2f + Log2(_dim);
        scene.Texture = art.Font;
        scene.LocalLights = PickLights(eye, at, aspect);
        if (_cctvOpen) DrawWall(scene, art, aspect);
        else art.Static.AppendVisible(scene);

        // what the story has put in place
        foreach (var (prop, batches) in art.Props)
        {
            if (!Prop(prop)) continue;
            if (prop == "shutter")
            {
                var lift = CreateTranslation(0, _shutter * 2.55f, 0);
                foreach (var b in batches) scene.Batches.Add(new(b.Mesh, [new Instance(lift, Vector4.One)]) { Passes = RenderPass.Color });
            }
            else if (prop == "desk_chair" && _deskYaw != DeskChairYaw)
            {
                // the chair at the security desk, turned about its own post
                var turn = CreateTranslation(-DeskChair) * CreateRotationY(_deskYaw - DeskChairYaw) * CreateTranslation(DeskChair);
                foreach (var b in batches) scene.Batches.Add(new(b.Mesh, b.Instances.Select(i => i with { Model = i.Model * turn }).ToArray()) { Passes = RenderPass.Color });
            }
            else scene.Batches.AddRange(batches);
        }
        DrawDoors(scene, art);
        DrawStrips(scene, art);
        DrawFronts(scene, eye);
        DrawHaze(scene, eye);
        if (_pulseGain > .01f && _pulseZ > -50)
        {
            float x = FigAx(FigNearest(_feet.X));
            scene.Batches.Add(new(art.Pulse, [new Instance(CreateScale(.12f, .05f, .9f) * CreateTranslation(x + 1.27f, 2.49f, _pulseZ), Vector4.One),
                new Instance(CreateScale(.12f, .05f, .9f) * CreateTranslation(x - 1.27f, 2.49f, _pulseZ), Vector4.One)]) { Passes = RenderPass.Color });
        }
        if (_figActive && (_room == "hall_b" || _cine.Playing) && !_cctvOpen) DrawFigure(scene, art, _figPos, _figYaw, _figRoll, _figWalk, _figPhase, _figHunch, _figReach, _figLook);
        if (_cctvOpen && _twinOn) DrawFigure(scene, art, _twinPos, PI, 0, .3f, _tick * .05f, .2f, 0, _twinLook);
        DrawAir(scene, art, eye, Vector3.Normalize(at - eye));
        DrawEffects(scene, eye);
        DrawFigureHaze(scene, eye, fov, aspect);
        if (!_cctvOpen) DrawHands(scene, aspect);
        DrawGlass(scene, aspect);
        return scene;
    }

    private LocalLight[] PickLights(Vector3 eye, Vector3 at, float aspect)
    {
        _lightPick.Clear();
        var look = Vector3.Normalize(at - eye);
        void Consider(Vector3 p, Vector3 colour, float energy, float range)
        {
            if (energy <= 0) return;
            var to = p - eye;
            float d = to.Length();
            // a light whose reach lies wholly behind the eye, or deep in the fog, lights nothing
            // you can see; the camera wall's views need every light
            if (!_cctvOpen && (d > 45 + range || Vector3.Dot(to, look) < -range)) return;
            float ahead = d < 2 ? 1 : Vector3.Dot(to / d, look) > -.1f ? 1 : .45f;
            _lightPick.Add((energy * ahead / (1 + d * d * .25f), LocalLight.Point(p, colour * energy * Pi, range)));
        }
        foreach (var l in World.Lights)
        {
            if (l.Prop != null && !Prop(l.Prop)) continue;
            if (l.Prop == null && !RoomLit(l.Room) && l.Room != "security") continue;
            Consider(l.Position, l.Colour, l.Energy, l.Range);
        }
        for (int i = 0; i < World.Strips.Count; i++)
        {
            float g = StripGain(i);
            if (g <= 0) continue;
            var s = World.Strips[i];
            Consider(StripLight(s), s.HallB ? Lin3(.78f, .95f, .92f) : Cool, s.Full * g, 7.5f);
        }
        RedLights(eye, Consider);
        if (_pulseGain > .01f && _pulseZ > -50)
            _lightPick.Add((1000, LocalLight.Point(new(FigAx(FigNearest(_feet.X)), 2.3f, _pulseZ), Teal * 9 * _pulseGain, 8)));
        // atmos.gd's fill: the little you can see by once your eyes are used to it
        if (_fillE > .01f && !_cctvOpen)
            _lightPick.Add((1e6f, LocalLight.Point(eye + new Vector3(0, .3f, 0), Lin3(.5f, .9f, .85f) * _fillE * Pi, 6.5f)));
        float torch = _cine.Playing || _cctvOpen ? 0 : _torchK;
        if (torch > 0)
        {
            // the beam leaves the lens in your left hand, so it bobs and lags with the hand
            var (from, dir) = TorchBeam();
            _lightPick.Add((1e6f, LocalLight.Spot(from, Lin3(.86f, .93f, 1) * 34 * torch, 18, dir, .28f, .6f, shadows: true)));
        }
        if (_rise > 0 && !_cine.Playing && !_cctvOpen)
        {
            // the handheld's screen lights your hands and the rack in front of you
            var (device, _) = DevicePlace(aspect);
            var glow = Vector3.Transform(Vector3.Transform(new Vector3(0, 0, .1f), device), CameraMatrix());
            _lightPick.Add((1e5f, LocalLight.Point(glow, Lin3(.7f, .85f, 1) * .25f * Pi, 1.6f)));
        }
        if (_cctvOpen && _twinOn)
        {
            // the technician on camera 4 carries a torch
            var from = _twinPos + new Vector3(.18f, 1.45f, -.2f);
            _lightPick.Add((1e5f, LocalLight.Spot(from, Lin3(.86f, .93f, 1) * 30, 14, -Vector3.UnitZ, .4f, 30 * PI / 180)));
        }
        // every lamp that can reach the view is its own light: the engine sorts them into clusters
        if (_lightPick.Count > LocalLight.Limit) _lightPick.Sort((a, b) => b.Score.CompareTo(a.Score));
        int count = Math.Min(LocalLight.Limit, _lightPick.Count);
        if (_lights.Length != count) _lights = new LocalLight[count];
        for (int i = 0; i < count; i++) _lights[i] = _lightPick[i].Light;
        return _lights;
    }

    private LocalLight[] _lights = [];

    private static ScreenShader? _post;
    private ScreenEffect? _postNow;
    private (int, int, int, int, bool) _postKey = (-1, -1, -1, -1, false);

    /// <summary>
    /// The lens of post.gdshader (tools/shaders/post.glsl): 360 rows of big pixels, the grade, the
    /// dither, the fringe, the vignette and grain that deepen with the night, the eyelid and the
    /// signal loss when you are caught. An effect is made again only when one of those moves.
    /// </summary>
    private Lens Lens()
    {
        if (_cctvOpen) return new(1);
        lock (ArtGate) _post ??= Assets.Load(typeof(ProjectGame).Assembly).Screen("post");
        bool lens = _started || _cine.Playing;
        var key = ((int)(_dread * 100), (int)(_lid * 60), (int)(_noise * 60), (int)MathF.Round(Gamma * 20), lens);
        if (_postNow == null || key != _postKey)
        {
            _postKey = key;
            _postNow = _post.CreateEffect().With("state", new Vector4(key.Item1 / 100f, key.Item2 / 60f, key.Item3 / 60f, key.Item4 / 20f))
                .With("look", new Vector4(.0018f, lens ? .42f : 0, lens ? .05f : 0, 1.08f));
        }
        return new Lens { Rows = Rows, Screen = _postNow, Time = _tick / 60f };
    }

    private void DrawDoors(Scene scene, Art art)
    {
        _misc.Clear();
        foreach (var list in _ledNow.Values) list.Clear();
        bool blink = _tick / 15 % 2 == 0;
        for (int i = 0; i < World.Doors.Count; i++)
        {
            var leaf = DoorLeaf(i);
            _misc.Add(new(CreateScale(leaf.HalfSize * 2) * CreateTranslation(leaf.Center), Vector4.One));
            var plan = World.Doors[i];
            var d = _doors[i];
            string colour = d.Flash > 0 ? (blink ? (d.FlashOk ? "green" : "red") : "dead") : d.State;
            if (!art.Leds.ContainsKey(colour)) colour = "red";
            if (!_ledNow.TryGetValue(colour, out var leds)) _ledNow[colour] = leds = [];
            foreach (float s in new[] { -1f, 1f })
            {
                var p = plan.Position + plan.Slide * .82f + plan.Normal * (s * .15f) + new Vector3(0, 1.28f, 0);
                var size = plan.AlongX ? new Vector3(.05f, .025f, .012f) : new Vector3(.012f, .025f, .05f);
                leds.Add(new(CreateScale(size) * CreateTranslation(p), Vector4.One));
            }
        }
        scene.Batches.Add(new(art.Steel, _misc.ToArray()) { Passes = RenderPass.Color });
        foreach (var (colour, list) in _ledNow)
            if (list.Count > 0) scene.Batches.Add(new(art.Leds[colour], list.ToArray()) { Passes = RenderPass.Color });
    }

    private void DrawStrips(Scene scene, Art art)
    {
        _tubesOn.Clear();
        _tubesOff.Clear();
        for (int i = 0; i < World.Strips.Count; i++)
        {
            var s = World.Strips[i];
            var model = CreateScale(1.6f, .035f, .12f) * CreateTranslation(s.X, 3.235f, s.Z);
            (StripGain(i) > .5f ? _tubesOn : _tubesOff).Add(new(model, Vector4.One));
        }
        if (!System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_tubesOn).SequenceEqual(_tubesOnArr)) _tubesOnArr = _tubesOn.ToArray();
        if (!System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_tubesOff).SequenceEqual(_tubesOffArr)) _tubesOffArr = _tubesOff.ToArray();
        if (_tubesOnArr.Length > 0) scene.Batches.Add(new(art.TubeOn, _tubesOnArr) { Passes = RenderPass.Color });
        if (_tubesOffArr.Length > 0) scene.Batches.Add(new(art.TubeOff, _tubesOffArr) { Passes = RenderPass.Color });
    }

    /// <summary>
    /// The figure: flat black, a little too tall, all of it angles. A stride that follows the
    /// ground it covers, a chest that bends while it hunts, arms that come up when it has you.
    /// </summary>
    private static void DrawFigure(Scene scene, Art art, Vector3 at, float yaw, float roll, float walk, float phase,
        float hunch, float reach, float look)
    {
        var root = CreateRotationZ(roll) * CreateRotationY(yaw) * CreateTranslation(at);
        var parts = new List<Instance>(12);
        void Part(Vector3 size, Matrix4x4 local) => parts.Add(new(CreateScale(size) * local * root, Vector4.One));
        float swing = Sin(phase) * .55f * walk;
        const float Hip = 1.04f;
        // legs, hung from the hip
        foreach (float side in new[] { -1f, 1f })
        {
            float a = swing * side;
            Part(new(.11f, 1.02f, .13f), CreateTranslation(0, -.51f, 0) * CreateRotationX(a) * CreateTranslation(side * .1f, Hip, 0));
        }
        // the body bends forward from the hip
        var bend = CreateRotationX(hunch * .5f) * CreateTranslation(0, Hip, 0);
        Part(new(.36f, .78f, .2f), CreateTranslation(0, .39f, 0) * bend);
        Part(new(.12f, .12f, .12f), CreateTranslation(0, .84f, 0) * bend);
        Part(new(.19f, .27f, .23f), CreateTranslation(0, .14f, .02f) * CreateRotationY(look) * CreateTranslation(0, .9f, 0) * bend);
        foreach (float side in new[] { -1f, 1f })
        {
            float arm = -swing * side * .7f - reach * 1.45f;
            Part(new(.075f, .9f, .075f), CreateTranslation(0, -.45f, 0) * CreateRotationX(arm) * CreateRotationZ(side * (.08f + reach * .12f))
                * CreateTranslation(side * .24f, .74f, 0) * bend);
        }
        scene.Batches.Add(new(art.Black, parts.ToArray()) { Passes = RenderPass.Color });
    }
}
