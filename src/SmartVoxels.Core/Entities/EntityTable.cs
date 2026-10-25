namespace SmartVoxels;

/// <summary>
/// All live entities of one type as parallel arrays (SoA). Rows are dense; removing a row moves the last row
/// into the gap, so rows are not stable across despawns. Use <see cref="EntityId"/> for stable identity.
/// </summary>
public sealed class EntityTable
{
    private readonly IColumn[] _columns;
    private EntityId[] _ids = [];
    private Int3[] _positions = [];
    private Direction[] _facings = [];

    internal ActionRequest[] Actions = [];
    internal ActionResult[] Results = [];

    internal EntityTable(EntityType type)
    {
        Type = type;
        _columns = type.ColumnSpecs.Select(c => c.Create()).ToArray();
    }

    public EntityType Type { get; }

    public int Count { get; private set; }

    public ReadOnlySpan<EntityId> Ids => _ids.AsSpan(0, Count);

    public ReadOnlySpan<Int3> Positions => _positions.AsSpan(0, Count);

    public ReadOnlySpan<Direction> Facings => _facings.AsSpan(0, Count);

    /// <summary>The action each entity requested in the last step.</summary>
    public ReadOnlySpan<ActionRequest> LastActions => Actions.AsSpan(0, Count);

    /// <summary>The outcome of each entity's last action, including failure reasons.</summary>
    public ReadOnlySpan<ActionResult> LastResults => Results.AsSpan(0, Count);

    internal int ColumnCount => _columns.Length;

    public Span<T> Column<T>(ColumnRef<T> column)
        where T : unmanaged => ColumnData(column).AsSpan(0, Count);

    internal T[] ColumnData<T>(ColumnRef<T> column)
        where T : unmanaged
    {
        if (column.Type != Type.Id || _columns[column.Index] is not Column<T> typed)
        {
            throw new ArgumentException($"The column does not belong to entity type '{Type.Name}' or has a different element type.");
        }

        return typed.Data;
    }

    internal IColumn RawColumn(int index) => _columns[index];

    internal void SetPosition(int row, Int3 position) => _positions[row] = position;

    internal void SetFacing(int row, Direction facing) => _facings[row] = facing;

    internal int Add(EntityId id, Int3 position, Direction facing)
    {
        if (Count == _ids.Length)
        {
            Grow(Math.Max(16, Count * 2));
        }

        int row = Count++;
        _ids[row] = id;
        _positions[row] = position;
        _facings[row] = facing;
        Actions[row] = ActionRequest.None;
        Results[row] = ActionResult.None;
        foreach (var column in _columns)
        {
            column.Reset(row);
        }

        return row;
    }

    /// <summary>Removes a row by moving the last row into it. Returns the id of the moved entity, or None.</summary>
    internal EntityId RemoveAt(int row)
    {
        int last = --Count;
        if (row == last)
        {
            return EntityId.None;
        }

        _ids[row] = _ids[last];
        _positions[row] = _positions[last];
        _facings[row] = _facings[last];
        Actions[row] = Actions[last];
        Results[row] = Results[last];
        foreach (var column in _columns)
        {
            column.Move(last, row);
        }

        return _ids[row];
    }

    private void Grow(int capacity)
    {
        Array.Resize(ref _ids, capacity);
        Array.Resize(ref _positions, capacity);
        Array.Resize(ref _facings, capacity);
        Array.Resize(ref Actions, capacity);
        Array.Resize(ref Results, capacity);
        foreach (var column in _columns)
        {
            column.Resize(capacity);
        }
    }
}
