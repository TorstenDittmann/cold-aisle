using System.Numerics;
using static System.MathF;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>
/// The night shift, in five acts: scripts/story.gd. Tickets, the door log and its predictions,
/// which doors your badge opens, what the building does to you, and the three ways out.
///
/// The door log runs ahead of you. Each prediction names a door and a time a few minutes in
/// the future. When you open that door the clock snaps to the logged time, so the log is
/// always right. Where a second door would do, using it instead is defiance: the hidden
/// counter that decides how hard the building pushes back and which endings are clean.
/// </summary>
public sealed partial class ProjectGame
{
    private static readonly float[] ActClock = [0, 1320, 1390, 1470, 1520, 1570];
    private static readonly float[] ActCap = [0, 1385, 1465, 1516, 1566, 1620];
    private static readonly string[] ActName = ["", "HANDOVER", "TICKETS", "OUT OF SYNC", "UNDER THE FLOOR", "CAGE 7"];
    private static readonly string[] NoteOrder = ["handover", "label", "ups_log", "note1", "note2", "note3"];
    private static readonly Dictionary<string, string> Notes = new()
    {
        ["label"] = "[b]ASSET LABEL[/b]  from the failed drive, Zone A K-147\nHALDEN DC-3 · ZONE B · ROW P · 07\nZone B has rows A to N.",
        ["note1"] = "[b]NOTE[/b]  taped inside the CH-2 panel\nIt writes the door log before the doors open. I checked three nights running.\nIt only holds while you go where it says. Use the other door and watch what it does.\nThe tile at the far end of Zone B, between rows I and J, is loose. I left the lifter here.\nDo not jog in there. It hears the tiles.\n  D. Marsh, nights",
        ["note2"] = "[b]NOTE[/b]  meet-me room, behind panel 7\nPort 12 is on no patch schedule. Yellow, unlabelled, straight down through the floor.\nClip the fault locator on and it glows the whole way. Open damper P-7 or you will not get past.\nIt ends under a cage that is not on the plan.\n  D. M.",
        ["note3"] = "[b]BADGE[/b]  on the plenum floor\n0388 · D. MARSH · NIGHTS\nLast entry, three weeks ago: MANTRAP IN. There is no exit entry.\nOn the back, in pen: It does not want you gone. It wants you certain. There is a chair.",
        ["handover"] = "[b]HANDOVER SHEET[/b]  nights, security desk\n\n  Mon   0388 MARSH    nothing to report\n  Tue   0388 MARSH    nothing to report\n  Wed   0388 MARSH    B2 tripped 23:44. reset.\n  Thu   0388 MARSH    B2 tripped 23:44. reset. same minute?\n  Fri   0388 MARSH    it knew I would check\n  Sat   0388 MARSH\n\nThree weeks of empty lines follow. The agency sent nobody.\n\n  Tonight   0417   ______________",
        ["ups_log"] = "[b]BREAKER LOG[/b]  UPS room, panel B\n\n  B2   tripped 23:44   reset 23:45\n  B2   tripped 23:44   reset 23:45\n  B2   tripped 23:44   reset 23:45\n\nThe same line, every night, for three weeks. Nobody was on nights for three weeks.\n\nIn the margin, in pen: there is nothing wrong with B2. It trips so that somebody walks here.  D.M.",
    };
    private static readonly string[] DoorIds = ["dock_mantrap", "mantrap_corr", "dock_corr", "security", "mmr", "ups", "hall_a1", "hall_a2", "hall_b1", "hall_b2", "chillers"];

    /// <summary>Small jobs nobody raised a real ticket for. When two are done, the third turns out to be done already.</summary>
    private static readonly Dictionary<string, string[]> Jobs = new()
    {
        ["job_ups"] = ["Battery string 3, UPS room", "Amber lamp on battery cabinet 3. Acknowledge it at the cabinet.", "Acknowledge the battery alarm"],
        ["job_mmr"] = ["Loose patch lead, meet-me room", "Second rack from the door: a lead is hanging out of its port. Reseat it.", "Reseat the loose patch lead"],
        ["job_plant"] = ["Weeping valve, chiller plant", "The isolation valve on pump 2 is weeping. A quarter turn closes it.", "Close the weeping valve"],
    };

    public sealed class Entry(float t, string text, string kind)
    {
        public float T = t;
        public string Text = text;
        /// <summary>real, pred, true, void or ghost.</summary>
        public string Kind = kind;
    }

    public sealed record Ticket(string Id, string Title, string Body)
    {
        public bool Open { get; set; } = true;
    }

    public sealed record Message(string Who, string Text, float T);

    private sealed class Prediction(string door, float t, string[] alts, Entry entry)
    {
        public string Door = door;
        public float T = t;
        public string[] Alts = alts;
        public Entry Entry = entry;
        public bool Warned;
    }

    private int _act, _defy, _caughtN, _gen;
    private string _step = "";
    private readonly List<string> _notes = [];
    private bool _haveHandheld, _haveLifter, _ended, _busy, _busyInput;
    private readonly Dictionary<string, bool> _granted = [];
    private readonly List<Entry> _log = [];
    private readonly List<Ticket> _tickets = [];
    private readonly List<Message> _messages = [];
    private readonly HashSet<string> _flags = [];
    private readonly List<string> _jobs = [];
    private string _jobGhost = "";
    private float _jobGhostT, _countdown = -1, _stripT, _relayT = 3, _pulseGain, _pulseZ = -100, _endingAge;
    private string _endingKind = "";
    private readonly List<Prediction> _queue = [];
    private readonly List<Co> _scripts = [];
    private readonly List<Co> _adding = [];

    private void ResetStory()
    {
        _act = _defy = _caughtN = _gen = 0;
        _step = "";
        _notes.Clear();
        _haveHandheld = _haveLifter = _ended = _busy = _busyInput = false;
        _granted.Clear();
        _log.Clear();
        _tickets.Clear();
        _messages.Clear();
        _flags.Clear();
        _jobs.Clear();
        _jobGhost = "";
        _jobGhostT = _stripT = _pulseGain = _endingAge = 0;
        _countdown = -1;
        _relayT = 3;
        _pulseZ = -100;
        _endingKind = "";
        _queue.Clear();
        _scripts.Clear();
        _adding.Clear();
    }

    // ---------------------------------------------------------------- running scripts

    private void Run(IEnumerator<W> body, bool bound = true) => _adding.Add(new(body, _gen, bound));

