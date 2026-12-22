using System.Numerics;
using Mantis.Core;
using static System.MathF;
using static System.Numerics.Matrix4x4;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>Surface images the renderer generates. None is a plain colour.</summary>
public enum Tex { None, Floor, HallFloor, Wall, HallWall, Ceiling, RackBody, Front0, Front1, Front2, Front3, FrontCage, Door, Wire, Paper, Sign }

/// <summary>A material: linear base colour, roughness, metal, emitted light and an optional image.</summary>
public readonly record struct M(Vector4 Color, float Rough = .6f, float Metal = 0, Vector3 Emit = default, Tex Tex = Tex.None, string? Image = null);

public enum Shape { Cube, Quad, Cylinder, Model, Plate }

/// <summary>One thing to draw. Prop names a group the story can show or hide.</summary>
public sealed record Piece(Shape Shape, M Look, Matrix4x4 World, string? Prop, string? Model = null, Vector2 Tile = default);

public sealed record Label(string Text, Matrix4x4 World, float Height, Vector3 Colour, string? Prop);

/// <summary>A strip light over a cold aisle.</summary>
public sealed class Strip(bool hallB, int aisle, int index, float x, float z, float full, bool dead)
{
    public bool HallB { get; } = hallB;
    public int Aisle { get; } = aisle;
    public int Index { get; } = index;
    public float X { get; } = x;
    public float Z { get; } = z;
    public float Full { get; } = full;
    public bool Dead { get; } = dead;
}

/// <summary>
/// The whole building, assembled once in code the way scripts/build.gd does it: collision,
/// the things you can use, the doors, the spots the story moves you to, the lights and a list
/// of pieces to draw. Nothing here changes during the night; that state lives in the game.
/// </summary>
public sealed class Building
{
    public Dictionary<string, Room> Rooms { get; } = [];
    public List<DoorPlan> Doors { get; } = [];
    public Dictionary<string, Usable> Uses { get; } = [];
    public Dictionary<string, (Vector3 At, float Yaw)> Spots { get; } = [];
    public List<PhysicsBox> Solids { get; } = [];
    /// <summary>Collision that comes and goes with a prop: the cage panel and the damper.</summary>
    public Dictionary<string, PhysicsBox> PropSolids { get; } = [];
    public List<LightSource> Lights { get; } = [];
    public List<Strip> Strips { get; } = [];
    /// <summary>Every rack front in the halls, for the lights on them that blink.</summary>
    public List<(Matrix4x4 World, float Rid, bool HallB, bool Cage)> Fronts { get; } = [];

    /// <summary>A rack front, drawn by the front surface shader (Art/front.glsl). Its number comes
    /// from where it stands, plus a seed per aisle, as rack_front.gdshader works it out.</summary>
    private void RackFront(Vector3 at, float yaw, float seed, bool hallB, bool cage) =>
        Fronts.Add((CreateScale(RackW, RackH, 1) * CreateRotationY(yaw) * CreateTranslation(at),
            MathF.Floor(at.Z / .62f) + MathF.Floor(at.X * 2) * 17 + 1 + seed, hallB, cage));
    public List<Piece> Pieces { get; } = [];
    public List<Label> Labels { get; } = [];
    public List<(Vector3 A, Vector3 B)> Fibre { get; } = [];
    public List<(Vector3 Eye, Vector3 Look)> Cameras { get; } = [];

    private string? _prop;
    private Room _room = null!;
    private float _wallH = CeilY;
    private M? _wallLook;

    public static readonly M Dark = new(Lin(.07f, .072f, .08f), .8f);
    public static readonly M Void = new(Lin(.008f, .01f, .013f), 1);
    public static readonly M LampOff = new(Lin(.1f, .105f, .11f), .6f);
    private static readonly M WallM = new(Lin(.3f, .31f, .33f), .8f, 0, default, Tex.Wall);
    private static readonly M HallWallM = new(Lin(.05f, .052f, .058f), .9f, 0, default, Tex.HallWall);
    private static readonly M CeilM = new(Lin(.22f, .225f, .24f), .8f, 0, default, Tex.Ceiling);

    public static M Mat(float r, float g, float b, float rough = .6f, float metal = 0) => new(Lin(r, g, b), rough, metal);
    public static M Glow(Vector3 linear, float energy = 3) => new(new(.02f, .02f, .02f, 1), .5f, 0, linear * energy * .5f);
    public static M Glow(float r, float g, float b, float energy = 3) => Glow(Lin3(r, g, b), energy);

    public Building()
    {
        AddRoom("dock", "LOADING DOCK", -9, -2.2f, RoomZ0, RoomZ1, "bed_room");
        AddRoom("mantrap", "MANTRAP", -2, 1, RoomZ0, RoomZ1, "bed_room");
        AddRoom("security", "SECURITY DESK", 1.2f, 9, RoomZ0, RoomZ1, "bed_room");
        AddRoom("mmr", "MEET-ME ROOM", 9.2f, 18, RoomZ0, RoomZ1, "bed_room");
        AddRoom("ups", "UPS ROOM", 18.2f, 26, RoomZ0, RoomZ1, "bed_plant");
        AddRoom("corridor", "CORRIDOR", CorrX0, CorrX1, CorrZ0, CorrZ1, "bed_room");
        AddRoom("hall_a", "DATA HALL · ZONE A", -HallWest, HallHalfW, -EndPad, HallZ1, "bed_hall_a");
        AddRoom("hall_b", "DATA HALL · ZONE B", HallBX - HallWest, HallBX + HallHalfW, -EndPad, HallZ1, "bed_hall_b");
        AddRoom("chillers", "CHILLER PLANT", 27.8f + ChDx, 36 + ChDx, -EndPad, 10, "bed_plant");
        AddRoom("plenum", "PLENUM", -1, 17 * Cell, PlenumZ - 1, PlenumZ + 11 * Cell, "bed_plenum");

        // one slab of collision under the whole ground floor
        Solids.Add(new(new(13.5f, -.1f, 20.5f), new(48, .1f, 35)));
        BuildWalls();
        BuildDoors();
        BuildSmallRooms();
        DressRooms();
        BuildCorridor();
        BuildHall(false);
        BuildHall(true);
        BuildChillers();
        BuildPlenum();
        BuildCameras();
    }

    private void AddRoom(string id, string title, float x0, float x1, float z0, float z1, string bed) =>
        Rooms[id] = new(id, title, x0, x1, z0, z1, bed);

    public string RoomAt(Vector3 p)
    {
        if (p.Y < -10) return "plenum";
        foreach (var (id, r) in Rooms)
            if (id != "plenum" && r.Contains(p, .12f)) return id;
        return "";
    }

    // ---------------------------------------------------------------- kit of parts

    private void In(string room) => _room = Rooms[room];

    public void Box(Vector3 pos, Vector3 size, M look, Matrix4x4? turn = null)
    {
        if (size.X <= 0 || size.Y <= 0 || size.Z <= 0) return;
        var world = CreateScale(size) * (turn ?? Identity) * CreateTranslation(pos);
        Pieces.Add(new(Shape.Cube, look, world, _prop, null, look.Tex is Tex.None ? default : TileOf(look.Tex, size, turn)));
    }

    private static Vector2 TileOf(Tex tex, Vector3 size, Matrix4x4? turn) => tex switch
    {
        Tex.Floor or Tex.HallFloor => new(.6f, .6f),
        Tex.Wall or Tex.HallWall => new(1.2f, 1.2f),
        Tex.Ceiling => new(.6f, .6f),
        _ => default
    };

    private void Solid(Vector3 pos, Vector3 size) => Solids.Add(new(pos, size / 2));

    private void Block(Vector3 pos, Vector3 size, M look)
    {
        Solid(pos, size);
        Box(pos, size, look);
    }

    public void Cyl(Vector3 pos, float radius, float height, M look, Matrix4x4? turn = null) =>
        Pieces.Add(new(Shape.Cylinder, look, CreateScale(radius * 2, height, radius * 2) * (turn ?? Identity) * CreateTranslation(pos), _prop));

    /// <summary>A flat picture facing +Z, size in metres.</summary>
    private void Plate(Vector3 pos, Vector2 size, M look, float yaw = 0) =>
        Pieces.Add(new(Shape.Quad, look, CreateScale(size.X, size.Y, 1) * CreateRotationY(yaw) * CreateTranslation(pos), _prop));

    /// <summary>A made model stood on the floor at pos, front towards +Z at yaw 0.</summary>
    public void Model(string id, Vector3 pos, float yaw = 0, float k = 1, float lean = 0)
    {
        if (id.StartsWith("sign_"))
        {
            // a printed sign: a flat plate with its picture on it
            Pieces.Add(new(Shape.Quad, new(Lin(.5f, .5f, .5f), .6f, 0, default, Tex.Sign, id),
                CreateScale(.26f, .26f, 1) * CreateRotationY(yaw) * CreateTranslation(pos + new Vector3(0, .13f, 0)), _prop));
            return;
        }
        Pieces.Add(new(Shape.Model, default, CreateScale(k) * CreateRotationX(lean) * CreateRotationY(yaw) * CreateTranslation(pos), _prop, id));
    }

