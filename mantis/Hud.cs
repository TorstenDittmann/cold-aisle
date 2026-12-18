using System.Numerics;
using Mantis.Rendering;
using static System.MathF;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>What is drawn on the glass each frame, from the UI state in Ui.cs.</summary>
public sealed partial class ProjectGame
{
    private readonly Glass _glass = new();
    private static readonly Vector4 Ink = new(.9f, .92f, .94f, 1), Dim = Glass.Hex("#7f8791"), AmberInk = Glass.Hex("#ffb347");
    private static readonly Vector4 Shade = new(0, 0, 0, .62f), RedInk = new(1, .32f, .26f, 1), TealInk = new(.35f, .95f, .85f, 1);

    private static Vector4 A(Vector4 c, float a) => c with { W = c.W * Math.Clamp(a, 0, 1) };

    private void DrawGlass(Scene scene, float aspect)
    {
        var g = _glass;
        g.Begin(aspect);
        float w = g.Width, h = Glass.Height;
        // the lens: darker at its edges as the night goes on, and a fine grain over everything
        if (!_cctvOpen && (_started || _cine.Playing))
        {
            g.Vignette(.42f + .2f * _dread);
            FilmGrain(g, w, h, .05f + .05f * _dread);
        }

        if (_cctvOpen) Cctv(g, w, h);
        bool play = !_cine.Playing && _endingLines == null && _started;
        if (play && !_cctvOpen && !_terminal.Open)
        {
            // the dot, and what it is on
            bool on = _target != null;
            g.Rect(w / 2 - 2, h / 2 - 2, 4, 4, on ? Ink : A(Ink, .45f));
            if (on && Controllable && !_handheldUp)
            {
                string prompt = _target!.StartsWith("door:") ? "Badge the reader" : PromptFor(_target);
                if (prompt != "")
                {
                    string text = $"[color=#ffb347]E[/color]  {prompt}";
                    float tw = Glass.Measure(text, 17);
                    g.Rect(w / 2 - tw / 2 - 10, h / 2 + 24, tw + 20, 30, Shade);
                    g.Text(w / 2 - tw / 2, h / 2 + 28, text, 17, Ink);
                }
            }
            // where you are going
            string goal = Objective();
            if (goal != "")
            {
                float a = _goalT > 0 ? 1 : .75f;
                g.Text(28, 24, "[color=#7f8791]" + Clock(_clock) + "[/color]   " + goal, 15, A(Ink, a), w * .6f);
            }
            if (_haveHandheld && _unread.Count > 0 && !_handheldUp)
                g.Text(w - 28, 24, $"HANDHELD  {_unread.Count} NEW  [color=#7f8791]Q[/color]", 14, AmberInk, 0, 1);
            // the lamp's cells
            if (_cellsShown > 0 || _battery < BatteryLow)
            {
                float a = _cellsShown > 0 ? Math.Min(1, _cellsShown) : .8f;
                for (int i = 0; i < 3; i++)
                {
                    float fill = Math.Clamp(_battery * 3 - i, 0, 1);
                    var c = _battery < BatteryLow ? RedInk : _batteryDead ? Dim : Ink;
                    g.Frame(w - 118 + i * 30, h - 48, 24, 14, 1.5f, A(Dim, a));
                    g.Rect(w - 115 + i * 30, h - 45, 18 * fill, 8, A(c, a));
                }
            }
            // a control hint, bottom left
            string hint = HintText();
            if (hint != "") g.Text(28, h - 52, hint, 14, A(Ink, Math.Min(1, _hintT * 2)));
        }
        if (play && _rise > 0) Handheld(g, w, h);
        if (_terminal.Open) TerminalGlass(g, w, h);

        // messages
        if (_toastT > 0 && _toast != "" && _endingLines == null)
        {
            float tw = Math.Min(760, w - 80), rows = Glass.Rows(_toast, 17, tw);
            float y = h - 170 - rows * Glass.Line(17);
            float a = Math.Min(1, _toastT * 2);
            g.Rect(w / 2 - tw / 2 - 16, y - 10, tw + 32, rows * Glass.Line(17) + 20, A(Shade, a));
            g.Text(w / 2 - tw / 2, y, _toast, 17, A(Ink, a), tw, .5f);
        }
        if (_notifyT > 0 && _notify != "")
            g.Text(w - 28, 52, _notify, 14, A(AmberInk, Math.Min(1, _notifyT * 2)), 0, 1);
        if (_banner != "")
        {
            float bw = Glass.Measure(_banner, 26) + 48;
            bool on = _tick / 20 % 2 == 0;
            g.Rect(w / 2 - bw / 2, 60, bw, 52, new(.35f, .02f, .02f, .8f));
            g.Text(w / 2, 72, _banner, 26, on ? RedInk : AmberInk, 0, .5f);
        }

        // cutscenes: bars and a line of speech
        if (_cine.Playing || _cine.Bar > 0)
        {
            float bar = 74 * (_cine.Playing ? 1 : _cine.Bar);
            g.Rect(0, 0, w, bar, new(0, 0, 0, 1));
            g.Rect(0, h - bar, w, bar, new(0, 0, 0, 1));
            if (_cine.Playing && _cine.Caption != "")
            {
                float tw = Math.Min(820, w - 120);
                float rows = Glass.Rows(_cine.Caption, 19, tw);
                g.Text(w / 2 - tw / 2, h - bar - 26 - rows * Glass.Line(19), _cine.Caption, 19, Ink, tw, .5f);
            }
            if (_cine.Playing && _cine.Age > .7f && !_cine.Skip)
                g.Text(w - 28, h - 46, "SPACE  skip", 13, A(Dim, .8f), 0, 1);
        }

        // fades, the eyelids, and the grain when something is wrong with the picture
        if (_noise > 0) Grain(g, w, h, _noise);
        if (_lid > 0)
        {
            float k = _lid * _lid * (3 - 2 * _lid);
            g.Rect(0, 0, w, h / 2 * k, new(0, 0, 0, 1));
            g.Rect(0, h - h / 2 * k, w, h / 2 * k, new(0, 0, 0, 1));
        }
        if (_fade > 0) g.Rect(0, 0, w, h, new(0, 0, 0, _fade));
        if (_cardT > 0 && _card != "")
        {
            float a = Math.Min(1, Math.Min(_cardT, 4 - _cardT) * 1.5f);
            g.Text(w / 2, h * .42f, _card, 30, A(Ink, a), 0, .5f);
        }
        if (_endingLines != null) Ending(g, w, h);
        if (!_started && !_cine.Playing && _endingLines == null && _act == 0)
            g.Rect(0, 0, w, h, new(0, 0, 0, 1));

        if (g.Build() is { } mesh) scene.Batches.Add(new(mesh, [new Instance(Matrix4x4.Identity, Vector4.One)]) { Passes = RenderPass.Overlay });
    }

