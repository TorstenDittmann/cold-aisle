using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using Mantis.Core;
using Mantis.Game;
using static Mantis.Game.PlayerButtons;
using static System.MathF;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>
/// The recorded night that ships with the game, in Assets/route.txt.gz: one line per tick that
/// had any input. It is made by the test player below (tools/Playtest writes it again).
/// </summary>
public static class Route
{
    public const string Resource = "Assets/route.txt.gz";

    public static Replay<PlayerCommand> Load()
    {
        using var stream = typeof(Route).Assembly.GetManifestResourceStream(Resource);
        if (stream == null) return new([]);
        using var gz = new GZipStream(stream, CompressionMode.Decompress);
        using var reader = new StreamReader(gz);
        var list = new List<ScheduledInput<PlayerCommand>>();
        while (reader.ReadLine() is { } line)
            if (line.Length > 0) list.Add(Parse(line));
        return new(list.ToArray());
    }

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    public static string Format(int tick, PlayerCommand c) => string.Join(' ', tick.ToString(C),
        c.MoveX.ToString("R", C), c.MoveY.ToString("R", C), c.LookX.ToString("R", C), c.LookY.ToString("R", C),
        c.Lean.ToString("R", C), ((int)c.Held).ToString(C), ((int)c.Pressed).ToString(C), ((int)c.Released).ToString(C));

    private static ScheduledInput<PlayerCommand> Parse(string line)
    {
        var p = line.Split(' ');
        double D(int i) => double.Parse(p[i], C);
        int I(int i) => int.Parse(p[i], C);
        return new(I(0), new PlayerCommand(D(1), D(2), D(3), D(4), D(5), (PlayerButtons)I(6), (PlayerButtons)I(7), (PlayerButtons)I(8)));
    }

    public static void Save(string path, IEnumerable<ScheduledInput<PlayerCommand>> inputs)
    {
        using var file = File.Create(path);
        using var gz = new GZipStream(file, CompressionLevel.SmallestSize);
        using var writer = new StreamWriter(gz);
        foreach (var e in inputs) writer.WriteLine(Format(e.Tick, e.Input));
    }
}

public sealed partial class ProjectGame
{
    /// <summary>
    /// Play the whole night to one ending as a person would, after scripts/bot.gd: hold the walk
    /// key, turn the view, badge readers, press E on things and pick lines at consoles. Nothing
    /// is teleported and no story function is called, so a wall in the wrong place, a prompt out
    /// of reach or a door that will not open stops it. Returns the inputs and what went wrong.
    /// </summary>
    public static (List<ScheduledInput<PlayerCommand>> Inputs, string? Failure, ProjectGame Game) Playtest(string ending, int limit = 60 * 60 * 60, Action<string>? log = null, Action<ProjectGame>? watch = null)
    {
        var game = new ProjectGame();
        game.Reset();
        var bot = new Bot(game, ending, log);
        var inputs = new List<ScheduledInput<PlayerCommand>>();
        foreach (var command in bot.Run())
        {
            if (game.IsComplete || game.Tick >= limit) break;
            game.StepCommand(command);
            watch?.Invoke(game);
            if (command != default) inputs.Add(new(game.Tick, command));
        }
        // let the ending play out
        while (!game.IsComplete && game.Tick < limit && bot.Failure == null)
        {
            game.StepCommand(default);
            watch?.Invoke(game);
        }
        string? failure = bot.Failure ?? (game.IsComplete ? null : "ran out of time");
        // mark the end, so a plain replay runs until the ending has played
        if (failure == null && (inputs.Count == 0 || inputs[^1].Tick < game.Tick)) inputs.Add(new(game.Tick, new PlayerCommand(Released: Jump)));
        return (inputs, failure, game);
    }

    private sealed class Bot
    {
        private readonly ProjectGame _g;
        private readonly string _ending;
        private readonly Action<string>? _log;
        private readonly Dictionary<string, Vector2> _nodes = [];
        private readonly List<(string A, string B, string Door)> _edges = [];
        private readonly Dictionary<string, Vector2> _stand = [];
        private PlayerButtons _held;
        private float _skipT;
        public string? Failure { get; private set; }

        public Bot(ProjectGame game, string ending, Action<string>? log)
        {
            _g = game;
            _ending = ending;
            _log = log;
            BuildMap();
        }

