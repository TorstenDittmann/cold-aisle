using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using Mantis.Game;
using static Mantis.Game.PlayerButtons;
using static System.MathF;

namespace MantisProject;

/// <summary>
/// main.gd's title, settings.gd's pause screen and brightness check, and the checkpoint story.gd
/// keeps. Everything a player sets is kept in the host's local profile; replays and headless runs
/// have no profile, so they start the night at once with the defaults, as Godot's test mode does.
/// </summary>
public sealed partial class ProjectGame : IProfileGame
{
    public GameProfile Profile { get; } = new("cold-aisle", 1);

    private static readonly int[] PixelRows = [180, 240, 300, 360, 540];
    private static readonly float[] CaptionScale = [.85f, 1, 1.25f, 1.5f];
    private static readonly string[] CaptionNames = ["small", "medium", "large", "largest"];
    private static readonly string[] Endings = ["comply", "defy", "stay"];

    /// <summary>One row of the settings: its id, its name on screen and its range.</summary>
    private readonly record struct Option(string Id, string Title, float Lo, float Hi, float Step, bool Gap = false);

    private static readonly Option[] Options =
    [
        new("gamma", "brightness", .6f, 1.8f, .05f),
        new("sens", "look speed", .3f, 3, .1f),
        new("invert", "invert look", 0, 1, 1),
        new("fov", "field of view", 58, 90, 1),
        new("shake", "camera shake", 0, 1, .1f),
        new("rows", "pixel size", 1, 5, 1),
        new("captions", "caption size", 0, 3, 1),
        new("volume", "volume", 0, 1, .05f, true),
        new("Music", "music", 0, 1, .05f),
        new("Voice", "voice", 0, 1, .05f),
        new("Effects", "effects", 0, 1, .05f),
        new("Ambience", "building", 0, 1, .05f),
    ];

    private static Dictionary<string, float> DefaultOptions() => new()
    {
        ["gamma"] = 1, ["sens"] = 1, ["invert"] = 0, ["fov"] = 66, ["shake"] = 1, ["rows"] = 4, ["captions"] = 1,
        ["volume"] = .8f, ["Music"] = .8f, ["Voice"] = 1, ["Effects"] = 1, ["Ambience"] = 1, ["calibrated"] = 0
    };

    private Dictionary<string, float> _opt = DefaultOptions();
    private readonly HashSet<string> _seen = [];
    private JsonObject? _checkpoint;

    // 0 playing, 1 the title, 2 the brightness check
    private int _front;
    private int _titleFocus, _titleAct, _menuFocus, _begin;
    private bool _paused;
    private float _titleZ, _menuHeld, _moveXMenu, _moveYMenu;

    private float Gamma => _opt["gamma"];
    private float Sens => _opt["sens"];
    private bool Invert => _opt["invert"] > .5f;
    private float Fov0 => _opt["fov"];
    private int Rows => PixelRows[Math.Clamp((int)_opt["rows"] - 1, 0, PixelRows.Length - 1)];
    private float Captions => CaptionScale[Math.Clamp((int)_opt["captions"], 0, 3)];
    private bool Calibrated => _opt["calibrated"] > .5f;

    /// <summary>How loud a group plays: sound.gd's master volume times its bus.</summary>
    private float Level(AudioGroup group) => _opt["volume"] * group switch
    {
        AudioGroup.Music => _opt["Music"],
        AudioGroup.Dialogue => _opt["Voice"],
        AudioGroup.Ambience => _opt["Ambience"],
        _ => _opt["Effects"]
    };

    /// <summary>Read the profile, if this is a player's own game, and decide how the night opens.</summary>
    private void ResetFront()
    {
        _opt = DefaultOptions();
        _seen.Clear();
        _checkpoint = null;
        if (Profile.Current?.Data is { } data)
        {
            if (data["options"] is JsonObject o)
                foreach (var key in _opt.Keys.ToArray())
                    if (o[key] is JsonValue v && v.TryGetValue(out double d) && double.IsFinite(d)) _opt[key] = (float)d;
            if (data["seen"] is JsonArray seen)
                foreach (var s in seen)
                    if (s?.GetValue<string>() is { } k && Endings.Contains(k)) _seen.Add(k);
            if (data["save"] is JsonObject save && (save["act"]?.GetValue<int>() ?? 0) is >= 1 and <= 5) _checkpoint = save;
        }
        foreach (var o in Options) _opt[o.Id] = Math.Clamp(_opt[o.Id], o.Lo, o.Hi);
        _front = Profile.Enabled ? 1 : 0;
        _titleFocus = _titleAct = _menuFocus = _begin = 0;
        _paused = false;
        _titleZ = .4f;
        _menuHeld = _moveXMenu = _moveYMenu = 0;
    }

