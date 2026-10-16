namespace SmartVoxels;

/// <summary>
/// Counter-based random numbers. A generator is a pure function of its key, so every value depends only on
/// (seed, tick, subject, stream) and never on the order in which entities or voxels are processed.
/// This keeps runs reproducible when the engine becomes multithreaded.
/// </summary>
public struct Rng
{
    private const ulong Gamma = 0x9E3779B97F4A7C15UL;

    private readonly ulong _key;
    private ulong _counter;

    public Rng(ulong key)
    {
        _key = key;
        _counter = 0;
    }

    public static Rng For(ulong seed, long tick, ulong subject, ulong stream) =>
        new(Hash(seed, (ulong)tick, subject, stream));

    public static ulong Hash(ulong a, ulong b, ulong c, ulong d)
    {
        ulong h = Mix(a + Gamma);
        h = Mix(h ^ (b + Gamma));
        h = Mix(h ^ (c + Gamma));
        return Mix(h ^ (d + Gamma));
    }

    /// <summary>SplitMix64 finaliser.</summary>
    public static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public ulong NextUInt64() => Mix(_key + Gamma * ++_counter);

    /// <summary>Uniform float in [0, 1).</summary>
    public float NextFloat() => (NextUInt64() >> 40) * (1f / (1 << 24));

    /// <summary>Uniform integer in [0, maxExclusive).</summary>
    public int NextInt(int maxExclusive)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxExclusive);
        return (int)(((NextUInt64() >> 32) * (ulong)maxExclusive) >> 32);
    }

    /// <summary>Uniform integer in [min, maxExclusive).</summary>
    public int NextInt(int min, int maxExclusive) => min + NextInt(maxExclusive - min);

    public bool Chance(float probability) => NextFloat() < probability;
}

/// <summary>Stream ids that keep different consumers of randomness independent of each other.</summary>
public static class RngStreams
{
    public const ulong Policy = 1;
    public const ulong Resolver = 2;
    public const ulong System = 3;
    public const ulong WorldGen = 4;
}