    public void Text(string text, Vector3 pos, float yaw, float px, Vector3 colour, float roll = 0) =>
        Labels.Add(new(text, CreateRotationZ(roll) * CreateRotationY(yaw) * CreateTranslation(pos), 48 * px, colour, _prop));

    private void Use(string id, Vector3 pos, Vector3 size) => Uses[id] = new(id, pos, size);

    private void Omni(Vector3 pos, Vector3 colour, float energy, float range, string? prop = null) =>
        Lights.Add(new(_room.Id, pos, colour, energy, range, prop ?? _prop));

    /// <summary>An ordinary ceiling fitting: a glowing bar and the light it casts.</summary>
    private void Lamp(float x, float z, float energy = 5, float range = 8, bool alongX = true)
    {
        int index = _room.Lamps.Count;
        string id = $"lamp:{_room.Id}:{index}";
        var size = alongX ? new Vector3(1.2f, .06f, .14f) : new Vector3(.14f, .06f, 1.2f);
        Group(id, () => Box(new(x, CeilY - .05f, z), size, Glow(Cool, 4)));
        Group(id + ":off", () => Box(new(x, CeilY - .05f, z), size, LampOff));
        var house = alongX ? new Vector3(1.34f, .05f, .3f) : new Vector3(.3f, .05f, 1.34f);
        Box(new(x, CeilY - .012f, z), house, Mat(.5f, .51f, .53f, .4f, .5f));
        _room.Lamps.Add(Lights.Count);
        Lights.Add(new(_room.Id, new(x, CeilY - .3f, z), Cool, energy * 1.5f, range * 1.15f, id));
    }

    /// <summary>Everything drawn inside action belongs to prop: shown and hidden by the story.</summary>
    private void Group(string prop, Action action)
    {
        var before = _prop;
        _prop = prop;
        action();
        _prop = before;
    }

    private void Floor(float x0, float x1, float z0, float z1, bool hall = false) =>
        Box(new((x0 + x1) / 2, -.05f, (z0 + z1) / 2), new(x1 - x0, .1f, z1 - z0),
            new(hall ? Lin(.3f, .31f, .32f) : Lin(.36f, .37f, .38f), .5f, 0, default, hall ? Tex.HallFloor : Tex.Floor));

    private void Plain(Room r)
    {
        Floor(r.X0, r.X1, r.Z0, r.Z1);
        Box(new((r.X0 + r.X1) / 2, CeilY + .1f, (r.Z0 + r.Z1) / 2), new(r.X1 - r.X0 + .4f, .2f, r.Z1 - r.Z0 + .4f), CeilM);
    }

    private void WallPiece(Vector3 pos, Vector3 size)
    {
        if (size.X <= .01f || size.Z <= .01f) return;
        Solid(pos, size);
        Box(pos, size, _wallLook ?? WallM);
    }

    /// <summary>A wall running east-west at depth z, with a door opening centred on each x in holes.</summary>
    private void WallX(float z, float x0, float x1, float[] holes, float thick = .2f)
    {
        float a = x0;
        foreach (float hx in holes.Order())
        {
            float e = hx - DoorW / 2;
            WallPiece(new((a + e) / 2, _wallH / 2, z), new(e - a, _wallH, thick));
            WallPiece(new(hx, (DoorH + _wallH) / 2, z), new(DoorW, _wallH - DoorH, thick));
            a = hx + DoorW / 2;
        }
        WallPiece(new((a + x1) / 2, _wallH / 2, z), new(x1 - a, _wallH, thick));
    }

    private void WallZ(float x, float z0, float z1, float[] holes, float thick = .2f)
    {
        float a = z0;
        foreach (float hz in holes.Order())
        {
            float e = hz - DoorW / 2;
            WallPiece(new(x, _wallH / 2, (a + e) / 2), new(thick, _wallH, e - a));
            WallPiece(new(x, (DoorH + _wallH) / 2, hz), new(thick, _wallH - DoorH, DoorW));
            a = hz + DoorW / 2;
        }
        WallPiece(new(x, _wallH / 2, (a + z1) / 2), new(thick, _wallH, z1 - a));
    }

    // ---------------------------------------------------------------- walls and doors

    private void BuildWalls()
    {
        var doorX = new Dictionary<string, float> { ["dock"] = -6, ["mantrap"] = -.5f, ["security"] = 5, ["mmr"] = 13.5f, ["ups"] = 22 };
        foreach (string id in new[] { "dock", "mantrap", "security", "mmr", "ups" })
        {
            var r = Rooms[id];
            In(id);
            WallX(RoomZ0 - .1f, r.X0 - .2f, r.X1 + .2f, []);
            WallX(RoomZ1 + .1f, r.X0 - .1f, r.X1 + .1f, [doorX[id]]);
        }
        In("corridor");
        WallX(RoomZ1 + .1f, 26.1f, CorrX1 + .2f, []);
        WallX(RoomZ1 + .1f, CorrX0 - .2f, -9.1f, []);
        WallZ(-9.1f, RoomZ0, RoomZ1, []);
        WallZ(-2.1f, RoomZ0, RoomZ1, [-9]);
        WallZ(1.1f, RoomZ0, RoomZ1, []);
        WallZ(9.1f, RoomZ0, RoomZ1, []);
        WallZ(18.1f, RoomZ0, RoomZ1, []);
        WallZ(26.1f, RoomZ0, RoomZ1, []);
        WallZ(CorrX0 - .1f, CorrZ0 - .2f, CorrZ1 + .2f, []);
        WallZ(CorrX1 + .1f, CorrZ0 - .2f, CorrZ1 + .2f, []);
        float ax0 = -HallWest, bx0 = HallBX - HallWest, bx1 = HallBX + HallHalfW, cx0 = 27.8f + ChDx;
        WallX(-EndPad - .1f, ax0 - .2f, 9, [-AislePitch, AislePitch]);
        WallX(-EndPad - .1f, bx0, bx1, [HallBX - AislePitch, HallBX + AislePitch]);
        WallX(-EndPad - .1f, cx0, cx0 + 8.4f, [30 + ChDx]);
        // hall shells: tall, dark, and a long way off
        _wallLook = HallWallM;
        _wallH = HallCeil;
        In("hall_a");
        WallZ(ax0 - .1f, -EndPad, HallZ1, []);
        WallZ(bx1 + .2f, -EndPad - .2f, HallZ1 + .2f, [], .4f);
        WallX(HallZ1 + .1f, ax0 - .2f, 9, []);
        WallX(HallZ1 + .1f, bx0, bx1, []);
        // the halls rise above the corridor that feeds them
        float up = HallCeil - CeilY;
        Box(new((ax0 + 9) / 2, CeilY + up / 2, -EndPad - .05f), new(9 - ax0, up, .1f), Void);
        Box(new((bx0 + bx1) / 2, CeilY + up / 2, -EndPad - .05f), new(bx1 - bx0, up, .1f), Void);
        _wallLook = null;
        _wallH = CeilY;
        In("chillers");
        WallX(10.1f, cx0, cx0 + 8.4f, []);
        WallZ(cx0 + 8.3f, -EndPad, 10, []);
    }