        private void Fail(string what)
        {
            if (Failure != null) return;
            var p = _g._feet;
            Failure = $"{what}  (act {_g._act}, step {_g._step}, room {_g._room}, at {p.X:0.0} {p.Y:0.0} {p.Z:0.0}, tick {_g.Tick})";
        }

        // ---------------------------------------------------------------- the night, as a list

        private List<object[]> Plan()
        {
            bool defiant = _ending != "comply";
            var p = new List<object[]>
            {
                new object[] { "start" },
                new object[] { "travel", "c_trap" }, new object[] { "step", "to_security" },
                new object[] { "travel", "sec_d" },
                new object[] { "use", "handover" }, new object[] { "close" },
                new object[] { "walk", new Vector2(6, -9.2f) }, new object[] { "walk", new Vector2(4.2f, -9.3f) },
                new object[] { "use", "handheld" }, new object[] { "step", "swap" },
                new object[] { "pages" },
                new object[] { "travel", "a0_n", "hall_a2" },
                new object[] { "use", "rack_a147" }, new object[] { "until", "step", "return", 6f },
                new object[] { "travel", "sec_d" },
                new object[] { "use", "desk_bin" }, new object[] { "until", "act", 2, 30f },
                new object[] { "until", "flag", "hot", 60f },
                new object[] { "travel", "b0_n", "hall_b2" },
                new object[] { "walk", new Vector2(HallBX + .1f, 4.03f) }, new object[] { "until", "step", "console", 25f },
                new object[] { "use", "rack_b07" }, new object[] { "keys", "1234E" }, new object[] { "step", "ups" },
                new object[] { "travel", "ups_d", defiant ? "hall_b2" : "hall_b1" },
                new object[] { "use", "ups_log" }, new object[] { "close" },
                new object[] { "use", "breaker_b2" }, new object[] { "step", "to_desk2" },
                new object[] { "travel", "sec_d" },
                new object[] { "use", "cctv" }, new object[] { "until", "act", 3, 30f }, new object[] { "until", "flag", "cams_done", 40f },
                new object[] { "keys", "E" }, new object[] { "step", "fire_panel" },
                new object[] { "travel", "a0_s", defiant ? "hall_a1" : "hall_a2" },
                new object[] { "use", "fire_panel_a" }, new object[] { "step", "abort" }, new object[] { "torch", true }, new object[] { "jog", true },
                new object[] { "travel", "a0_n" }, new object[] { "jog", false },
                new object[] { "use", "abort_a" }, new object[] { "step", "chiller" },
                new object[] { "travel", "ch_m", defiant ? "hall_a2" : "hall_a1" },
                new object[] { "use", "chiller2" }, new object[] { "until", "act", 4, 40f },
                new object[] { "use", "note1" }, new object[] { "close" }, new object[] { "torch", false },
                new object[] { "travel", "b1_s", "hall_b1" },
                new object[] { "use", "hatch_b" }, new object[] { "until", "room", "plenum", 8f }, new object[] { "torch", true },
                new object[] { "crawl", 'H', 'M' }, new object[] { "use", "hatch_m" }, new object[] { "until", "room", "mmr", 8f },
                new object[] { "use", "note2" }, new object[] { "close" }, new object[] { "use", "panel7" }, new object[] { "use", "damper" },
                new object[] { "use", "hatch_mmr" }, new object[] { "until", "room", "plenum", 8f },
                new object[] { "crawl", 'M', 'C' }, new object[] { "crawl", 'C', 'N' }, new object[] { "use", "note3" }, new object[] { "close" },
                new object[] { "crawl", 'N', 'C' }, new object[] { "use", "hatch_c" }, new object[] { "until", "act", 5, 40f },
                new object[] { "travel", "cage_c" }, new object[] { "use", "console7" }, new object[] { "keys", "12" },
            };
            if (_ending == "stay") p.Add(["keys", "3"]);
            else
            {
                p.AddRange([["keys", "E"], ["travel", "cage_n"], ["use", "cage_gate"], ["torch", false]]);
                if (_ending == "defy")
                    p.AddRange([["travel", "b0_n"], ["use", "epo_b"], ["torch", true], ["travel", "dock"], ["use", "dock_shutter"]]);
                else p.Add(["travel", "trap"]);
            }
            p.Add(["ending"]);
            return p;
        }

