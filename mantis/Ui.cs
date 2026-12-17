using System.Numerics;
using Mantis.Game;
using static Mantis.Game.PlayerButtons;
using static System.MathF;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>
/// Everything on the glass: toasts, the objective line, control hints, the handheld, the
/// consoles, the security cameras, the act cards, fades and cutscenes. All of it is game
/// state, so a replay shows the same screen at the same tick.
/// </summary>
public sealed partial class ProjectGame
{
    public static readonly string[] Pages = ["TICKETS", "PLAN", "DOOR LOG", "MESSAGES", "NOTES"];

    private string _toast = "", _notify = "", _banner = "", _card = "";
    private float _toastT, _notifyT, _cardT, _fade, _fadeTarget, _fadeSpeed, _lid, _cellsShown, _goalT;
    private bool _handheldUp, _alarm, _silenced, _cctvOpen, _twinOn;
    private int _page, _cctvCam;
    private float _cctvStatic, _twinLook;
    private Vector3 _twinPos;
    private string _cctvTag = "";
    private readonly HashSet<int> _unread = [];
    private string[]? _endingLines;
    private readonly List<(string Id, string Keys, Func<bool> Until, float Max)> _hints = [];
    private readonly HashSet<string> _hintSeen = [];
    private float _hintT;
    private string _hintNow = "";
    private float _moveYWas;

    public sealed class Terminal
    {
        public bool Open;
        public string Title = "", Text = "";
        public List<(string Label, Action Run)> Choices = [];
        public int Focus;
    }

    private readonly Terminal _terminal = new();

    public sealed record Shot(Vector3 From, Vector3 To, Vector3 Look, float Secs, string Text,
        Action? Start = null, Action<float>? Tick = null, float Fov = 50)
    {
        public Vector3 LookTo { get; init; } = Look;
    }

    public sealed class CineState
    {
        public bool Playing;
        public List<Shot> Shots = [];
        public int Index;
        public float T, Age, Bar, Secs;
        public bool Skip;
        public string Caption = "";
        public Vector3 Eye, At;
        public float Fov = 50;
    }

    private readonly CineState _cine = new();

    private void ResetUi()
    {
        _toast = _notify = _banner = _card = _cctvTag = _hintNow = "";
        _toastT = _notifyT = _cardT = _fade = _fadeTarget = _lid = _cellsShown = _goalT = _hintT = _cctvStatic = _twinLook = _moveYWas = 0;
        _fadeSpeed = 1;
        _handheldUp = _alarm = _silenced = _cctvOpen = _twinOn = false;
        _page = _cctvCam = 0;
        _unread.Clear();
        _endingLines = null;
        _hints.Clear();
        _hintSeen.Clear();
        _terminal.Open = false;
        _terminal.Choices = [];
        _cine.Playing = false;
        _cine.Shots = [];
        _cine.Caption = "";
        _cine.Bar = 0;
        _started = false;
    }

    private void Toast(string text, float secs = 6)
    {
        _toast = text;
        _toastT = secs;
    }

    private void Notify(string text)
    {
        _notify = text;
        _notifyT = 3;
        Sfx("chime", -14);
    }

    private void ActCard(int n, string title)
    {
        _card = $"ACT {n}  ·  {title}";
        _cardT = 4;
        _goalT = 6;
    }

    private void Hint(string id, string keys, Func<bool> until, float max = 40)
    {
        if (_hintSeen.Contains(id) || _hints.Any(h => h.Id == id)) return;
        _hints.Add((id, keys, until, max));
    }

    private void Mark(int page)
    {
        if (_handheldUp && _page == page) return;
        _unread.Add(page);
    }

    private void ToggleHandheld()
    {
        _handheldUp = !_handheldUp;
        Sfx(_handheldUp ? "cloth0" : "cloth1", -10);
        if (_handheldUp)
        {
            // open on the newest thing
            for (int i = 0; i < Pages.Length; i++)
                if (_unread.Contains(i))
                {
                    _page = i;
                    break;
                }
            _unread.Remove(_page);
        }
    }

    private void NextPage()
    {
        _page = (_page + 1) % Pages.Length;
        _unread.Remove(_page);
        Sfx("click_m", -14);
    }

    private void ShowScreen(string title, string text, List<(string, Action)>? choices = null)
    {
        _terminal.Open = true;
        _terminal.Title = title;
        _terminal.Text = text;
        _terminal.Choices = choices ?? [];
        _terminal.Focus = Math.Clamp(_terminal.Focus, 0, Math.Max(0, _terminal.Choices.Count));
        _frozen = true;
        _handheldUp = false;
    }

