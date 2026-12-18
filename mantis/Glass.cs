using System.Globalization;
using System.Numerics;
using Mantis.Rendering;

namespace MantisProject;

/// <summary>
/// Text and flat shapes on the glass in front of the scene, set in IBM Plex Mono from
/// Assets/ui/font.png. Coordinates are pixels of a screen 720 high; text understands the
/// little markup the story writes: [b], [color=#rrggbb] and [s].
/// </summary>
public sealed class Glass
{
    public const int CellW = 12, CellH = 24, Em = 20, Cols = 16, Top = 4, AtlasW = 192, AtlasH = 172;
    private const string Extra = "·°—…";
    public const float Height = 720;

    public float Width { get; private set; } = 1280;
    private readonly List<Vertex> _v = [];
    private readonly List<uint> _i = [];
    private static readonly Vector2 White = new(1.5f / AtlasW, 1.5f / AtlasH);

    /// <summary>Where the drawing lands and how big: the handheld's screen draws itself at its own size
    /// and is then laid over the device in the hand.</summary>
    public Vector2 Origin { get; set; }
    public float Scale { get; set; } = 1;
    public float Alpha { get; set; } = 1;

    public void Begin(float aspect)
    {
        Origin = Vector2.Zero;
        Scale = Alpha = 1;
        Width = Height * aspect;
        _v.Clear();
        _i.Clear();
    }

    public static (float U0, float V0, float U1, float V1) Glyph(char c)
    {
        int index = c is >= ' ' and <= '~' ? c - ' ' : Extra.IndexOf(c) is >= 0 and var e ? 95 + e : '?' - ' ';
        float x = index % Cols * CellW, y = Top + index / Cols * CellH;
        return (x / AtlasW, y / AtlasH, (x + CellW) / AtlasW, (y + CellH) / AtlasH);
    }

    private void Quad(float x, float y, float w, float h, Vector4 colour, Vector2 uv0, Vector2 uv1)
    {
        colour.W *= Alpha;
        if (colour.W <= 0 || w <= 0 || h <= 0) return;
        x = Origin.X + x * Scale;
        y = Origin.Y + y * Scale;
        w *= Scale;
        h *= Scale;
        uint b = (uint)_v.Count;
        Vector3 P(float px, float py) => new(px / Width * 2 - 1, 1 - py / Height * 2, 0);
        _v.Add(new(P(x, y), Vector3.Zero, colour, uv0));
        _v.Add(new(P(x + w, y), Vector3.Zero, colour, new(uv1.X, uv0.Y)));
        _v.Add(new(P(x + w, y + h), Vector3.Zero, colour, uv1));
        _v.Add(new(P(x, y + h), Vector3.Zero, colour, new(uv0.X, uv1.Y)));
        _i.AddRange([b, b + 1, b + 2, b, b + 2, b + 3]);
    }

    /// <summary>The lens darkening towards its edges: rings of black that thicken from the middle out,
    /// as post.gdshader's smoothstep(0.3, 1.1, distance) does.</summary>
    public void Vignette(float strength)
    {
        if (strength <= 0) return;
        const int Seg = 40;
        float[] radii = [.3f, .45f, .6f, .75f, .9f, 1.1f, 2.2f];
        Vector3 P(float px, float py) => new(px / Width * 2 - 1, 1 - py / Height * 2, 0);
        float cx = Width / 2, cy = Height / 2;
        for (int ring = 0; ring + 1 < radii.Length; ring++)
        {
            uint b = (uint)_v.Count;
            for (int k = 0; k < 2; k++)
            {
                float r = radii[ring + k];
                float t = Math.Clamp((r - .3f) / .8f, 0, 1);
                float a = t * t * (3 - 2 * t) * strength;
                // distance is measured in screen heights, after the 1.15 of the shader
                float px = r / 1.15f * Height;
                for (int i = 0; i <= Seg; i++)
                {
                    float ang = i * MathF.Tau / Seg;
                    _v.Add(new(P(cx + MathF.Cos(ang) * px, cy + MathF.Sin(ang) * px), Vector3.Zero, new(0, 0, 0, a * Alpha), White));
                }
            }
            for (uint i = 0; i < Seg; i++)
            {
                uint i0 = b + i, i1 = b + i + 1, o0 = b + Seg + 1 + i, o1 = o0 + 1;
                _i.AddRange([i0, o0, i1, i1, o0, o1]);
            }
        }
    }

    public void Rect(float x, float y, float w, float h, Vector4 colour) => Quad(x, y, w, h, colour, White, White);

    public void Frame(float x, float y, float w, float h, float t, Vector4 colour)
    {
        Rect(x, y, w, t, colour);
        Rect(x, y + h - t, w, t, colour);
        Rect(x, y + t, t, h - 2 * t, colour);
        Rect(x + w - t, y + t, t, h - 2 * t, colour);
    }

    public static float Advance(float size) => size * CellW / Em * .92f;
    public static float Line(float size) => size * 1.3f;

