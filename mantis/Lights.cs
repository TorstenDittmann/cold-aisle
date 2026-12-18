using System.Numerics;
using static System.MathF;

namespace MantisProject;

/// <summary>Which lights are on: rooms, single fittings, the aisle strips and both halls.</summary>
public sealed partial class ProjectGame
{
    private readonly bool[] _hallDead = new bool[2];

    private bool RoomLit(string id) => !_darkRooms.Contains(id);

    private void SetRoomLit(string id, bool on)
    {
        if (on) _darkRooms.Remove(id);
        else _darkRooms.Add(id);
        if (World.Rooms.TryGetValue(id, out var room))
            foreach (int i in room.Lamps) LampProps(i);
        _version++;
    }

    private void SetLamp(int light, bool on)
    {
        if (on) _lampsOut.Remove(light);
        else _lampsOut.Add(light);
        LampProps(light);
        _version++;
    }

    private void LampProps(int light)
    {
        var l = World.Lights[light];
        if (l.Prop is not { } id) return;
        bool on = RoomLit(l.Room) && !_lampsOut.Contains(light);
        SetProp(id, on);
        SetProp(id + ":off", !on);
    }

    /// <summary>A whole hall: its strips and its cross-aisle lights. A hall that has lost its power stays dark.</summary>
    private void SetHallLit(bool hallB, bool on)
    {
        string id = hallB ? "hall_b" : "hall_a";
        if (on) _darkRooms.Remove(id);
        else _darkRooms.Add(id);
        SetProp(hallB ? "cross:b" : "cross:a", on);
        if (on)
            for (int i = 0; i < World.Strips.Count; i++)
                if (World.Strips[i].HallB == hallB) _stripOn[i] = !World.Strips[i].Dead;
        _version++;
    }

    private void SetStrip(int index, bool on)
    {
        _stripOn[index] = on;
        _version++;
    }

    /// <summary>Whether a strip is giving light now: its hall is powered and it has not gone out.
    /// Some tubes are sick and fall into fits of flicker, more of them as the night goes on.</summary>
    private float StripGain(int i)
    {
        var s = World.Strips[i];
        if (!_stripOn[i] || !RoomLit(s.HallB ? "hall_b" : "hall_a") || _hallDead[s.HallB ? 1 : 0]) return 0;
        if (_stripBusy.Length > i && _stripBusy[i]) return _busyGain[i];
        if (_out.Length > i && _out[i]) return 0;
        if (!Air.Sick[i]) return 1;
        // steady for a while, then a fit of flicker
        float ph = Air.Ph[i], t = _tick / 60f;
        bool fit = Hash(Floor(t * .4f + ph) + ph) > .62f - .25f * _dread;
        if (!fit) return 1;
        return Hash(Floor(t * 17) * .731f + ph) > .42f ? 1 : .12f;
    }

    private static float Hash(float n)
    {
        float v = Sin(n * 127.1f) * 43758.5453f;
        return v - Floor(v);
    }

    private static Vector3 StripLight(Strip s) => new(s.X, 3.05f, s.Z);
}
