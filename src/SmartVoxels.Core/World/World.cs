namespace SmartVoxels;

/// <summary>
/// A running simulation: the authoritative world state plus the tick pipeline that advances it.
/// Each <see cref="Step"/> computes S(t + 1) from S(t).
/// </summary>
public sealed class World
{
    private readonly TickPipeline _pipeline;

    private World(WorldSpec spec)
    {
        spec.Freeze();
        Spec = spec;
        Voxels = new VoxelGrid(spec.Size, spec.Materials);
        Occupancy = new OccupancyIndex(Voxels.Count);
        Entities = new EntityStore(spec.EntityTypes, Voxels, Occupancy);
        Globals = new Globals(spec.GlobalDeclarations);
        _pipeline = new TickPipeline(this, spec);
    }

    public WorldSpec Spec { get; }

    public Int3 Size => Spec.Size;

    public ulong Seed => Spec.Seed;

    /// <summary>Number of completed steps.</summary>
    public long Tick { get; private set; }

    public MaterialTable Materials => Spec.Materials;

    public VoxelGrid Voxels { get; }

    public OccupancyIndex Occupancy { get; }

    public EntityStore Entities { get; }

    public Globals Globals { get; }

    public WorldView View => new(this);

    /// <summary>Statistics of the most recent step, or null before the first one.</summary>
    public StepStats? LastStep { get; private set; }

    public bool IsStepping { get; private set; }

    public static World Create(WorldSpec spec) => new(spec);

    /// <summary>
    /// Spawns an entity immediately; for world setup. Returns None if the voxel is out of bounds, solid or occupied.
    /// During a step, use <see cref="SystemContext.Commands"/> instead.
    /// </summary>
    public EntityId Spawn(EntityType type, Int3 position, Direction facing = Direction.PosX)
    {
        if (type.Id.Value >= Spec.EntityTypes.Count || Spec.EntityTypes[type.Id.Value] != type)
        {
            throw new ArgumentException($"Entity type '{type.Name}' belongs to a different spec.", nameof(type));
        }

        ThrowIfStepping();
        _pipeline.InvalidateObservations();
        return Entities.Create(type.Id, position, facing);
    }

    /// <summary>Removes an entity immediately; for world setup. During a step, use the command buffer.</summary>
    public bool Despawn(EntityId id)
    {
        ThrowIfStepping();
        _pipeline.InvalidateObservations();
        return Entities.Destroy(id);
    }

    public EntityRef Entity(EntityId id) => new(this, id);

    /// <summary>Moves an entity outside the action pipeline (e.g. gravity). Fails if the target is blocked.</summary>
    public bool TryTeleport(EntityId id, Int3 to)
    {
        _pipeline.InvalidateObservations();
        return Entities.TryRelocate(id, to);
    }

    /// <summary>
    /// Computes what every entity with a policy observes in the current state, so a host can hand the observations
    /// to an outside policy (see <see cref="Policies.ExternalPolicy"/>) before stepping. The next <see cref="Step"/>
    /// uses them instead of observing again. Spawning, despawning or teleporting discards them; after changing voxels
    /// or columns directly, call Observe again.
    /// </summary>
    public void Observe()
    {
        ThrowIfStepping();
        _pipeline.Observe();
    }

    /// <summary>
    /// The observations from <see cref="Observe"/> for one entity type, [count, ObservationSize] row-major in the
    /// order of the type's <see cref="EntityTable"/> rows. Valid until the next Observe or Step.
    /// </summary>
    public ReadOnlySpan<float> ObservationsOf(EntityType type)
    {
        if (type.Id.Value >= Spec.EntityTypes.Count || Spec.EntityTypes[type.Id.Value] != type)
        {
            throw new ArgumentException($"Entity type '{type.Name}' belongs to a different spec.", nameof(type));
        }

        return _pipeline.ObservationsOf(type);
    }

    public void Step()
    {
        if (IsStepping)
        {
            throw new InvalidOperationException("Step is not re-entrant.");
        }

        IsStepping = true;
        try
        {
            LastStep = _pipeline.Run();
            Tick++;
        }
        finally
        {
            IsStepping = false;
        }
    }

    /// <summary>Hash of the full world state, independent of entity storage order. Used for determinism checks.</summary>
    public ulong ComputeHash() => WorldHash.Compute(this);

    private void ThrowIfStepping()
    {
        if (IsStepping)
        {
            throw new InvalidOperationException("Use SystemContext.Commands to spawn or despawn during a step.");
        }
    }
}
