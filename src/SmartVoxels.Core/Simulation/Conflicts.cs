namespace SmartVoxels;

/// <summary>One entity competing for a voxel.</summary>
public readonly record struct Contender(EntityId Entity, EntityTypeId Type, byte Actuator, IntentKind Kind);

public readonly struct ConflictContext
{
    private readonly ulong _seed;
    private readonly int _voxelIndex;

    internal ConflictContext(WorldView world, Int3 voxel, int voxelIndex, ulong seed)
    {
        World = world;
        Voxel = voxel;
        _voxelIndex = voxelIndex;
        _seed = seed;
    }

    public WorldView World { get; }

    public Int3 Voxel { get; }

    public long Tick => World.Tick;

    /// <summary>Deterministic randomness for this voxel and tick.</summary>
    public Rng Random => Rng.For(_seed, Tick, (ulong)_voxelIndex, RngStreams.Resolver);
}

/// <summary>Decides which of several entities claiming the same voxel in one tick gets it.</summary>
public interface IConflictResolver
{
    /// <summary>
    /// Returns the index of the winner, or -1 to reject every claim. Contenders are sorted by entity id, so the
    /// result never depends on processing order.
    /// </summary>
    int PickWinner(ReadOnlySpan<Contender> contenders, in ConflictContext context);
}

public static class Resolvers
{
    /// <summary>Uniformly random winner, reproducible from the world seed.</summary>
    public static IConflictResolver RandomWinner { get; } = new RandomWinnerResolver();

    /// <summary>Nobody gets the voxel.</summary>
    public static IConflictResolver AllFail { get; } = new AllFailResolver();

    /// <summary>The oldest entity (lowest id) wins.</summary>
    public static IConflictResolver LowestId { get; } = new LowestIdResolver();

    /// <summary>Highest priority wins; ties are broken randomly.</summary>
    public static IConflictResolver ByPriority(Func<Contender, WorldView, int> priority) => new PriorityResolver(priority);

    private sealed class RandomWinnerResolver : IConflictResolver
    {
        public int PickWinner(ReadOnlySpan<Contender> contenders, in ConflictContext context) =>
            context.Random.NextInt(contenders.Length);
    }

    private sealed class AllFailResolver : IConflictResolver
    {
        public int PickWinner(ReadOnlySpan<Contender> contenders, in ConflictContext context) => -1;
    }

    private sealed class LowestIdResolver : IConflictResolver
    {
        public int PickWinner(ReadOnlySpan<Contender> contenders, in ConflictContext context) => 0;
    }

    private sealed class PriorityResolver(Func<Contender, WorldView, int> priority) : IConflictResolver
    {
        public int PickWinner(ReadOnlySpan<Contender> contenders, in ConflictContext context)
        {
            int best = int.MinValue, winner = -1, ties = 0;
            var rng = context.Random;
            for (int i = 0; i < contenders.Length; i++)
            {
                int p = priority(contenders[i], context.World);
                if (p > best)
                {
                    best = p;
                    winner = i;
                    ties = 1;
                }
                else if (p == best && rng.NextInt(++ties) == 0)
                {
                    // Reservoir sampling keeps every tied contender equally likely.
                    winner = i;
                }
            }

            return winner;
        }
    }
}