    private void CloseScreen()
    {
        if (!_terminal.Open) return;
        _terminal.Open = false;
        _terminal.Focus = 0;
        _frozen = false;
    }

    private void OpenCctv(int cam = 0)
    {
        _cctvOpen = true;
        _cctvCam = cam;
        _cctvStatic = 0;
        _cctvTag = "";
        _frozen = true;
        _handheldUp = false;
        Sfx("click_m", -8);
    }

    private void CloseCctv()
    {
        _cctvOpen = false;
        _frozen = false;
        _cctvStatic = 0;
        OnCctvClosed();
    }

    /// <summary>Close the eye: run what happens while it is shut, and open it again.</summary>
    private IEnumerable<W> Blink(Action shut, float secs, float hold = 0)
    {
        for (float t = 0; t < secs; t += Dt)
        {
            _lid = t / secs;
            yield return W.Frame;
        }
        _lid = 1;
        shut();
        if (hold > 0) yield return W.Real(hold);
        for (float t = 0; t < secs; t += Dt)
        {
            _lid = 1 - t / secs;
            yield return W.Frame;
        }
        _lid = 0;
    }

    private IEnumerable<W> FadeTo(float target, float secs)
    {
        _fadeTarget = target;
        _fadeSpeed = 1 / Max(secs, Dt);
        yield return W.When(() => _fade == _fadeTarget);
    }

    private void UpdateUi(PlayerCommand command, PlayerButtons pressed, bool leanTap)
    {
        _toastT = Max(0, _toastT - Dt);
        _notifyT = Max(0, _notifyT - Dt);
        _cardT = Max(0, _cardT - Dt);
        _goalT = Max(0, _goalT - Dt);
        _cellsShown = Max(0, _cellsShown - Dt);
        if (_fade != _fadeTarget)
        {
            float step = _fadeSpeed * Dt;
            _fade = Abs(_fadeTarget - _fade) <= step ? _fadeTarget : _fade + Sign(_fadeTarget - _fade) * step;
        }
        if (_cctvStatic > 0 && _cctvTag != "SIGNAL LOST") _cctvStatic = Max(0, _cctvStatic - Dt);

        // a cutscene: Space skips once the first line has had a moment
        if (_cine.Playing && (pressed & (Jump | Use | Fire)) != 0 && _cine.Age > .7f) _cine.Skip = true;

        // the consoles: up and down pick a command, E runs it, Q or Ctrl backs out
        float moveY = (float)command.MoveY;
        if (_terminal.Open && Controllable)
        {
            int count = _terminal.Choices.Count + 1;
            if (moveY > .5f && _moveYWas <= .5f) _terminal.Focus = (_terminal.Focus + count - 1) % count;
            if (moveY < -.5f && _moveYWas >= -.5f) _terminal.Focus = (_terminal.Focus + 1) % count;
            if ((pressed & (Use | Fire | Jump)) != 0)
            {
                if (_terminal.Focus >= _terminal.Choices.Count) CloseScreen();
                else
                {
                    Sfx("click_m", -10);
                    _terminal.Choices[_terminal.Focus].Run();
                }
            }
            else if ((pressed & (Inventory | Crouch)) != 0) CloseScreen();
        }
        else if (_cctvOpen && Controllable)
        {
            float moveX = (float)command.MoveX;
            if (Abs(moveX) > .5f && Abs(_moveXWas) <= .5f && !_twinOn)
            {
                _cctvCam = (_cctvCam + (moveX > 0 ? 1 : World.Cameras.Count - 1)) % World.Cameras.Count;
                _cctvStatic = .25f;
                Sfx("click_m", -12);
            }
            if ((pressed & (Use | Fire | Inventory | Crouch | Jump)) != 0) CloseCctv();
            _moveXWas = moveX;
        }
        _moveYWas = moveY;

        // control hints: one at a time, each until it has been used or has had its time
        if (_hintNow == "" && _hints.Count > 0 && Controllable && !_terminal.Open)
        {
            _hintNow = _hints[0].Id;
            _hintT = 0;
        }
        if (_hintNow != "")
        {
            int i = _hints.FindIndex(h => h.Id == _hintNow);
            _hintT += Dt;
            if (i < 0 || _hints[i].Until() || _hintT > _hints[i].Max)
            {
                if (i >= 0) _hints.RemoveAt(i);
                _hintSeen.Add(_hintNow);
                _hintNow = "";
            }
        }
    }