    private void RunScripts()
    {
        _scripts.AddRange(_adding);
        _adding.Clear();
        for (int i = 0; i < _scripts.Count; i++)
        {
            var co = _scripts[i];
            if (co.Bound && (co.Gen != _gen || _ended))
            {
                _scripts.RemoveAt(i--);
                continue;
            }
            if (co.Started && !Ready(co)) continue;
            co.Started = true;
            if (!co.Body.MoveNext())
            {
                _scripts.RemoveAt(i--);
                continue;
            }
            co.Waiting = co.Body.Current;
            co.Left = co.Waiting.Seconds;
            // a new script started from inside this one runs from the next tick
        }
        _scripts.AddRange(_adding);
        _adding.Clear();
    }

    private bool Ready(Co co)
    {
        var w = co.Waiting;
        switch (w.Kind)
        {
            case 0:
                if (!_cine.Playing) co.Left -= Dt;
                return co.Left <= 0 && !_cine.Playing;
            case 1:
                co.Left -= Dt;
                return co.Left <= 0;
            default:
                return w.Until!();
        }
    }

    // ---------------------------------------------------------------- helpers

    private void OpsAt(string text, float t)
    {
        _messages.Add(new("ops", text, t));
        Mark(3);
        Notify("MESSAGE");
    }

    private void Ops(string text)
    {
        _messages.Add(new("ops", text, _clock));
        Mark(3);
        if (_haveHandheld) Notify("MESSAGE");
    }

    private void You(string text)
    {
        _messages.Add(new("you", text, _clock));
        Mark(3);
    }

    private void TicketIn(string id, string title, string body)
    {
        _tickets.Add(new(id, title, body));
        Mark(0);
        if (_haveHandheld) Notify("TICKET #" + id);
    }

    private void CloseTicket(string id)
    {
        foreach (var t in _tickets)
            if (t.Id == id) t.Open = false;
        Mark(0);
    }

    private void DoJob(string id)
    {
        _jobs.Add(id);
        Sfx(id switch { "job_ups" => "relay", "job_mmr" => "click_m", _ => "creak" }, -6);
        ShowJobs();
        Mark(0);
        Toast("Small job closed", 4);
        if (_jobs.Count == 2 && _jobGhost == "")
        {
            // the last one is closed already, under your badge, a few minutes from now
            foreach (string other in Jobs.Keys)
                if (!_jobs.Contains(other)) _jobGhost = other;
            _jobGhostT = _clock + 9;
            ShowJobs();
            Run(SayLater(6, "All three of the small jobs show closed under 0417. Tidy. I had not got round to raising the third."));
        }
        SaveJobs();
    }

    private bool JobDone(string id) => _jobs.Contains(id) || _jobGhost == id;

    private void ShowJobs()
    {
        SetProp("job_ups_amber", !JobDone("job_ups"));
        SetProp("job_ups_green", JobDone("job_ups"));
        SetProp("job_mmr_loose", !JobDone("job_mmr"));
        SetProp("job_mmr_seated", JobDone("job_mmr"));
        SetProp("job_plant_wet", !JobDone("job_plant"));
    }

    private void AddNote(string id)
    {
        if (_notes.Contains(id)) return;
        _notes.Add(id);
        Mark(4);
    }

    private Entry LogLine(string text, string kind = "real", float t = -1)
    {
        var e = new Entry(t < 0 ? _clock : t, text, kind);
        _log.Add(e);
        Mark(2);
        return e;
    }

    private static string Line(string title, string result = "GRANTED") => $"{title,-15} {result}";

    private string DoorTitle(string id) => World.Doors[DoorIndex(id)].Title;

    /// <summary>Write a door into the log, ahead minutes in the future.</summary>
    private void Predict(string door, float ahead, string[]? alts = null, string title = "")
    {
        float b = _clock;
        if (_queue.Count > 0) b = Max(b, _queue[^1].T);
        float t = Floor(b + ahead);
        string name = title != "" ? title : DoorTitle(door);
        var e = LogLine(Line(name), "pred", t);
        _queue.Add(new(door, t, alts ?? [], e));
    }

    private void VoidQueue()
    {
        foreach (var p in _queue) p.Entry.Kind = "void";
        _queue.Clear();
    }

    private void Grant(IEnumerable<string> ids, bool on = true)
    {
        foreach (string id in ids) _granted[id] = on;
        RefreshDoors();
    }

    private void RefreshDoors()
    {
        foreach (string id in DoorIds)
        {
            string state = _granted.GetValueOrDefault(id) ? "green" : "red";
            if (_flags.Contains("epo")) state = "dead";
            SetDoorState(id, state);
        }
    }

    private void Beacon(bool on) => SetProp("b07_led", on);

    /// <summary>What you are meant to be doing, in one line, and where.</summary>
    private (string Text, Vector3? At) Goal()
    {
        Vector3 U(string id) => World.Uses[id].Centre;
        Vector3 D(string id) => World.Doors[DoorIndex(id)].Position;
        switch (_act)
        {
            case 1:
                return _step switch
                {
                    "badge_in" => ("Badge in through the mantrap", D("dock_mantrap")),
                    "to_security" => ("Security desk: pick up the handheld", U("handheld")),
                    "swap" => ("#4471   Zone A · Row K · rack 147", U("rack_a147")),
                    "return" => ("#4471   Security desk: the RETURNS bin", U("desk_bin")),
                    _ => ("", null)
                };
            case 2:
                if (_step is "to_hall_b" or "pulse" or "console")
                {
                    if (_flags.Contains("hot")) return ("#4473   Zone B · Row K · rack 07", U("rack_b07"));
                    if (_tickets.Count > 0 && _tickets[^1].Id == "4472") return ("#4472   Zone B · Row P · rack 07", null);
                }
                if (_step == "ups") return ("#4474   UPS room: breaker B2", U("breaker_b2"));
                if (_step == "to_desk2") return ("Security desk: the cameras", U("cctv"));
                break;
            case 3:
                if (_step == "fire_panel") return ("#4475   Zone A, far end: fire panel FP-A", U("fire_panel_a"));
                if (_step == "abort") return ("GAS ABORT   Zone A, corridor end, between the doors", U("abort_a"));
                if (_step == "chiller" && _tickets.Count > 0 && _tickets[^1].Id == "4476") return ("#4476   Chiller plant: restart CH-2", U("chiller2"));
                break;
            case 4:
                if (!_notes.Contains("note1")) return ("The CH-2 panel: something is taped inside", U("note1"));
                if (_room == "plenum")
                {
                    if (_flags.Contains("fibre") && !_flags.Contains("damper")) return ("Follow the lit fibre to damper P-7 and pull its release", U("damper_pull"));
                    return _flags.Contains("fibre") ? ("Follow the lit fibre", null) : ("Under the floor: find the hatch up to the meet-me room", U("hatch_m"));
                }
                if (!_flags.Contains("fibre"))
                    return _room == "mmr" ? ("Meet-me room: panel 7, port 12", U("panel7")) : ("Zone B, far end, rows I and J: the loose tile", U("hatch_b"));
                return ("Under the floor: follow the lit fibre", U("hatch_mmr"));
            case 5:
                if (!_flags.Contains("console7")) return ("Cage 7: the console", U("console7"));
                if (!_flags.Contains("epo")) return ("02:31   MANTRAP OUT   is already in the log", null);
                break;
        }
        return ("", null);
    }

