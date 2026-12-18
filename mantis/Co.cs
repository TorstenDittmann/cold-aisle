namespace MantisProject;

/// <summary>
/// What a scripted sequence waits for. GDScript's story is written with await; here each
/// sequence is a C# iterator that yields one of these, and the game advances every waiting
/// sequence once a tick, so a replay of the same inputs runs the same script the same way.
/// </summary>
public readonly record struct W(int Kind, float Seconds, Func<bool>? Until)
{
    /// <summary>Seconds of play: time spent in a cutscene does not count.</summary>
    public static W Play(float seconds) => new(0, seconds, null);
    /// <summary>Seconds on the clock, whatever is on screen.</summary>
    public static W Real(float seconds) => new(1, seconds, null);
    public static W Frame => new(1, 0, null);
    public static W When(Func<bool> condition) => new(2, 0, condition);
}

public sealed class Co(IEnumerator<W> body, int gen, bool bound)
{
    public IEnumerator<W> Body { get; } = body;
    /// <summary>A bound sequence stops when the act changes under it, as story.gd's _wait did.</summary>
    public int Gen { get; } = gen;
    public bool Bound { get; } = bound;
    public W Waiting { get; set; } = W.Frame;
    public float Left { get; set; }
    public bool Started { get; set; }
}