    private float _moveXWas;

    private string HintText() => _hintNow == "" ? "" : _hints.FirstOrDefault(h => h.Id == _hintNow).Keys ?? "";

    // ---------------------------------------------------------------- cutscenes

    private void PlayShots(List<Shot> shots)
    {
        if (shots.Count == 0) return;
        _cine.Playing = true;
        _cine.Shots = shots;
        _cine.Index = -1;
        _cine.Skip = false;
        _cine.Age = 0;
        _handheldUp = false;
        NextShot();
    }

    private void NextShot()
    {
        _cine.Index++;
        if (_cine.Index >= _cine.Shots.Count || _cine.Skip)
        {
            _cine.Playing = false;
            _cine.Caption = "";
            return;
        }
        var s = _cine.Shots[_cine.Index];
        s.Start?.Invoke();
        _cine.T = 0;
        _cine.Caption = s.Text;
        _cine.Fov = s.Fov;
        float voice = Sounds.VoiceSeconds(s.Text);
        // hold the shot until the line is said, with a beat after it
        _cine.Secs = voice > 0 ? Max(s.Secs, voice + .6f) : s.Secs;
        if (voice > 0) SfxVoice(s.Text);
        if (_cine.Index > 0) Sfx("tick", -16);
        if (_cine.Index == 0) _fadeTarget = 0;
        Frame(s, 0);
    }

    private void Frame(Shot s, float k)
    {
        float e = k * k * (3 - 2 * k);
        _cine.Eye = Vector3.Lerp(s.From, s.To, e);
        _cine.At = Vector3.Lerp(s.Look, s.LookTo, e);
    }

    private void Cine()
    {
        _cine.Bar = Math.Clamp(_cine.Bar + (_cine.Playing ? 2.5f : -2.5f) * Dt, 0, 1);
        if (!_cine.Playing) return;
        _cine.Age += Dt;
        var s = _cine.Shots[_cine.Index];
        _cine.T += Dt;
        float k = Math.Clamp(_cine.T / _cine.Secs, 0, 1);
        Frame(s, k);
        s.Tick?.Invoke(k);
        if (_cine.T >= _cine.Secs || _cine.Skip)
        {
            s.Tick?.Invoke(1);
            if (_cine.Skip)
            {
                _cine.Playing = false;
                _cine.Caption = "";
            }
            else NextShot();
        }
    }

    private readonly Dictionary<string, float> _shot = [];

    private List<Shot> OpeningShots()
    {
        float bx = HallBX;
        return
        [
            new(new(-24, 7.2f, 1), new(-17, 6.2f, 6), new(-2, 1.5f, 46), 8, "Halden DC-3. One data hall, forty thousand machines and, after ten at night, one person."),
            new(new(0, 1.5f, .6f), new(0, 1.5f, 7.5f), new(0, 1.25f, 40), 6, "It takes a minute to walk one aisle end to end. There are fourteen aisles."),
            new(new(bx, 1.6f, 27.5f), new(bx, 1.6f, 22), new(bx, 1.2f, -2), 7, "For three weeks that person was Marsh. Marsh stopped coming in. Nobody on days can say why."),
            new(new(7.9f, 2, -6.9f), new(6.9f, 1.8f, -8.3f), new(4.6f, 1.2f, -11.5f), 6.5f, "The work is simple. A ticket arrives on the handheld. You walk to where it says."),
            new(new(-7.9f, 1.7f, -7.2f), new(-6.6f, 1.64f, -8.7f), new(-2.1f, 1.3f, -9), 5, "Tonight it is you. Badge 0417.",
                () => SetDoorState("dock_mantrap", "green")),
        ];
    }

