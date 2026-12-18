using Mantis.Game;
using Mantis.Rendering;
using static System.MathF;

namespace MantisProject;

/// <summary>
/// The surfaces, painted in code: raised-floor tiles, wall panels, ceiling grid, rack fronts
/// with their status lights, cage mesh, paper. Each is a small sRGB image that tiles.
/// </summary>
public static class Textures
{
    public sealed record Look(TextureMap Base, TextureMap? Glow = null, AlphaMode Alpha = AlphaMode.Opaque, bool TwoSided = false);

    private static readonly Dictionary<string, Look> Cache = [];
    private static readonly Lock Gate = new();

    public static Look For(Tex tex, string? image = null)
    {
        string key = tex == Tex.Sign ? "sign:" + image : tex.ToString();
        lock (Gate)
        {
            if (!Cache.TryGetValue(key, out var look)) Cache[key] = look = Make(tex, image);
            return look;
        }
    }

    private static TextureMap Map(Atlas a, bool repeat = true, bool sharp = false) =>
        new(a, 0, repeat ? 10497 : 33071, repeat ? 10497 : 33071, 9987, sharp ? 9728 : 9729);

    private static Look Make(Tex tex, string? image) => tex switch
    {
        Tex.Floor => new(Map(Tiles(64, false))),
        Tex.HallFloor => new(Map(Tiles(64, true))),
        Tex.Wall => new(Map(Panel(64, 205))),
        Tex.HallWall => new(Map(Panel(64, 190))),
        Tex.Ceiling => new(Map(Grid(64))),
        Tex.RackBody => new(Map(Brushed(32, 128))),
        Tex.Front0 or Tex.Front1 or Tex.Front2 or Tex.Front3 or Tex.FrontCage => Front(tex),
        Tex.Door => new(Map(Brushed(64, 128))),
        Tex.Wire => new(Map(Wire(32)), null, AlphaMode.Mask, true),
        Tex.Paper => new(Map(Paper(64, 96), false)),
        Tex.Sign => new(Map(Sign(image!), false)),
        _ => new(Map(Atlas.White))
    };

