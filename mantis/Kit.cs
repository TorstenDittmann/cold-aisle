using System.Numerics;
using Mantis.Core;
using static System.MathF;

namespace MantisProject;

/// <summary>
/// The building's measurements, the same numbers as scripts/build.gd. Godot and Mantis share
/// a right-handed, Y-up frame in metres, so every coordinate carries over unchanged.
/// </summary>
public static class Kit
{
    public const float RackW = .62f, RackH = 2.12f, RackD = 1.12f;
    public const float AislePitch = 5.44f, RowX = 1.66f, FrontX = 1.1f, CeilY = 3.28f, StripGap = 3.1f;
    public const float EndPad = 2.6f, HallHalfW = 9f;
    public const int Aisles = 7, Mid = 5, Racks = 80, Bay = 20, Gap0 = 38, Gap1 = 42;
    public const float HallWest = Mid * AislePitch + 3.56f, HallCeil = 9f;
    public const float AisleLen = Racks * RackW, SouthPad = 6f, HallZ1 = AisleLen + SouthPad;
    public const float GapZ0 = Gap0 * RackW, GapZ1 = (Gap1 + 1) * RackW;
    public const float HallBX = HallHalfW + HallWest, ChDx = HallBX - 18.4f;
    public const float CageZ0 = AisleLen - 6.64f, ConsoleZ = CageZ0 + 4f;
    public const float DoorW = 1.1f, DoorH = 2.1f;
    public const float RoomZ0 = -12f, RoomZ1 = -6f, CorrZ0 = -5.8f, CorrZ1 = -2.8f;
    public const float CorrX0 = -HallWest, CorrX1 = 32f + ChDx;
    public const float PlenumY = -30f, PlenumZ = 60f, PlenumH = 1.2f, Cell = 1.8f;

    /// <summary>'#' wall, '.' crawl space, H/M/C hatches (Zone B, meet-me room, Cage 7), D damper, N the last note.</summary>
    public static readonly string[] PlenumMap =
    [
        "#################",
        "#H..#.....#....N#",
        "#.#.#.###.#.#####",
        "#.#...#...#.....#",
        "#.#####.#####.#.#",
        "#.......#...D.#.#",
        "#.#####.#.###.#.#",
        "#.#...#.#.#...#.#",
        "#.#.#.#...#.###.#",
        "#...#.M####....C#",
        "#################",
    ];

    public static float AisleX(bool hallB, int a) => (hallB ? HallBX : 0) + (a - Mid) * AislePitch;
    public static Vector3 CellPos(int c, int row) => new(c * Cell, PlenumY, PlenumZ + row * Cell);
    public static char CellAt(int c, int row) =>
        row < 0 || row >= PlenumMap.Length || c < 0 || c >= PlenumMap[row].Length ? '#' : PlenumMap[row][c];

    public static (int C, int Row) Mark(char ch)
    {
        for (int row = 0; row < PlenumMap.Length; row++)
            for (int c = 0; c < PlenumMap[row].Length; c++)
                if (PlenumMap[row][c] == ch) return (c, row);
        throw new ArgumentException($"No mark {ch} on the plenum map.");
    }

    public static List<(int C, int Row)> PlenumPath((int C, int Row) from, (int C, int Row) to)
    {
        var prev = new Dictionary<(int, int), (int, int)> { [from] = from };
        var queue = new Queue<(int C, int Row)>();
        queue.Enqueue(from);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (cur == to) break;
            foreach (var (dc, dr) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var nb = (cur.C + dc, cur.Row + dr);
                if (CellAt(nb.Item1, nb.Item2) != '#' && prev.TryAdd(nb, cur)) queue.Enqueue(nb);
            }
        }
        var path = new List<(int C, int Row)> { to };
        while (path[0] != from) path.Insert(0, prev[path[0]]);
        return path;
    }

    /// <summary>The letter of the row on the west (-1) or east (+1) side of aisle a. O is skipped.</summary>
    public static char RowLetter(int a, float side) => "ABCDEFGHIJKLMN"[a * 2 + (side < 0 ? 0 : 1)];

    public static bool InCage(Vector3 p) =>
        p.Y > -5 && p.X > HallBX + 3.2f && p.X < HallBX + HallHalfW && p.Z > CageZ0;

    public static string Clock(float minutes)
    {
        int m = (int)Floor(minutes) % 1440;
        return $"{m / 60:00}:{m % 60:00}";
    }

    // Godot colours are sRGB; Mantis materials take linear light.
    public static float Lin(float c) => c <= .04045f ? c / 12.92f : Pow((c + .055f) / 1.055f, 2.4f);
    public static Vector4 Lin(float r, float g, float b, float a = 1) => new(Lin(r), Lin(g), Lin(b), a);
    public static Vector3 Lin3(float r, float g, float b) => new(Lin(r), Lin(g), Lin(b));

    public static readonly Vector3 Cool = Lin3(.82f, .92f, 1f), Warm = Lin3(1f, .8f, .58f);
    public static readonly Vector3 Teal = Lin3(.1f, .9f, .78f), Amber = Lin3(1f, .7f, .28f);
    public static readonly Vector3 Green = Lin3(.1f, 1f, .35f), Red = Lin3(1f, .12f, .08f);
}

public sealed class Room(string id, string title, float x0, float x1, float z0, float z1, string bed)
{
    public string Id { get; } = id;
    public string Title { get; } = title;
    public float X0 { get; } = x0;
    public float X1 { get; } = x1;
    public float Z0 { get; } = z0;
    public float Z1 { get; } = z1;
    public string Bed { get; } = bed;
    public List<int> Lamps { get; } = [];
    public Vector3 Centre => new((X0 + X1) / 2, 0, (Z0 + Z1) / 2);
    public bool Contains(Vector3 p, float grow = 0) =>
        p.X >= X0 - grow && p.X <= X1 + grow && p.Z >= Z0 - grow && p.Z <= Z1 + grow;
}

/// <summary>A source of light the renderer may pick as one of its four local lights.</summary>
public sealed record LightSource(string Room, Vector3 Position, Vector3 Colour, float Energy, float Range, string? Prop = null);

public sealed record Usable(string Id, Vector3 Centre, Vector3 Size)
{
    public PhysicsBox Box => new(Centre, Size / 2);
}

public sealed record DoorPlan(string Id, string Title, Vector3 Position, bool AlongX, string RoomA, string RoomB)
{
    /// <summary>The direction the leaf slides, and the door's normal.</summary>
    public Vector3 Slide => AlongX ? Vector3.UnitX : Vector3.UnitZ;
    public Vector3 Normal => AlongX ? Vector3.UnitZ : Vector3.UnitX;
}
