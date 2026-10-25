using System.Diagnostics;
using SmartVoxels;
using SmartVoxels.Recording;
using SmartVoxels.Samples.AntNest;

var options = Options.Parse(args);
if (options is null)
{
    Console.WriteLine($"usage: AntNest [--ticks 6000] [--seed 7] [--size 128x128x44] [--colonies 2 (1..{AntNest.MaxColonies})] [--every 2] [--out out/nest.svrec | --no-record]");
    return 1;
}

var forest = AntNest.Create(options.Size, options.Seed, options.Colonies);
var world = forest.World;
using var recorder = options.OutPath is null ? null : new Recorder(world, options.OutPath);
foreach (var colony in forest.Colonies)
{
    recorder?.ShowHeldMaterial(colony.Carrying);
}

recorder?.Capture();

Console.WriteLine(
    $"Forest {world.Size.X}x{world.Size.Y}x{world.Size.Z}, seed {world.Seed}, {forest.Terrain.Trees.Count} trees, " +
    $"colonies of at most {ColonyRules.Capacity}: {string.Join(", ", forest.Colonies.Select(c => $"{c.Name} at {c.Plan.Entrance}"))}");
var stopwatch = Stopwatch.StartNew();
var lastReport = TimeSpan.Zero;
for (int t = 0; t < options.Ticks; t++)
{
    world.Step();
    if (world.Tick % options.Every == 0 || world.Tick == options.Ticks)
    {
        recorder?.Capture();
    }

    if (world.Tick % 500 == 0 || world.Tick == options.Ticks)
    {
        var elapsed = stopwatch.Elapsed;
        long ticks = world.Tick % 500 == 0 ? 500 : world.Tick % 500;
        Report(forest, (elapsed - lastReport).TotalMilliseconds / ticks);
        lastReport = elapsed;
    }
}

Console.WriteLine($"Done: {world.Tick} ticks in {stopwatch.Elapsed.TotalSeconds:F1} s, world hash {world.ComputeHash():x16}");
if (options.OutPath is not null)
{
    Console.WriteLine($"Recording: {Path.GetFullPath(options.OutPath)} ({recorder!.FrameCount} frames)");
}

return 0;

static void Report(AntNest forest, double msPerTick)
{
    var world = forest.World;
    var g = world.Globals;
    Console.WriteLine($"tick {world.Tick,5} | trail {g[forest.TrailCells],3} | blocked {world.LastStep!.Count(ActionResult.Occupied),2} | {msPerTick:F2} ms/tick");
    foreach (var colony in forest.Colonies)
    {
        var s = colony.Stats;
        var (spoil, height) = forest.SurveyMound(colony);
        int members = 1 + (int)(g[s.Workers] + g[s.Eggs] + g[s.Larvae] + g[s.Pupae]);
        Console.WriteLine(
            $"    {colony.Name,-6} | {members,2}/{ColonyRules.Capacity}: queen, {g[s.Workers],2} workers, brood {g[s.Eggs]}/{g[s.Larvae]}/{g[s.Pupae]} " +
            $"| laid {g[s.Laid],3} emerged {g[s.Emerged],3} died {g[s.Died],3} | meals {g[s.Fed],3} honey {g[s.Honey],3}/{colony.Plan.VaultCapacity} " +
            $"| nest {g[s.NestDug],3}/{colony.Plan.Volume} | mound {spoil,3} high {height}");
    }
}

internal sealed record Options(int Ticks, ulong Seed, Int3 Size, int Colonies, int Every, string? OutPath)
{
    public static Options? Parse(string[] args)
    {
        var options = new Options(6000, 7, new Int3(128, 128, 44), 2, 2, Path.Combine("out", "nest.svrec"));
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
                case "--colonies" when int.TryParse(Next(), out int colonies) && colonies >= 1 && colonies <= AntNest.MaxColonies:
                    options = options with { Colonies = colonies };
                    break;
                case "--every" when int.TryParse(Next(), out int every) && every > 0:
                    options = options with { Every = every };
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