    private string Objective() => _ended || _act == 0 ? "" : Goal().Text;

    private bool AllNotes() => _notes.Contains("note1") && _notes.Contains("note2") && _notes.Contains("note3");

    // ---------------------------------------------------------------- doors

    /// <summary>Called by a door when you badge it. Returns whether it opens.</summary>
    private bool OnBadge(DoorPlan door)
    {
        string id = door.Id;
        if (_flags.Contains("epo"))
            return id is not ("dock_mantrap" or "mantrap_corr");   // no power: inner doors fail open, the mantrap fails shut
        if (!_granted.GetValueOrDefault(id))
        {
            if (_act >= 4 && _flags.Add("denied_hint")) Toast("Revoked. Your badge opened this an hour ago.");
            return false;
        }
        if (_queue.Count > 0)
        {
            var p = _queue[0];
            if (id == p.Door)
            {
                // the log was right; if you were early, the clock agrees with the log anyway
                _clock = Max(_clock, p.T);
                p.Entry.Kind = "true";
                _queue.RemoveAt(0);
                Mark(2);
                AfterDoor(id);
                return true;
            }
            if (p.Alts.Contains(id))
            {
                if (!p.Warned)
                {
                    p.Warned = true;   // the building objects, once
                    return false;
                }
                _defy++;
                p.Entry.Kind = "void";
                _queue.RemoveAt(0);
                LogLine(Line(door.Title, "GRANTED  UNPREDICTED"));
                OnDefied();
                AfterDoor(id);
                return true;
            }
        }
        LogLine(Line(door.Title));
        AfterDoor(id);
        return true;
    }

    private void OnDefied()
    {
        Sfx("stall", -6);
        Run(Flicker(), false);
        if (_defy == 1) Run(SayLater(4, "Your badge just took a door the system did not expect. It has flagged it. I have never seen that flag before."));
        else if (_defy == 2) Run(SayLater(4, "It flagged you again. Whatever you are doing, it does not like it."));
    }

    private IEnumerator<W> SayLater(float secs, string text)
    {
        yield return W.Play(secs);
        Ops(text);
    }

    private IEnumerator<W> Flicker()
    {
        for (int i = 0; i < 3; i++)
        {
            _dim = .25f;
            yield return W.Real(.07f);
            _dim = 1;
            yield return W.Real(.09f);
        }
    }

    private void AfterDoor(string id)
    {
        if (_act == 2 && _flags.Contains("console_b") && id is "hall_b1" or "hall_b2") _flags.Add("left_b");
        if (_act == 5 && id == "mantrap_corr" && _flags.Contains("console7")) _flags.Add("comply");
    }

    // ---------------------------------------------------------------- using things

    /// <summary>The words under the reticle. An empty string means there is nothing to do here.</summary>
    private string PromptFor(string id)
    {
        if (Jobs.TryGetValue(id, out var job)) return _act < 2 || JobDone(id) ? "" : job[2];
        return id switch
        {
            "handheld" => _haveHandheld ? "" : "Pick up the handheld and the spare drive",
            "rack_a147" => _step == "swap" ? "Swap the failed drive" : "",
            "desk_bin" => _step == "return" ? "Drop the dead drive in returns" : "",
            "handover" => _notes.Contains("handover") ? "" : "Take the handover sheet",
            "ups_log" => _notes.Contains("ups_log") ? "" : "Take the breaker log",
            "cctv" => _haveHandheld ? "Watch the cameras" : "",
            "rack_b07" => _act >= 2 && !_flags.Contains("epo") ? "Plug in the console cable" : "",
            "breaker_b2" => _step == "ups" ? "Reset breaker B2" : "",
            "fire_panel_a" => _step == "fire_panel" ? "Acknowledge fire panel FP-A" : "",
            "abort_a" => _step == "abort" ? "Hold the gas abort" : "",
            "chiller2" => _step == "chiller" ? "Restart CH-2" : "",
            "note1" => _act >= 4 && !_notes.Contains("note1") ? "Take what is taped inside the panel" : "",
            "note2" => _notes.Contains("note2") ? "" : "Read the note",
            "note3" => _notes.Contains("note3") ? "" : "Pick up the badge",
            "hatch_b" => _act >= 4 ? "Lift the loose floor tile" : "",
            "hatch_h_up" => "Climb up into Zone B",
            "hatch_m" => "Climb up into the meet-me room",
            "hatch_c" => "Climb up",
            "hatch_mmr" or "hatch_cage" => "Climb down under the floor",
            "panel7" => _flags.Contains("fibre") ? "" : "Clip the fault locator on port 12",
            "damper" => _flags.Contains("damper") ? "Close damper P-7" : "Open damper P-7",
            "damper_pull" => _flags.Contains("damper") ? "" : _flags.Contains("fibre") ? "Pull the damper release" : "Damper P-7 release",
            "console7" => _act >= 5 ? "Use the console" : "",
            "cage_gate" => _act >= 5 && !_flags.Contains("gate") && InCage(_feet) ? "Unbolt the mesh panel" : "",
            "epo_b" => _flags.Contains("epo") ? "" : "Emergency power off · Zone B",
            "dock_shutter" => "Raise the shutter",
            _ => ""
        };
    }