    private static Atlas Paint(int w, int h, Func<int, int, (float R, float G, float B, float A)> f)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (r, g, b, a) = f(x, y);
                int i = (y * w + x) * 4;
                px[i] = (byte)Math.Clamp(r * 255, 0, 255);
                px[i + 1] = (byte)Math.Clamp(g * 255, 0, 255);
                px[i + 2] = (byte)Math.Clamp(b * 255, 0, 255);
                px[i + 3] = (byte)Math.Clamp(a * 255, 0, 255);
            }
        return new(w, h, px);
    }

    private static float Noise(int x, int y, int seed = 0)
    {
        uint h = (uint)(x * 374761393 + y * 668265263 + seed * 2147483647);
        h = (h ^ (h >> 13)) * 1274126177;
        return ((h ^ (h >> 16)) & 0xffff) / 65535f;
    }

    private static (float, float, float, float) Grey(float v) => (v, v, v, 1);

    /// <summary>One 600 mm raised-floor tile: a bevelled edge, and in the halls a field of holes.</summary>
    private static Atlas Tiles(int n, bool perforated) => Paint(n, n, (x, y) =>
    {
        float v = .82f + .06f * Noise(x, y, 3);
        int e = Math.Min(Math.Min(x, y), Math.Min(n - 1 - x, n - 1 - y));
        if (e == 0) v = .35f;
        else if (e == 1) v *= .8f;
        else if (e == 2) v *= 1.08f;
        if (perforated && e > 5)
        {
            int gx = (x - 6) % 6, gy = (y - 6) % 6;
            if (gx is >= 0 and < 2 && gy is >= 0 and < 2 && x < n - 7 && y < n - 7) v = .25f;
        }
        return Grey(v);
    });

    private static Atlas Panel(int n, int baseLevel) => Paint(n, n, (x, y) =>
    {
        float v = baseLevel / 255f + .05f * (Noise(x / 2, y / 2, 7) - .5f);
        if (x == 0 || y == 0) v *= .55f;
        if (x == 1 || y == 1) v *= 1.06f;
        return Grey(v);
    });

    private static Atlas Grid(int n) => Paint(n, n, (x, y) =>
    {
        float v = .78f + .08f * (Noise(x, y, 11) - .5f);
        if (x < 2 || y < 2) v = .42f;
        return Grey(v);
    });

    private static Atlas Brushed(int w, int h) => Paint(w, h, (x, y) =>
        Grey(.7f + .2f * Noise(x, y / 8, 5) + .06f * Noise(x, y, 6)));

    private static Atlas Wire(int n) => Paint(n, n, (x, y) =>
    {
        // diamond mesh: two families of diagonal wires
        int a = (x + y) % 16, b = (x - y + 64) % 16;
        bool wire = a < 2 || b < 2;
        return (.75f, .76f, .78f, wire ? 1 : 0);
    });

    private static Atlas Paper(int w, int h) => Paint(w, h, (x, y) =>
    {
        float v = .93f + .05f * Noise(x, y, 9);
        // lines of type
        int row = (y - 10) / 5;
        if (y >= 10 && y < h - 8 && (y - 10) % 5 < 2 && x > 6 && x < w - 6 - (int)(Noise(row, 1, 4) * 26))
            v = .35f + .2f * Noise(x / 3, row, 2);
        return (v, v * .98f, v * .92f, 1);
    });

    private static Atlas Sign(string id)
    {
        using var s = typeof(Textures).Assembly.GetManifestResourceStream($"Assets/models/{id}.png");
        return s == null ? Atlas.White : Assets.ReadPng(s);
    }

    /// <summary>
    /// A rack front: a perforated door over a stack of machines. Each machine carries a few status
    /// lights, painted into the glow map; the door itself stays dark.
    /// </summary>
    private static Look Front(Tex tex)
    {
        const int W = 48, H = 168;
        int seed = (int)tex * 7919;
        var rng = new Random(seed);
        var unit = new int[H];          // machine index per row, -1 for a blanking panel
        var leds = new List<(int X, int Y, float R, float G, float B)>();
        var blink = new List<(int X, int Y)>();
        var rows = new List<int>();
        int y0 = 6, m = 0;
        while (y0 < H - 6)
        {
            int units = rng.Next(4) switch { 0 => 4, 1 => 8, _ => 4 * (1 + rng.Next(3)) };
            int top = y0, bottom = Math.Min(H - 6, y0 + units);
            bool blank = rng.NextSingle() < .18f;
            for (int y = top; y < bottom; y++) unit[y] = blank ? -1 : m;
            if (!blank)
            {
                int count = 1 + rng.Next(3);
                for (int k = 0; k < count; k++)
                {
                    var (r, g, b) = tex == Tex.FrontCage ? (.1f, .95f, .8f)
                        : rng.NextSingle() switch { < .55f => (.15f, 1f, .35f), < .85f => (.5f, .75f, 1f), _ => (1f, .7f, .25f) };
                    leds.Add((W - 7 - k * 3, top + 1, r, g, b));
                }
                if (rng.NextSingle() < .5f) blink.Add((5, top + 1));   // activity: drawn blinking, by the game
                rows.Add(top + 1);
            }
            m++;
            y0 = bottom;
        }
        var baseMap = Paint(W, H, (x, y) =>
        {
            if (x < 3 || x >= W - 3 || y < 4 || y >= H - 4) return Grey(.18f);
            float v = unit[y] < 0 ? .1f : .2f + .05f * (unit[y] % 3);
            if (y > 0 && unit[y] != unit[y - 1]) v = .06f;
            // the perforated door in front: a grid of holes
            if (x % 3 == 0 || y % 3 == 0) v = Max(v, .32f);
            return Grey(v);
        });
        var glow = Paint(W, H, (x, y) =>
        {
            foreach (var l in leds)
                if (x >= l.X && x < l.X + 2 && y == l.Y) return (l.R, l.G, l.B, 1);
            return (0, 0, 0, 1);
        });
        lock (Gate) Blinks[tex] = (blink.ToArray(), rows.ToArray());
        return new(Map(baseMap, false, true), Map(glow, false, true));
    }

    public const int FrontW = 48, FrontH = 168;
    private static readonly Dictionary<Tex, ((int X, int Y)[] Activity, int[] Rows)> Blinks = [];

    /// <summary>The activity lights on a rack front, in texels, and the top row of each machine on it.</summary>
    public static ((int X, int Y)[] Activity, int[] Rows) FrontLights(Tex tex)
    {
        For(tex);
        lock (Gate) return Blinks[tex];
    }

    // ---------------------------------------------------------------- what the air does

    private static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Soft value noise over a tile of the given period, 0..1.</summary>
    private static float Soft(float x, float y, int period, int seed)
    {
        int x0 = (int)Floor(x), y0 = (int)Floor(y);
        float fx = x - x0, fy = y - y0;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        float N(int i, int j) => Noise(((i % period) + period) % period, ((j % period) + period) % period, seed);
        float a = N(x0, y0) + (N(x0 + 1, y0) - N(x0, y0)) * fx;
        float b = N(x0, y0 + 1) + (N(x0 + 1, y0 + 1) - N(x0, y0 + 1)) * fx;
        return a + (b - a) * fy;
    }

    private static float Fbm(float u, float v, int period, int seed) =>
        .55f * Soft(u * period, v * period, period, seed) + .3f * Soft(u * period * 2, v * period * 2, period * 2, seed + 7)
        + .15f * Soft(u * period * 4, v * period * 4, period * 4, seed + 13);

    /// <summary>A slice of mist standing in the aisle: thin, uneven, thickest at knee height, fading at every edge.</summary>
    public static Look Mist(int variant)
    {
        lock (Gate)
        {
            string key = "mist" + variant;
            if (Cache.TryGetValue(key, out var look)) return look;
            var a = Paint(64, 64, (x, y) =>
            {
                float u = x / 64f, v = y / 64f;
                float n = Fbm(u, v, 4, 40 + variant * 3);
                float edge = Smooth(0, .22f, u) * Smooth(1, .78f, u) * Smooth(0, .35f, v) * Smooth(1, .9f, v);
                float low = .55f + .45f * Smooth(.2f, .85f, v);
                return (1, 1, 1, Math.Clamp((n - .32f) * 1.6f, 0, 1) * edge * low * .32f);
            });
            look = new(Map(a, false), null, AlphaMode.Blend, true);
            Cache[key] = look;
            return look;
        }
    }

    /// <summary>Cold air rising off a leaking tile: a column that widens and thins as it climbs.</summary>
    public static Look Steam()
    {
        lock (Gate)
        {
            if (Cache.TryGetValue("steam", out var look)) return look;
            var a = Paint(32, 64, (x, y) =>
            {
                float u = x / 32f, v = y / 64f;   // v 0 at the top
                float up = 1 - v;
                float width = .12f + .3f * up;
                float across = 1 - Smooth(width * .4f, width, Abs(u - .5f));
                float n = Fbm(u, v, 4, 91);
                float alpha = across * Smooth(1, .85f, up) * Smooth(0, .25f, v) * (.35f + .65f * n) * .38f;
                return (1, 1, 1, alpha);
            });
            look = new(new(a, 0, 33071, 10497, 9987, 9729), null, AlphaMode.Blend, true);
            Cache["steam"] = look;
            return look;
        }
    }

    /// <summary>A bare wet footprint: heel, sole, five toes.</summary>
    public static Look Print()
    {
        lock (Gate)
        {
            if (Cache.TryGetValue("print", out var look)) return look;
            var a = Paint(32, 64, (x, y) =>
            {
                float u = (x + .5f) / 32f - .5f, v = (y + .5f) / 64f;   // v 0 at the toes
                float d = 1;
                // heel and ball, joined along the outside edge
                d = Min(d, Ellipse(u + .02f, v - .8f, .17f, .13f));
                d = Min(d, Ellipse(u - .02f, v - .42f, .25f, .17f));
                d = Min(d, Ellipse(u + .1f, v - .6f, .1f, .16f));
                for (int t = 0; t < 5; t++)
                {
                    float tx = -.17f + t * .085f + (t == 0 ? -.02f : 0), ty = .16f - (t == 0 ? .03f : 0) + t * t * .012f;
                    float r = t == 0 ? .075f : .05f - t * .004f;
                    d = Min(d, Ellipse(u - tx, v - ty, r, r * 1.15f));
                }
                float wet = Smooth(1.05f, .75f, d) * (.75f + .25f * Noise(x, y, 77));
                return (1, 1, 1, wet * .85f);
            });
            look = new(Map(a, false), null, AlphaMode.Blend, true);
            Cache["print"] = look;
            return look;
        }
    }

    private static float Ellipse(float x, float y, float rx, float ry) => Sqrt(x * x / (rx * rx) + y * y / (ry * ry));

    /// <summary>Someone in the floor: a pale, upside-down figure, soft at the edges, the head nearest you.</summary>
    public static Look Reflection()
    {
        lock (Gate)
        {
            if (Cache.TryGetValue("below", out var look)) return look;
            var a = Paint(32, 128, (x, y) =>
            {
                float u = (x + .5f) / 32f - .5f, v = (y + .5f) / 128f;   // v 0 at the feet, 1 at the head
                float d = 1;
                foreach (float s in new[] { -1f, 1f }) d = Min(d, Box(u - s * .09f, v - .25f, .06f, .25f));   // legs
                d = Min(d, Box(u, v - .66f, .2f, .17f));                                                       // body
                foreach (float s in new[] { -1f, 1f }) d = Min(d, Box(u - s * .27f, v - .63f, .045f, .2f));   // arms
                d = Min(d, Ellipse(u, v - .9f, .1f, .065f));                                                   // head
                float body = Smooth(1.15f, .85f, d);
                float ripple = .8f + .2f * Fbm((x + .5f) / 32f, v * 4, 4, 5);
                return (1, 1, 1, body * ripple * Smooth(0, .08f, v) * .9f);
            });
            look = new(Map(a, false), null, AlphaMode.Blend, true);
            Cache["below"] = look;
            return look;
        }
    }

    private static float Box(float x, float y, float hx, float hy) => Max(Abs(x) / hx, Abs(y) / hy);
}