        private void BuildMap()
        {
            float bx = HallBX, ap = AislePitch, cz = -4.3f;
            var corridor = new List<(string, float)>
            {
                ("c_dock", -6), ("c_a1", -ap), ("c_trap", -.5f), ("c_sec", 5), ("c_a2", ap), ("c_b1", bx - ap),
                ("c_mmr", 13.5f), ("c_ups", 22), ("c_b2", bx + ap), ("c_ch", 30 + ChDx)
            };
            corridor.Sort((a, b) => a.Item2.CompareTo(b.Item2));
            for (int i = 0; i < corridor.Count; i++)
            {
                _nodes[corridor[i].Item1] = new(corridor[i].Item2, cz);
                if (i > 0) _edges.Add((corridor[i - 1].Item1, corridor[i].Item1, ""));
            }
            var more = new Dictionary<string, Vector2>
            {
                ["dock_n"] = new(-6, -7.4f), ["dock"] = new(-6, -9.2f), ["dock_e"] = new(-3.5f, -9),
                ["trap"] = new(-.5f, -9), ["trap_n"] = new(-.5f, -7.4f),
                ["sec_d"] = new(5, -7.4f), ["mmr_d"] = new(13.5f, -7.4f), ["ups_d"] = new(22, -7.4f),
                ["ch"] = new(30 + ChDx, -1.3f), ["ch_m"] = new(31.6f + ChDx, 3.3f),
                ["cage_n"] = new(bx + ap, CageZ0 + 1), ["cage_m"] = new(bx + 6.5f, CageZ0 + 2.2f), ["cage_c"] = new(bx + 6.5f, ConsoleZ),
                ["cage_s"] = new(bx + 6.5f, HallZ1 - 1.84f), ["cage"] = new(bx + 4.4f, HallZ1 - 1.84f),
            };
            foreach (var (k, v) in more) _nodes[k] = v;
            foreach (var (h, ox) in new[] { ("a", 0f), ("b", bx) })
            {
                string[] names = ["1", "0", "2"];
                float[] xs = [-ap, 0, ap];
                for (int a = 0; a < 3; a++)
                {
                    string n = h + names[a];
                    _nodes[n + "_n"] = new(ox + xs[a], -1.3f);
                    if (!(h == "b" && a == 2))
                    {
                        _nodes[n + "_s"] = new(ox + xs[a], AisleLen + 1.3f);
                        _edges.Add((n + "_n", n + "_s", ""));
                    }
                }
                _edges.Add((h + "1_n", h + "0_n", ""));
                _edges.Add((h + "0_n", h + "2_n", ""));
                _edges.Add((h + "1_s", h + "0_s", ""));
                _edges.Add(("c_" + h + "1", h + "1_n", "hall_" + h + "1"));
                _edges.Add(("c_" + h + "2", h + "2_n", "hall_" + h + "2"));
            }
            _edges.Add(("a0_s", "a2_s", ""));
            _edges.AddRange([
                ("c_dock", "dock_n", "dock_corr"), ("dock_n", "dock", ""), ("dock", "dock_e", ""), ("dock_e", "trap", "dock_mantrap"),
                ("trap", "trap_n", ""), ("trap_n", "c_trap", "mantrap_corr"),
                ("c_sec", "sec_d", "security"), ("c_mmr", "mmr_d", "mmr"), ("c_ups", "ups_d", "ups"),
                ("c_ch", "ch", "chillers"), ("ch", "ch_m", ""),
                ("b2_n", "cage_n", "#gate"), ("cage_n", "cage_m", ""), ("cage_m", "cage_c", ""), ("cage_c", "cage_s", ""), ("cage_s", "cage", ""),
            ]);
            var stand = new Dictionary<string, Vector2>
            {
                ["handover"] = new(6.2f, -9.9f), ["handheld"] = new(3.8f, -9.9f), ["desk_bin"] = new(7.9f, -10), ["cctv"] = new(5, -10),
                ["rack_a147"] = new(.1f, 7.5f * RackW), ["rack_b07"] = new(bx + .1f, 6.5f * RackW),
                ["ups_log"] = new(19.4f, -8), ["breaker_b2"] = new(24.6f, -9),
                ["fire_panel_a"] = new(2, HallZ1 - 1.3f), ["chiller2"] = new(31.9f + ChDx, 2.8f), ["note1"] = new(31.9f + ChDx, 4.4f),
                ["note2"] = new(11 + 5 * RackW, -9.5f), ["panel7"] = new(11 + 4 * RackW, -9.5f),
                ["damper"] = new(16.8f, -9), ["hatch_mmr"] = new(16.5f, -8.4f),
                ["console7"] = new(bx + 6.5f, ConsoleZ), ["cage_gate"] = new(bx + ap, CageZ0 + 1.2f), ["dock_shutter"] = new(-5.6f, -10.3f),
            };
            foreach (var (k, v) in stand) _stand[k] = v;
        }

