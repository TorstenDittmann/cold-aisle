using System.Globalization;
using System.Numerics;
using System.Text;
using Mantis.Game;
using static System.MathF;

namespace MantisProject;

/// <summary>
/// The recordings in Assets/audio, stored as 24 kHz mono IMA ADPCM WAV and decoded on first
/// use. Lengths are read from the header alone, so headless runs never decode anything.
/// </summary>
public static class Sounds
{
    private static readonly Dictionary<string, SoundClip?> Clips = [];
    private static readonly Dictionary<string, float> Lengths = [];
    private static readonly Lock Gate = new();

    private static Stream? Open(string name) =>
        typeof(Sounds).Assembly.GetManifestResourceStream($"Assets/audio/{name}.wav");

    /// <summary>Voice lines are stored by the first ten hex digits of the md5 of their text.</summary>
    public static string VoiceName(string text) =>
        "voice/" + Convert.ToHexStringLower(Md5(Encoding.UTF8.GetBytes(text)))[..10];

    /// <summary>MD5, written out: the browser build has no MD5 of its own.</summary>
    private static byte[] Md5(byte[] message)
    {
        int[] s = [7, 12, 17, 22, 7, 12, 17, 22, 7, 12, 17, 22, 7, 12, 17, 22, 5, 9, 14, 20, 5, 9, 14, 20, 5, 9, 14, 20, 5, 9, 14, 20,
            4, 11, 16, 23, 4, 11, 16, 23, 4, 11, 16, 23, 4, 11, 16, 23, 6, 10, 15, 21, 6, 10, 15, 21, 6, 10, 15, 21, 6, 10, 15, 21];
        var k = new uint[64];
        for (int i = 0; i < 64; i++) k[i] = (uint)(long)Math.Floor(Math.Abs(Math.Sin(i + 1)) * 4294967296.0);
        int padded = (message.Length + 8) / 64 * 64 + 64;
        var data = new byte[padded];
        message.CopyTo(data, 0);
        data[message.Length] = 0x80;
        BitConverter.GetBytes((ulong)message.Length * 8).CopyTo(data, padded - 8);
        uint a0 = 0x67452301, b0 = 0xefcdab89, c0 = 0x98badcfe, d0 = 0x10325476;
        var m = new uint[16];
        for (int chunk = 0; chunk < padded; chunk += 64)
        {
            for (int i = 0; i < 16; i++) m[i] = BitConverter.ToUInt32(data, chunk + i * 4);
            uint a = a0, b = b0, c = c0, d = d0;
            for (int i = 0; i < 64; i++)
            {
                uint f;
                int g;
                if (i < 16) { f = (b & c) | (~b & d); g = i; }
                else if (i < 32) { f = (d & b) | (~d & c); g = (5 * i + 1) % 16; }
                else if (i < 48) { f = b ^ c ^ d; g = (3 * i + 5) % 16; }
                else { f = c ^ (b | ~d); g = 7 * i % 16; }
                f = f + a + k[i] + m[g];
                a = d;
                d = c;
                c = b;
                b += (f << s[i]) | (f >> (32 - s[i]));
            }
            a0 += a; b0 += b; c0 += c; d0 += d;
        }
        var result = new byte[16];
        BitConverter.GetBytes(a0).CopyTo(result, 0);
        BitConverter.GetBytes(b0).CopyTo(result, 4);
        BitConverter.GetBytes(c0).CopyTo(result, 8);
        BitConverter.GetBytes(d0).CopyTo(result, 12);
        return result;
    }

    public static float VoiceSeconds(string text) => text == "" ? 0 : Seconds(VoiceName(text));

    public static float Seconds(string name)
    {
        lock (Gate)
        {
            if (Lengths.TryGetValue(name, out float s)) return s;
            using var stream = Open(name);
            s = stream == null ? 0 : Read(stream, false).Frames / 24000f;
            return Lengths[name] = s;
        }
    }

    public static SoundClip? Clip(string name)
    {
        lock (Gate)
        {
            if (Clips.TryGetValue(name, out var clip)) return clip;
            using var stream = Open(name);
            if (stream != null)
            {
                var (_, samples) = Read(stream, true);
                clip = samples is { Length: > 0 } ? new SoundClip(samples) : null;
            }
            return Clips[name] = clip;
        }
    }

    private static readonly int[] IndexTable = [-1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8];
    private static readonly int[] StepTable =
    [
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97,
        107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
        876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871,
        5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623,
        27086, 29794, 32767
    ];

