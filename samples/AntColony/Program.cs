using System.Diagnostics;
using SmartVoxels;
using SmartVoxels.Recording;
using SmartVoxels.Samples.AntColony;
using SmartVoxels.Server;

if (args is ["serve", .. var serveArgs])
{
    return ScenarioServer.Run(serveArgs, new AntColonyScenario());
}

var options = Options.Parse(args);
if (options is null)
{
    Console.WriteLine("usage: AntColony [--ticks 2000] [--seed 7] [--size 128x128x32] [--out out/ants.svrec | --no-record]");
    Console.WriteLine("       AntColony serve [--port 0]      (serve the ant_colony scenario to Python)");
    return 1;
}

var settings = new AntColonySettings { Size = [options.Size.X, options.Size.Y, options.Size.Z] };
var colony = AntColony.Create(settings, new ScenarioContext(options.Seed));
var world = colony.World;
using var recorder = options.OutPath is null ? null : new Recorder(world, options.OutPath);
recorder?.ShowHeldMaterial(colony.Carrying);
recorder?.Capture();

Console.WriteLine($"Ant colony {world.Size.X}x{world.Size.Y}x{world.Size.Z}, seed {world.Seed}, {world.Entities.Count} ants");
var stopwatch = Stopwatch.StartNew();
var lastReport = TimeSpan.Zero;
for (int t = 0; t < options.Ticks; t++)
{
    world.Step();
    recorder?.Capture();
    if (world.Tick % 100 == 0 || world.Tick == options.Ticks)
    {
        var elapsed = stopwatch.Elapsed;
        long ticks = world.Tick % 100 == 0 ? 100 : world.Tick % 100;
        Report(world, colony.Globals, (elapsed - lastReport).TotalMilliseconds / ticks);
        lastReport = elapsed;
    }
}

Console.WriteLine($"Done: {world.Tick} ticks in {stopwatch.Elapsed.TotalSeconds:F1} s, world hash {world.ComputeHash():x16}");
if (options.OutPath is not null)
{
    Console.WriteLine($"Recording: {Path.GetFullPath(options.OutPath)} ({recorder!.FrameCount} frames)");
}

return 0;

static void Report(World world, ColonyGlobals globals, double msPerTick)
{
    var g = world.Globals;
    var step = world.LastStep!;
    Console.WriteLine(
        $"tick {world.Tick,5} | ants {world.Entities.Count,3} | store {g[globals.Food],3} | delivered {g[globals.Delivered],4} " +
        $"| born {g[globals.Born],3} died {g[globals.Died],3} | ok {step.Count(ActionResult.Success),3} " +
        $"occupied {step.Count(ActionResult.Occupied),2} conflict {step.Count(ActionResult.LostConflict),2} | {msPerTick:F2} ms/tick");
}

internal sealed record Options(int Ticks, ulong Seed, Int3 Size, string? OutPath)
{
    public static Options? Parse(string[] args)
    {
        var options = new Options(2000, 7, new Int3(128, 128, 32), Path.Combine("out", "ants.svrec"));
        for (int i = 0; i < args.Length; i++)
        {
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (args[i])
            {
                case "--ticks" when int.TryParse(Next(), out int ticks) && ticks > 0:
                    options = options with { Ticks = ticks };
                    break;
                case "--seed" when ulong.TryParse(Next(), out ulong seed):
                    options = options with { Seed = seed };
                    break;
                case "--size" when TryParseSize(Next(), out var size):
                    options = options with { Size = size };
                    break;
                case "--out" when Next() is { } path:
                    options = options with { OutPath = path };
                    break;
                case "--no-record":
                    options = options with { OutPath = null };
                    break;
                default:
                    return null;
            }
        }

        return options;
    }

    private static bool TryParseSize(string? text, out Int3 size)
    {
        size = default;
        var parts = text?.Split('x');
        if (parts is not { Length: 3 } || !int.TryParse(parts[0], out int x) || !int.TryParse(parts[1], out int y) || !int.TryParse(parts[2], out int z))
        {
            return false;
        }

        size = new Int3(x, y, z);
        return true;
    }
}
