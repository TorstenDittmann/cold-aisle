using System.Numerics;
using Mantis.Game;
using Mantis.Rendering;
using static System.MathF;
using static System.Numerics.Matrix4x4;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>The meshes for what the air does: made once, shared by every game.</summary>
public sealed class AirArt
{
    public Mesh Seat { get; }
    public Mesh Panel { get; }
    public Mesh Cable { get; }
    public Mesh[] Reds { get; } = new Mesh[8];
    public ShaderMaterial MistBase { get; }
    public ShaderMaterial SteamBase { get; }
    public ShaderMaterial FigureHaze { get; }
    public Mesh Print { get; }
    public Mesh Below { get; }
    public SurfaceShader Front { get; }
    public ShaderMaterial HazeBase { get; }
    public SurfaceMaps HazeMaps { get; } = new(BaseColor: new TextureMap(Atlas.White), Alpha: AlphaMode.Blend, DoubleSided: true);
    public ShaderMaterial FrontBase { get; }
    public Vertex[] FrontVertices { get; }
    public uint[] FrontIndices { get; } = [0, 2, 1, 0, 3, 2];
    public Vector2[] FrontUv { get; }

    public AirArt()
    {
        Seat = Plain(Lin(.05f, .052f, .06f), .85f, 0, default);
        Panel = Plain(Lin(.12f, .125f, .135f), .5f, .5f, default);
        Cable = Plain(Lin(.05f, .05f, .055f), .6f, 0, default);
        for (int i = 0; i < Reds.Length; i++)
        {
            float red = (i + 1f) / Reds.Length;
            Reds[i] = Plain(new Vector4(new Vector3(1, .1f, .05f) * (.1f + .9f * red), 1), .5f, 0, Red * red * 3);
        }
        Print = Quad(new(Lin(.42f, .47f, .48f), 0, .2f, default), Textures.Print(), RenderPass.Transparent);
        Below = Quad(new(new(0, 0, 0, 1), 0, 1, Lin3(.4f, .5f, .53f) * .35f), Textures.Reflection(), RenderPass.Transparent);
        // the rack fronts: a quad per rack, every light on it drawn by Art/front.glsl
        var assets = Assets.Load(typeof(AirArt).Assembly);
        Front = assets.Surface("front");
        // Godot's blend_add air: unlit, added, and kept out of the fog where Godot's was (fog_disabled)
        var air = new MaterialState { Blend = MaterialBlend.Add };
        var pbr = new PbrMaterial(Vector4.One, 0, 1, Vector3.One);
        MistBase = assets.Surface("mist").CreateMaterial(pbr, air with { Fog = false });
        SteamBase = assets.Surface("steam").CreateMaterial(pbr, air with { Fog = false });
        HazeBase = assets.Surface("haze").CreateMaterial(pbr, air);
        FigureHaze = assets.Surface("figurehaze").CreateMaterial(pbr, new MaterialState { Blend = MaterialBlend.Mix, Fog = false });
        FrontBase = Front.CreateMaterial(new PbrMaterial(Vector4.One, 0, .6f, default));
        Vertex V(float x, float y, float u, float v) => new(new(x, y, 0), Vector3.UnitZ, Vector4.One, new(u, v));
        FrontVertices = [V(-.5f, .5f, 0, 0), V(.5f, .5f, 1, 0), V(.5f, -.5f, 1, 1), V(-.5f, -.5f, 0, 1)];
        FrontUv = FrontVertices.Select(v => v.UV).ToArray();
    }

    private static Mesh Plain(Vector4 colour, float rough, float metal, Vector3 emit)
    {
        var cube = Geometry.Cube;
        return new Mesh(cube.Vertices, cube.Indices) { Material = new PbrMaterial(colour, metal, rough, emit) };
    }

    /// <summary>A unit quad facing +Z, v running from the top edge down, with its own material and image.</summary>
    private static Mesh Quad(PbrMaterial material, Textures.Look look, RenderPass pass)
    {
        Vertex V(float x, float y, float u, float v) => new(new(x, y, 0), Vector3.UnitZ, Vector4.One, new(u, v));
        Vertex[] vertices = [V(-.5f, .5f, 0, 0), V(.5f, .5f, 1, 0), V(.5f, -.5f, 1, 1), V(-.5f, -.5f, 0, 1)];
        return new Mesh(vertices, [0, 2, 1, 0, 3, 2])
        {
            Material = material,
            Maps = new SurfaceMaps(BaseColor: look.Base, Alpha: look.Alpha, DoubleSided: look.TwoSided || pass == RenderPass.Transparent),
            Uv1 = vertices.Select(v => v.UV).ToArray()
        };
    }
}