    private static (int Frames, float[]? Samples) Read(Stream stream, bool decode)
    {
        using var r = new BinaryReader(stream);
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "RIFF") throw new InvalidDataException("not a WAV file");
        r.ReadInt32();
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "WAVE") throw new InvalidDataException("not a WAV file");
        int format = 0, block = 0, perBlock = 0, frames = -1;
        byte[]? data = null;
        while (stream.Position + 8 <= stream.Length)
        {
            string id = Encoding.ASCII.GetString(r.ReadBytes(4));
            int size = r.ReadInt32();
            long next = stream.Position + size + (size & 1);
            switch (id)
            {
                case "fmt ":
                    format = r.ReadUInt16();
                    r.ReadUInt16();      // channels: always mono here
                    r.ReadInt32();       // rate: always 24 kHz
                    r.ReadInt32();
                    block = r.ReadUInt16();
                    r.ReadUInt16();
                    if (size >= 20)
                    {
                        r.ReadUInt16();
                        perBlock = r.ReadUInt16();
                    }
                    break;
                case "fact":
                    frames = r.ReadInt32();
                    break;
                case "data":
                    if (decode) data = r.ReadBytes(size);
                    if (frames < 0 && format == 0x11 && block > 0) frames = size / block * perBlock;
                    if (frames < 0 && format == 1) frames = size / 2;
                    break;
            }
            stream.Position = next;
        }
        if (!decode || data == null) return (Math.Max(frames, 0), null);
        var output = new float[frames];
        if (format == 1)
        {
            for (int i = 0; i < frames; i++) output[i] = BitConverter.ToInt16(data, i * 2) / 32768f;
            return (frames, output);
        }
        int n = 0;
        for (int b = 0; b + 4 <= data.Length && n < frames; b += block)
        {
            int predictor = BitConverter.ToInt16(data, b), index = Math.Clamp((int)data[b + 2], 0, 88);
            output[n++] = predictor / 32768f;
            int end = Math.Min(b + block, data.Length);
            for (int i = b + 4; i < end && n < frames; i++)
                for (int half = 0; half < 2 && n < frames; half++)
                {
                    int nibble = half == 0 ? data[i] & 15 : data[i] >> 4;
                    int step = StepTable[index], diff = step >> 3;
                    if ((nibble & 4) != 0) diff += step;
                    if ((nibble & 2) != 0) diff += step >> 1;
                    if ((nibble & 1) != 0) diff += step >> 2;
                    predictor = Math.Clamp((nibble & 8) != 0 ? predictor - diff : predictor + diff, -32768, 32767);
                    index = Math.Clamp(index + IndexTable[nibble], 0, 88);
                    output[n++] = predictor / 32768f;
                }
        }
        return (frames, output);
    }
}

/// <summary>
/// All sound, after scripts/sound.gd. The beds, the building's hum, your breath, the score, the
/// alarm and the camera static are loops that fade and bend from tick to tick (see Loops); the rest
/// are one-shots.
/// </summary>
public sealed partial class ProjectGame
{
    private const string Sep = "|";
    private static readonly string[] BedNames = ["bed_room", "bed_hall_a", "bed_hall_b", "bed_plant", "bed_plenum"];
    private static readonly float[] BedDbs = [-14, -5, -4, -2, -8];
    private int _soundCount;
    private float _farT = 12, _beat, _stingQuiet;
    private float _breathLv, _fearLv, _lowLv, _highLv, _dread, _deepLv, _wrongLv, _fanPitch = 1, _soundT;
    private readonly float[] _bedLv = new float[5];
    private string _bed = "";
    private bool _staticOn;
    private float _lowStart, _highStart;
    private Random _ear = new(0);

    private static float Amp(float db) => Math.Clamp(Pow(10, db / 20), 0, 1);

    /// <summary>Queue a sound for this tick. Without a position it plays centred.</summary>
    private void Sfx(string name, float db = 0, Vector3? at = null, float near = 4, float far = 40, AudioGroup group = AudioGroup.Effects, float pitch = 1)
    {
        if (_soundCount >= 200) return;
        _soundCount++;
        var c = CultureInfo.InvariantCulture;
        string reason = at is { } p
            ? string.Join(Sep, ((int)group).ToString(c), Amp(db).ToString("R", c), pitch.ToString("R", c), p.X.ToString("R", c),
                p.Y.ToString("R", c), p.Z.ToString("R", c), near.ToString("R", c), far.ToString("R", c))
            : string.Join(Sep, ((int)group).ToString(c), Amp(db).ToString("R", c), pitch.ToString("R", c));
        Emit(new("sfx", name, reason));
    }

    private void SfxVoice(string text) => Sfx(Sounds.VoiceName(text), 0, null, group: AudioGroup.Dialogue);