    /// <summary>Film grain on the big-pixel grid, changing twelve times a second.</summary>
    private void FilmGrain(Glass g, float w, float h, float k)
    {
        uint seed = (uint)(_tick / 5) * 2246822519u + 7;
        for (int i = 0; i < 700; i++)
        {
            seed = seed * 1664525 + 1013904223;
            float x = (seed >> 8) % 10000 / 10000f * w;
            seed = seed * 1664525 + 1013904223;
            float y = (seed >> 8) % 10000 / 10000f * h;
            float v = (seed >> 4) % 100 / 100f;
            g.Rect(MathF.Floor(x / 3) * 3, MathF.Floor(y / 3) * 3, 3, 3, v > .5f ? new(1, 1, 1, k * (v - .5f)) : new(0, 0, 0, k * (.5f - v) * 2));
        }
    }

    private void Grain(Glass g, float w, float h, float k)
    {
        uint seed = (uint)_tick * 2654435761u;
        for (int i = 0; i < 260 * k; i++)
        {
            seed = seed * 1664525 + 1013904223;
            float x = (seed >> 8) % 10000 / 10000f * w;
            seed = seed * 1664525 + 1013904223;
            float y = (seed >> 8) % 10000 / 10000f * h;
            float v = (seed >> 4) % 100 / 100f;
            g.Rect(x, y, 3 + 5 * v, 2, new(v, v, v, .5f * k));
        }
        g.Rect(0, 0, w, h, new(0, 0, 0, .35f * k));
    }