public sealed partial class ProjectGame
{
    private static AirArt? _airArt;
    private static AirArt TheAir
    {
        get
        {
            lock (ArtGate) return _airArt ??= new AirArt();
        }
    }

    private readonly List<Instance> _airParts = [];

    private static Instance At(Matrix4x4 m, float alpha = 1) => new(m, new(1, 1, 1, alpha));

    /// <summary>A flat quad lying on the floor: across and along are its edges in the world.</summary>
    private static Matrix4x4 FloorQuad(Vector3 centre, Vector3 across, Vector3 along)
    {
        var up = Vector3.Normalize(Vector3.Cross(across, along));
        return new(across.X, across.Y, across.Z, 0, along.X, along.Y, along.Z, 0, up.X, up.Y, up.Z, 0,
            centre.X, centre.Y, centre.Z, 1);
    }

    private void Add(Scene scene, Mesh mesh, RenderPass pass = RenderPass.Color)
    {
        if (_airParts.Count == 0) return;
        scene.Batches.Add(new(mesh, _airParts.ToArray()) { Passes = pass });
        _airParts.Clear();
    }

    /// <summary>Everything atmos.gd and uncanny.gd put in the world, drawn from the state the tick left.</summary>
    private void DrawAir(Scene scene, Art art, Vector3 eye, Vector3 look)
    {
        var air = TheAir;
        float t = _tick / 60f;
        _airParts.Clear();
        bool here = !_cctvOpen;

        if (_inHall)
        {
            // rack doors that are not where you left them
            foreach (var d in _rackDoors)
            {
                if (d.Key < 0) continue;
                float ang = _rackDoorAngle.GetValueOrDefault(d.Key, .2f) * d.Side;
                _airParts.Add(At(CreateScale(.03f, RackH - .06f, .6f) * CreateTranslation(0, RackH / 2, -.3f) * CreateRotationY(ang) * CreateTranslation(d.P)));
            }
            Add(scene, air.Panel);

            // cable hanging off the tray, never quite still
            foreach (var c in _cables)
            {
                if (c.Key < 0) continue;
                var sway = CreateRotationZ(Sin(t * 1.9f + c.Ph) * c.Amp) * CreateRotationX(Sin(t * 1.3f + c.Ph * 2.3f) * c.Amp * 1.6f);
                for (int i = 0; i < 2; i++)
                {
                    float drop = c.Drop * (i == 0 ? 1 : .62f);
                    var offset = i == 0 ? Vector3.Zero : new Vector3(.09f, 0, .05f);
                    _airParts.Add(At(CreateScale(.07f, drop, .07f) * CreateTranslation(0, -drop / 2, 0) * sway * CreateTranslation(c.P + offset)));
                }
            }
            Add(scene, air.Cable);

            // the emergency lamps
            float red = RedLevel();
            if (red > .01f)
            {
                foreach (var p in Air.Reds)
                    if (Vector3.DistanceSquared(p, eye) < 60 * 60) _airParts.Add(At(CreateScale(.22f, .09f, .07f) * CreateTranslation(p)));
                Add(scene, air.Reds[Math.Clamp((int)(red * air.Reds.Length), 0, air.Reds.Length - 1)]);
            }
        }

        // the uncanny: a chair in the aisle, a reflection, prints on the floor
        if (_chairOn && here) DrawChair(scene, art, air);
        if (_belowOn && here)
        {
            var flat = _belowAt - eye with { Y = _belowAt.Y };
            float d = flat.Length(), e = eye.Y, h = 1.9f;
            if (d > .5f)
            {
                var u = flat / d;
                float near = d * e / (e + h);
                var across = new Vector3(-u.Z, 0, u.X) * .55f;
                var centre = new Vector3(eye.X, .006f, eye.Z) + u * ((near + d) / 2);
                _airParts.Add(At(FloorQuad(centre, across, u * (d - near))));
                Add(scene, air.Below, RenderPass.Transparent);
            }
        }
        if (_printsOn && here)
        {
            foreach (var (p, yaw, mirror) in _prints)
            {
                var f = new Vector3(-Sin(yaw), 0, -Cos(yaw));
                var across = new Vector3(-f.Z, 0, f.X) * (.13f * mirror);
                _airParts.Add(At(FloorQuad(p, across, f * .28f), _printFade));
            }
            Add(scene, air.Print, RenderPass.Transparent);
        }

        // mist standing in the aisle, and cold air rising off the floor
        if (_inHall && here)
        {
            // mist.gdshader: thicker as the night goes on, lit by the strips near it and the torch
            float amount = .6f + .6f * _dread;
            var mist = new List<Instance>(_mist.Count);
            // blended slices go back to front, so the near ones lie over the far
            foreach (var m in _mist.OrderByDescending(m => Vector3.DistanceSquared(m.P, eye)))
                mist.Add(new(CreateScale(m.Size.X, m.Size.Y, 1) * CreateRotationY(m.Turn) * CreateTranslation(m.P),
                    new(MistLight(m.Key, m.P), (m.Key % 7 + 7) % 7 * 3.7f + 1, m.Edge > 0 ? -m.Size.X : m.Size.X, amount)));
            if (mist.Count > 0)
            {
                var mesh = new Mesh(air.FrontVertices, air.FrontIndices)
                {
                    Shading = air.MistBase.With("eye", new Vector4(eye, _torch && !_cine.Playing ? 1 : 0)).With("look", new Vector4(look, 0)),
                    Maps = air.HazeMaps, Uv1 = air.FrontUv
                };
                scene.Batches.Add(new(mesh, mist.ToArray()) { Passes = RenderPass.Transparent, SoftDistance = .7f });
            }
        }
        if ((_inHall || _hRoom == "chillers") && here)
        {
            // steam.gdshader: one card a leak, turned to you about the upright, 0.7 by 1.7 m
            var steam = new List<Instance>(_steamOn.Length);
            float amount = .6f + .5f * _dread;
            foreach (int i in _steamOn)
            {
                if (i < 0) continue;
                var (p, hall, a, seed) = Air.Steam[i];
                var to = eye - p;
                float yaw = Atan2(to.X, to.Z);
                float lit = hall < 0 ? (_hRoom != "" && !RoomLit(_hRoom) ? .2f : .8f) : MistLight((hall * 100 + a) * 1000L + 500, p);
                steam.Add(new(CreateScale(.7f, 1.7f, 1) * CreateTranslation(0, .85f, 0) * CreateRotationY(yaw) * CreateTranslation(p), new(lit, seed, amount, 0)));
            }
            if (steam.Count > 0)
            {
                var mesh = new Mesh(air.FrontVertices, air.FrontIndices)
                {
                    Shading = air.SteamBase.With("eye", new Vector4(eye, _torch && !_cine.Playing ? 1 : 0)).With("look", new Vector4(look, 0)),
                    Maps = air.HazeMaps, Uv1 = air.FrontUv
                };
                scene.Batches.Add(new(mesh, steam.ToArray()) { Passes = RenderPass.Transparent, SoftDistance = .45f });
            }
        }

        // someone at the end of the aisle; someone at the end of the corridor, or on a camera
        if (_watch > 0 && here) DrawFigure(scene, art, _watchAt, FacingEye(_watchAt, eye), 0, 0, 0, 0, 0, 0);
        if (_uncFigOn && (here || _unc == "screen")) DrawFigure(scene, art, _uncFigAt, FacingEye(_uncFigAt, eye), 0, 0, 0, 0, 0, 0);
    }