    private void BuildDoors()
    {
        void Door(string id, string title, Vector3 pos, bool alongX, string a, string b) =>
            Doors.Add(new(id, title, pos, alongX, a, b));
        Door("dock_mantrap", "MANTRAP", new(-2.1f, 0, -9), false, "dock", "mantrap");
        Door("mantrap_corr", "MANTRAP", new(-.5f, 0, RoomZ1 + .1f), true, "mantrap", "corridor");
        Door("dock_corr", "GOODS IN", new(-6, 0, RoomZ1 + .1f), true, "dock", "corridor");
        Door("security", "SECURITY DESK", new(5, 0, RoomZ1 + .1f), true, "security", "corridor");
        Door("mmr", "MEET-ME ROOM", new(13.5f, 0, RoomZ1 + .1f), true, "mmr", "corridor");
        Door("ups", "UPS ROOM", new(22, 0, RoomZ1 + .1f), true, "ups", "corridor");
        Door("hall_a1", "ZONE A-1", new(-AislePitch, 0, -EndPad - .1f), true, "corridor", "hall_a");
        Door("hall_a2", "ZONE A-2", new(AislePitch, 0, -EndPad - .1f), true, "corridor", "hall_a");
        Door("hall_b1", "ZONE B-1", new(HallBX - AislePitch, 0, -EndPad - .1f), true, "corridor", "hall_b");
        Door("hall_b2", "ZONE B-2", new(HallBX + AislePitch, 0, -EndPad - .1f), true, "corridor", "hall_b");
        Door("chillers", "CHILLER PLANT", new(30 + ChDx, 0, -EndPad - .1f), true, "corridor", "chillers");
        var steel = Mat(.16f, .165f, .175f, .4f, .7f);
        foreach (var d in Doors)
        {
            _room = Rooms[d.RoomA];
            var sideways = d.AlongX ? Identity : CreateRotationY(PI / 2);
            // the frame it runs in: two jambs and a head, proud of the wall on both faces
            foreach (var (offset, y, w, h) in new[] { (-.62f, 1.09f, .09f, 2.18f), (.62f, 1.09f, .09f, 2.18f), (0f, 2.15f, 1.33f, .09f) })
                Box(d.Position + d.Slide * offset + new Vector3(0, y, 0), new(w, h, .3f), steel, sideways);
            Box(d.Position + new Vector3(0, .008f, 0), new(1.16f, .016f, .34f), Mat(.3f, .31f, .32f, .35f, .8f), sideways);
            foreach (float s in new[] { -1f, 1f })
            {
                var at = d.Position + d.Slide * .82f + d.Normal * (s * .12f) + new Vector3(0, 1.2f, 0);
                Box(at, new(.11f, .2f, .05f), Mat(.05f, .052f, .058f, .45f, .3f), sideways);
                Box(at + new Vector3(0, -.035f, 0) + d.Normal * (s * .03f), new(.12f, .03f, .03f), Mat(.05f, .052f, .058f, .45f, .3f), sideways);
                // the plate the door's name is printed on
                float yaw = d.AlongX ? (s > 0 ? 0 : PI) : s * PI / 2;
                var plate = d.Position + d.Normal * (s * .104f) + new Vector3(0, 2.36f, 0);
                Box(plate, new(1.12f, .3f, .012f), Glow(.55f, .58f, .62f, .9f), sideways);
                Box(plate + d.Normal * (s * .008f), new(1.07f, .25f, .012f), Glow(.03f, .07f, .17f, .9f), sideways);
                Text(d.Title, d.Position + d.Normal * (s * .128f) + new Vector3(0, 2.36f, 0), yaw,
                    Min(.0029f, .94f / (Math.Max(d.Title.Length, 1) * 28.8f)), Lin3(.92f, .94f, .97f));
            }
        }
    }

    // ---------------------------------------------------------------- small rooms

    private void BuildSmallRooms()
    {
        var steel = Mat(.2f, .21f, .23f, .5f, .4f);

        // loading dock: where the night starts, and one way it can end
        var dock = Rooms["dock"];
        In("dock");
        Plain(dock);
        Lamp(-5.6f, -9, 4, 8);
        Group("shutter", () =>
        {
            for (int i = 0; i < 9; i++) Box(new(-5.6f, .2f + i * .3f, -11.93f), new(3.6f, .26f, .08f), steel);
        });
        Group("dawn", () => Box(new(-5.6f, 1.35f, -11.96f), new(3.6f, 2.7f, .02f), Glow(.5f, .62f, .8f, 2.4f)));
        Omni(new(-5.6f, 1.2f, -10.9f), Lin3(.6f, .72f, .95f), 7, 9, "dawn");
        Solid(new(-5.6f, 1.4f, -11.95f), new(3.6f, 2.8f, .1f));
        Use("dock_shutter", new(-5.6f, 1.3f, -11.8f), new(3.6f, 2.4f, .3f));
        Model("wooden_crate", new(-8.2f, 0, -10.9f), 1.66f);
        Solid(new(-8.2f, .5f, -10.9f), new(1.2f, 1, 1.2f));
        Model("wooden_crate", new(-8.3f, 0, -9.4f), 1.45f, .8f);
        Solid(new(-8.3f, .4f, -9.4f), new(1, .8f, 1));
        Model("wooden_crate", new(-8.25f, 1, -10.9f), 1.3f, .6f);
        Model("wood_pallet", new(-3.3f, 0, -7.2f), .15f);
        Solid(new(-3.3f, .08f, -7.2f), new(1.2f, .16f, 1));
        Spots["dock"] = (new(-6.2f, 0, -9), -PI / 2);

        var trap = Rooms["mantrap"];
        In("mantrap");
        Plain(trap);
        Lamp(-.5f, -9, 6, 6);

        // security desk: the hub. CCTV wall, the handheld, the returns bin.
        var sec = Rooms["security"];
        In("security");
        Plain(sec);
        Lamp(5, -8.6f, 4, 8);
        var deskC = new Vector3(5, 0, -11.18f);
        Box(deskC + new Vector3(0, .42f, 0), new(3.3f, .68f, .84f), Mat(.2f, .21f, .225f, .55f, .35f));
        Box(deskC + new Vector3(0, .04f, -.03f), new(3.24f, .08f, .76f), Dark);
        Box(deskC + new Vector3(0, .78f, .04f), new(3.5f, .04f, 1), Mat(.3f, .31f, .32f, .45f));
        Solid(new(5, .38f, -11.2f), new(3.3f, .76f, .84f));
        // the chair, pushed back as if someone has just got up
        Group("desk_chair", () => Model("office_chair", new(5.5f, 0, -10.05f), PI + .25f));
        Solid(new(5.5f, .45f, -10.05f), new(.5f, .9f, .5f));
        // the camera wall: six monitors on a frame, each showing a feed
        var bezel = Mat(.03f, .03f, .035f, .4f, .3f);
        for (int i = 0; i < 6; i++)
        {
            float sx = 4.2f + i % 3 * .8f, sy = 1.55f + i / 3 * .55f;
            Box(new(sx, sy, -11.9f), new(.76f, .5f, .07f), bezel);
            Group("monitor", () => Box(new(sx, sy, -11.862f), new(.69f, .43f, .004f), Glow(.1f, .16f, .14f, 1.2f)));
            Box(new(sx + .3f, sy - .232f, -11.86f), new(.02f, .012f, .01f), Glow(Green, 2));
        }
        foreach (float sx in new[] { 3.8f, 4.6f, 5.4f, 6.2f }) Box(new(sx, 1.55f, -11.95f), new(.06f, 1.5f, .06f), steel);
        Box(new(5, 1.27f, -11.95f), new(2.5f, .05f, .05f), steel);
        Box(new(5, 2.37f, -11.95f), new(2.5f, .05f, .05f), steel);
        Omni(new(5, 1.7f, -11.3f), Lin3(.55f, 1, .8f), .7f, 3.5f);
        Box(new(5, .815f, -11), new(.46f, .025f, .16f), bezel);
        Box(new(5.5f, .83f, -11), new(.2f, .06f, .2f), bezel);
        Box(new(5.5f, .92f, -11), new(.03f, .14f, .03f), steel);
        Box(new(6.2f, .87f, -11.3f), new(.5f, .13f, .36f), bezel);
        for (int k = 0; k < 4; k++)
            Box(new(6.02f + k * .05f, .87f, -11.115f), new(.015f, .015f, .01f), Glow(k != 2 ? Green : Amber, 2.5f));
        Cyl(new(4.35f, .85f, -11.05f), .04f, .095f, Mat(.32f, .33f, .34f, .5f));
        Use("cctv", new(5, 1.75f, -11.7f), new(2.6f, 1.3f, .5f));
        Group("handheld", () => Model("handheld", new(3.8f, .805f, -11), .5f));
        Use("handheld", new(3.8f, .9f, -11), new(.5f, .3f, .5f));
        Model("drop_box", new(7.9f, 0, -11.3f));
        Solid(new(7.9f, .35f, -11.3f), new(.6f, .7f, .6f));
        Use("desk_bin", new(7.9f, .6f, -11.2f), new(.8f, 1, .8f));
        Model("lockers", new(1.55f, 0, -9), PI / 2);
        Solid(new(1.6f, 1, -9), new(.6f, 2, 1.8f));
        Group("handover", () => Box(new(6.2f, .815f, -11), new(.22f, .015f, .3f), new(Lin(.72f, .7f, .62f), .9f, 0, default, Tex.Paper)));
        Use("handover", new(6.2f, .9f, -11), new(.5f, .3f, .5f));
        Spots["desk"] = (new(5, 0, -9.6f), 0);

        // meet-me room: where every carrier's fibre lands
        var mmr = Rooms["mmr"];
        In("mmr");
        Plain(mmr);
        Lamp(13.5f, -8.8f, 4, 8);
        RackRow(11, -11.4f, 6);
        Solid(new(11 + 2.5f * RackW, RackH / 2, -11.4f), new(6 * RackW, RackH, RackD));
        var yellow = Mat(.85f, .58f, .04f, .5f);
        Box(new(12.55f, 2.7f, -11.3f), new(4.2f, .04f, .5f), steel);
        for (int i = 0; i < 6; i++) Box(new(11 + i * RackW, 2.42f, -11.25f), new(.05f, .56f, .05f), yellow);
        Text("PANEL 7", new(11 + 4 * RackW, 2.2f, -10.82f), 0, .0011f, Lin3(.75f, .78f, .82f));
        Use("panel7", new(11 + 4 * RackW, 1.2f, -10.8f), new(.6f, 1.6f, .3f));
        // a small job for whoever passes: a patch lead hanging out of its port
        Group("job_mmr_loose", () =>
        {
            Box(new(11 + RackW + .1f, 1.33f, -10.8f), new(.016f, .34f, .016f), Mat(.8f, .55f, .05f, .5f), CreateRotationZ(.12f));
            Box(new(11 + RackW + .125f, 1.15f, -10.8f), new(.03f, .05f, .022f), Mat(.75f, .75f, .72f, .4f));
        });
        Group("job_mmr_seated", () => Box(new(11 + RackW + .1f, 1.5f, -10.81f), new(.03f, .05f, .03f), Mat(.75f, .75f, .72f, .4f)));
        Use("job_mmr", new(11 + RackW + .1f, 1.35f, -10.78f), new(.5f, .7f, .25f));
        Group("note2", () => Box(new(11 + 5 * RackW, 1.45f, -10.83f), new(.16f, .22f, .01f), new(Lin(.7f, .68f, .6f), .9f, 0, default, Tex.Paper)));
        Use("note2", new(11 + 5 * RackW, 1.45f, -10.8f), new(.4f, .5f, .25f));
        Box(new(17.93f, 1.3f, -9), new(.06f, .3f, .2f), Mat(.5f, .42f, .08f, .6f));
        Use("damper", new(17.8f, 1.3f, -9), new(.4f, .6f, .5f));
        FloorHatch("hatch_mmr", new(16.5f, 0, -7.4f), .4f);
        Use("hatch_mmr", new(16.5f, .15f, -7.4f), new(.7f, .3f, .7f));
        Spots["mmr_hatch"] = (new(16.5f, 0, -8.3f), 0);

        // UPS room: batteries, breakers and relays
        var ups = Rooms["ups"];
        In("ups");
        Plain(ups);
        Lamp(22, -8.8f, 3.2f, 8);
        for (int i = 0; i < 5; i++)
        {
            float bx = 19.2f + i * 1.3f;
            Model("ups_cabinet", new(bx, 0, -11.5f));
            Solid(new(bx, 1, -11.5f), new(1.2f, 2, .9f));
        }
        Group("job_ups_amber", () => Box(new(21.8f, 1.52f, -11.03f), new(.05f, .05f, .02f), Glow(Amber, 3)));
        Group("job_ups_green", () => Box(new(21.8f, 1.52f, -11.03f), new(.05f, .05f, .02f), Glow(Green, 2.5f)));
        Box(new(21.8f, 1.42f, -11.035f), new(.07f, .07f, .02f), Mat(.12f, .12f, .13f, .5f));
        Use("job_ups", new(21.8f, 1.45f, -11), new(.6f, .7f, .25f));
        Model("breaker_panel", new(25.94f, .65f, -9), -PI / 2);
        Text("PANEL B\nB1  B2  B3  B4  B5  B6", new(25.86f, 1.85f, -9), -PI / 2, .0011f, Lin3(.75f, .78f, .82f));
        Group("breaker_led", () => Box(new(25.86f, 1.35f, -9.3f), new(.02f, .05f, .05f), Glow(Amber, 3)));
        Use("breaker_b2", new(25.8f, 1.4f, -9), new(.4f, 1.4f, 1.8f));
        Group("ups_log", () => Box(new(18.23f, 1.4f, -8), new(.02f, .3f, .22f), new(Lin(.72f, .7f, .62f), .9f, 0, default, Tex.Paper)));
        Use("ups_log", new(18.35f, 1.4f, -8), new(.3f, .5f, .4f));
    }