        // ---------------------------------------------------------------- hands

        /// <summary>One tick of input. A person would watch a little of each cutscene, then skip it.</summary>
        private PlayerCommand Tick(PlayerCommand c = default)
        {
            c = c with { Held = c.Held | _held, LookX = Math.Round(c.LookX, 5), LookY = Math.Round(c.LookY, 5) };
            if (_g._cine.Playing)
            {
                _skipT += Dt;
                if (_skipT > 2.5f)
                {
                    _skipT = 2;
                    c = c with { Pressed = c.Pressed | Jump, Held = c.Held | Jump };
                }
            }
            else _skipT = 0;
            return c;
        }

        private IEnumerable<PlayerCommand> Wait(float secs)
        {
            for (float t = 0; t < secs; t += Dt) yield return Tick();
        }

        private IEnumerable<PlayerCommand> Press(PlayerButtons b)
        {
            yield return Tick(new(Held: b, Pressed: b));
            yield return Tick(new(Released: b));
        }

        private bool Blocked => _g._frozen || _g._busy || _g._busyInput || _g._handHold || _g._handsBusy || _g._cine.Playing || !_g.Controllable;

        private IEnumerable<PlayerCommand> ReadyToMove()
        {
            float t = 0;
            while (Blocked && Failure == null)
            {
                yield return Tick();
                t += Dt;
                if (t > 90) Fail("the player never got control back");
            }
        }

        private PlayerCommand Turn(float yawErr, float pitchErr, double move = 0) =>
            Tick(new(MoveY: move, LookX: -Math.Clamp(yawErr, -.14f, .14f), LookY: Math.Clamp(pitchErr, -.1f, .1f)));

        private static float WrapPi(float a) => (float)Math.IEEERemainder(a, Math.Tau);

        /// <summary>Walk to a point on the floor. False means something moved you (you were caught).</summary>
        private IEnumerable<PlayerCommand> WalkTo(Vector2 goal, Action<bool> done, float tol = .18f)
        {
            foreach (var c in ReadyToMove()) yield return c;
            var last = _g._feet;
            float t = 0, limit = 8 + Vector2.Distance(new(last.X, last.Z), goal) * 1.6f;
            while (Failure == null)
            {
                var p = _g._feet;
                if (Vector3.Distance(p, last) > 2.5f)
                {
                    done(false);
                    yield break;
                }
                last = p;
                var d = goal - new Vector2(p.X, p.Z);
                if (d.Length() < tol) break;
                if (Blocked)
                {
                    foreach (var c in ReadyToMove()) yield return c;
                    continue;
                }
                float err = WrapPi(Atan2(-d.X, -d.Y) - _g._yaw);
                yield return Turn(err, -_g._pitch, Abs(err) < .3f ? 1 : 0);
                t += Dt;
                if (t > limit) Fail($"could not walk to {goal.X:0.0}, {goal.Y:0.0}");
            }
            done(Failure == null);
        }

        private IEnumerable<PlayerCommand> Aim(Vector3 at)
        {
            for (int i = 0; i < 90; i++)
            {
                var d = at - _g.Eye;
                float yawErr = WrapPi(Atan2(-d.X, -d.Z) - _g._yaw);
                float pitchErr = Atan2(d.Y, new Vector2(d.X, d.Z).Length()) - _g._pitch;
                if (Abs(yawErr) < .006f && Abs(pitchErr) < .006f) break;
                yield return Turn(yawErr, pitchErr);
            }
            yield return Tick();
            yield return Tick();
        }

        private IEnumerable<PlayerCommand> Badge(string id)
        {
            int i = _g.DoorIndex(id);
            var d = _g._doors[i];
            if (d.Open > .6f && d.Target >= 1) yield break;
            var plan = World.Doors[i];
            for (int attempt = 0; attempt < 3; attempt++)
            {
                foreach (var c in Aim(plan.Position + new Vector3(0, 1.2f, 0))) yield return c;
                if (_g._target != "door:" + id)
                {
                    Fail($"standing at door {id} but the dot is on {_g._target ?? "nothing"}");
                    yield break;
                }
                foreach (var c in Press(Use)) yield return c;
                foreach (var c in Wait(.3f)) yield return c;
                while (_g._handsBusy) yield return Tick();   // the card goes into the reader and comes out again
                foreach (var c in Wait(.2f)) yield return c;
                if (d.Target >= 1) break;
            }
            if (d.Target < 1)
            {
                Fail("door would not open: " + id);
                yield break;
            }
            while (d.Open < .9f) yield return Tick();
        }

