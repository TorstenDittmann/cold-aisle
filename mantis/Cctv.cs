using System.Numerics;
using Mantis.Rendering;
using static System.MathF;
using static System.Numerics.Matrix4x4;
using static MantisProject.Kit;

namespace MantisProject;

/// <summary>
/// The camera wall at the security desk, after scripts/cctv.gd: six views, drawn small and slowly.
/// Each camera renders into its own 192 × 144 texture, one of them every 0.11 s, and the six glow on
/// screens laid exactly under the wall's frames on the glass.
/// </summary>
public sealed partial class ProjectGame
{
    private static readonly string[] FeedNames =
    [
        "CAM 01  LOADING DOCK", "CAM 02  CORRIDOR", "CAM 03  ZONE A · AISLE 2",
        "CAM 04  ZONE B · AISLE 2", "CAM 05  UPS ROOM", "CAM 06  MEET-ME ROOM"
    ];

    /// <summary>A void well below the building where the wall's own camera hangs.</summary>
    private static readonly Vector3 WallEye = new(0, -400, 0);
    private const float WallFov = 50 * PI / 180, WallD = 1;

    private sealed class Feeds
    {
        public readonly RenderTexture[] Targets = new RenderTexture[6];
        public readonly Mesh[] Screens = new Mesh[6];
        public Mesh Back = null!;
    }

    private static Feeds? _feeds;
    private int _wallTick = -1;

    private static Feeds TheFeeds
    {
        get
        {
            lock (ArtGate)
            {
                if (_feeds != null) return _feeds;
                var f = new Feeds();
                Vertex V(float x, float y, float u, float v) => new(new(x, y, 0), Vector3.UnitZ, Vector4.One, new(u, v));
                Vertex[] vertices = [V(-.5f, .5f, 0, 0), V(.5f, .5f, 1, 0), V(.5f, -.5f, 1, 1), V(-.5f, -.5f, 0, 1)];
                uint[] indices = [0, 2, 1, 0, 3, 2];
                var uv = vertices.Select(v => v.UV).ToArray();
                for (int i = 0; i < 6; i++)
                {
                    f.Targets[i] = new RenderTexture(192, 144);
                    // black, and lit only by what the camera sees: a grey-green monitor, scaled up as
                    // cctv.gdshader does, after the engine's tone curve takes its share
                    f.Screens[i] = new Mesh(vertices, indices)
                    {
                        Material = new PbrMaterial(new(0, 0, 0, 1), 0, 1, new Vector3(.8f, 1, .86f) * 5.5f),
                        // nearest: a monitor's pixels are big
                        Maps = new SurfaceMaps(Emissive: new TextureMap(f.Targets[i].Image, MinFilter: 9728, MagFilter: 9728)),
                        Uv1 = uv
                    };
                }
                f.Back = new Mesh(vertices, indices) { Material = new PbrMaterial(new(0, 0, 0, 1), 0, 1, Lin3(.008f, .01f, .012f) * 6) };
                return f;
            }
        }
    }

    /// <summary>Where the six frames sit on the glass, as cctv.gd scales its 1184 × 632 grid to fit.</summary>
    private static (Vector2 Origin, float K) WallLayout(float aspect)
    {
        var room = new Vector2(Glass.Height * aspect, Glass.Height);
        float k = Min(1, Min(room.X / 1208, room.Y / 648));
        return ((room - new Vector2(1184, 632) * k) * .5f, k);
    }

    private static Vector2 FeedAt(int i) => new(i % 3 * 400, i / 3 * 316);