    private void OnUse(string id)
    {
        if (_ended || _busy || PromptFor(id) == "") return;
        if (Jobs.ContainsKey(id))
        {
            DoJob(id);
            return;
        }
        switch (id)
        {
            case "handheld":
                _haveHandheld = true;
                SetProp("handheld", false);
                Sfx("tone");
                HandheldHints();
                Run(SayLater(16, "Housekeeping. Zone A-2 is the door straight across the corridor from the security office. Row K is one aisle to your right once you are inside. The row letters hang over every aisle. You should not need Zone B tonight."));
                Ops("Evening, 0417. Operations desk here, remote as always. You are the only one on site tonight. One ticket in the queue, should be a quiet shift.");
                TicketIn("4471", "Failed drive, Zone A", "Zone A · Row K · rack 147, drive bay 3. Swap it for the spare and bring the dead one back to RETURNS at the security desk. Row K is in the aisle between the two doors, near the corridor end. It is showing an amber fault light.");
                _step = "swap";
                break;
            case "rack_a147":
                Run(SwapDrive(), false);
                break;
            case "desk_bin":
                CloseTicket("4471");
                Sfx("relay");
                Run(ChangeAct(2), false);
                break;
            case "cctv":
                UseCctv();
                break;
            case "handover":
            case "ups_log":
                AddNote(id);
                SetProp(id, false);
                Sfx("paper", -6);
                ShowScreen(id == "handover" ? "HANDOVER SHEET · saved to the handheld" : "BREAKER LOG · saved to the handheld", Notes[id]);
                break;
            case "rack_b07":
                ConsoleB();
                break;
            case "breaker_b2":
                ResetBreaker();
                break;
            case "fire_panel_a":
                FirePanel();
                break;
            case "abort_a":
                Run(AbortGas(false), true);
                break;
            case "chiller2":
                Sfx("breaker", 0);
                SetProp("chiller_led:amber", false);
                SetProp("chiller_led:green", true);
                CloseTicket("4476");
                Run(ChangeAct(4), false);
                break;
            case "note1":
                AddNote("note1");
                _haveLifter = true;
                SetProp("note1", false);
                ReadNote("note1", "A note, and a floor-tile lifter.");
                break;
            case "note2":
            case "note3":
                AddNote(id);
                SetProp(id, false);
                ReadNote(id, "");
                break;
            case "hatch_b":
                if (!_haveLifter)
                    Toast("The tile rocks under your boot, but you cannot get a grip on it without a lifter.");
                else
                {
                    Sfx("tile");
                    Run(Hatch("plenum_h"), false);
                }
                break;
            case "hatch_h_up": Run(Hatch("hall_b_hatch"), false); break;
            case "hatch_m": Run(Hatch("mmr_hatch"), false); break;
            case "hatch_mmr": Run(Hatch("plenum_m"), false); break;
            case "hatch_cage": Run(Hatch("plenum_c"), false); break;
            case "hatch_c":
                if (_act < 5) Run(ChangeAct(5), false);
                else Run(Hatch("cage"), false);
                break;
            case "panel7":
                _flags.Add("fibre");
                SetFibre(true);
                Sfx("beep");
                Toast("Port 12 lights up red. Under the floor, one fibre is glowing.");
                break;
            case "damper_pull":
                if (!_flags.Contains("fibre"))
                {
                    // the way on stays shut until the meet-me room has been found
                    Sfx("tick", -4);
                    Toast("The release will not move. A tag on it reads: INTERLOCKED · MEET-ME ROOM · PANEL 7.", 7);
                    return;
                }
                _flags.Add("damper");
                SetDamper(true);
                Sfx("breaker", -6);
                Toast("The damper drops open. The fibre runs on through it.");
                break;
            case "damper":
                if (!_flags.Remove("damper")) _flags.Add("damper");
                SetDamper(_flags.Contains("damper"));
                Sfx("breaker", -6);
                Toast(_flags.Contains("damper") ? "Something heavy moves under the floor." : "The damper closes.");
                break;
            case "console7":
                Console7();
                break;
            case "cage_gate":
                _flags.Add("gate");
                SetProp("cage_gate", false);
                Sfx("tile", -3);
                break;
            case "epo_b":
                Epo();
                break;
            case "dock_shutter":
                if (_flags.Contains("epo")) Run(Ending(_defy >= 2 ? "defy" : "defy_logged"), false);
                else Toast("The shutter is interlocked with the door log. It does not move.");
                break;
        }
    }

    private void ReadNote(string id, string lead)
    {
        Sfx("paper", -6);
        string text = Notes[id];
        if (lead != "") text = lead + "\n\n" + text;
        ShowScreen("NOTE · saved to the handheld", text);
    }

    private IEnumerator<W> Hatch(string spot)
    {
        _busy = true;
        Sfx("hatch", -4);
        foreach (var w in Blink(() => Teleport(spot), .25f)) yield return w;
        _busy = false;
    }

    private void SetDamper(bool open)
    {
        SetProp("damper", !open);
    }

    private void SetFibre(bool on)
    {
        SetProp("fibre:lit", on);
        SetProp("fibre:dark", !on);
    }

    // ---------------------------------------------------------------- acts

    private void NewGame()
    {
        _defy = _caughtN = 0;
        _notes.Clear();
        _jobs.Clear();
        _jobGhost = "";
        BeginAct(1, true);
        Run(Opening(), false);
    }

    /// <summary>Start the night at act n. Whatever the earlier acts would have handed you is in your pocket already.</summary>
    private void StartAt(int n)
    {
        _defy = _caughtN = 0;
        _notes.Clear();
        _jobs.Clear();
        _jobGhost = "";
        if (n >= 5) _notes.AddRange(["label", "note1", "note2", "note3"]);
        BeginAct(n, true);
        Run(StartPlay(), false);
    }

    private IEnumerator<W> Opening()
    {
        _fade = 1;
        PlayShots(OpeningShots());
        yield return W.When(() => !_cine.Playing);
        foreach (var w in FadeTo(0, .9f)) yield return w;
        OnPlayBegins();
    }

    private IEnumerator<W> StartPlay()
    {
        _fade = 1;
        foreach (var w in FadeTo(0, .9f)) yield return w;
        OnPlayBegins();
    }

    /// <summary>Move to the next act where you stand: the frame closes, a short scene plays, the clock moves on.</summary>
    private IEnumerator<W> ChangeAct(int n)
    {
        _busy = true;
        Sfx("swell", -2);
        foreach (var w in FadeTo(1, .5f)) yield return w;
        BeginAct(n, false);
        var shots = ActShots(n);
        if (shots.Count == 0) yield return W.Real(1.2f);
        else
        {
            PlayShots(shots);
            yield return W.When(() => !_cine.Playing);
            WorldForAct(n);
        }
        ActCard(n, ActName[n]);
        foreach (var w in FadeTo(0, .8f)) yield return w;
        _busy = false;
    }