        private string Nearest()
        {
            var p = _g._feet;
            string here = World.RoomAt(p), best = "";
            float bestD = 1e9f;
            foreach (var (n, v) in _nodes)
            {
                float d = Vector2.Distance(v, new(p.X, p.Z));
                if (World.RoomAt(new(v.X, 0, v.Y)) == here && d < bestD)
                {
                    best = n;
                    bestD = d;
                }
            }
            return best;
        }

        private List<string> RouteTo(string from, string to, string[] avoid)
        {
            var prev = new Dictionary<string, string> { [from] = "" };
            var queue = new Queue<string>([from]);
            while (queue.Count > 0)
            {
                string cur = queue.Dequeue();
                if (cur == to) break;
                foreach (var (a, b, door) in _edges)
                {
                    if (avoid.Contains(door) || !Passable(door)) continue;
                    string nb = a == cur ? b : b == cur ? a : "";
                    if (nb != "" && prev.TryAdd(nb, cur)) queue.Enqueue(nb);
                }
            }
            if (!prev.ContainsKey(to)) return [];
            var path = new List<string> { to };
            while (prev[path[0]] != "") path.Insert(0, prev[path[0]]);
            return path;
        }

        /// <summary>Like a person, the bot only tries doors whose reader is green.</summary>
        private bool Passable(string door)
        {
            if (door == "") return true;
            if (door == "#gate") return _g._flags.Contains("gate");
            if (_g._flags.Contains("epo")) return door is not ("dock_mantrap" or "mantrap_corr");
            return _g._granted.GetValueOrDefault(door);
        }

        private string DoorBetween(string a, string b)
        {
            foreach (var e in _edges)
                if (e.A == a && e.B == b || e.A == b && e.B == a)
                    return e.Door.StartsWith('#') ? "" : e.Door;
            return "";
        }

        private IEnumerable<PlayerCommand> Choose(int index)
        {
            for (int guard = 0; guard < 12 && _g._terminal.Focus != index; guard++)
            {
                yield return Tick(new(MoveY: -1));
                yield return Tick();
            }
            foreach (var c in Press(Use)) yield return c;
            foreach (var c in Wait(.25f)) yield return c;
        }

        // ---------------------------------------------------------------- steps

        public IEnumerable<PlayerCommand> Run()
        {
            foreach (var step in Plan())
            {
                _log?.Invoke($"  bot  {_g.Tick,6}  act {_g._act}  {_g._room,-9} {string.Join(' ', step.Select(s => s.ToString()))}");
                foreach (var c in Do(step)) yield return c;
                if (Failure != null) yield break;
            }
        }