    private void Ending(Glass g, float w, float h)
    {
        g.Rect(0, 0, w, h, new(0, 0, 0, Math.Min(1, _endingAge)));
        var lines = _endingLines!;
        float tw = Math.Min(760, w - 120);
        float total = lines.Sum(l => Math.Max(1, Glass.Rows(l, 18, tw)) * Glass.Line(18) + 8);
        float y = h / 2 - total / 2;
        for (int i = 0; i < lines.Length; i++)
        {
            float a = Math.Clamp(_endingAge - .8f - i * .9f, 0, 1);
            bool last = i == lines.Length - 1;
            y += g.Text(w / 2 - tw / 2, y, lines[i], last ? 15 : 18, A(last ? Dim : Ink, a), tw, .5f) + 8;
            if (lines[i] == "") y += Glass.Line(18);
        }
    }

    // ---------------------------------------------------------------- the handheld

    private void Handheld(Glass g, float w, float h)
    {
        // the screen is drawn at its own size, 400 by 600, and laid exactly over the device in your hand
        const float pw = 400, ph = 600;
        float x = 0, y = 0;
        var (sx, sy, sw, alpha) = DeviceScreen(w / h);
        if (alpha <= 0) return;
        g.Origin = new(sx, sy);
        g.Scale = sw / pw;
        g.Alpha = alpha;
        g.Rect(x, y, pw, ph, new(.015f, .02f, .025f, .97f));
        // the tabs
        float tx = x + 12;
        for (int i = 0; i < Pages.Length; i++)
        {
            string name = Pages[i];
            var c = i == _page ? Ink : _unread.Contains(i) ? AmberInk : Dim;
            float tw = g.Run(tx, y + 10, name, 12, c);
            if (i == _page) g.Rect(tx, y + 28, tw, 2, AmberInk);
            tx += tw + 14;
        }
        g.Rect(x + 12, y + 34, pw - 24, 1, A(Dim, .5f));
        float bx = x + 16, by = y + 46, bw = pw - 32;
        if (_page == 1) Plan(g, bx, by, bw, ph - 110);
        else
        {
            string text = PageText();
            float size = 13.5f;
            // the newest is what matters: keep the end of a long page in view
            int rows = Glass.Rows(text, size, bw), fit = (int)((ph - 100) / Glass.Line(size));
            if (rows > fit && _page is 2 or 3)
            {
                var parts = text.Split('\n').ToList();
                while (parts.Count > 1 && Glass.Rows(string.Join('\n', parts), size, bw) > fit) parts.RemoveAt(0);
                text = string.Join('\n', parts);
            }
            g.Text(bx, by, text, size, Ink, bw);
        }
        g.Text(x + 14, y + ph - 26, $"[color=#7f8791]{Clock(_clock)}   R  next page   Q  put away[/color]", 12, Ink);
        g.Origin = Vector2.Zero;
        g.Scale = g.Alpha = 1;
    }