    /// <summary>A short piece of score. A second sting soon after the first is dropped, unless you were caught.</summary>
    private void Sting(string kind)
    {
        if (_stingQuiet > 0 && kind != "caught") return;
        _stingQuiet = 9;
        Sfx("sting_" + kind, kind switch { "caught" => 0, "reveal" => -7, "hunt" => -5, _ => -6 }, group: AudioGroup.Music);
    }

    public override SpatialSound? SpatialSoundFor(GameEvent item)
    {
        if (item.Kind != "sfx" || Sounds.Clip(item.ObjectId) is not { } clip) return null;
        var parts = (item.Reason ?? "").Split(Sep);
        var c = CultureInfo.InvariantCulture;
        var group = parts.Length > 0 ? (AudioGroup)int.Parse(parts[0], c) : AudioGroup.Effects;
        float volume = parts.Length > 1 ? float.Parse(parts[1], c) : 1;
        float pitch = parts.Length > 2 ? Math.Clamp(float.Parse(parts[2], c), SpatialSound.MinPitch, SpatialSound.MaxPitch) : 1;
        volume *= Level(group);
        if (parts.Length < 8) return new(clip, null, volume, Group: group, Pitch: pitch);
        var at = new Vector3(float.Parse(parts[3], c), float.Parse(parts[4], c), float.Parse(parts[5], c));
        return new(clip, at, volume, float.Parse(parts[6], c), float.Parse(parts[7], c), group, pitch);
    }

    public override AudioListener Listener
    {
        get
        {
            var (eye, at, _) = View();
            var look = at - eye;
            var right = new Vector3(-look.Z, 0, look.X);
            return new(eye, right.LengthSquared() > 1e-6f ? Vector3.Normalize(right) : Vector3.UnitX);
        }
    }

    private void ResetSound()
    {
        _soundCount = 0;
        _beat = _stingQuiet = _soundT = 0;
        _breathLv = _fearLv = _lowLv = _highLv = _deepLv = _wrongLv = 0;
        _fanPitch = 1;
        Array.Clear(_bedLv);
        _bed = "";
        _staticOn = false;
        _lowStart = _highStart = 0;
        _ear = new Random(Seed * 4513 + 29);
        _dread = .1f;
        _farT = 12;
    }

    /// <summary>How far gone the night is: the score and the hum follow it.</summary>
    private float DreadWant()
    {
        if (_act <= 0) return .1f;
        float frac = Math.Clamp((_clock - ActClock[_act]) / (ActCap[_act] - ActClock[_act]), 0, 1);
        return Math.Clamp((_act - 1 + frac) / 5 + .03f * _defy + .02f * _caughtN, 0, 1);
    }

    private static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>The ambient life of the building, once a tick, after the story has moved.</summary>
    private void Atmos()
    {
        _dread = Toward(_dread, DreadWant(), Dt * .04f);
        _stingQuiet = Max(0, _stingQuiet - Dt);
    }

