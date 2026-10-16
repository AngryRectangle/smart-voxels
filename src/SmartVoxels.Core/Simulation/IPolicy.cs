namespace SmartVoxels;

/// <summary>
/// Chooses actions for all entities of one type at once, from their observations only. Policies never see the
/// world store, so a scripted C# policy and an external (Python) policy get exactly the same information.
/// </summary>
public interface IPolicy
{
    void Decide(PolicyBatch batch);
}

/// <summary>Observations in, actions out, for every entity of one type.</summary>
public sealed class PolicyBatch
{
    private readonly EntityTable _table;
    private readonly float[] _observations;
    private readonly ulong _seed;

    internal PolicyBatch(EntityTable table, float[] observations, ulong seed, long tick)
    {
        _table = table;
        _observations = observations;
        _seed = seed;
        Tick = tick;
    }

    public EntityType Type => _table.Type;

    public int Count => _table.Count;

    public long Tick { get; }

    public ReadOnlySpan<EntityId> Ids => _table.Ids;

    public int ObservationSize => Type.ObservationSize;

    /// <summary>All observations, [Count, ObservationSize] row-major.</summary>
    public ReadOnlySpan<float> Observations => _observations.AsSpan(0, Count * ObservationSize);

    /// <summary>Write one action per entity. Pre-filled with <see cref="ActionRequest.None"/>.</summary>
    public Span<ActionRequest> Actions => _table.Actions.AsSpan(0, Count);

    public ReadOnlySpan<float> Observation(int row) => _observations.AsSpan(row * ObservationSize, ObservationSize);

    public ReadOnlySpan<float> Observation(int row, SensorHandle sensor)
    {
        if (sensor.Type != Type.Id)
        {
            throw new ArgumentException($"The sensor does not belong to entity type '{Type.Name}'.", nameof(sensor));
        }

        return _observations.AsSpan(row * ObservationSize + sensor.Offset, sensor.Size);
    }

    /// <summary>Deterministic randomness for one entity this tick.</summary>
    public Rng RandomFor(int row) => Rng.For(_seed, Tick, Ids[row].Value, RngStreams.Policy);
}
