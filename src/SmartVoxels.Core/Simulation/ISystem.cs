namespace SmartVoxels;

/// <summary>
/// World rules that run after actions are applied: physics, growth, metabolism, spawning. Systems run in the
/// order they were added, each on its own interval, and may read and write the whole world. Spawns and
/// despawns go through <see cref="SystemContext.Commands"/> and take effect at the end of the tick.
/// </summary>
public interface ISystem
{
    void Run(SystemContext context);
}

public sealed class SystemContext
{
    private readonly ulong _stream;

    internal SystemContext(World world, CommandBuffer commands, int systemIndex)
    {
        World = world;
        Commands = commands;
        _stream = RngStreams.System ^ ((ulong)(systemIndex + 1) << 32);
    }

    public World World { get; }

    public CommandBuffer Commands { get; }

    /// <summary>The tick being computed: the step from S(Tick) to S(Tick + 1).</summary>
    public long Tick => World.Tick;

    /// <summary>Deterministic randomness, independent per system and per <paramref name="subject"/>.</summary>
    public Rng Random(ulong subject = 0) => Rng.For(World.Seed, Tick, subject, _stream);
}

internal sealed record ScheduledSystem(ISystem System, int Every, int Offset)
{
    public bool IsDue(long tick) => tick >= Offset && (tick - Offset) % Every == 0;
}