    /// <summary>atmos.gd's _light_at: roughly how much strip light reaches a slice of mist, 1 under a
    /// working tube and a little in the dark.</summary>
    private float MistLight(long key, Vector3 p)
    {
        if (key < 0) return RoomLit(_hRoom) ? .75f : .22f;
        long ha = key / 1000;
        bool hallB = ha / 100 == 1;
        int a = (int)(ha % 100);
        float best = .16f;
        for (int i = 0; i < World.Strips.Count; i++)
        {
            var s = World.Strips[i];
            if (s.HallB != hallB || s.Aisle != a) continue;
            float g = StripGain(i);
            if (g > 0) best = Max(best, g * Math.Clamp(1.25f - Abs(s.Z - p.Z) / 4.5f, 0, 1));
        }
        return best;
    }

    private readonly List<Instance> _hazeNow = [];
    private readonly List<Instance> _figHazeNow = [];

    /// <summary>haze.gd: the air bending in front of every figure in the hall, a card 2.4 by 3.8 m
    /// that turns to you and stands 0.45 m nearer than the figure (tools/shaders/figurehaze.glsl).</summary>
    private void DrawFigureHaze(Scene scene, Vector3 eye, float fov, float aspect)
    {
        if (_cctvOpen) return;
        _figHazeNow.Clear();
        void Card(Vector3 at)
        {
            var to = new Vector3(eye.X - at.X, 0, eye.Z - at.Z);
            var fwd = to.LengthSquared() > 1e-6f ? Vector3.Normalize(to) : Vector3.UnitZ;
            float yaw = Atan2(fwd.X, fwd.Z);
            _figHazeNow.Add(new(CreateScale(2.4f, 3.8f, 1) * CreateRotationY(yaw) * CreateTranslation(at + fwd * .45f + new Vector3(0, 1.5f, 0)), Vector4.One));
        }
        if (_figActive && (_room == "hall_b" || _cine.Playing)) Card(_figPos);
        if (_watch > 0) Card(_watchAt);
        if (_uncFigOn && _unc != "screen") Card(_uncFigAt);
        if (_figHazeNow.Count == 0) return;
        var air = TheAir;
        float p11 = 1 / Tan(fov / 2);
        var mesh = new Mesh(air.FrontVertices, air.FrontIndices)
        {
            Shading = air.FigureHaze.With("proj", new Vector4(p11 / aspect, p11, 1, 0)), Maps = air.HazeMaps, Uv1 = air.FrontUv
        };
        scene.Batches.Add(new(mesh, _figHazeNow.ToArray()) { Passes = RenderPass.Transparent });
    }

