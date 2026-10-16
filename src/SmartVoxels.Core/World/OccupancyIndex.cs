using System.Diagnostics;

namespace SmartVoxels;

/// <summary>
/// Which solid entity occupies each voxel; at most one per voxel. Dense for the prototype, behind an API that
/// lets it become sparse or chunked later. Non-solid entities are not indexed.
/// </summary>
public sealed class OccupancyIndex
{
    private readonly uint[] _cells;

    internal OccupancyIndex(int voxelCount)
    {
        _cells = new uint[voxelCount];
    }

    public EntityId Get(int index) => new(_cells[index]);

    public bool IsOccupied(int index) => _cells[index] != 0;

    internal void Set(int index, EntityId entity)
    {
        Debug.Assert(_cells[index] == 0, "Voxel is already occupied.");
        _cells[index] = entity.Value;
    }

    internal void Clear(int index, EntityId entity)
    {
        Debug.Assert(_cells[index] == entity.Value, "Voxel is not occupied by this entity.");
        _cells[index] = 0;
    }
}