    /// <summary>One run of plain text from its top-left corner. Returns the width drawn.</summary>
    public float Run(float x, float y, string text, float size, Vector4 colour, bool strike = false)
    {
        float adv = Advance(size), ch = size * CellH / Em, cw = size * CellW / Em;
        float dy = (Line(size) - ch) / 2;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != ' ')
            {
                var (u0, v0, u1, v1) = Glyph(text[i]);
                Quad(x + i * adv - (cw - adv) / 2, y + dy, cw, ch, colour, new(u0, v0), new(u1, v1));
            }
        }
        float width = text.Length * adv;
        if (strike) Rect(x, y + Line(size) * .52f, width, Math.Max(1, size * .07f), colour);
        return width;
    }

    public static float Measure(string text, float size) => Strip(text).Length * Advance(size);

    /// <summary>The text without its markup.</summary>
    public static string Strip(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '[')
            {
                int end = text.IndexOf(']', i);
                if (end > i && IsTag(text[(i + 1)..end])) { i = end; continue; }
            }
            sb.Append(text[i]);
        }
        return sb.ToString();
    }

    private static bool IsTag(string tag) =>
        tag is "b" or "/b" or "s" or "/s" or "/color" or "right" or "/right" || tag.StartsWith("color=");

    private readonly record struct Span(string Text, Vector4 Colour, bool Bold, bool Strike);

    /// <summary>
    /// Draw marked-up text wrapped to a width, from its top-left corner. align: 0 left, .5 centre, 1 right.
    /// Returns the height used.
    /// </summary>
    public float Text(float x, float y, string text, float size, Vector4 colour, float width = 10000, float align = 0)
    {
        float adv = Advance(size);
        bool free = width <= 0 || width >= 10000;
        int cols = free ? 100000 : Math.Max(1, (int)(width / adv));
        float line = Line(size), top = y;
        foreach (var raw in text.Split('\n'))
        {
            var spans = Parse(raw, colour);
            foreach (var row in Wrap(spans, cols))
            {
                int len = row.Sum(s => s.Text.Length);
                float left = free ? x - len * adv * align : x + (width - len * adv) * align;
                foreach (var s in row)
                {
                    var c = s.Bold ? Vector4.Min(Vector4.One, s.Colour * new Vector4(1.15f, 1.15f, 1.15f, 1)) : s.Colour;
                    left += Run(left, y, s.Text, size, c, s.Strike);
                    if (s.Bold) Run(left - s.Text.Length * adv + .6f, y, s.Text, size, c);
                }
                y += line;
            }
        }
        return y - top;
    }

    public static int Rows(string text, float size, float width)
    {
        int cols = Math.Max(1, (int)(width / Advance(size)));
        int n = 0;
        foreach (var raw in text.Split('\n'))
            n += Wrap(Parse(raw, Vector4.One), cols).Count;
        return n;
    }

    private static List<Span> Parse(string text, Vector4 colour)
    {
        var spans = new List<Span>();
        var stack = new Stack<Vector4>();
        var now = colour;
        bool bold = false, strike = false;
        var sb = new System.Text.StringBuilder();
        void Flush()
        {
            if (sb.Length > 0) spans.Add(new(sb.ToString(), now, bold, strike));
            sb.Clear();
        }
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '[')
            {
                int end = text.IndexOf(']', i);
                if (end > i && IsTag(text[(i + 1)..end]))
                {
                    string tag = text[(i + 1)..end];
                    Flush();
                    if (tag == "b") bold = true;
                    else if (tag == "/b") bold = false;
                    else if (tag == "s") strike = true;
                    else if (tag == "/s") strike = false;
                    else if (tag == "/color") now = stack.Count > 0 ? stack.Pop() : colour;
                    else if (tag.StartsWith("color="))
                    {
                        stack.Push(now);
                        now = Hex(tag[6..], now.W);
                    }
                    i = end;
                    continue;
                }
            }
            sb.Append(text[i]);
        }
        Flush();
        return spans;
    }

    public static Vector4 Hex(string hex, float alpha = 1)
    {
        hex = hex.TrimStart('#');
        if (hex.Length < 6) return new(1, 1, 1, alpha);
        int v = int.Parse(hex[..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new((v >> 16 & 255) / 255f, (v >> 8 & 255) / 255f, (v & 255) / 255f, alpha);
    }

    /// <summary>Break spans into rows of at most cols characters, at spaces where it can.</summary>
    private static List<List<Span>> Wrap(List<Span> spans, int cols)
    {
        var rows = new List<List<Span>> { new() };
        int used = 0;
        foreach (var span in spans)
        {
            var words = System.Text.RegularExpressions.Regex.Split(span.Text, "(?<= )");
            foreach (var w0 in words)
            {
                var w = w0;
                if (w.Length == 0) continue;
                while (w.Length > 0)
                {
                    int fit = cols - used;
                    if (w.TrimEnd().Length <= fit)
                    {
                        rows[^1].Add(span with { Text = w });
                        used += w.Length;
                        break;
                    }
                    if (used > 0)
                    {
                        rows.Add([]);
                        used = 0;
                        continue;
                    }
                    rows[^1].Add(span with { Text = w[..cols] });
                    w = w[cols..];
                    rows.Add([]);
                    used = 0;
                }
            }
        }
        return rows;
    }

    public Mesh? Build() => _v.Count == 0 ? null : new Mesh(_v.ToArray(), _i.ToArray());
}