    private void Extinguisher(Vector3 at, Vector3 outward)
    {
        float yaw = Atan2(outward.X, outward.Z);
        Model("extinguisher", at + new Vector3(0, .04f, 0) + outward * .12f, yaw);
        Model("sign_fire", at + new Vector3(0, 1, 0) + outward * .012f, yaw);
    }

    private void DressRooms()
    {
        var white = Mat(.62f, .64f, .63f, .3f);
        var alu = Mat(.4f, .41f, .43f, .35f, .7f);
        var yellow = Mat(.75f, .56f, .05f, .6f);
        var ink = Lin3(.06f, .07f, .09f);
        var paint = Mat(.42f, .35f, .09f, .75f);
        const float north = -11.975f;

        In("security");
        // the rota board: two names, and one of them has been on nights for a long time
        Box(new(1.325f, 1.6f, -7.1f), new(.03f, 1, 1.5f), white);
        foreach (float e in new[] { -1f, 1f })
        {
            Box(new(1.33f, 1.6f + e * .51f, -7.1f), new(.04f, .03f, 1.54f), alu);
            Box(new(1.33f, 1.6f, -7.1f + e * .76f), new(.04f, 1.05f, .03f), alu);
        }
        Text("ROTA  WK 47", new(1.345f, 1.97f, -7.1f), PI / 2, .0018f, ink * 4);
        Text("DAYS    0412 OKAFOR\nLATES   0409 LINDQVIST\nNIGHTS  0388 MARSH\nNIGHTS  0388 MARSH\nNIGHTS  0388 MARSH\nNIGHTS  0417",
            new(1.345f, 1.5f, -7.1f), PI / 2, .0014f, ink * 4);
        Model("wall_clock", new(2.9f, 2.33f, -6.12f), PI);
        Model("key_cabinet", new(8.93f, 1.22f, -8.7f), -PI / 2);
        Model("first_aid_box", new(8.935f, 1.38f, -9.8f), -PI / 2);
        Box(new(8.94f, 1.82f, -7.3f), new(.05f, .03f, .5f), alu);
        Model("hi_vis_jacket", new(8.84f, .85f, -7.3f), -PI / 2);
        Model("waste_bin", new(2.75f, 0, -11.4f));
        Model("sign_exit", new(5, 2.42f, -6.115f), PI);
        Extinguisher(new(6.6f, .75f, -6.1f), -Vector3.UnitZ);

        In("mmr");
        Box(new(11, 1.9f, -6.115f), new(1, .4f, .012f), yellow);
        Text("NO PATCHING\nWITHOUT A TICKET", new(11, 1.9f, -6.125f), PI, .0015f, ink * 4);
        Extinguisher(new(15, .75f, -6.1f), -Vector3.UnitZ);
        Model("sign_laser", new(9.225f, 1.6f, -9), PI / 2);
        Model("sign_laser", new(15.9f, 1.6f, north));
        Model("cable_drum", new(10, 0, -11.2f), .5f);
        Solid(new(10, .48f, -11.2f), new(.9f, .95f, .9f));
        Model("tote", new(9.75f, 0, -6.75f), PI / 2);
        Model("tote", new(9.75f, .34f, -6.75f), PI / 2 + .12f);
        Model("cardboard_boxes", new(9.8f, 0, -7.75f), .25f, .85f);
        Solid(new(9.75f, .36f, -7.2f), new(.6f, .72f, 1.6f));
        Model("step_ladder", new(17.35f, 0, -11.25f), -.5f);
        Solid(new(17.35f, .8f, -11.25f), new(.7f, 1.6f, .9f));

        In("ups");
        Box(new(20, 1.9f, -6.115f), new(.9f, .5f, .012f), yellow);
        Text("DANGER 400 V\nNO NAKED FLAME", new(20, 1.9f, -6.125f), PI, .0016f, ink * 4);
        Extinguisher(new(23.6f, .75f, -6.1f), -Vector3.UnitZ);
        for (int i = 0; i < 8; i++)
            Box(new(25.2f, .004f, -9.84f + i * .24f), new(.1f, .006f, .12f), i % 2 == 0 ? yellow : Dark);
        Box(new(21.8f, .006f, -10.55f), new(6.4f, .012f, .86f), Mat(.03f, .03f, .034f, .95f));
        Model("sign_voltage", new(25.975f, 2.3f, -9), -PI / 2);
        Model("wheelie_bin", new(25.25f, 0, -6.6f), PI);
        Solid(new(25.25f, .5f, -6.6f), new(1.2f, 1, .8f));

        In("dock");
        Box(new(-8.885f, 2.1f, -8), new(.012f, .36f, .9f), yellow);
        Text("STACK 2 HIGH\nSIGN FOR IT", new(-8.875f, 2.1f, -8), PI / 2, .0016f, ink * 4);
        Extinguisher(new(-7.6f, .75f, -6.1f), -Vector3.UnitZ);
        Model("pallet_truck", new(-4.3f, 0, -9.9f), .2f);
        Solid(new(-4.3f, .3f, -9.9f), new(.6f, .6f, 1.5f));
        Model("sign_cctv", new(-8.2f, 1.7f, north));
        Model("pallet_boxes", new(-2.95f, 0, -10.9f), .06f);
        Solid(new(-2.95f, .62f, -10.9f), new(1.3f, 1.25f, 1.3f));
        Model("platform_trolley", new(-8.35f, 0, -7.4f), PI / 2);
        Solid(new(-8.35f, .45f, -7.4f), new(.6f, .9f, 1.15f));
        Model("traffic_cone", new(-7.75f, 0, -11.45f), .4f);
        Model("traffic_cone", new(-3.95f, 0, -11.5f), 1.3f);
        Model("cardboard_boxes", new(-3.3f, .15f, -7.2f), .3f, .9f);

        In("mantrap");
        Model("sign_cctv", new(-.5f, 1.75f, north));
        Model("sign_noentry", new(.975f, 1.5f, -10.4f), -PI / 2);
        foreach (float e in new[] { -1f, 1f })
        {
            Box(new(-.5f + e * .5f, .003f, -9), new(.1f, .006f, 1.1f), paint);
            Box(new(-.5f, .003f, -9 + e * .5f), new(.9f, .006f, .1f), paint);
        }
        Box(new(-.5f, CeilY - .14f, -8.93f), new(.012f, .012f, .012f), Glow(Red, 3));
    }