    private List<Shot> ActShots(int n)
    {
        float bx = HallBX, cz = ConsoleZ;
        _shot.Clear();
        return n switch
        {
            2 =>
            [
                new(new(bx - 9.8f, 1.6f, -5.2f), new(bx - 7, 1.55f, -5), new(bx + 1, 1.25f, -2.8f), 7,
                    "23:10. One ticket closed. Along the corridor, two readers that were red all evening turn green.",
                    () => { SetDoorState("hall_b1", "red"); SetDoorState("hall_b2", "red"); },
                    k =>
                    {
                        if (k > .5f && _shot.TryAdd("b1", 1)) { SetDoorState("hall_b1", "green"); Sfx("beep", -8); }
                        if (k > .62f && _shot.TryAdd("b2", 1)) { SetDoorState("hall_b2", "green"); Sfx("beep", -12); }
                    }),
            ],
            4 =>
            [
                new(new(CorrX1 - 1.4f, 1.6f, -4.3f), new(CorrX1 - 3.2f, 1.6f, -4.3f), new(-9, 1.3f, -4.3f), 7.5f,
                    "01:20. CH-2 restarts. Then, from the far end of the corridor, the lights go out one at a time.",
                    () => { SetRoomLit("corridor", true); _shot["out"] = 0; },
                    k =>
                    {
                        // the corridor is long; only the last eight fittings are near enough to watch
                        var lamps = World.Rooms["corridor"].Lamps;
                        int count = lamps.Count, outNow = Math.Clamp((int)(k * 10.5f), 0, 8);
                        for (int i = 0; i < count; i++) SetLamp(lamps[i], i >= count - 8 + outNow);
                        if (outNow != (int)_shot.GetValueOrDefault("out"))
                        {
                            _shot["out"] = outNow;
                            Sfx("tick", -3);
                        }
                    }),
                new(new(bx, 1.5f, -1.6f), new(bx, 1.5f, 2.6f), new(bx, 1.2f, 20), 6.5f, "Your badge is down to four doors. Every one of them is on the way to Zone B."),
            ],
            5 =>
            [
                new(new(bx + 5.44f, 1.75f, cz - 12.7f), new(bx + 5.44f, 1.6f, cz - 7.4f), new(bx + 5.3f, 1.1f, cz), 7,
                    "02:10. Zone B, row P. A cage that is on no plan, running for one thousand one hundred and twenty-three days."),
                new(new(bx + 7.3f, 1.6f, cz + 2.4f), new(bx + 6.9f, 1.45f, cz + 1.4f), new(bx + 5.2f, 1, cz), 6, "One console. One chair. Somebody has been sitting in it."),
            ],
            _ => []
        };
    }

    private List<Shot> EndingShots(string kind)
    {
        float bx = HallBX, cz = ConsoleZ;
        _shot.Clear();
        return kind switch
        {
            "comply" =>
            [
                new(new(0, 1.5f, 8), new(0, 1.5f, 3), new(0, 1.25f, 40), 7, "02:31. As the mantrap closes behind you, every light in Halden DC-3 comes back on.",
                    () =>
                    {
                        SetHallLit(false, true);
                        SetHallLit(true, true);
                        _hallDead[0] = _hallDead[1] = false;
                        foreach (string id in new[] { "corridor", "dock", "mantrap", "mmr", "ups", "chillers", "security" }) SetRoomLit(id, true);
                        Sfx("breaker", -4);
                    }),
                new(new(5, 1.8f, -9.9f), new(5, 1.75f, -8.4f), new(5, 1.8f, -11.9f), 6.5f, "The cameras come back too. They show a technician leaving, exactly on time."),
            ],
            "defy" or "defy_logged" =>
            [
                new(new(-5.6f, 1.55f, -7.2f), new(-5.6f, 1.4f, -8.6f), new(-5.6f, 1.35f, -11.9f), 8, "The hand chain is cold. The shutter goes up one arm's length at a time.",
                    null,
                    k =>
                    {
                        // five pulls on the chain
                        float pulls = k * 5, whole = Floor(pulls), part = Math.Clamp((pulls - whole) / .55f, 0, 1);
                        SetShutter(Min(1, (whole + part * part * (3 - 2 * part)) / 5));
                        if ((int)pulls != (int)_shot.GetValueOrDefault("pull", -1) && k < 1)
                        {
                            _shot["pull"] = (int)pulls;
                            Sfx("door", -4);
                        }
                    }),
                new(new(bx, 1.5f, 1), new(bx, 1.5f, -1.2f), new(bx, 1.2f, 20), 6, "Behind you, Zone B is dark. Nothing in it is predicting anything."),
            ],
            _ =>
            [
                new(new(bx + 7.6f, 1.75f, cz + 2.2f), new(bx + 6.7f, 1.4f, cz + 1), new(bx + 5.2f, 1, cz), 7, "You sit. The chair is still warm."),
                new(new(bx, 3, -2.2f), new(bx, 3, -1.6f), new(bx, .4f, 11), 6.5f, "The log scrolls under your hands. You change one line, then another."),
            ],
        };
    }

    private void SetShutter(float k)
    {
        if (Abs(_shutter - k) < 1e-4f) return;
        _shutter = k;
        SetProp("dawn", k > .01f);
        _version++;
    }
}