    private string PageText()
    {
        const string D = "#7f8791", Am = "#ffb347";
        var t = new System.Text.StringBuilder();
        switch (_page)
        {
            case 0:
                if (_tickets.Count == 0) t.Append($"[color={D}]No tickets.[/color]");
                for (int i = _tickets.Count - 1; i >= 0; i--)
                {
                    var tk = _tickets[i];
                    if (tk.Open) t.Append($"[color={Am}]OPEN[/color]  [color={D}]#{tk.Id}[/color]\n[b]{tk.Title}[/b]\n{tk.Body}\n\n");
                    else t.Append($"[color={D}]closed  #{tk.Id}   {tk.Title}[/color]\n");
                }
                if (_act >= 2)
                {
                    t.Append($"\n[color={D}]WHEN YOU PASS[/color]\n");
                    foreach (var (id, job) in Jobs)
                    {
                        if (_jobs.Contains(id)) t.Append($"[color={D}]done  {job[0]}[/color]\n");
                        else if (_jobGhost == id) t.Append($"[color={Am}]done  {job[0]}   closed {Clock(_jobGhostT)} · 0417[/color]\n");
                        else t.Append($"- {job[0]}\n[color={D}]{job[1]}[/color]\n");
                    }
                }
                break;
            case 2:
                if (!_flags.Contains("log")) return $"[color={D}]DOOR LOG\nNo access. Ask the operations desk.[/color]";
                t.Append($"[color={D}]BADGE 0417 · ALL DOORS[/color]\n");
                foreach (var e in _log.OrderBy(e => e.T).TakeLast(24))
                {
                    string line = $"{Clock(e.T)}  {e.Text}";
                    t.Append(e.Kind switch
                    {
                        "pred" or "true" or "ghost" => $"[color={Am}]{line}[/color]\n",
                        "void" => $"[color={D}][s]{line}[/s]  NO RECORD[/color]\n",
                        _ => line + "\n"
                    });
                }
                break;
            case 3:
                if (_messages.Count == 0) t.Append($"[color={D}]No messages.[/color]");
                foreach (var m in _messages.TakeLast(9))
                    t.Append(m.Who == "you"
                        ? $"[color={D}]you  {Clock(m.T)}[/color]\n{m.Text}\n\n"
                        : $"[color={D}]OPS DESK  {Clock(m.T)}[/color]\n{m.Text}\n\n");
                break;
            case 4:
                if (_notes.Count == 0) t.Append($"[color={D}]Nothing noted yet.[/color]");
                foreach (string id in _notes) t.Append(Notes.GetValueOrDefault(id, "") + "\n\n");
                break;
        }
        return t.ToString().TrimEnd();
    }

    /// <summary>The floor plan: every room, every door, you, and the open job.</summary>
    private void Plan(Glass g, float x, float y, float w, float h)
    {
        float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
        foreach (var r in World.Rooms.Values)
        {
            if (r.Id == "plenum") continue;
            x0 = Min(x0, r.X0); x1 = Max(x1, r.X1); z0 = Min(z0, r.Z0); z1 = Max(z1, r.Z1);
        }
        // the building is wider than it is deep: turn it so it fills the tall screen
        float s = Min(w / (z1 - z0), (h - 60) / (x1 - x0));
        Vector2 P(float px, float pz) => new(x + (z1 - pz) * s + (w - (z1 - z0) * s) / 2, y + (px - x0) * s);
        var line = new Vector4(.5f, .53f, .57f, 1);
        foreach (var r in World.Rooms.Values)
        {
            if (r.Id == "plenum") continue;
            var a = P(r.X0, r.Z1);
            var b = P(r.X1, r.Z0);
            g.Frame(a.X, a.Y, b.X - a.X, b.Y - a.Y, 1, line);
            string name = r.Id switch
            {
                "dock" => "DOCK", "security" => "DESK", "mmr" => "MMR", "ups" => "UPS", "hall_a" => "ZONE A",
                "hall_b" => "ZONE B", "chillers" => "CH", _ => ""
            };
            if (name != "") g.Run(a.X + 3, a.Y + 2, name, 10, line);
        }
        foreach (var d in World.Doors)
        {
            var p = P(d.Position.X, d.Position.Z);
            g.Rect(p.X - 3, p.Y - 3, 6, 6, new(.04f, .05f, .06f, 1));
            g.Frame(p.X - 3, p.Y - 3, 6, 6, 1, A(line, .7f));
        }
        if (_feet.Y > -10)
        {
            var me = P(_feet.X, _feet.Z);
            float blink = .6f + .4f * Sin(_tick * .13f);
            g.Rect(me.X - 3.5f, me.Y - 3.5f, 7, 7, new(1, 1, 1, blink));
        }
        else g.Run(x, y + h - 40, "NO POSITION FIX", 12, AmberInk);
        if (Goal().At is { } at)
        {
            var p = P(at.X, at.Z);
            g.Frame(p.X - 5, p.Y - 5, 10, 10, 2, AmberInk);
        }
        g.Text(x, y + h - 20, "[color=#7f8791]HALDEN DC-3 · GROUND FLOOR[/color]", 11, Ink);
    }

