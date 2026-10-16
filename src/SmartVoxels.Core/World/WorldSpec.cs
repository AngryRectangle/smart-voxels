namespace SmartVoxels;

/// <summary>
/// Declarative description of a world: size, seed, materials, entity types, globals, systems and conflict rules.
/// A spec is frozen once a world is created from it; several worlds can be created from one spec.
/// </summary>
public sealed class WorldSpec
{
    private readonly List<EntityType> _entityTypes = [];
    private readonly List<(string Name, double Initial)> _globals = [];
    private readonly List<ScheduledSystem> _systems = [];
    private IConflictResolver _resolver = Resolvers.RandomWinner;
    private bool _allowSwaps;
    private bool _frozen;

    public WorldSpec(Int3 size, ulong seed = 0)
    {
        if (size.X <= 0 || size.Y <= 0 || size.Z <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, "World size must be positive on every axis.");
        }

        Size = size;
        Seed = seed;
    }

    public Int3 Size { get; }

    public ulong Seed { get; }

    public MaterialTable Materials { get; } = new();

    public IReadOnlyList<EntityType> EntityTypes => _entityTypes;

    internal IReadOnlyList<(string Name, double Initial)> GlobalDeclarations => _globals;

    internal IReadOnlyList<ScheduledSystem> Systems => _systems;

    /// <summary>Decides contested voxels. Defaults to <see cref="Resolvers.RandomWinner"/>.</summary>
    public IConflictResolver ConflictResolver
    {
        get => _resolver;
        set
        {
            ThrowIfFrozen();
            _resolver = value;
        }
    }

    /// <summary>
    /// Whether two entities may swap places in one tick. Off by default; longer rotation cycles always succeed.
    /// </summary>
    public bool AllowSwaps
    {
        get => _allowSwaps;
        set
        {
            ThrowIfFrozen();
            _allowSwaps = value;
        }
    }

    public MaterialId AddMaterial(string name, bool solid = true, uint color = 0x808080)
    {
        ThrowIfFrozen();
        return Materials.Add(name, solid, color);
    }

    public EntityType AddEntityType(string name, Body? body = null, uint color = 0xffffff)
    {
        ThrowIfFrozen();
        if (_entityTypes.Any(t => t.Name == name))
        {
            throw new ArgumentException($"Entity type '{name}' already exists.", nameof(name));
        }

        var type = new EntityType(new EntityTypeId(checked((ushort)_entityTypes.Count)), name, body ?? new Body(), color);
        _entityTypes.Add(type);
        return type;
    }

    public GlobalId AddGlobal(string name, double initial = 0)
    {
        ThrowIfFrozen();
        if (_globals.Any(g => g.Name == name))
        {
            throw new ArgumentException($"Global '{name}' already exists.", nameof(name));
        }

        _globals.Add((name, initial));
        return new GlobalId(_globals.Count - 1);
    }

    /// <summary>Adds a system that runs on ticks where (tick - offset) is a non-negative multiple of every.</summary>
    public void AddSystem(ISystem system, int every = 1, int offset = 0)
    {
        ThrowIfFrozen();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(every);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        _systems.Add(new ScheduledSystem(system, every, offset));
    }

    public void AddSystem(string name, Action<SystemContext> run, int every = 1, int offset = 0) =>
        AddSystem(new Systems.DelegateSystem(name, run), every, offset);

    internal void Freeze()
    {
        if (_frozen)
        {
            return;
        }

        _frozen = true;
        Materials.Freeze();
        foreach (var type in _entityTypes)
        {
            type.Freeze();
        }
    }

    private void ThrowIfFrozen()
    {
        if (_frozen)
        {
            throw new InvalidOperationException("The spec cannot change after a world has been created from it.");
        }
    }
}
