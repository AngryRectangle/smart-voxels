namespace SmartVoxels;

/// <summary>Read-only view of one entity during sensing and intent collection.</summary>
public readonly struct EntityView
{
    private readonly EntityTable _table;
    private readonly int _row;

    internal EntityView(WorldView world, EntityTable table, int row)
    {
        World = world;
        _table = table;
        _row = row;
    }

    public WorldView World { get; }

    public EntityType Type => _table.Type;

    public EntityId Id => _table.Ids[_row];

    public Int3 Position => _table.Positions[_row];

    public Direction Facing => _table.Facings[_row];

    public T Get<T>(ColumnRef<T> column)
        where T : unmanaged => _table.ColumnData(column)[_row];

    public float GetAsFloat(IColumnRef column)
    {
        Type.EnsureOwns(column);
        return _table.RawColumn(column.Index).ReadAsFloat(_row);
    }
}

/// <summary>Mutable access to one entity while a committed action is applied.</summary>
public readonly struct ApplyContext
{
    private readonly EntityTable _table;
    private readonly int _row;

    internal ApplyContext(World world, EntityTable table, int row)
    {
        World = world;
        _table = table;
        _row = row;
    }

    public World World { get; }

    public EntityType Type => _table.Type;

    public EntityId Id => _table.Ids[_row];

    public Int3 Position => _table.Positions[_row];

    public Direction Facing => _table.Facings[_row];

    public ref T Get<T>(ColumnRef<T> column)
        where T : unmanaged => ref _table.ColumnData(column)[_row];

    public void SetFacing(Direction facing) => _table.SetFacing(_row, facing);
}

/// <summary>
/// Handle to one entity for code outside the action pipeline: world setup, systems and spawn initialisers.
/// Looks the entity up on every access, so it stays valid while other entities are removed.
/// </summary>
public readonly struct EntityRef
{
    private readonly World _world;

    internal EntityRef(World world, EntityId id)
    {
        _world = world;
        Id = id;
    }

    public EntityId Id { get; }

    public bool IsAlive => _world.Entities.Contains(Id);

    public EntityType Type => Table.Type;

    public Int3 Position => Table.Positions[Row];

    public Direction Facing => Table.Facings[Row];

    private EntityTable Table => _world.Entities[Locate().Type];

    private int Row => Locate().Row;

    public ref T Get<T>(ColumnRef<T> column)
        where T : unmanaged
    {
        var location = Locate();
        return ref _world.Entities[location.Type].ColumnData(column)[location.Row];
    }

    public void SetFacing(Direction facing)
    {
        var location = Locate();
        _world.Entities[location.Type].SetFacing(location.Row, facing);
    }

    private EntityLocation Locate() =>
        _world.Entities.TryLocate(Id, out var location)
            ? location
            : throw new InvalidOperationException($"{Id} does not exist.");
}