    private void BuildCorridor()
    {
        var r = Rooms["corridor"];
        In("corridor");
        float cz = (CorrZ0 + CorrZ1) / 2;
        for (float x0 = CorrX0; x0 < CorrX1; x0 += 14)
        {
            float x1 = Min(CorrX1, x0 + 14);
            Floor(x0, x1, CorrZ0 - .1f, CorrZ1 + .1f);
            Box(new((x0 + x1) / 2, CeilY + .1f, cz), new(x1 - x0, .2f, 3.4f), CeilM);
            // a guide line on the floor, and the services on the ceiling
            Box(new((x0 + x1) / 2, .003f, cz + 1.08f), new(x1 - x0, .006f, .08f), Mat(.42f, .35f, .09f, .75f));
            Cyl(new((x0 + x1) / 2, 3.17f, CorrZ1 - .3f), .1f, x1 - x0, Mat(.12f, .24f, .36f, .5f, .3f), CreateRotationZ(PI / 2));
            Cyl(new((x0 + x1) / 2, 3.17f, CorrZ1 - .52f), .1f, x1 - x0, Mat(.4f, .1f, .08f, .5f, .3f), CreateRotationZ(PI / 2));
        }
        for (float x = CorrX0 + 2.6f; x < CorrX1; x += 5.4f) Lamp(x, cz, 3.6f, 6, false);
        // things with a place along the north wall
        float zn = CorrZ0 + .3f;
        Model("lockers", new(-28.6f, 0, zn + .1f), 0);
        Solid(new(-28.6f, 1, zn + .1f), new(1.8f, 2, .6f));
        Model("bench", new(-22.4f, 0, zn), 0);
        Solid(new(-22.4f, .3f, zn), new(1.7f, .6f, .45f));
        Model("vending_machine", new(-18.4f, 0, zn + .2f), 0);
        Solid(new(-18.4f, .95f, zn + .2f), new(1, 1.9f, .8f));
        Model("water_cooler", new(-16.9f, 0, zn), 0);
        Model("notice_board", new(-14, 1, CorrZ0 + .03f), 0);
        Model("mop_bucket", new(-11.4f, 0, zn), .4f);
        Model("hose_reel", new(2.4f, 1, CorrZ0 + .05f), 0);
        foreach (float x in new[] { -3.2f, 9.3f, 17.8f }) Extinguisher(new(x, .75f, CorrZ0 + .02f), Vector3.UnitZ);
        Model("electrical_cabinet", new(28.4f, 0, zn), 0);
        Solid(new(28.4f, 1, zn), new(1, 2, .46f));
        Model("wooden_crate", new(34, 0, zn + .2f), .2f, .8f);
        Model("stacked_chairs", new(37.2f, 0, zn + .1f), .3f);
        Model("platform_trolley", new(40.6f, 0, zn + .2f), PI / 2);
        Model("cardboard_boxes", new(44.2f, 0, zn), .1f);
        Model("wheelie_bin", new(47.6f, 0, zn + .2f), PI);
        Solid(new(41, .5f, zn + .2f), new(16, 1, .8f));
        Model("sign_voltage", new(23.25f, 1.5f, CorrZ0 + .012f));
        Model("sign_laser", new(14.75f, 1.5f, CorrZ0 + .012f));
        Model("sign_noentry", new(15.1f, 1.5f, CorrZ0 + .012f));
        Model("sign_cctv", new(.75f, 1.5f, CorrZ0 + .012f));
        Model("sign_ear", new(31.25f + ChDx, 1.5f, CorrZ1 - .012f), PI);
        // the plan of the floor on the wall, as fire regulations ask
        foreach (float x in new[] { 0f, 39.76f })
        {
            Box(new(x, 1.5f, CorrZ1 - .02f), new(1.2f, .8f, .02f), Mat(.7f, .7f, .66f, .8f));
            Text("YOU ARE HERE", new(x, 1.84f, CorrZ1 - .035f), PI, .0013f, Lin3(.6f, .05f, .03f));
        }
    }

    // ---------------------------------------------------------------- data halls

    /// <summary>A row of rack bodies with lit fronts facing south, used outside the halls.</summary>
    private void RackRow(float x0, float z, int count)
    {
        var body = new M(Lin(.06f, .062f, .07f), .55f, .3f, default, Tex.RackBody);
        for (int i = 0; i < count; i++)
        {
            Box(new(x0 + i * RackW, RackH / 2, z), new(RackW - .012f, RackH, RackD), body);
            Plate(new(x0 + i * RackW, RackH / 2, z + RackD / 2 + .004f), new(RackW, RackH), Front(i % 4, false));
        }
    }

    private static M Front(int variant, bool hallB) =>
        new(Vector4.One, .45f, .2f, Vector3.One * (hallB ? 1.1f : 1.4f), variant switch { 0 => Tex.Front0, 1 => Tex.Front1, 2 => Tex.Front2, _ => Tex.Front3 });

    private void BuildHall(bool isB)
    {
        string id = isB ? "hall_b" : "hall_a";
        var r = Rooms[id];
        In(id);
        float ox = isB ? HallBX : 0, xw = ox - HallWest, xe = ox + HallHalfW;
        // the floor, the roof a long way up that nothing lights
        Floor(xw, xe, -EndPad, HallZ1, true);
        Box(new((xw + xe) / 2, HallCeil + .1f, (HallZ1 - EndPad) / 2), new(xe - xw + .4f, .2f, HallZ1 + EndPad + .4f), Void);
        // high-bay fittings on standby: pinpricks that show how far the roof goes
        var dot = isB ? Glow(.2f, .17f, .12f, .35f) : Glow(.14f, .17f, .22f, .35f);
        for (int a = 0; a <= Aisles; a++)
            for (float z = 3; z < AisleLen; z += 12.4f)
                Box(new(ox + (a - Mid - .5f) * AislePitch, HallCeil - .06f, z), new(.5f, .02f, .12f), dot);
        // the emergency exit at the far end, and the green sign over it
        Box(new(ox, 1.05f, HallZ1 - .02f), new(1, 2.1f, .06f), Mat(.09f, .095f, .105f, .5f, .6f));
        Box(new(ox, 2.45f, HallZ1 - .03f), new(.48f, .15f, .04f), Glow(Green, 3));
        Omni(new(ox, 2.4f, HallZ1 - .4f), Lin3(.1f, 1, .3f), .5f, 5, "exit_light");
        // where the rows end against the corridor wall, a painted line
        Box(new((xw + xe) / 2, .003f, -.32f), new(xe - xw, .006f, .1f), Mat(.42f, .35f, .09f, .75f));
        for (int a = 0; a < Aisles; a++) BuildAisle(isB, a);
        if (isB)
        {
            BuildCage();
            Model("epo_button", new(ox, 1.18f, -EndPad + .07f));
            Use("epo_b", new(ox, 1.3f, -EndPad + .15f), new(.5f, .6f, .3f));
            float hx = ox - AislePitch;
            FloorHatch("hatch_b", new(hx, 0, AisleLen + 1.3f), -.7f);
            Use("hatch_b", new(hx, .15f, AisleLen + 1.3f), new(.7f, .3f, .7f));
            Spots["hall_b_hatch"] = (new(hx, 0, AisleLen + .4f), 0);
            RackUse("rack_b07", ox, -1, 6);
            // the rack the ticket is about shows an amber fault light, like any other fault
            Group("b07_led", () => Box(new(ox - FrontX + .02f, 1.25f, 6.5f * RackW), new(.02f, .05f, .05f), Glow(Amber, 5)));
            Omni(new(ox - FrontX + .3f, 1.25f, 6.5f * RackW), Amber, .6f, 2.4f, "b07_led");
        }
        else
        {
            Model("fire_panel", new(2, 1.2f, HallZ1 - .07f), PI);
            Use("fire_panel_a", new(2, 1.4f, HallZ1 - .2f), new(.7f, .8f, .3f));
            Omni(new(2, 1.5f, HallZ1 - .5f), Red, .7f, 4.5f, "fp_light");
            Model("epo_button", new(0, 1.18f, -EndPad + .07f));
            Use("abort_a", new(0, 1.3f, -EndPad + .15f), new(.5f, .6f, .3f));
            RackUse("rack_a147", 0, -1, 7);
            Group("fault_led", () => Box(new(-FrontX + .02f, 1.25f, 7.5f * RackW), new(.02f, .05f, .05f), Glow(Amber, 5)));
            Omni(new(-FrontX + .3f, 1.25f, 7.5f * RackW), Amber, .5f, 2.2f, "fault_led");
        }
    }

