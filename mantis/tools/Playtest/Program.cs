// Plays the night to each ending the way a person would, headless, and reports where it got
// stuck. With --write, the comply run becomes the game's recorded route (Assets/route.txt.gz).
//   dotnet run --project tools/Playtest -- [comply|defy|stay ...] [--write] [-v]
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
if (args.Length >= 2 && args[0] == "--md5") { Console.WriteLine(Sounds.VoiceName(args[1])); return 0; }
var endings = args.Where(a => !a.StartsWith('-')).DefaultIfEmpty("comply").ToList();
if (endings.Contains("all")) endings = ["comply", "defy", "stay"];
bool write = args.Contains("--write"), verbose = args.Contains("-v");
int failed = 0;
foreach (string ending in endings)
{
    var clock = Stopwatch.StartNew();
    var (inputs, failure, game) = ProjectGame.Playtest(ending, log: verbose ? Console.WriteLine : null);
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
