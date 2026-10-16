namespace SmartVoxels;

public readonly record struct EntityLocation(EntityTypeId Type, int Row);

/// <summary>One <see cref="EntityTable"/> per entity type, plus id lookup and occupancy bookkeeping.</summary>
public sealed class EntityStore
{
    private readonly EntityTable[] _tables;
    private readonly Dictionary<EntityId, EntityLocation> _locations = [];
    private readonly VoxelGrid _voxels;
    private readonly OccupancyIndex _occupancy;
    private uint _nextId = 1;

    internal EntityStore(IReadOnlyList<EntityType> types, VoxelGrid voxels, OccupancyIndex occupancy)
    {
        _tables = types.Select(t => new EntityTable(t)).ToArray();
        _voxels = voxels;
        _occupancy = occupancy;
    }

    public IReadOnlyList<EntityTable> Tables => _tables;

    public EntityTable this[EntityTypeId type] => _tables[type.Value];

    public EntityTable this[EntityType type] => _tables[type.Id.Value];

    /// <summary>Total number of live entities.</summary>
    public int Count => _locations.Count;

    internal uint NextId => _nextId;

    public bool Contains(EntityId id) => _locations.ContainsKey(id);

    public bool TryLocate(EntityId id, out EntityLocation location) => _locations.TryGetValue(id, out location);

    /// <summary>Creates an entity, or returns None if the voxel is out of bounds, solid, or taken by a solid body.</summary>
    internal EntityId Create(EntityTypeId type, Int3 position, Direction facing)
    {
        var table = _tables[type.Value];
        if (!_voxels.InBounds(position))
        {
            return EntityId.None;
        }

        int index = _voxels.IndexOf(position);
        if (_voxels.Materials.IsSolid(_voxels.Get(index)))
        {
            return EntityId.None;
        }

        bool solid = table.Type.Body.Solid;
        if (solid && _occupancy.IsOccupied(index))
        {
            return EntityId.None;
        }

        var id = new EntityId(_nextId++);
        int row = table.Add(id, position, facing);
        _locations[id] = new EntityLocation(type, row);
        if (solid)
        {
            _occupancy.Set(index, id);
        }

        return id;
    }

    internal bool Destroy(EntityId id)
    {
        if (!_locations.Remove(id, out var location))
        {
            return false;
        }

        var table = _tables[location.Type.Value];
        if (table.Type.Body.Solid)
        {
            _occupancy.Clear(_voxels.IndexOf(table.Positions[location.Row]), id);
        }

        var moved = table.RemoveAt(location.Row);
        if (moved.IsValid)
        {
            _locations[moved] = location;
        }

        return true;
    }

    /// <summary>Moves an entity, keeping occupancy in sync. Fails if the target is blocked.</summary>
    internal bool TryRelocate(EntityId id, Int3 to)
    {
        if (!_locations.TryGetValue(id, out var location) || !_voxels.InBounds(to))
        {
            return false;
        }

        int target = _voxels.IndexOf(to);
        if (_voxels.Materials.IsSolid(_voxels.Get(target)))
        {
            return false;
        }

        var table = _tables[location.Type.Value];
        if (table.Type.Body.Solid)
        {
            if (_occupancy.IsOccupied(target))
            {
                return false;
            }

            _occupancy.Clear(_voxels.IndexOf(table.Positions[location.Row]), id);
            _occupancy.Set(target, id);
        }

        table.SetPosition(location.Row, to);
        return true;
    }
}