    // ---------------------------------------------------------------- consoles and cameras

    private void TerminalGlass(Glass g, float w, float h)
    {
        float tw = Math.Min(760, w - 80), size = 15;
        int bodyRows = Glass.Rows(_terminal.Text, size, tw - 40);
        float th = 90 + (bodyRows + _terminal.Choices.Count + 2) * Glass.Line(size);
        float x = w / 2 - tw / 2, y = Max(30, h / 2 - th / 2);
        g.Rect(0, 0, w, h, new(0, 0, 0, .55f));
        g.Rect(x, y, tw, th, new(.01f, .03f, .025f, .97f));
        g.Frame(x, y, tw, th, 1.5f, A(TealInk, .5f));
        g.Run(x + 20, y + 14, _terminal.Title, 13, A(TealInk, .8f));
        float ty = y + 46;
        ty += g.Text(x + 20, ty, _terminal.Text, size, new(.7f, 1, .85f, 1), tw - 40) + Glass.Line(size);
        for (int i = 0; i <= _terminal.Choices.Count; i++)
        {
            string label = i < _terminal.Choices.Count ? _terminal.Choices[i].Label : "close";
            bool focus = i == _terminal.Focus;
            if (focus) g.Rect(x + 16, ty - 1, tw - 32, Glass.Line(size) + 2, new(.1f, .35f, .3f, .9f));
            g.Run(x + 22, ty, (focus ? "> " : "  ") + label, size, focus ? Ink : new(.6f, .85f, .75f, 1));
            ty += Glass.Line(size) + 2;
        }
        g.Run(x + 20, y + th - 26, "W/S choose   E run   Q close", 12, A(Dim, .9f));
    }

    private void Cctv(Glass g, float w, float h)
    {
        // a cheap camera: scan lines, a vignette of black at the edges, and the burnt-in text
        for (float y = 0; y < h; y += 4) g.Rect(0, y, w, 1.4f, new(0, 0, 0, .28f));
        g.Rect(0, 0, w, 22, new(0, 0, 0, .5f));
        g.Rect(0, h - 22, w, 22, new(0, 0, 0, .5f));
        string label = $"CAM {_cctvCam + 1:00}   {Clock(_clock)}";
        g.Run(30, 34, label, 18, new(.9f, .95f, .9f, .9f));
        if (_tick / 30 % 2 == 0) g.Rect(w - 64, 40, 12, 12, RedInk);
        g.Run(w - 46, 36, "REC", 16, new(.9f, .95f, .9f, .9f));
        if (_cctvTag != "") g.Text(w / 2, h / 2 - 20, _cctvTag, 24, AmberInk, 0, .5f);
        if (_cctvStatic > 0) Grain(g, w, h, Math.Min(1, _cctvStatic * 4));
        if (!_twinOn) g.Text(w / 2, h - 50, "[color=#7f8791]A/D  camera     E  stop watching[/color]", 13, Ink, 0, .5f);
    }
}