    /// <summary>build.gd's haze under every lit strip: a slab of lit air across the aisle, 2.6 × 3.2 m,
    /// that thins out with distance (tools/shaders/haze.glsl).</summary>
    private void DrawHaze(Scene scene, Vector3 eye)
    {
        var air = TheAir;
        _hazeNow.Clear();
        var coolHaze = new Vector4(Lin3(.82f, .92f, 1), .026f);
        var warmHaze = new Vector4(Lin3(1, .8f, .58f), .014f);
        for (int i = 0; i < World.Strips.Count; i++)
        {
            var s = World.Strips[i];
            float dx = s.X - eye.X, dz = s.Z - eye.Z;
            if (dx * dx + dz * dz > 27 * 27 || StripGain(i) <= .5f) continue;
            _hazeNow.Add(new(CreateScale(2.6f, 3.2f, 1) * CreateTranslation(s.X, 1.62f, s.Z), s.HallB ? warmHaze : coolHaze));
        }
        if (_hazeNow.Count == 0) return;
        var mesh = new Mesh(air.FrontVertices, air.FrontIndices)
        {
            Shading = air.HazeBase, Maps = air.HazeMaps, Uv1 = air.FrontUv
        };
        scene.Batches.Add(new(mesh, _hazeNow.ToArray()) { Passes = RenderPass.Transparent, SoftDistance = .6f });
    }

    private readonly List<Instance> _frontsNow = [];
    private ShaderMaterial? _frontMat;
    private Mesh? _frontMesh;
    private (Vector4, Vector4, Vector4, Vector4) _frontSent;

    /// <summary>
    /// Every rack front, through the front surface shader: each rack its own number, the hall's
    /// power and the teal bar in the instance, and what atmos.gd sends to every front (the two
    /// nearest dead patches and the one under you, the hall's unrest and the story's pulse).
    /// </summary>
    private Instance[]? _frontArray;
    private (bool, bool) _frontDead;

