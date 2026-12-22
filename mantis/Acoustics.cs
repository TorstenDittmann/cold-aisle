using System.Numerics;
using Mantis.Game;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>
/// The building as the engine's audio rooms: every room a box with its own reverb, every door a
/// portal that opens with its leaf. The data halls ring long and bright, the small rooms are dry, the
/// plenum is a tight concrete box, and a sound behind a shut door comes through muffled, while one
/// through an open door arrives from the doorway.
/// </summary>
public sealed partial class ProjectGame
{
    private AudioEnvironment? _acoustics;
    private AcousticPortal[] _portals = [];

    private AudioEnvironment Acoustics()
    {
        if (_acoustics != null) return _acoustics;
        var env = new AudioEnvironment(Audio) { Blend = 1.5f, Outdoors = new(.3f, .5f, .1f) };
        var rooms = new Dictionary<string, AcousticRoom>();
        foreach (var (id, r) in World.Rooms)
        {
            bool plenum = id == "plenum";
            float y0 = plenum ? PlenumY - 1 : -1, y1 = plenum ? PlenumY + PlenumH + 1 : id.StartsWith("hall_") || id == "chillers" ? HallCeil : CeilY + .3f;
            var feel = id switch
            {
                "hall_a" or "hall_b" => new RoomAcoustics(.92f, .3f, .4f),
                "chillers" => new RoomAcoustics(.8f, .35f, .34f),
                "ups" => new RoomAcoustics(.55f, .45f, .22f),
                "plenum" => new RoomAcoustics(.3f, .7f, .28f),
                "corridor" => new RoomAcoustics(.6f, .5f, .24f),
                _ => RoomAcoustics.Room
            };
            rooms[id] = env.AddRoom(id, new(r.X0, y0, r.Z0), new(r.X1, y1, r.Z1), feel);
        }
        _portals = new AcousticPortal[World.Doors.Count];
        for (int i = 0; i < World.Doors.Count; i++)
        {
            var d = World.Doors[i];
            _portals[i] = env.AddPortal(d.Id, d.Position + new Vector3(0, DoorH / 2, 0), rooms[d.RoomA], rooms.GetValueOrDefault(d.RoomB), 0);
        }
        return _acoustics = env;
    }

    /// <summary>Doors as they stand and the reverb for where you are, once a tick.</summary>
    private void HearRooms()
    {
        var env = Acoustics();
        for (int i = 0; i < _portals.Length && i < _doors.Length; i++) _portals[i].Open = Math.Clamp(_doors[i].Open, 0, 1);
        env.Update(View().Eye);
    }

    /// <summary>
    /// A sound for the room you hear it in: one with a place goes round the walls and through the
    /// doors, and your own sounds, which have none, ring in the room you stand in.
    /// </summary>
    private SpatialSound InRoom(SpatialSound sound)
    {
        var env = Acoustics();
        if (sound.Position is null)
            return sound.Group == AudioGroup.Effects && sound.Bus == null ? sound with { Bus = env.Bus.Name } : sound;
        return env.Place(sound, View().Eye);
    }
}