    /// <summary>Start an act. With fresh the whole building is put into the state that act begins in.</summary>
    private void BeginAct(int n, bool fresh)
    {
        _gen++;
        _act = n;
        _ended = false;
        _countdown = -1;
        VoidQueue();
        _clock = ActClock[n];
        _banner = "";
        _alarm = false;
        _silenced = false;
        SaveCheckpoint();
        if (fresh) Restore(n);
        switch (n)
        {
            case 1:
                _step = "badge_in";
                Grant(DoorIds, false);
                Grant(["dock_mantrap", "mantrap_corr", "security", "hall_a1", "hall_a2"]);
                LogLine(Line("STAFF GATE"), "real", 1318);
                Toast("22:00. Badge in through the mantrap.", 8);
                break;
            case 2:
                _step = "to_hall_b";
                Grant(["hall_b1", "hall_b2"]);
                Run(Act2());
                break;
            case 3:
                _step = "cctv";
                _flags.Add("log");
                Grant(["ups"], false);
                Run(WatchCameras());
                break;
            case 4:
                _step = "note1";
                Run(Act4());
                break;
            case 5:
                _step = "cage";
                Grant(DoorIds, false);
                Grant(["security", "hall_b1", "hall_b2", "chillers"]);
                _flags.Add("fibre");
                _flags.Add("damper");
                Teleport("cage");
                Toast("NO SERVICE", 5);
                _messages.Add(new("ops", "0417, are you still there? Your badge has stopped moving.", _clock));
                break;
        }
        WorldForAct(n);
        ActCard(n, ActName[n]);
    }

    /// <summary>What the building looks like when act n begins.</summary>
    private void WorldForAct(int n)
    {
        SetHallLit(false, n <= 3);
        SetHallLit(true, n <= 3);
        _hallDead[0] = _hallDead[1] = false;
        SetProp("cage_light", true);
        foreach (string id in new[] { "corridor", "dock", "mantrap", "mmr", "ups", "chillers" }) SetRoomLit(id, n <= 3);
        SetRoomLit("security", true);
        SetProp("fault_led", n == 1);
        SetProp("breaker_led", n <= 2);
        Beacon(n == 2 && _flags.Contains("hot") && !_flags.Contains("b_cleared"));
        SetProp("handheld", !_haveHandheld);
        ShowJobs();
        foreach (string id in new[] { "note1", "handover", "ups_log", "note2", "note3" }) SetProp(id, !_notes.Contains(id));
        foreach (string hid in new[] { "hatch_b", "hatch_mmr", "hatch_cage" }) OpenHatch(hid, false);
        SetDamper(_flags.Contains("damper"));
        SetFibre(_flags.Contains("fibre"));
        _pulseZ = -100;
        _pulseGain = 0;
        SetProp("cage_gate", !_flags.Contains("gate"));
        _figActive = n >= 4;
        FigureReset();
        _torchFlicker = 0;
        RefreshDoors();
    }

    private void OpenHatch(string id, bool open)
    {
        SetProp(id + ":open", open);
        SetProp(id + ":shut", !open);
    }

    /// <summary>Rebuild the handheld's history for a game that starts at act n.</summary>
    private void Restore(int n)
    {
        _flags.Clear();
        _log.Clear();
        _tickets.Clear();
        _messages.Clear();
        _haveHandheld = n >= 2;
        _haveLifter = _notes.Contains("note1");
        if (n == 1) _notes.Clear();
        else if (!_notes.Contains("label")) _notes.Insert(0, "label");
        foreach (string d in DoorIds) Shut(d);
        var past = new (float, string)[]
        {
            (1318, "STAFF GATE"), (1321, "MANTRAP"), (1323, "SECURITY DESK"), (1331, "ZONE A-1"), (1352, "SECURITY DESK"),
            (1396, "ZONE B-1"), (1421, "ZONE B-2"), (1425, "UPS ROOM"), (1440, "SECURITY DESK"),
            (1481, "ZONE A-1"), (1498, "ZONE A-2"), (1502, "CHILLER PLANT"),
        };
        int upto = new[] { 0, 0, 5, 9, 12, 12 }[n];
        for (int i = 0; i < upto; i++) LogLine(Line(past[i].Item2), i < 6 ? "real" : "true", past[i].Item1);
        var old = new[] { ("4471", "Failed drive, Zone A"), ("4472", "Link down, Zone B P-07"), ("4473", "High temperature, Zone B"),
            ("4474", "Breaker B2, UPS room"), ("4475", "Fire panel FP-A"), ("4476", "Chiller CH-2 tripped") };
        int closed = new[] { 0, 0, 1, 4, 6, 6 }[n];
        for (int i = 0; i < closed; i++) _tickets.Add(new(old[i].Item1, old[i].Item2, "") { Open = false });
        if (n >= 3)
        {
            _flags.Add("log");
            _flags.Add("console_b");
        }
        if (n >= 5)
        {
            _flags.Add("fibre");
            _flags.Add("damper");
        }
        if (n >= 4)
        {
            SetProp("chiller_led:amber", false);
            SetProp("chiller_led:green", true);
        }
        _unread.Clear();
        Teleport(new[] { "", "dock", "desk", "desk", "chillers", "cage" }[n]);
    }

    private IEnumerator<W> Act2()
    {
        yield return W.Play(3);
        TicketIn("4472", "Link down, Zone B P-07", "Zone B · Row P · rack 07: link down on port 47. Reseat the fibre.");
        yield return W.Play(7);
        Ops("Row P? Zone B stops at row N on my plan. Do not go looking for it. Same row as the label on that dead drive, though. Leave it with me.");
        yield return W.Play(9);
        Sfx("chime", -6);
        _flags.Add("hot");
        Beacon(true);
        TicketIn("4473", "High temperature, Zone B", "HIGH TEMP alarm, Zone B. Plug your console cable into Row K · rack 07 and read what it says. Row K is in the aisle between the two doors, a few racks in from the corridor end. The rack is showing an amber fault light.");
    }

    private IEnumerator<W> Act4()
    {
        Grant(DoorIds, false);
        Grant(["security", "hall_b1", "hall_b2", "chillers"]);
        Shut("chillers");
        Sfx("breaker", -3);
        yield return W.Play(4);
        Ops("Your badge just dropped off every zone except Zone B. I did not do that. And I have lost you on the cameras.");
        Predict("hall_b2", 6, ["hall_b1"]);
        yield return W.Play(10);
        Ops("There is a line in your log for Zone B, east door. Six minutes from now. I would like to know who is writing those.");
        yield return W.Play(28);
        OpsAt("Good shift, 0417. Badge logged out at the mantrap. Get some sleep.", 1591);
        yield return W.Play(7);
        Ops("I did not send that. Look at the time on it. I am going to stop typing for a while.");
    }