    private void RackUse(string id, float cx, float side, int i) =>
        Use(id, new(cx + side * (FrontX - .05f), 1.1f, (i + .5f) * RackW), new(.24f, 1.7f, RackW));

    /// <summary>One cold aisle: two facing rows of racks, the fibre overhead, and its strip lights.</summary>
    private void BuildAisle(bool isB, int a)
    {
        float ox = isB ? HallBX : 0, cx = ox + (a - Mid) * AislePitch;
        int count = isB && a == Aisles - 1 ? Racks - 12 : Racks;   // Cage 7 stands at the end of the last aisle
        float length = count * RackW;
        bool story = Math.Abs(a - Mid) <= 1;
        var jig = new Random((isB ? 5000 : 3000) + a * 31);
        var body = new M(Lin(.06f, .062f, .07f), .55f, .3f, default, Tex.RackBody);
        var cable = isB ? Mat(.05f, .5f, .45f, .5f) : Mat(.85f, .58f, .04f, .5f);
        var race = isB ? Mat(.03f, .3f, .27f, .6f) : Mat(.5f, .35f, .03f, .6f);
        var tray = Mat(.1f, .1f, .11f, .5f, .5f);
        var colour = isB ? Lin3(1, .75f, .4f) : Lin3(.8f, .88f, 1);
        foreach (float side in new[] { -1f, 1f })
        {
            for (int i = 0; i < count; i++)
            {
                if (i is >= Gap0 and <= Gap1) continue;
                float z = (i + .5f) * RackW;
                // nobody ever lines a row up exactly: racks sit a little back, a little askew
                float back = 0, skew = 0;
                if (!(story && i < 13))
                {
                    back = jig.NextSingle() * .025f;
                    skew = (jig.NextSingle() * 2 - 1) * .014f;
                }
                var turn = CreateRotationY(skew);
                Box(new(cx + side * (RowX + back), RackH / 2, z), new(RackD, RackH, RackW - .012f), body, turn);
                jig.Next(4);   // the painted front this once chose; kept so the jig stays the same
                var at = new Vector3(cx + side * (FrontX - .008f + back), RackH / 2, z);
                RackFront(at, -side * PI / 2 + skew, a * 97 + (isB ? 500 : 0), isB, false);
                if (story && i % 4 == 2 || !story && i % 10 == 2 || story && !isB && i == 7)
                {
                    char letter = RowLetter(a, side);
                    string text = isB ? $"ZONE B · ROW {letter} · {i + 1:00}" : $"ZONE A · ROW {letter} · {140 + i}";
                    float yaw = -side * PI / 2 + skew;
                    var face = new Vector3(cx + side * (FrontX - .02f + back), 1.98f, z);
                    Box(face + new Vector3(side * .003f, 0, 0), new(.006f, .05f, .5f), Mat(.75f, .76f, .74f, .6f));
                    Text(text, face - new Vector3(side * .004f, 0, 0), yaw, .00062f, Lin3(.05f, .05f, .06f) * 3);
                }
                if (i % 4 == 1) Box(new(cx + side * 1.25f, 2.26f, z), new(.07f, .24f, .1f), race);
            }
            float s0 = 0, s1 = length;
            foreach (var (lo, hi) in new[] { (0f, GapZ0), (GapZ1, length) })
            {
                Box(new(cx + side * 1.27f, 2.42f, (lo + hi) / 2), new(.16f, .11f, hi - lo), race);
                Box(new(cx + side * 2.05f, 2.72f, (lo + hi) / 2), new(1.4f, 1.14f, hi - lo), Dark);
                Solid(new(cx + side * RowX, RackH / 2, (lo + hi) / 2), new(RackD, RackH, hi - lo));
            }
            _ = s0 + s1;
            // the ends of the rows: a panel and an extinguisher
            foreach (var (ez, outward) in new[] { (-.03f, -1f), (length + .03f, 1f), (GapZ0 + .03f, 1f), (GapZ1 - .03f, -1f) })
            {
                float rx = cx + side * RowX;
                Box(new(rx, RackH / 2, ez), new(RackD - .03f, RackH - .02f, .04f), Mat(.1f, .1f, .11f, .5f, .4f));
                Box(new(rx - .18f, 1.67f, ez + outward * .03f), new(.03f, .03f, .01f), Glow(jig.NextSingle() < .85f ? Green : Amber, 2));
                if (outward < 0 && ez < 0) Model("power_panel", new(rx - .18f, .99f, ez + outward * .065f), PI);
            }
        }
        // cable tray down the middle, two runs of fibre on top of it
        Box(new(cx, 2.86f, length / 2), new(.6f, .04f, length), tray);
        Box(new(cx, 2.93f, length / 2), new(.3f, .1f, length), cable);
        // services overhead: chilled water along the aisle
        Cyl(new(cx - .74f, 3.6f, length / 2), .11f, length, Mat(.12f, .24f, .36f, .5f, .3f), CreateRotationX(PI / 2));
        Cyl(new(cx + .74f, 3.6f, length / 2), .11f, length, Mat(.4f, .1f, .08f, .5f, .3f), CreateRotationX(PI / 2));

        // the cross corridor lights and the row letters hung over the mouth of the aisle
        foreach (float z in new[] { -EndPad / 2, AisleLen + EndPad / 2, AisleLen + 4.2f })
        {
            if (isB && a == Aisles - 1 && z > 0) continue;   // Cage 7 stands here
            bool far = z > AisleLen + 2;
            Omni(new(cx, 2.9f, z), isB ? Teal : Cool, (isB ? 1 : 1.6f) * (far ? 1.5f : 1), far ? 7.5f : 6, $"cross:{(isB ? "b" : "a")}");
            if (far) continue;
            bool northEnd = z < 0;
            float sz = northEnd ? -.1f : length + .1f, outward = northEnd ? -1 : 1;
            string words = northEnd ? $"{RowLetter(a, 1)}        {RowLetter(a, -1)}" : $"{RowLetter(a, -1)}        {RowLetter(a, 1)}";
            Box(new(cx, 2.5f, sz), new(2.2f, .42f, .03f), Void);
            Text(words, new(cx, 2.5f, sz + outward * .03f), northEnd ? PI : 0, .0058f, colour);
            foreach (float side in new[] { -1f, 1f })
            {
                float bx = cx + side * RowX, bz = sz + outward * .42f;
                Box(new(bx, 2.42f, bz), new(.03f, .5f, .6f), Void);
                foreach (float face in new[] { -1f, 1f })
                    Text(RowLetter(a, side).ToString(), new(bx + face * .03f, 2.42f, bz), face * PI / 2, .0075f, colour);
            }
        }

        // strip lights: the renderer lights the few nearest the eye
        int strips = (int)MathF.Floor(length / StripGap) + 1;
        float z0 = (length - (strips - 1) * StripGap) / 2;
        var house = Mat(.42f, .43f, .45f, .4f, .5f);
        for (int i = 0; i < strips; i++)
        {
            float z = z0 + i * StripGap;
            Box(new(cx, 3.275f, z), new(1.72f, .04f, .32f), house);
            foreach (float e in new[] { -1f, 1f }) Box(new(cx + e * .5f, 3.6f, z), new(.04f, .12f, .2f), Dark);
            bool dead = jig.NextSingle() < .09f && !(story && z < 12);
            Strips.Add(new(isB, a, i, cx, z, (isB ? 1.3f : 3.4f) * (.7f + .3f * jig.NextSingle()), dead));
        }
    }