        private IEnumerable<PlayerCommand> Do(object[] s)
        {
            switch ((string)s[0])
            {
                case "start":
                    foreach (var c in ReadyToMove()) yield return c;
                    foreach (var c in Wait(1)) yield return c;
                    break;
                case "travel":
                {
                    string to = (string)s[1];
                    string[] avoid = s.Length > 2 ? [(string)s[2]] : [];
                    for (int attempt = 0; attempt < 8 && Failure == null; attempt++)
                    {
                        foreach (var c in ReadyToMove()) yield return c;
                        string from = Nearest();
                        var path = RouteTo(from, to, avoid);
                        if (path.Count == 0)
                        {
                            Fail($"no route from {from} to {to}");
                            yield break;
                        }
                        bool ok = true;
                        for (int i = 0; i < path.Count && ok && Failure == null; i++)
                        {
                            if (i > 0)
                            {
                                string door = DoorBetween(path[i - 1], path[i]);
                                if (door != "")
                                    foreach (var c in Badge(door)) yield return c;
                            }
                            foreach (var c in WalkTo(_nodes[path[i]], r => ok = r)) yield return c;
                        }
                        if (Failure != null) yield break;
                        if (ok) yield break;
                        _log?.Invoke("  bot  moved by the building; finding the way again");
                        foreach (var c in Wait(1)) yield return c;
                    }
                    Fail("never arrived at " + to);
                    break;
                }
                case "walk":
                {
                    bool ok = true;
                    foreach (var c in WalkTo((Vector2)s[1], r => ok = r)) yield return c;
                    if (!ok) Fail("moved while walking");
                    break;
                }
                case "use":
                {
                    string id = (string)s[1];
                    bool ok = true;
                    if (_stand.TryGetValue(id, out var at))
                        foreach (var c in WalkTo(at, r => ok = r)) yield return c;
                    if (!ok)
                    {
                        Fail("moved away while walking to " + id);
                        yield break;
                    }
                    foreach (var c in ReadyToMove()) yield return c;
                    foreach (var c in Aim(World.Uses[id].Centre)) yield return c;
                    if (_g._target != id)
                    {
                        Fail($"cannot reach {id}: the dot is on {_g._target ?? "nothing"}");
                        yield break;
                    }
                    foreach (var c in Press(Use)) yield return c;
                    foreach (var c in Wait(.1f)) yield return c;
                    while (_g._handHold || _g._busyInput) yield return Tick();
                    foreach (var c in Wait(.4f)) yield return c;
                    break;
                }
                case "close":
                    if (!_g._terminal.Open)
                    {
                        Fail("expected something to read");
                        yield break;
                    }
                    foreach (var c in Wait(.6f)) yield return c;
                    foreach (var c in Choose(_g._terminal.Choices.Count)) yield return c;
                    if (_g._terminal.Open) Fail("the page would not close");
                    break;
                case "keys":
                    foreach (char k in (string)s[1])
                    {
                        if (k == 'E')
                        {
                            if (_g._terminal.Open)
                                foreach (var c in Choose(_g._terminal.Choices.Count)) yield return c;
                            else
                                foreach (var c in Press(Use)) yield return c;
                        }
                        else
                        {
                            int n = k - '1';
                            if (!_g._terminal.Open || n >= _g._terminal.Choices.Count)
                            {
                                Fail($"no line {k} on the console");
                                yield break;
                            }
                            foreach (var c in Choose(n)) yield return c;
                        }
                        foreach (var c in Wait(.25f)) yield return c;
                    }
                    break;
                case "pages":
                    foreach (var c in Press(Inventory)) yield return c;
                    if (!_g._handheldUp)
                    {
                        Fail("Q did not raise the handheld");
                        yield break;
                    }
                    for (int i = 0; i < 5; i++)
                    {
                        foreach (var c in Wait(.3f)) yield return c;
                        foreach (var c in Press(Reload)) yield return c;
                    }
                    foreach (var c in Press(Inventory)) yield return c;
                    if (_g._handheldUp) Fail("Q did not put the handheld away");
                    break;
                case "torch":
                    if (_g._torch != (bool)s[1])
                    {
                        foreach (var c in ReadyToMove()) yield return c;
                        foreach (var c in Press(Interact)) yield return c;
                    }
                    if (_g._torch != (bool)s[1]) Fail("the torch did not switch");
                    break;
                case "jog":
                    _held = (bool)s[1] ? Sprint : 0;
                    break;
                case "step":
                    if (_g._step != (string)s[1]) Fail($"expected step {s[1]}, got {_g._step}");
                    break;
                case "until":
                {
                    string what = (string)s[1];
                    float secs = (float)s[3];
                    for (float t = 0; t < secs; t += Dt)
                    {
                        bool ok = what switch
                        {
                            "step" => _g._step == (string)s[2],
                            "act" => _g._act == (int)s[2] && !_g._busy,
                            "flag" => _g._flags.Contains((string)s[2]),
                            "room" => _g._room == (string)s[2] && !_g._busy,
                            _ => false
                        };
                        if (ok) yield break;
                        yield return Tick();
                    }
                    Fail($"waited {secs:0} s for {what} = {s[2]}");
                    break;
                }
                case "crawl":
                {
                    var path = PlenumPath(Kit.Mark((char)s[1]), Kit.Mark((char)s[2]));
                    foreach (var cell in path)
                    {
                        var g = CellPos(cell.C, cell.Row);
                        bool ok = true;
                        foreach (var c in WalkTo(new(g.X, g.Z), r => ok = r, .25f)) yield return c;
                        if (!ok)
                        {
                            Fail("moved out of the crawl space");
                            yield break;
                        }
                    }
                    break;
                }
                case "ending":
                    for (float t = 0; !(_g._ended && _g._endingLines != null); t += Dt)
                    {
                        if (t > 90)
                        {
                            Fail("no ending reached");
                            yield break;
                        }
                        yield return Tick();
                    }
                    break;
            }
        }
    }
}