    // ---------------------------------------------------------------- act 1

    private IEnumerator<W> SwapDrive()
    {
        _busy = true;
        _frozen = true;
        Sfx("swap");
        yield return W.Real(1.7f);
        _frozen = false;
        _busy = false;
        SetProp("fault_led", false);
        AddNote("label");
        _step = "return";
        Toast("The new drive spins up. The dead one has an asset label for Zone B, row P. It is in your notes.", 8);
        Run(SayLater(13, "Marsh had your shift until three weeks ago. Stopped coming in, never handed the badge back. The agency took a while to find you."));
        Run(SayLater(6, "Rebuild has started. Drop the dead drive in RETURNS at the security desk and I will close the ticket."));
    }

    // ---------------------------------------------------------------- act 2

    private IEnumerator<W> PulseEvent()
    {
        _step = "pulse";
        Sfx("stall", -3);
        float z = AisleLen;
        for (float t = 0; t < 9; t += Dt)
        {
            float pz = _feet.Z;
            if (t < 2.6f)
            {
                // it runs down the row toward you
                float k = t / 2.6f;
                z = float.Lerp(AisleLen, pz, k * k * (3 - 2 * k));
                _pulseGain = 1;
            }
            else if (t < 7.5f)
            {
                // and stops level with you. Move, and it moves.
                z = float.Lerp(z, pz, .06f);
                _pulseGain = 1;
            }
            else _pulseGain = 1 - (t - 7.5f) / 1.5f;
            _pulseZ = z;
            yield return W.Frame;
        }
        _pulseZ = -100;
        _pulseGain = 0;
        if (_step == "pulse")
        {
            _step = "console";
            You("Every status light in the aisle went out and came back, one rack at a time. It stopped next to me.");
            Run(SayLater(5, "Nothing in my logs. Nothing ran. Plug in at K-07 and read me what the console says."));
        }
    }

    private void ConsoleB()
    {
        const string title = "CONSOLE · hb-k07 · Zone B row K rack 07";
        if (_act != 2 || _flags.Contains("b_cleared"))
        {
            ShowScreen(title, "hb-k07-con> show status\n  inlet temp     21.3 C\n  fans           6/6\n  alarms         none\n  port 47        hb-p07   up   [CAGE 7]");
            return;
        }
        Sfx("beep", -6);
        ConsoleBMenu("hb-k07-con>\n  console cable connected. 9600 8N1.");
    }

    private void ConsoleBMenu(string text)
    {
        var choices = new List<(string, Action)>
        {
            ("show status", () => ConsoleBMenu("hb-k07-con> show status\n  inlet temp     21.4 C     alarm threshold 32.0 C\n  fans           6/6\n  HIGH TEMP raised by    hb-p07\n  hb-p07                 no such rack in inventory")),
            ("show link partners", () => ConsoleBMenu("hb-k07-con> show link partners\n  port 1    hb-k06     up    211 d\n  port 2    hb-k08     up    211 d\n  port 47   hb-p07     up   1123 d    [CAGE 7]\n  CAGE 7                no such location in inventory")),
            ("show door log, badge 0417", ConsoleBLog),
        };
        if (_flags.Contains("console_b")) choices.Add(("clear the temperature alarm", ConsoleBClear));
        ShowScreen("CONSOLE · hb-k07 · Zone B row K rack 07", text, choices);
    }

    private string LogTail(int n, Func<Entry, bool> amber)
    {
        var lines = _log.OrderBy(e => e.T).ToList();
        var text = new System.Text.StringBuilder();
        foreach (var e in lines.Skip(Math.Max(0, lines.Count - n)))
        {
            string l = $"  {Clock(e.T)}  {e.Text}";
            text.Append(amber(e) ? $"[color=#ffb347]{l}[/color]\n" : l + "\n");
        }
        return text.ToString();
    }

    private void ConsoleBLog()
    {
        if (_flags.Add("console_b"))
        {
            _flags.Add("log");
            Predict("hall_b2", 6, ["hall_b1"]);
            Predict("ups", 4);
            Run(SayLater(9, "I have pushed the door log to your handheld. Two of those lines have not happened yet. Tell me that is a clock fault."));
        }
        ConsoleBMenu("hb-k07-con> show door log badge 0417\n" + LogTail(8, e => e.Kind == "pred") + $"\n  system time    {Clock(_clock)}");
    }

    private void ConsoleBClear()
    {
        _flags.Add("b_cleared");
        Beacon(false);
        CloseTicket("4473");
        CloseTicket("4472");
        Grant(["ups"]);
        _step = "ups";
        ShowScreen("CONSOLE · hb-k07 · Zone B row K rack 07", "hb-k07-con> clear alarm\n  HIGH TEMP cleared.\n  note: alarm source hb-p07 is not in inventory. Nothing was hot.");
        TicketIn("4474", "Breaker B2, UPS room", "UPS room, panel B: breaker B2 has tripped. Reset it by hand. Your badge has the UPS room for tonight.");
    }

    private void ResetBreaker()
    {
        Sfx("breaker");
        SetProp("breaker_led", false);
        CloseTicket("4474");
        Run(Flicker(), false);
        _step = "to_desk2";
        Predict("security", 5);
        Run(SayLater(4, "B2 is back. Come to the security desk and look at the cameras for me. I want a second pair of eyes on something."));
    }

    // ---------------------------------------------------------------- act 3

    private void UseCctv()
    {
        if (_step == "to_desk2")
        {
            Run(ChangeAct(3), false);
            return;
        }
        OpenCctv();
    }

    private IEnumerator<W> WatchCameras()
    {
        // camera 4 shows a technician with a torch in Zone B. The badge on the overlay is yours.
        yield return W.When(() => !_cine.Playing && _fade < .5f);
        OpenCctv(3);
        _twinOn = true;
        _twinPos = new(HallBX, 0, 13);
        _twinLook = 0;
        _cctvTag = "BADGE 0417 · IN ROOM";
        for (float t = 0; t < 7 && _cctvOpen; t += Dt)
        {
            _twinPos.Z -= Dt * .7f;
            yield return W.Frame;
        }
        // it stops, and looks up at the camera
        _twinLook = .5f;
        yield return W.Real(1.6f);
        _cctvStatic = 1;
        _cctvTag = "SIGNAL LOST";
        _staticOn = _cctvOpen;
        _twinOn = false;
        Ops("No. There is nobody else badged in tonight. Why do you ask?");
        yield return W.Real(2.5f);
        You("Is anyone else on site?");
        _flags.Add("cams_done");
        if (!_cctvOpen) OnCctvClosed();
    }