    private void BuildCage()
    {
        float ox = HallBX, x0 = ox + 3.2f, x1 = ox + HallHalfW, z0 = CageZ0, z1 = HallZ1, gx = ox + AislePitch;
        var wire = new M(Lin(.3f, .31f, .33f), .5f, .6f, default, Tex.Wire);
        var post = Mat(.09f, .09f, .1f, .5f, .6f);
        float wl = gx - .55f - x0, wr = x1 - (gx + .55f);
        Box(new(x0 + wl / 2, CeilY / 2, z0), new(wl, CeilY, .03f), wire);
        Box(new(x1 - wr / 2, CeilY / 2, z0), new(wr, CeilY, .03f), wire);
        Box(new(gx, (2.1f + CeilY) / 2, z0), new(1.1f, CeilY - 2.1f, .03f), wire);
        Solid(new(x0 + wl / 2, CeilY / 2, z0), new(wl, CeilY, .1f));
        Solid(new(x1 - wr / 2, CeilY / 2, z0), new(wr, CeilY, .1f));
        Group("cage_gate", () => Box(new(gx, 1.05f, z0), new(1.1f, 2.1f, .03f), wire));
        PropSolids["cage_gate"] = new(new(gx, 1.05f, z0), new(.55f, 1.05f, .05f));
        Use("cage_gate", new(gx, 1.1f, z0 + .25f), new(1.1f, 1.8f, .3f));
        Box(new(x0, CeilY / 2, (z0 + z1) / 2), new(.03f, CeilY, z1 - z0), wire);
        Solid(new(x0, CeilY / 2, (z0 + z1) / 2), new(.1f, CeilY, z1 - z0));
        foreach (var p in new Vector3[] { new(x0, 0, z0), new(gx - .58f, 0, z0), new(gx + .58f, 0, z0), new(x0, 0, (z0 + z1) / 2) })
            Box(p + new Vector3(0, CeilY / 2, 0), new(.07f, CeilY, .07f), post);
        Text("7", new(gx - 1.4f, 2.3f, z0 - .03f), PI, .003f, Lin3(.3f, .32f, .34f));
        // eight racks along the east wall, every light on them teal
        for (int i = 0; i < 8; i++)
            RackFront(new(x1 - RackD - .004f, RackH / 2, z0 + 1.8f + i * RackW), -PI / 2, 777, true, true);
        Block(new(x1 - RackD / 2, RackH / 2, z0 + 1.8f + 3.5f * RackW), new(RackD, RackH, 8 * RackW), Mat(.06f, .06f, .065f, .55f, .3f));
        // the console, and the chair in front of it
        float cz = ConsoleZ;
        Block(new(x0 + 1.9f, .45f, cz), new(.7f, .9f, 1.3f), Mat(.1f, .105f, .115f, .5f, .5f));
        Group("console_screen", () => Box(new(x0 + 2.1f, 1.2f, cz), new(.05f, .42f, .62f), Glow(Teal * .5f, 1.6f)));
        Model("office_chair", new(x0 + 2.9f, 0, cz), -PI / 2 + .3f);
        Use("console7", new(x0 + 2.2f, 1, cz), new(.6f, 1.2f, 1.3f));
        Box(new(x0 + 2.12f, .915f, cz), new(.16f, .025f, .44f), Mat(.04f, .04f, .045f, .7f));
        Cyl(new(x0 + 1.85f, .945f, cz + .47f), .042f, .09f, Mat(.6f, .6f, .57f, .4f));
        Model("flight_case", new(x1 - 2, 0, z1 - .55f));
        Model("flight_case", new(x1 - 2.05f, .6f, z1 - .58f), .12f, .8f);
        Model("flight_case", new(x1 - 3.3f, 0, z1 - .5f), -.2f, .85f);
        Solid(new(x1 - 2.4f, .5f, z1 - .55f), new(2.6f, 1, .8f));
        Box(new(x1 - RackD / 2, 2.82f, z0 + 1.8f + 3.5f * RackW), new(.5f, .05f, 8 * RackW + .6f), Mat(.34f, .35f, .37f, .4f, .7f));
        Omni(new(x0 + 3, 2.6f, cz + .3f), Teal, 2.6f, 7.5f, "cage_light");
        FloorHatch("hatch_cage", new(x0 + 1.2f, 0, z1 - 1.3f), 2.2f);
        Use("hatch_cage", new(x0 + 1.2f, .15f, z1 - 1.3f), new(.7f, .3f, .7f));
        Spots["cage"] = (new(x0 + 1.2f, 0, z1 - 2.2f), 0);
    }

    /// <summary>A way down through the raised floor: one tile taped off, in a steel frame.</summary>
    private void FloorHatch(string id, Vector3 at, float aside)
    {
        var steel = Mat(.3f, .31f, .33f, .4f, .7f);
        foreach (float e in new[] { -1f, 1f })
        {
            Box(at + new Vector3(e * .315f, .008f, 0), new(.03f, .016f, .66f), steel);
            Box(at + new Vector3(0, .008f, e * .315f), new(.6f, .016f, .03f), steel);
        }
        var tape = Mat(.75f, .56f, .05f, .6f);
        Group(id + ":shut", () => Box(at + new Vector3(0, .014f, 0), new(.6f, .028f, .6f), Mat(.32f, .33f, .34f, .5f)));
        Group(id + ":open", () =>
        {
            var dir = new Vector3(Cos(aside), 0, Sin(aside));
            Box(at + dir * .68f + new Vector3(0, .044f, 0), new(.6f, .028f, .6f), Mat(.32f, .33f, .34f, .5f), CreateFromYawPitchRoll(aside * .4f + .3f, .05f, .07f));
            Box(at + new Vector3(0, .004f, 0), new(.6f, .006f, .6f), Void);
            Box(at + dir * .68f + new Vector3(0, .1f, 0), new(.25f, .024f, .03f), Mat(.55f, .07f, .04f, .45f, .2f));
        });
        foreach (float e in new[] { -1f, 1f })
            Box(at + new Vector3(e * .33f, .02f, e * .33f), new(.12f, .004f, .04f), tape);
    }

    // ---------------------------------------------------------------- plant

    private void BuildChillers()
    {
        var r = Rooms["chillers"];
        In("chillers");
        float dx = ChDx;
        Plain(r);
        Lamp(31 + dx, .5f, 3.4f, 8.5f);
        Lamp(31 + dx, 6.5f, 3.4f, 8.5f);
        var pipe = Mat(.12f, .24f, .36f, .5f, .3f);
        for (int i = 0; i < 3; i++)
        {
            float z = .2f + i * 3.5f;
            Model("chiller_unit", new(34.4f + dx, 0, z), -PI / 2);
            Solid(new(34.4f + dx, 1.2f, z), new(2.6f, 2.4f, 2.8f));
            foreach (float px in new[] { -.5f, .5f })
            {
                Cyl(new(34.4f + dx + px * .9f, 2.82f, z), .11f, .86f, pipe);
                Box(new(34.4f + dx + px * .9f, 2.5f, z), new(.3f, .05f, .3f), Mat(.3f, .31f, .33f, .4f, .7f));
            }
            if (i == 1)
            {
                Group("chiller_led:amber", () => Box(new(33.06f + dx, 1.75f, z - .9f), new(.02f, .05f, .05f), Glow(Amber, 3)));
                Group("chiller_led:green", () => Box(new(33.06f + dx, 1.75f, z - .9f), new(.02f, .05f, .05f), Glow(Green, 3)));
            }
            else Box(new(33.06f + dx, 1.75f, z - .9f), new(.02f, .05f, .05f), Glow(Green, 3));
            Text($"CH-{i + 1}", new(33.08f + dx, 2.1f, z), -PI / 2, .002f, Lin3(.75f, .78f, .82f));
        }
        foreach (float x in new[] { 28.25f, 28.7f }) Cyl(new(x + dx, 2.8f, 3.7f), .12f, 12.4f, pipe, CreateRotationX(PI / 2));
        Cyl(new(31.6f + dx, 2.8f, 8.9f), .12f, 6.8f, pipe, CreateRotationZ(PI / 2));
        Use("chiller2", new(33 + dx, 1.5f, 2.8f), new(.4f, .9f, .7f));
        Group("note1", () => Box(new(33.08f + dx, 1.3f, 4.4f), new(.01f, .22f, .16f), new(Lin(.7f, .68f, .6f), .9f, 0, default, Tex.Paper)));
        Use("note1", new(33 + dx, 1.3f, 4.4f), new(.3f, .5f, .4f));
        for (int i = 0; i < 2; i++)
        {
            float pz = 1.2f + i * 3.4f, px = 28.75f + dx;
            Model("pump", new(px, 0, pz + .1f), PI / 2);
            Cyl(new(px, 1.72f, pz - .28f), .085f, 2.2f, pipe);
            Model("gate_valve", new(px, 1.38f, pz - .28f), PI / 2);
            if (i == 1)
            {
                Group("job_plant_wet", () => Box(new(px + .5f, .006f, pz - .2f), new(.7f, .004f, .5f), Mat(.02f, .03f, .035f, .05f, .4f)));
                Use("job_plant", new(px + .3f, 1.38f, pz - .28f), new(.5f, .6f, .6f));
            }
            Solid(new(px, .6f, pz), new(.62f, 1.2f, 1.3f));
        }
        Model("pressure_tank", new(28.75f + dx, 0, 8));
        Solid(new(28.75f + dx, .9f, 8), new(.72f, 1.8f, .72f));
        foreach (float lx in new[] { 29.75f, 32.75f }) Box(new(lx + dx, .003f, 3.7f), new(.2f, .006f, 11.6f), Mat(.42f, .35f, .09f, .75f));
        float px0 = 33.2f + dx, pz0 = -EndPad + .12f;
        Box(new(px0, 1.5f, pz0), new(.9f, 1.2f, .22f), Mat(.3f, .31f, .33f, .5f, .3f));
        Box(new(px0, 1.72f, pz0 + .115f), new(.36f, .22f, .01f), Glow(.12f, .3f, .2f, 1.1f));
        for (int k = 0; k < 4; k++)
            Box(new(px0 - .3f + k * .2f, 1.36f, pz0 + .115f), new(.05f, .05f, .02f), Glow(k == 1 ? Amber : Green, 2.2f));
        Model("sign_ear", new(31.6f + ChDx, 1.45f, -EndPad + .03f));
        Model("sign_voltage", new(34.3f + ChDx, 1.6f, -EndPad + .03f));
        Spots["chillers"] = (new(31.6f + dx, 0, 3.3f), -PI / 2);
    }

