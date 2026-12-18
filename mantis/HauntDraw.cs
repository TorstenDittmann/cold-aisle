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
    public Mesh[] Mist { get; } = new Mesh[2];
    public Mesh Steam { get; }
    public Mesh Print { get; }
    public Mesh Below { get; }
    public Mesh DeadFront { get; }
    public Mesh Activity { get; }
    public Mesh[] Faults { get; } = new Mesh[4];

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
        var mistColour = new Vector4(Lin3(.45f, .78f, .8f) * .07f, 1);
        for (int i = 0; i < Mist.Length; i++)
            Mist[i] = Quad(new(mistColour, 0, 1, Lin3(.45f, .78f, .8f) * .002f), Textures.Mist(i), RenderPass.Transparent);
        Steam = Quad(new(new Vector4(Lin3(.7f, .85f, .88f) * .25f, 1), 0, 1, Lin3(.5f, .7f, .72f) * .006f), Textures.Steam(), RenderPass.Transparent);
        Print = Quad(new(Lin(.42f, .47f, .48f), 0, .2f, default), Textures.Print(), RenderPass.Transparent);
        Below = Quad(new(new(0, 0, 0, 1), 0, 1, Lin3(.4f, .5f, .53f) * .35f), Textures.Reflection(), RenderPass.Transparent);
        Activity = Plain(new(0, 0, 0, 1), .5f, 0, Lin3(.5f, .75f, 1) * 1.6f);
        for (int i = 0; i < Faults.Length; i++)
        {
            float u = i / (Faults.Length - 1f);
            Faults[i] = Plain(new(0, 0, 0, 1), .5f, 0, Vector3.Lerp(Lin3(1, .55f, .1f), Lin3(1, .1f, .04f), u) * (2.4f + 2 * u));
        }
        var front = Textures.For(Tex.Front0);
        DeadFront = Quad(new(Vector4.One, .2f, .45f, default), new(front.Base), RenderPass.Color);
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
    private void DrawAir(Scene scene, Art art, Vector3 eye)
    {
        var air = TheAir;
        float t = _tick / 60f;
        _airParts.Clear();
        bool here = !_cctvOpen;

        // racks that have stopped: the same fronts with every light on them dead
        if (_inHall)
        {
            void Dead(Vector2 p, float r)
            {
                var (h, a, cx, _, _) = NearestAisle(p.X);
                if (Abs(p.X - cx) > 2) return;
                float side = Sign(p.X - cx);
                int i0 = Math.Max(0, (int)Floor((p.Y - r) / RackW)), i1 = Math.Min(Air.Count(h, a) - 1, (int)Floor((p.Y + r) / RackW));
                for (int i = i0; i <= i1; i++)
                {
                    if (i is >= Gap0 and <= Gap1) continue;
                    float z = (i + .5f) * RackW;
                    if (Abs(z - p.Y) > r) continue;
                    _airParts.Add(At(CreateScale(RackW, RackH, 1) * CreateRotationY(-side * PI / 2) * CreateTranslation(cx + side * (FrontX - .036f), RackH / 2, z)));
                }
            }
            foreach (var (p, r, onset) in Air.Zones)
                if (ZoneStrength(onset) > .5f && Vector2.Distance(p, new(eye.X, eye.Z)) < 45) Dead(p, r * .75f);
            if (_dyn.W > .5f) Dead(new(_dyn.X, _dyn.Y), _dyn.Z);
            Add(scene, air.DeadFront);
            RackLights(scene, air, eye, t);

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
            float amount = Math.Clamp(.6f + .6f * _dread, 0, 1.4f);
            // blended slices go back to front, so the near ones lie over the far
            var order = _mist.Select(m => (D: Vector3.DistanceSquared(m.P, eye), M: m)).OrderByDescending(e => e.D);
            foreach (var (_, m) in order)
            {
                // never a wall in your face, never a pop far off
                float d = Vector3.Distance(m.P, eye);
                float fade = Smooth(.7f, 2.6f, d) * Smooth(17, 10, d);
                if (fade > .01f) _airParts.Add(At(CreateScale(m.Size.X, m.Size.Y, 1) * CreateRotationY(m.Turn) * CreateTranslation(m.P), amount * fade));
            }
            Add(scene, air.Mist[0], RenderPass.Transparent);
        }
        if ((_inHall || _hRoom == "chillers") && here)
        {
            foreach (int i in _steamOn)
            {
                if (i < 0) continue;
                var (p, _, _, seed) = Air.Steam[i];
                var to = eye - p;
                float yaw = Atan2(to.X, to.Z);
                for (int k = 0; k < 2; k++)
                {
                    float ph = (t * .33f + seed + k * .5f) % 1;
                    float alpha = Sin(ph * PI) * (.6f + .5f * _dread);
                    _airParts.Add(At(CreateScale(.7f + .3f * ph, 1.7f, 1) * CreateTranslation(0, .85f + ph * .5f, 0) * CreateRotationY(yaw + k * .7f) * CreateTranslation(p), alpha));
                }
            }
            Add(scene, air.Steam, RenderPass.Transparent);
        }

        // someone at the end of the aisle; someone at the end of the corridor, or on a camera
        if (_watch > 0 && here) DrawFigure(scene, art, _watchAt, FacingEye(_watchAt, eye), 0, 0, 0, 0, 0, 0);
        if (_uncFigOn && (here || _unc == "screen")) DrawFigure(scene, art, _uncFigAt, FacingEye(_uncFigAt, eye), 0, 0, 0, 0, 0, 0);
    }

    /// <summary>
    /// The lights on the racks near you that a painted front cannot do: blue activity lights that
    /// blink, each at its own pace, and fault lights that come on as the night goes wrong, amber
    /// at first, then red, then beating.
    /// </summary>
    private void RackLights(Scene scene, AirArt air, Vector3 eye, float t)
    {
        float unrest = Smooth(.15f, .9f, _dread);
        int fault = Math.Clamp((int)(unrest * air.Faults.Length), 0, air.Faults.Length - 1);
        var faults = new List<Instance>();
        var fronts = World.Fronts;
        for (int r = 0; r < fronts.Count; r++)
        {
            var (m, tex, hallB) = fronts[r];
            var at = m.Translation;
            float dx = at.X - eye.X, dz = at.Z - eye.Z;
            if (dx * dx + dz * dz > 11 * 11) continue;
            if (!RoomLit(hallB ? "hall_b" : "hall_a") && _hallDead[hallB ? 1 : 0]) continue;
            // a rack among the dead ones shows nothing
            if (Deadness(new(at.X, at.Z)) > .5f) continue;
            var (activity, rows) = Textures.FrontLights(tex);
            float rid = r * 1.37f + 1;
            Matrix4x4 Led(int x, int y) => CreateScale(2f / Textures.FrontW, 1f / Textures.FrontH, .004f)
                * CreateTranslation((x + 1f) / Textures.FrontW - .5f, .5f - (y + .5f) / Textures.FrontH, .002f) * m;
            for (int i = 0; i < activity.Length; i++)
            {
                var (x, y) = activity[i];
                float hr = H(y * 7.3f + rid * 13.1f);
                if (H(y + rid * 3 + Floor(t * (3 + 9 * hr))) > .5f) _airParts.Add(At(Led(x, y)));
            }
            foreach (int y in rows)
            {
                if (H(y * 3.7f + rid * 5.3f) < .985f - .13f * unrest) continue;
                bool beat = unrest < .5f || (t * .9f + H(rid)) % 1 < .5f;
                if (beat) faults.Add(At(Led(9, y)));
            }
        }
        Add(scene, air.Activity);
        if (faults.Count > 0) scene.Batches.Add(new(air.Faults[fault], faults.ToArray()) { Passes = RenderPass.Color });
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