    private void OnCctvClosed()
    {
        _twinOn = false;
        if (_act == 3 && _step == "cctv" && _flags.Contains("cams_done"))
        {
            _step = "fire_panel";
            Sfx("chime", -6);
            TicketIn("4475", "Fire panel FP-A", "Fire panel FP-A reports a fault. It is on the south wall at the far end of Zone A. Acknowledge it at the panel.");
            Predict("hall_a1", 5, ["hall_a2"]);
        }
    }

    private void FirePanel()
    {
        _step = "abort";
        _countdown = 56 - 4 * _defy;
        SetHallLit(false, false);
        Sfx("breaker", -4);
        _alarm = true;
        Toast("FP-A: NO FAULT. PRE-DISCHARGE STARTED. The abort station is on the north wall, between the doors.", 9);
    }

    private IEnumerator<W> AbortGas(bool byItself)
    {
        _countdown = -1;
        _banner = "";
        _alarm = false;
        CloseTicket("4475");
        _step = "chiller";
        Grant(["chillers"]);
        if (!byItself)
        {
            Sfx("beep");
            Predict("hall_a2", 4, ["hall_a1"]);
        }
        Predict("chillers", 4);
        yield return W.Play(2.5f);
        Ops(byItself ? "Suppression aborted itself at zero. Then the cameras came back and you were on the floor of the security office." : "That was not me. I have not touched suppression.");
        yield return W.Play(2.5f);
        You(byItself ? "What happened?" : "Did you trigger that?");
        yield return W.Play(5);
        TicketIn("4476", "Chiller CH-2 tripped", "CH-2 tripped on the suppression signal. Restart it at its local panel in the chiller plant, east end of the corridor.");
    }

    // ---------------------------------------------------------------- act 5 and the endings

    private void Console7()
    {
        if (_flags.Add("console7"))
        {
            _clock = Max(_clock, 1573);
            Grant(DoorIds);
            Grant(["dock_corr", "mmr"], false);
            SetRoomLit("corridor", true);
            SetRoomLit("mantrap", true);
            Predict("mantrap_corr", 18, [], "MANTRAP OUT");
            _queue[0].Entry.Text = Line("MANTRAP OUT", "NO RECORD");
        }
        Console7Menu("c7-con> tail door log badge 0417\n" + LogTail(7, e => e.Kind is "pred" or "true" or "ghost")
            + $"  -- end of log --\n\n  system time    {Clock(_clock)}");
    }

    private void Console7Menu(string text)
    {
        var choices = new List<(string, Action)>
        {
            ("show model", () => Console7Menu($"c7-con> show model\n  tenant       [withheld]\n  inputs       door log, cameras, power, cooling, suppression\n  target       next door, next minute, per badge\n  controls     lighting, access zones, cooling, suppression, clocks\n  objective    minimise prediction error\n  method       predict. where a prediction fails, act until it holds.\n\n  error, badge 0417, tonight      {ErrorText()}")),
            ("show subjects", () => Console7Menu($"c7-con> show subjects\n  0388  MARSH D    21 nights   error 0.0 %    status RESIDENT\n  0417  (you)       1 night    error {ErrorText()}    status OPEN\n\n  final entry for 0417      02:31  MANTRAP OUT  NO RECORD\n  final entry for 0388      [edited at this console]")),
        };
        if (AllNotes())
            choices.Add(("take the chair", () =>
            {
                CloseScreen();
                Run(Ending("stay"), false);
            }));
        ShowScreen("CONSOLE · c7 · CAGE 7", text, choices);
    }

    private string ErrorText() => $"{_defy * 3.1f + _caughtN * .4f:0.0} %";

    private void Epo()
    {
        if (!_flags.Contains("console7"))
        {
            Toast("The cover is sealed with a numbered tag. You have no reason to break it. Yet.");
            return;
        }
        _flags.Add("epo");
        VoidQueue();
        Sfx("powerdown");
        _silenced = true;
        _hallDead[1] = true;
        SetHallLit(true, false);
        SetProp("cage_light", false);
        foreach (string id in new[] { "corridor", "mantrap", "dock", "mmr", "ups", "chillers" }) SetRoomLit(id, false);
        _figActive = false;
        RefreshDoors();
        Run(EpoAfter());
    }

    private IEnumerator<W> EpoAfter()
    {
        yield return W.Play(6);
        Toast("Zone B is dark. For the first time tonight, the building is quiet. The mantrap has no power. The loading dock has a hand chain.", 10);
    }

    private IEnumerator<W> Ending(string kind)
    {
        if (_ended) yield break;
        _ended = true;
        _gen++;
        _endingKind = kind;
        SawEnding(kind);
        string[] lines = kind switch
        {
            "comply" =>
            [
                "[color=#ffb347]02:31  MANTRAP OUT[/color]",
                "You leave at the logged time. Nothing is recorded. You drive home and you sleep.",
                "",
                "[color=#ffb347]21:58  STAFF GATE      GRANTED\n22:01  MANTRAP         GRANTED\n22:03  SECURITY DESK   GRANTED\n22:11  ZONE A-1        GRANTED[/color]",
                "",
                "Tomorrow night is already written.",
                "ENDING 1 OF 3 · COMPLY",
            ],
            "defy" => ["02:31", "Outside it is getting light. The car park is empty except for your car.", "", "No entry is written.", "", "ENDING 2 OF 3 · DEFY"],
            "defy_logged" =>
            [
                "Outside it is getting light. The handheld buzzes once in your pocket.",
                "",
                "[color=#ffb347]02:31  LOADING DOCK    GRANTED[/color]",
                "",
                "You went everywhere it said tonight. It had this door too.",
                "ENDING 2 OF 3 · DEFY, AS LOGGED",
            ],
            _ =>
            [
                "[color=#ffb347]22:00  0431  STAFF GATE      GRANTED\n22:02  0431  MANTRAP         GRANTED[/color]",
                "",
                "Somebody starts the night shift tomorrow. You already know which doors they will open.",
                "",
                "ENDING 3 OF 3 · STAY",
            ],
        };
        if (kind == "comply") _clock = 1591;
        _alarm = false;
        _handheldUp = false;
        CloseScreen();
        foreach (var w in FadeTo(1, .7f)) yield return w;
        PlayShots(EndingShots(kind));
        yield return W.When(() => !_cine.Playing);
        _endingLines = lines;
    }