    /// <summary>The wall: the six views, and the screens they glow on in front of the wall's camera.</summary>
    private void DrawWall(Scene scene, Art art, float aspect)
    {
        var feeds = TheFeeds;
        // the views need the whole building, not just what the wall's camera sees
        scene.ViewProjection = CreateScale(.001f, .001f, .0002f) * CreateTranslation(0, 0, .5f);
        art.Static.AppendVisible(scene);
        var pose = new CameraPose(WallEye, WallEye - Vector3.UnitZ, WallFov);
        scene.ViewProjection = pose.ViewProjection(aspect, .05f, 10);
        // the eye that haze is measured from is the wall's, or the screens would sit in the fog
        scene.Lighting = scene.Lighting!.Value with { EyeTime = new(WallEye, _tick / 60f) };

        // one camera at a time, every 0.11 s, round the wall; all six as the wall comes on
        // (a frame drawn again at the same tick, paused or seeking, shows every screen)
        int slot = _tick / 7;
        bool all = _tick - _cctvOpenedAt < 30 || _tick == _wallTick;
        _wallTick = _tick;
        for (int i = 0; i < 6; i++)
        {
            if (!all && slot % 6 != i) continue;
            var (eye, look) = World.Cameras[i];
            scene.Views.Add(CameraView.Look(feeds.Targets[i], new CameraPose(eye, look, 78 * PI / 180), .05f, 45) with
            {
                ClearColor = new(0, 0, 0, 1),
                Tint = new(.8f, 1, .86f),
                Lens = new Lens(1, .15f, 0)
            });
        }

        // glass coordinates to the plane one unit in front of the wall's camera
        float halfH = Tan(WallFov / 2) * WallD, halfW = halfH * aspect;
        Matrix4x4 Place(float x, float y, float w, float h)
        {
            float cx = (x + w / 2) / (Glass.Height * aspect) * 2 - 1, cy = 1 - (y + h / 2) / Glass.Height * 2;
            return CreateScale(w / (Glass.Height * aspect) * 2 * halfW, h / Glass.Height * 2 * halfH, 1)
                * CreateTranslation(WallEye + new Vector3(cx * halfW, cy * halfH, -WallD));
        }
        scene.Add(feeds.Back, Place(0, 0, Glass.Height * aspect, Glass.Height) * CreateTranslation(0, 0, -.01f), Vector4.One);
        var (origin, k) = WallLayout(aspect);
        for (int i = 0; i < 6; i++)
        {
            var at = origin + FeedAt(i) * k;
            scene.Add(feeds.Screens[i], Place(at.X, at.Y, 384 * k, 288 * k), Vector4.One);
        }
    }

    /// <summary>The wall's burnt-in text: names, tags, the stamp, and the noise on each screen.</summary>
    private void WallText(Glass g, float w, float h)
    {
        var (origin, k) = WallLayout(w / h);
        for (int i = 0; i < 6; i++)
        {
            var at = origin + FeedAt(i) * k;
            float fw = 384 * k, fh = 288 * k;
            float noise = i == _cctvCam && _cctvStatic > 0 ? Math.Min(1, _cctvStatic * 4) : .05f;
            GrainIn(g, at.X, at.Y, fw, fh, noise, i);
            g.Run(at.X + 8 * k, at.Y + 6 * k, FeedNames[i], 12 * k, Ink);
            if (i == _cctvCam && _cctvTag != "") g.Run(at.X + 8 * k, at.Y + 264 * k, _cctvTag, 12 * k, new(1, .7f, .28f, 1));
        }
        g.Run(origin.X, origin.Y + 612 * k, $"HALDEN DC-3 · SECURITY · {Clock(_clock)}          E  step away", 12 * k, new(.5f, .53f, .57f, 1));
    }

    /// <summary>A monitor's noise over one screen; at full strength the picture is gone.</summary>
    private void GrainIn(Glass g, float x0, float y0, float w, float h, float k, int salt)
    {
        uint seed = (uint)(_tick / 4 * 6 + salt) * 2654435761u;
        int n = (int)(220 * k);
        for (int i = 0; i < n; i++)
        {
            seed = seed * 1664525 + 1013904223;
            float x = (seed >> 8) % 10000 / 10000f * (w - 6);
            seed = seed * 1664525 + 1013904223;
            float y = (seed >> 8) % 10000 / 10000f * (h - 2);
            float v = (seed >> 4) % 100 / 100f * .7f;
            g.Rect(x0 + x, y0 + y, 2 + 4 * v, 2, new(v * .8f, v, v * .86f, .6f * Math.Min(1, k * 2)));
        }
        if (k > .5f) g.Rect(x0, y0, w, h, new(.05f, .06f, .055f, (k - .5f) * 1.6f));
    }
}
