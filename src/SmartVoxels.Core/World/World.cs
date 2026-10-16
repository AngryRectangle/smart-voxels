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
        return Entities.Create(type.Id, position, facing);
    }

    /// <summary>Removes an entity immediately; for world setup. During a step, use the command buffer.</summary>
    public bool Despawn(EntityId id)
    {
        ThrowIfStepping();
        return Entities.Destroy(id);
    }

    public EntityRef Entity(EntityId id) => new(this, id);

    /// <summary>Moves an entity outside the action pipeline (e.g. gravity). Fails if the target is blocked.</summary>
    public bool TryTeleport(EntityId id, Int3 to) => Entities.TryRelocate(id, to);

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
