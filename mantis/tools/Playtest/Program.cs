// Plays the night to each ending the way a person would, headless, and reports where it got
// stuck. With --write, the comply run becomes the game's recorded route (Assets/route.txt.gz).
//   dotnet run --project tools/Playtest -- [comply|defy|stay ...] [--write] [-v] [--air]
using System.Diagnostics;
using MantisProject;

if (args.Length >= 3 && args[0] == "--solids")
{
    float x = float.Parse(args[1]), z = float.Parse(args[2]);
    foreach (var b in ProjectGame.World.Solids)
        if (Math.Abs(b.Center.X - x) < b.HalfSize.X + .6f && Math.Abs(b.Center.Z - z) < b.HalfSize.Z + .6f && b.Center.Y - b.HalfSize.Y < 1.5f && b.Center.Y + b.HalfSize.Y > .1f)
            Console.WriteLine($"{b.Center}  half {b.HalfSize}");
    return 0;
}
if (args.Length >= 2 && args[0] == "--draw")
{
    // step the recorded route to a tick and report what one frame draws
    var g = new ProjectGame();
    int until = int.Parse(args[1]);
    g.Reset();
    var inputs = g.CommandReplay.Inputs.ToArray();
    int next = 0;
    while (g.Tick < until)
        g.StepCommand(next < inputs.Length && inputs[next].Tick == g.Tick + 1 ? inputs[next++].Input : default);
    var scene = g.Draw(true, 16 / 9f, 0);
    foreach (var b in scene.Batches)
        if ((b.Passes & Mantis.Rendering.RenderPass.Overlay) != 0)
            Console.WriteLine($"overlay vertices={b.Mesh.Vertices.Length} maxAlpha={b.Mesh.Vertices.Max(v => v.Color.W)} dark={b.Mesh.Vertices.Count(v => v.Color.X == 0 && v.Color.W > .3f)} first={b.Mesh.Vertices[0]} idx0={b.Mesh.Indices[0]},{b.Mesh.Indices[1]},{b.Mesh.Indices[2]}");
    Console.WriteLine($"batches={scene.Batches.Count} lights={scene.LocalLights?.Length}");
    return 0;
}
if (args.Length >= 2 && args[0] == "--md5") { Console.WriteLine(Sounds.VoiceName(args[1])); return 0; }
var endings = args.Where(a => !a.StartsWith('-')).DefaultIfEmpty("comply").ToList();
if (endings.Contains("all")) endings = ["comply", "defy", "stay"];
bool write = args.Contains("--write"), verbose = args.Contains("-v"), air = args.Contains("--air");
int failed = 0;
foreach (string ending in endings)
{
    var clock = Stopwatch.StartNew();
    string lastAir = "";
    void Air(ProjectGame g)
    {
        var a = g.State["air"]!;
        string now = $"watch={a["watch"]} pacing={a["pacing"]} moment={a["moment"]} hands={a["hands"]}";
        if (now == lastAir) return;
        lastAir = now;
        Console.WriteLine($"  air {g.Tick,6} {g.State["player"]!["room"],-9} dread={a["dread"]} out={a["out"]} {now} seen={a["seen"]!.ToJsonString()}");
    }
    var (inputs, failure, game) = ProjectGame.Playtest(ending, log: verbose ? Console.WriteLine : null, watch: air ? Air : null);
    var story = game.State["story"]!;
    string summary = $"ending={ending}  ticks={game.Tick} ({game.Tick / 3600.0:0.0} min)  inputs={inputs.Count}  act={story["act"]}  defy={story["defy"]}  caught={story["caught"]}  clock={story["clock"]}  {clock.Elapsed.TotalSeconds:0.0} s";
    if (failure != null)
    {
        failed++;
        Console.WriteLine($"PLAYTEST FAILED  {failure}\n  {summary}");
        continue;
    }
    Console.WriteLine($"PLAYTEST OK  {summary}");
    if (write && ending == "comply")
    {
        string path = Path.Combine(AppContext.BaseDirectory, "../../../../../Assets/route.txt.gz");
        Route.Save(Path.GetFullPath(path), inputs);
        Console.WriteLine($"  wrote {Path.GetFullPath(path)}");
    }
}
return failed;
