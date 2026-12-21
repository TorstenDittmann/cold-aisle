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
    foreach (var grp in scene.Batches.GroupBy(b => (b.Passes, b.Mesh.Shading != null, b.Mesh.Vertices.Length > 2000 ? "big" : b.Mesh.Vertices.Length > 100 ? "mid" : "small")).OrderByDescending(x => x.Count()))
        Console.WriteLine($"  {grp.Key}: {grp.Count()} batches, {grp.Sum(b => b.Instances.Length)} instances, distinct meshes {grp.Select(b => b.Mesh).Distinct().Count()}");
    return 0;
}
if (args.Length >= 1 && args[0] == "--profile")
{
    // step the recorded route, timing the simulation and one Draw every 20 ticks, as the browser would
    var g = new ProjectGame();
    g.Reset();
    var inputs = g.CommandReplay.Inputs.ToArray();
    int next = 0, until = args.Length > 1 ? int.Parse(args[1]) : inputs[^1].Tick;
    var tick = new List<double>();
    var draw = new List<(double Ms, int Tick, int Batches, int Lights)>();
    var sw = new Stopwatch();
    while (g.Tick < until)
    {
        sw.Restart();
        g.StepCommand(next < inputs.Length && inputs[next].Tick == g.Tick + 1 ? inputs[next++].Input : default);
        tick.Add(sw.Elapsed.TotalMilliseconds);
        if (g.Tick % 20 == 0 && g.Tick > 600)
        {
            sw.Restart();
            var scene = g.Draw(true, 16 / 9f, 0);
            draw.Add((sw.Elapsed.TotalMilliseconds, g.Tick, scene.Batches.Count, scene.LocalLights?.Length ?? 0));
        }
    }
    double P(IEnumerable<double> v, double q) { var a = v.Order().ToArray(); return a[(int)(q * (a.Length - 1))]; }
    Console.WriteLine($"tick ms  median {P(tick, .5):0.000}  p95 {P(tick, .95):0.000}  max {tick.Max():0.00}");
    var d = draw.Select(x => x.Ms).ToArray();
    Console.WriteLine($"draw ms  median {P(d, .5):0.00}  p95 {P(d, .95):0.00}  max {d.Max():0.00}  batches~{draw.Average(x => x.Batches):0} lights~{draw.Average(x => x.Lights):0}");
    foreach (var x in draw.OrderByDescending(x => x.Ms).Take(8)) Console.WriteLine($"  slow draw {x.Ms:0.0} ms at tick {x.Tick}  batches {x.Batches} lights {x.Lights}");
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