    // ---------------------------------------------------------------- plenum

    private void BuildPlenum()
    {
        In("plenum");
        int rows = PlenumMap.Length, cols = PlenumMap[0].Length;
        float w = cols * Cell, d = rows * Cell;
        var mid = new Vector3((cols - 1) * Cell / 2, PlenumY, PlenumZ + (rows - 1) * Cell / 2);
        var concrete = Mat(.1f, .1f, .1f, .95f);
        Block(mid + new Vector3(0, -.1f, 0), new(w, .2f, d), concrete);
        Block(mid + new Vector3(0, PlenumH + .1f, 0), new(w, .2f, d), new(Lin(.16f, .16f, .17f), .8f, 0, default, Tex.Ceiling));
        var wallLook = new M(Lin(.13f, .13f, .135f), .9f, 0, default, Tex.Wall);
        var postLook = Mat(.2f, .2f, .21f, .5f, .7f);
        var open = new List<(int C, int Row)>();
        for (int row = 0; row < rows; row++)
        {
            for (int c = 0; c < cols; c++)
            {
                var p = CellPos(c, row);
                if (CellAt(c, row) == '#')
                {
                    Box(p + new Vector3(0, PlenumH / 2, 0), new(Cell, PlenumH, Cell), wallLook);
                    continue;
                }
                open.Add((c, row));
                foreach (float px in new[] { -.78f, .78f })
                    foreach (float pz in new[] { -.78f, .78f })
                        Box(p + new Vector3(px, PlenumH / 2, pz), new(.05f, PlenumH, .05f), postLook);
                foreach (float e in new[] { -.78f, .78f })
                {
                    Box(p + new Vector3(0, PlenumH - .02f, e), new(Cell, .03f, .025f), postLook);
                    Box(p + new Vector3(e, PlenumH - .02f, 0), new(.025f, .03f, Cell), postLook);
                }
            }
            for (int c = 0; c < cols;)
            {
                if (CellAt(c, row) != '#') { c++; continue; }
                int c0 = c;
                while (c < cols && CellAt(c, row) == '#') c++;
                var p0 = CellPos(c0, row);
                var p1 = CellPos(c - 1, row);
                Solid((p0 + p1) / 2 + new Vector3(0, PlenumH / 2, 0), new((c - c0) * Cell, PlenumH, Cell));
            }
        }
        // cable: years of it, pulled by different people
        var rng = new Random(7741);
        var shades = new[] { Mat(.04f, .04f, .045f, .55f), Mat(.3f, .3f, .31f, .55f), Mat(.75f, .55f, .06f, .55f),
            Mat(.08f, .22f, .6f, .55f), Mat(.6f, .6f, .56f, .55f), Mat(.55f, .1f, .06f, .55f) };
        for (int i = 0; i < 22; i++)
        {
            var from = open[rng.Next(open.Count)];
            var to = open[rng.Next(open.Count)];
            var cells = PlenumPath(from, to);
            if (cells.Count < 4) continue;
            var off = new Vector2((rng.NextSingle() * 2 - 1) * .6f, (rng.NextSingle() * 2 - 1) * .6f);
            var look = shades[rng.Next(shades.Length)];
            float lift = .012f + .004f * (i % 5);
            for (int k = 0; k + 1 < cells.Count; k++)
            {
                var a = CellPos(cells[k].C, cells[k].Row) + new Vector3(off.X, lift, off.Y);
                var b = CellPos(cells[k + 1].C, cells[k + 1].Row) + new Vector3(off.X, lift, off.Y);
                Segment(a, b, rng.NextSingle() * .013f + .011f, look);
            }
        }
        // and one fibre that is not on any schedule: meet-me room to Cage 7, unbroken
        var fibre = PlenumPath(Mark('M'), Mark('C'));
        for (int k = 0; k + 1 < fibre.Count; k++)
        {
            var a = CellPos(fibre[k].C, fibre[k].Row) + new Vector3(-.12f, .05f, .1f);
            var b = CellPos(fibre[k + 1].C, fibre[k + 1].Row) + new Vector3(-.12f, .05f, .1f);
            Fibre.Add((a, b));
            Group("fibre:dark", () => Segment(a, b, .014f, Mat(.5f, .34f, .03f, .6f)));
            Group("fibre:lit", () => Segment(a, b, .014f, Glow(1, .25f, .05f, 3)));
        }
        // hatches: a square of light from the room above, and a ladder up to it
        var ladder = Mat(.3f, .3f, .32f, .5f, .6f);
        foreach (var (key, id, colour) in new[] { ('H', "hatch_h_up", Warm), ('M', "hatch_m", Cool), ('C', "hatch_c", Teal) })
        {
            var mc = Mark(key);
            var p = CellPos(mc.C, mc.Row);
            Box(p + new Vector3(0, PlenumH - .01f, 0), new(.6f, .02f, .6f), Glow(colour * .5f, 1.5f));
            Omni(p + new Vector3(0, PlenumH - .25f, 0), colour, .9f, 3.5f);
            foreach (float e in new[] { -1f, 1f })
                Box(p + new Vector3(.36f, PlenumH / 2, e * .19f), new(.035f, PlenumH, .035f), ladder);
            for (int k = 0; k < 4; k++) Box(p + new Vector3(.36f, .2f + k * .28f, 0), new(.024f, .024f, .38f), ladder);
            Use(id, p + new Vector3(.36f, .6f, 0), new(.36f, 1.2f, .7f));
            Spots["plenum_" + char.ToLower(key)] = (p + new Vector3(-.2f, 0, 0), -PI / 2);
        }
        // the damper across the route to Cage 7
        var dc = Mark('D');
        var dp = CellPos(dc.C, dc.Row) + new Vector3(0, PlenumH / 2, 0);
        Group("damper", () => Box(dp, new(.12f, PlenumH, Cell), Mat(.16f, .16f, .17f, .4f, .8f)));
        PropSolids["damper"] = new(dp, new(.06f, PlenumH / 2, Cell / 2));
        Group("damper", () => Box(dp + new Vector3(-.09f, 0, .5f), new(.06f, .22f, .1f), Glow(Amber, 2.5f)));
        Omni(dp + new Vector3(-.5f, 0, .3f), Amber, .7f, 3, "damper");
        Use("damper_pull", dp + new Vector3(-.15f, -.05f, 0), new(.4f, 1, Cell - .2f));
        // where the last technician stopped
        var nc = Mark('N');
        var np = CellPos(nc.C, nc.Row);
        Group("note3", () => Box(np + new Vector3(.3f, .02f, .1f), new(.09f, .01f, .06f), Mat(.75f, .75f, .72f, .5f)));
        Box(np + new Vector3(.1f, .03f, -.2f), new(.16f, .05f, .05f), Mat(.12f, .12f, .13f, .4f, .5f));
        Use("note3", np + new Vector3(.2f, .2f, 0), new(.9f, .5f, .9f));
    }

    private void Segment(Vector3 a, Vector3 b, float radius, M look)
    {
        var d = b - a;
        float length = d.Length();
        if (length < 1e-4f) return;
        float yaw = Atan2(d.X, d.Z);
        Box((a + b) / 2, new(radius * 2, radius * 2, length + radius * 2), look, CreateRotationY(yaw));
    }

    // ---------------------------------------------------------------- cameras

    private void BuildCameras()
    {
        Cameras.AddRange([
            (new(-8.7f, 3, -11.7f), new(-4.5f, .6f, -8)),
            (new(-8.7f, 3, -4.3f), new(8, .4f, -4.3f)),
            (new(0, 3.1f, -2.3f), new(0, .4f, 11)),
            (new(HallBX, 3.1f, -2.3f), new(HallBX, .4f, 11)),
            (new(18.5f, 3, -11.7f), new(23, .6f, -8.5f)),
            (new(17.7f, 3, -6.3f), new(12.5f, .6f, -10.5f)),
        ]);
        foreach (var (eye, look) in Cameras)
        {
            var to = look - eye;
            Model("security_camera", eye + new Vector3(0, .1f, 0), Atan2(to.X, to.Z));
            Box(eye + new Vector3(0, .14f, 0) + Vector3.Normalize(new(to.X, 0, to.Z)) * -.1f, new(.014f, .014f, .01f), Glow(Red, 3));
        }
    }
}