    private void SaveProfile()
    {
        if (!Profile.Enabled) return;
        var options = new JsonObject();
        foreach (var (k, v) in _opt) options[k] = Math.Round(v, 3);
        var data = new JsonObject
        {
            ["options"] = options,
            ["seen"] = new JsonArray(Endings.Where(_seen.Contains).Select(k => (JsonNode)k).ToArray())
        };
        if (_checkpoint != null) data["save"] = _checkpoint.DeepClone();
        try { Profile.Save(data); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (InvalidOperationException) { }
    }

    /// <summary>story.gd's _save at the start of every act, and again when a small job closes.</summary>
    private void SaveCheckpoint()
    {
        if (!Profile.Enabled) return;
        _checkpoint = new JsonObject
        {
            ["act"] = _act, ["defy"] = _defy, ["caught"] = _caughtN,
            ["notes"] = new JsonArray(_notes.Select(n => (JsonNode)n).ToArray()),
            ["jobs"] = new JsonArray(_jobs.Select(n => (JsonNode)n).ToArray()),
            ["ghost"] = _jobGhost, ["ghostT"] = _jobGhostT
        };
        SaveProfile();
    }

    /// <summary>main.gd's saw_ending: the night is over, so the checkpoint goes and the ending is kept.</summary>
    private void SawEnding(string kind)
    {
        if (!Profile.Enabled) return;
        _seen.Add(kind.Replace("_logged", ""));
        _checkpoint = null;
        SaveProfile();
    }

    /// <summary>story.gd's continue_game: the act the checkpoint was made in, with what you had then.</summary>
    private void ContinueGame()
    {
        var save = _checkpoint!;
        _defy = save["defy"]?.GetValue<int>() ?? 0;
        _caughtN = save["caught"]?.GetValue<int>() ?? 0;
        _notes.Clear();
        _jobs.Clear();
        if (save["notes"] is JsonArray notes) _notes.AddRange(notes.Select(n => n!.GetValue<string>()));
        if (save["jobs"] is JsonArray jobs) _jobs.AddRange(jobs.Select(n => n!.GetValue<string>()));
        _jobGhost = save["ghost"]?.GetValue<string>() ?? "";
        _jobGhostT = save["ghostT"]?.GetValue<float>() ?? 0;
        BeginAct(save["act"]!.GetValue<int>(), true);
        Run(StartPlay(), false);
    }

    /// <summary>story.gd's _save_jobs: the checkpoint keeps the small jobs as they close.</summary>
    private void SaveJobs()
    {
        if (_checkpoint == null) return;
        _checkpoint["jobs"] = new JsonArray(_jobs.Select(n => (JsonNode)n).ToArray());
        _checkpoint["ghost"] = _jobGhost;
        _checkpoint["ghostT"] = _jobGhostT;
        SaveProfile();
    }

    private int CheckpointAct => _checkpoint?["act"]?.GetValue<int>() ?? 0;

    // ---------------------------------------------------------------- input

    /// <summary>A stick or arrow pushed past halfway, once per push, repeating while held.</summary>
    private int Edge(float axis, ref float was)
    {
        int dir = axis > .5f ? 1 : axis < -.5f ? -1 : 0;
        int prev = was > .5f ? 1 : was < -.5f ? -1 : 0;
        was = axis;
        if (dir == 0) return 0;
        if (dir != prev)
        {
            _menuHeld = 0;
            return dir;
        }
        _menuHeld += Dt;
        if (_menuHeld > .4f)
        {
            _menuHeld -= .08f;
            return dir;
        }
        return 0;
    }

    /// <summary>The title and the brightness check. True while they hold the night back.</summary>
    private bool FrontTick(PlayerCommand command)
    {
        if (_front == 0) return false;
        int x = Edge((float)command.MoveX, ref _moveXMenu);
        int y = Edge((float)command.MoveY, ref _moveYMenu);
        // a click begins the night, as on Godot's title; the brightness check wants a key
        bool go = (command.Pressed & (Jump | Use | (_front == 1 ? Fire : 0))) != 0;
        if (_front == 1)
        {
            // the title sits over a slow drift down Zone A
            _titleZ += Dt * .22f;
            if (_titleZ > 9) _titleZ = .4f;
            _feet = new(0, .02f, _titleZ);
            int rows = CheckpointAct > 0 ? 2 : 1;
            if (y != 0) _titleFocus = (_titleFocus + rows + (y > 0 ? -1 : 1)) % rows;
            if (x != 0 && _seen.Count > 0 && _titleFocus == 0)
            {
                _titleAct = (_titleAct + 6 + x) % 6;
                Sfx("tick", -12, pitch: 1.4f);
            }
            if (go)
            {
                _begin = _titleFocus == 1 ? -1 : _titleAct;
                if (Calibrated) Begin();
                else _front = 2;
            }
        }
        else
        {
            if (x != 0) _opt["gamma"] = Math.Clamp(MathF.Round((_opt["gamma"] + .05f * x) * 20) / 20, .6f, 1.8f);
            if (go)
            {
                _opt["calibrated"] = 1;
                SaveProfile();
                Begin();
            }
        }
        return true;
    }

    /// <summary>main.gd's begin: a beep, and the night from the start, from an act, or from the checkpoint.</summary>
    private void Begin()
    {
        _front = 0;
        _feet = Vector3.Zero;
        Sfx("beep", -6);
        if (_begin < 0) ContinueGame();
        else if (_begin > 0) StartAt(_begin);
        else NewGame();
    }

    /// <summary>The pause screen: START or O pauses, the arrows move through the settings.
    /// As in Godot only you stop; the building goes on.</summary>
    private bool PauseTick(PlayerCommand command)
    {
        bool can = _started && !_ended && !_cine.Playing;
        if (!can)
        {
            if (_paused) SaveProfile();
            _paused = false;
            return false;
        }
        if ((command.Pressed & Pause) != 0)
        {
            _paused = !_paused;
            _menuFocus = 0;
            _moveXMenu = _moveYMenu = 0;
            if (!_paused) SaveProfile();
            return _paused;
        }
        if (!_paused) return false;
        int x = Edge((float)command.MoveX, ref _moveXMenu);
        int y = Edge((float)command.MoveY, ref _moveYMenu);
        if (y != 0) _menuFocus = (_menuFocus + Options.Length + (y > 0 ? -1 : 1)) % Options.Length;
        var o = Options[_menuFocus];
        if (x != 0 || (o.Id == "invert" && (command.Pressed & (Jump | Use | Fire)) != 0))
        {
            float v = o.Id == "invert" ? 1 - _opt["invert"] : Math.Clamp(_opt[o.Id] + o.Step * x, o.Lo, o.Hi);
            _opt[o.Id] = MathF.Round(v / o.Step) * o.Step;
            Sfx("tick", -14, pitch: 1.5f, group: AudioGroup.UI);
        }
        if ((command.Pressed & Crouch) != 0)
        {
            _paused = false;
            SaveProfile();
        }
        return true;
    }

    private static string Shown(string id, float v) => id switch
    {
        "gamma" => v.ToString("0.00", CultureInfo.InvariantCulture),
        "sens" => v.ToString("0.0", CultureInfo.InvariantCulture),
        "invert" => v > .5f ? "on" : "off",
        "fov" => $"{(int)MathF.Round(v)}°",
        "rows" => $"{(int)v}",
        "captions" => CaptionNames[Math.Clamp((int)v, 0, 3)],
        _ => $"{(int)MathF.Round(v * 100)}%"
    };

    // ---------------------------------------------------------------- drawing

    private static readonly Vector4 Quiet = new(.6f, .63f, .69f, 1);

    /// <summary>The title: the name and one line, darker on the side the words sit on.</summary>
    private void TitleGlass(Glass g, float w, float h)
    {
        g.Rect(0, 0, w, h, new(0, 0, 0, .35f));
        int bands = 24;
        for (int i = 0; i < bands; i++)
            g.Rect(w * .62f * i / bands, 0, w * .62f / bands + 1, h, new(0, 0, 0, .72f * (1 - (i + .5f) / bands)));
        g.Text(80, 150, "COLD AISLE", 64, Ink);
        g.Text(84, 240, "HALDEN DC-3  ·  NIGHT SHIFT  ·  22:00", 14, Quiet);
        g.Rect(84, 276, 56, 2, A(AmberInk, .85f));
        string first = _titleAct == 0 ? "begin the night shift" : $"begin at Act {_titleAct} · {ActName[_titleAct]}";
        var lines = new List<string> { first };
        if (CheckpointAct > 0) lines.Add($"continue · Act {CheckpointAct} · {ActName[CheckpointAct]}");
        float y = 330;
        for (int i = 0; i < lines.Count; i++)
        {
            bool on = i == _titleFocus;
            if (on) g.Rect(78, y, 2, 22, A(AmberInk, .7f));
            g.Text(88, y, lines[i], 18, on ? AmberInk : A(AmberInk, .55f));
            y += 30;
        }
        string keys = "SPACE   begin" + (CheckpointAct > 0 ? "\nUP DOWN choose" : "") + (_seen.Count > 0 ? "\nLEFT RIGHT  choose an act" : "");
        y += 10 + g.Text(88, y + 10, keys, 13, Quiet);
        if (_seen.Count > 0)
        {
            string marks = string.Join("    ", Endings.Select(k => _seen.Contains(k) ? "+ " + k.ToUpperInvariant() : "- ?"));
            g.Text(88, y + 24, $"ENDINGS {_seen.Count} / 3   {marks}", 18, AmberInk);
        }
    }

    /// <summary>settings.gd's brightness check: one slider, and three marks of which the darkest
    /// should only just be there.</summary>
    private void CalibrationGlass(Glass g, float w, float h)
    {
        g.Rect(0, 0, w, h, new(0, 0, 0, 1));
        float cy = h / 2 - 150;
        g.Text(w / 2, cy, "BRIGHTNESS", 15, Quiet, 0, .5f);
        float[] bases = [.012f, .03f, .09f];
        for (int i = 0; i < 3; i++)
        {
            // the same curve as the lens: three marks a little above black
            float v = Pow(bases[i], 1 / Gamma);
            g.Rect(w / 2 - 205 + i * 150, cy + 42, 110, 110, new(v, v * 1.04f, v * 1.08f, 1));
        }
        g.Text(w / 2, cy + 176, "Move the slider until the left mark is only just visible\nand the middle one is plain to see.", 14, Ink, 0, .5f);
        Slider(g, w / 2 - 210, cy + 236, 420, (Gamma - .6f) / 1.2f, true);
        g.Text(w / 2, cy + 266, "LEFT RIGHT  adjust     SPACE  done", 14, AmberInk, 0, .5f);
        g.Text(w / 2, cy + 302, "You can change it later on the pause screen.", 12, Quiet, 0, .5f);
    }

    private static void Slider(Glass g, float x, float y, float w, float k, bool on)
    {
        k = Math.Clamp(k, 0, 1);
        g.Rect(x, y + 8, w, 2, A(Quiet, .35f));
        g.Rect(x, y + 8, w * k, 2, A(Ink, .8f));
        g.Rect(x + (w - 10) * k, y + 2, 10, 14, on ? AmberInk : Ink);
    }

    /// <summary>The pause screen: the hall goes dark behind it, the controls on the left and the
    /// settings on the right.</summary>
    private void PauseGlass(Glass g, float w, float h)
    {
        g.Rect(0, 0, w, h, new(.008f, .012f, .016f, .78f));
        const string controls = "W A S D  walk\nSHIFT    jog\nCTRL     crouch\nE        use, badge a door\nF        torch\nQ        handheld\nTAB      turn its page";
        string left = "HALDEN DC-3  ·  NIGHT SHIFT  ·  PAUSED\n\npress O to go back in\n\n\n" + controls;
        float lw = Glass.Measure("HALDEN DC-3  ·  NIGHT SHIFT  ·  PAUSED", 15);
        float lh = Glass.Rows(left, 15, 10000) * Glass.Line(15);
        g.Text(Max(60, w / 2 - lw - 60), (h - lh) / 2, left, 15, Ink);

        const float pw = 430, row = 25;
        float ph = 20 + Options.Length * row + row * .5f + 20;
        float px = Max(w / 2 + 20, w - pw - 80), py = (h - ph) / 2;
        g.Text(px, py, "SETTINGS", 13, Quiet);
        float y = py + 24;
        for (int i = 0; i < Options.Length; i++)
        {
            var o = Options[i];
            if (o.Gap) y += row * .5f;
            bool on = i == _menuFocus;
            if (on) g.Rect(px - 8, y - 2, 2, 20, A(AmberInk, .7f));
            g.Text(px, y, o.Title, 14, on ? AmberInk : Ink);
            if (o.Id == "invert")
            {
                g.Frame(px + 162, y + 1, 30, 14, 1.5f, on ? AmberInk : A(Ink, .8f));
                if (Invert) g.Rect(px + 178, y + 4, 11, 8, on ? AmberInk : Ink);
            }
            else Slider(g, px + 162, y - 1, 190, (_opt[o.Id] - o.Lo) / (o.Hi - o.Lo), on);
            g.Text(px + 364, y, Shown(o.Id, _opt[o.Id]), 14, Quiet);
            y += row;
        }
        g.Text(px, y + 14, "UP DOWN  choose    LEFT RIGHT  change", 12, Quiet);
    }
}