    // ---------------------------------------------------------------- being caught

    /// <summary>Not a game over: the frame closes, you wake at the security desk, the clock has moved on,
    /// and the log has gained an entry you did not make.</summary>
    private IEnumerator<W> Caught(string reason)
    {
        if (_busy || _ended) yield break;
        _busy = true;
        _caughtN++;
        _countdown = -1;
        _banner = "";
        _alarm = false;
        CloseScreen();
        if (reason == "figure")
            foreach (var w in Held()) yield return w;
        Sfx("thump");
        _noise = 1;
        void Wake()
        {
            if (reason == "figure") FigureRelease();
            Teleport("desk");
            _noise = 0;
            FigureReset();
            float cap = ActCap[_act];
            if (_queue.Count > 0) cap = Min(cap, _queue[0].T);
            _clock = Min(_clock + 11, cap);
            LogLine(Line("SECURITY DESK"), "ghost");
            _wake = 1;
            _hold = true;
        }
        foreach (var w in Blink(Wake, 2.2f, 1.4f)) yield return w;
        yield return W.Real(2.6f);
        _hold = false;
        _busy = false;
        Toast("You are on the floor of the security office. The door log says you walked here.", 8);
        if (reason == "gas") Run(AbortGas(true));
    }

    /// <summary>The two seconds before the frame closes, when the figure has you.</summary>
    private IEnumerable<W> Held()
    {
        _hold = true;
        _handheldUp = false;
        FigureGrab();
        Sfx("sting_caught", -2);
        var face = Face(_figPos + new Vector3(0, 1.45f, 0), .16f);
        while (face.MoveNext()) yield return face.Current;
        bool lamp = _torch || _battery > .05f;
        _torch = lamp;
        for (float t = 0; t < 1.7f; t += Dt)
        {
            _torchFlicker = Math.Clamp(t / 1.1f, 0, 1);
            _noise = Math.Clamp((t - 1) / .7f, 0, 1) * .6f;
            if (t > 1.25f) _torch = false;
            yield return W.Frame;
        }
        _torchFlicker = 0;
    }

    // ---------------------------------------------------------------- every tick

    private void OnRoom(string now, string before)
    {
        if (_ended) return;
        if (_act == 1 && _step == "badge_in" && now == "corridor")
        {
            _step = "to_security";
            Toast("Pick up the handheld at the security desk.", 7);
        }
        if (now == "hall_b" && _act >= 4)
        {
            FigureBackOff();
            if (!_flags.Contains("epo")) Hint("crouch", "CTRL   crouch.  Walk, do not jog.", () => _crouch, 12);
        }
        if (now is "hall_a" or "hall_b" && _haveHandheld) Hint("jog", "SHIFT   jog", () => _jog, 12);
        if (_act == 5 && _flags.Contains("comply") && now == "mantrap") Run(Ending("comply"), false);
    }

    private void StoryTick()
    {
        if (_ended) _endingAge += _endingLines != null ? Dt : 0;
        if (_act == 0 || _ended) return;
        // the clock: four times real speed, and never past the next line the log has written
        float cap = ActCap[_act];
        if (_queue.Count > 0) cap = Min(cap, _queue[0].T);
        if (_clock < cap && !_cine.Playing) _clock = Min(cap, _clock + Dt * 4 / 60);

        var p = _feet;
        if (_room != "" && _started && !_torch && (_room == "plenum" || !RoomLit(_room)))
            Hint("torch", "F   torch", () => _torch, 25);

        if (_act == 2 && _step == "to_hall_b" && _room == "hall_b" && Abs(p.X - HallBX) < 1.2f && p.Z > 1.5f && _flags.Contains("hot"))
            Run(PulseEvent());

        if (_act == 3 && _step == "fire_panel" && _room == "hall_a")
        {
            // the strip lights go out one bay at a time behind you
            _stripT -= Dt;
            if (_stripT <= 0)
            {
                foreach (var s in World.Strips)
                {
                    if (s.HallB) continue;
                    int i = World.Strips.IndexOf(s);
                    bool mine = Abs(p.X - s.X) < 1.4f;
                    if (_stripOn[i] && (mine && s.Z < p.Z - 3.4f || !mine && p.Z > 9 && s.Z < p.Z))
                    {
                        SetStrip(i, false);
                        Sfx("tick", -2, new Vector3(s.X, 3, s.Z));
                        _stripT = .4f;
                        break;
                    }
                }
            }
        }

        if (_countdown > 0)
        {
            _countdown -= Dt;
            _banner = $"GAS DISCHARGE IN  {(int)Ceiling(_countdown):00}";
            if (_countdown <= 0) Run(Caught("gas"), false);
        }

        if (_room == "ups")
        {
            _relayT -= Dt;
            if (_relayT <= 0)
            {
                _relayT = 1.5f + _rng.NextSingle() * 4.5f;
                Sfx("relay", -14);
            }
        }

        // the torch does not like Cage 7 equipment
        float nearCage = 0;
        if (_room == "hall_b" && !_flags.Contains("epo"))
        {
            float d = new Vector2(p.X - (HallBX + 6), p.Z - (ConsoleZ + .3f)).Length();
            nearCage = Math.Clamp(1 - (d - 4) / 7, 0, 1);
        }
        if (!_busy) _torchFlicker = nearCage * .8f;
    }

    // ---------------------------------------------------------------- teaching the controls

    private bool _started;

    /// <summary>Once the opening is over and you can move. Each control appears the first time it is useful.</summary>
    private void OnPlayBegins()
    {
        _started = true;
        Hint("look", "MOUSE   look around", () => _turned > 1.2f);
        Hint("walk", "W  A  S  D   walk", () => _walked > 2.5f);
        if (_act == 1 && _step == "badge_in")
            Hint("use", "E   use what the dot is on.  Badge the reader beside the door.", () => _step != "badge_in");
        if (_haveHandheld) HandheldHints();
    }

    private void HandheldHints()
    {
        Hint("pda", "Q   raise the handheld", () => _handheldUp);
        Hint("page", "TAB or R   next page   ·   Q   put it away", () => !_handheldUp, 25);
    }
}