    private void DrawFronts(Scene scene, Vector3 eye)
    {
        var air = TheAir;
        // the rack fronts change only when a hall loses power, so the same array is kept and
        // uploaded once, rather than two thousand instances every frame
        var dead = (_hallDead[0], _hallDead[1]);
        if (_frontArray == null || dead != _frontDead)
        {
            _frontDead = dead;
            _frontsNow.Clear();
            foreach (var (m, rid, hallB, cage) in World.Fronts)
            {
                float power = _hallDead[hallB ? 1 : 0] ? 0 : 1;
                _frontsNow.Add(new(m, new(rid, hallB ? power : 0, cage ? 1 : 0, power)));
            }
            _frontArray = _frontsNow.ToArray();
        }
        var here = new Vector2(eye.X, eye.Z);
        var live = Air.Zones.Where(z => ZoneStrength(z.Onset) > 0).OrderBy(z => Vector2.Distance(z.P, here)).Take(2).ToList();
        Vector4 Dead(int i) => i < live.Count ? new(live[i].P.X, live[i].P.Y, live[i].R, ZoneStrength(live[i].Onset)) : new(0, 0, 1, 0);
        var hall = new Vector4(Smooth(.15f, .9f, _dread), _pulseZ, _pulseGain, 2.2f);
        var sent = (Dead(0), Dead(1), _dyn, hall);
        if (_frontMesh == null || sent != _frontSent)
        {
            _frontSent = sent;
            _frontMat = air.FrontBase.With("dead0", sent.Item1).With("dead1", sent.Item2).With("dead2", sent.Item3).With("hall", hall);
            _frontMesh = new Mesh(air.FrontVertices, air.FrontIndices) { Shading = _frontMat, Uv1 = air.FrontUv };
        }
        scene.Batches.Add(new(_frontMesh, _frontArray) { Passes = RenderPass.Color });
    }

    /// <summary>The figure's yaw that turns its face to the eye: it faces -Z at yaw 0.</summary>
    private static float FacingEye(Vector3 at, Vector3 eye) => Atan2(-(eye.X - at.X), -(eye.Z - at.Z));

    /// <summary>The office chair from uncanny.gd, built of boxes, facing +Z at yaw 0.</summary>
    private void DrawChair(Scene scene, Art art, AirArt air)
    {
        var root = CreateRotationY(_chairYaw) * CreateTranslation(_chairAt);
        var seat = new List<Instance>();
        var steel = new List<Instance>();
        void Box(List<Instance> into, Vector3 pos, Vector3 size, Matrix4x4? turn = null) =>
            into.Add(At(CreateScale(size) * (turn ?? Identity) * CreateTranslation(pos) * root));
        Box(seat, new(0, .47f, 0), new(.48f, .08f, .46f));
        Box(seat, new(0, .82f, -.24f), new(.44f, .52f, .06f), CreateRotationX(-.12f));
        Box(steel, new(0, .6f, -.235f), new(.05f, .2f, .03f));
        Box(steel, new(0, .24f, 0), new(.06f, .42f, .06f));
        foreach (float s in new[] { -1f, 1f })
        {
            Box(seat, new(s * .27f, .66f, .02f), new(.05f, .03f, .3f));
            Box(steel, new(s * .27f, .57f, -.08f), new(.03f, .18f, .03f));
        }
        for (int i = 0; i < 5; i++)
        {
            float a = Tau * i / 5;
            Box(steel, new(Sin(a) * .15f, .06f, Cos(a) * .15f), new(.05f, .035f, .3f), CreateRotationY(a));
            Box(seat, new(Sin(a) * .29f, .025f, Cos(a) * .29f), new(.04f, .05f, .05f));
        }
        scene.Batches.Add(new(air.Seat, seat.ToArray()) { Passes = RenderPass.Color });
        scene.Batches.Add(new(art.Steel, steel.ToArray()) { Passes = RenderPass.Color });
    }

    /// <summary>The red lamps nearest you, as lights the renderer may pick.</summary>
    private void RedLights(Vector3 eye, Action<Vector3, Vector3, float, float> consider)
    {
        float red = RedLevel();
        if (red <= .01f) return;
        var near = new List<(float D, Vector3 P)>();
        foreach (var p in Air.Reds)
        {
            float d = Vector3.Distance(p, eye);
            if (d < 30) near.Add((d, p));
        }
        near.Sort((a, b) => a.D.CompareTo(b.D));
        for (int i = 0; i < Math.Min(3, near.Count); i++)
        {
            var at = near[i].P - new Vector3(0, .25f, 0);
            float d = Vector3.Distance(at, eye);
            consider(at, Lin3(1, .09f, .04f), 2.4f * red * Math.Clamp((26 - d) / 6, 0, 1), 6.5f);
        }
    }
}