    /// <summary>sound.gd's _process: the levels the loops play at, moved once a tick.</summary>
    private void Beds()
    {
        bool live = _started && !_ended;
        _soundT += Dt;
        _bed = _silenced || _room == "" ? "" : _room == "plenum" ? "bed_plenum" : World.Rooms.TryGetValue(_room, out var r) ? r.Bed : "";
        float hush = _inHall ? Deadness(new(_hEye.X, _hEye.Z)) : 0;
        float wrong = Smooth(.2f, .95f, _dread);

        // your own body: breath after a run, and a pulse that quickens when something is near
        float effort = 1 - _stamina;
        _breathLv = Toward(_breathLv, Math.Clamp((effort - .4f) / .6f, 0, 1), Dt * (effort > .4f ? .45f : .2f));
        _fearLv = Toward(_fearLv, Max(_fear, _breathLv * .35f), Dt * (_fear > _fearLv ? .6f : .15f));
        _beat -= Dt;
        if (_fearLv > .06f && _beat <= 0)
        {
            _beat = 60 / (62 + 68 * _fearLv);
            Sfx("heart", -21 + 15 * _fearLv, pitch: .95f + .1f * _fearLv);
        }

        // the score: two held layers that rise with the night and with the thing in the hall
        float lowWant = _silenced ? 0 : Math.Clamp((_dread - .08f) / .6f, 0, 1);
        float highWant = Math.Clamp(Max(_fearLv, (_dread - .55f) / .45f * .5f), 0, 1) * (_silenced ? .4f : 1);
        float lowWas = _lowLv, highWas = _highLv;
        _lowLv = Toward(_lowLv, live ? lowWant : 0, Dt * .05f);
        _highLv = Toward(_highLv, live ? highWant : 0, Dt * (highWant > _highLv ? .35f : .08f));
        // each time a layer comes up it starts somewhere new in its loop
        if (lowWas <= .01f && _lowLv > .01f) _lowStart = _ear.NextSingle() * (Sounds.Clip("music_low")?.Duration ?? 0);
        if (highWas <= .01f && _highLv > .01f) _highStart = _ear.NextSingle() * (Sounds.Clip("music_high")?.Duration ?? 0);

        // under the fans, the building itself: a low recorded tone in the big rooms, and now and
        // then something metal moving a long way off
        bool big = _bed != "bed_room" && _bed != "" && !_silenced;
        _deepLv = Toward(_deepLv, big ? 1 : 0, Dt * .4f);
        _wrongLv = Toward(_wrongLv, big ? wrong : 0, Dt * .3f);
        // the fans sag a little and wander as the night goes on
        float pitch = 1 - .055f * wrong + .012f * wrong * Sin(_soundT * .31f);
        if (Abs(pitch - _fanPitch) > .004f) _fanPitch = pitch;
        if (live && _bed != "")
        {
            _farT -= Dt;
            if (_farT <= 0)
            {
                // the figure's generator draws as it always has here, so its walk stays the same
                _farT = 16 + _rng.NextSingle() * 28;
                _rng.NextSingle();
                Sfx($"far{_rng.Next(6)}", -27 + _rng.NextSingle() * 8 + (_silenced ? 6 : 0), group: AudioGroup.Ambience, pitch: .6f + _ear.NextSingle() * .35f);
            }
        }
        for (int i = 0; i < BedNames.Length; i++)
        {
            float want = BedNames[i] == _bed && !_silenced ? 1 : 0;
            _bedLv[i] = Toward(_bedLv[i], want, Dt * (_silenced ? .5f : 1.2f));
        }
        _bedHush = hush;
        _soundCount = 0;
    }

    private float _bedHush;

    /// <summary>A loop, unless all sixteen are taken: sound.gd's players come first, then the air's.</summary>
    private void Keep(AudioLoops loops, string key, SpatialSound sound)
    {
        if (loops.Count < AudioLoops.Limit) loops.Add(key, sound with { Volume = sound.Volume * Level(sound.Group) });
    }

    /// <summary>What keeps playing after this tick, at the level and pitch sound.gd sets.</summary>
    public override void Loops(AudioLoops loops)
    {
        for (int i = 0; i < BedNames.Length; i++)
        {
            float lv = _bedLv[i] * (1 - _duck) * (1 - .6f * _bedHush);
            if (lv > .001f && Sounds.Clip(BedNames[i]) is { } bed)
                Keep(loops, BedNames[i], new(bed, Volume: Amp(BedDbs[i]) * lv, Group: AudioGroup.Ambience, Pitch: _fanPitch));
        }
        if (_deepLv > .001f && Sounds.Clip("bed_deep") is { } deep)
            Keep(loops, "bed_deep", new(deep, Volume: Amp(-15) * _deepLv * (1 - _duck * .5f), Group: AudioGroup.Ambience));
        if (_wrongLv > .02f && Sounds.Clip("hum_wrong") is { } hum)
            Keep(loops, "hum_wrong", new(hum, Volume: Amp(-30 + 20 * _wrongLv) * Max(.05f, 1 - _duck * .5f), Group: AudioGroup.Ambience));
        if (_breathLv > .02f && Sounds.Clip("breath") is { } breath)
            Keep(loops, "breath", new(breath, Volume: Amp(-27 + 17 * _breathLv), Pitch: .9f + .16f * _breathLv));
        if (_lowLv > .01f && Sounds.Clip("music_low") is { } low)
            Keep(loops, "music_low", new(low, Volume: Amp(-22 + 12 * _lowLv), Group: AudioGroup.Music) { StartOffset = _lowStart });
        if (_highLv > .01f && Sounds.Clip("music_high") is { } high)
            Keep(loops, "music_high", new(high, Volume: Amp(-30 + 16 * _highLv), Group: AudioGroup.Music) { StartOffset = _highStart });
        if (_alarm && Sounds.Clip("alarm") is { } alarm)
            Keep(loops, "alarm", new(alarm, Volume: Amp(-4)));
        if (_staticOn && _cctvOpen && Sounds.Clip("static") is { } hiss)
            Keep(loops, "static", new(hiss, Volume: Amp(-14)));
        AirLoops(loops);
    }
}
