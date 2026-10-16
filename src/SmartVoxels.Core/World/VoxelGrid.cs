namespace SmartVoxels;

/// <summary>
/// Material per voxel, stored densely with x varying fastest. The layout is hidden behind accessors so it can
/// become chunked later without touching callers.
/// </summary>
public sealed class VoxelGrid
{
    private readonly ushort[] _cells;
    private readonly List<int> _changes = [];
    private bool _trackChanges;

    internal VoxelGrid(Int3 size, MaterialTable materials)
    {
        if (size.X <= 0 || size.Y <= 0 || size.Z <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, "World size must be positive on every axis.");
        }

        Size = size;
        Materials = materials;
        _cells = new ushort[checked(size.X * size.Y * size.Z)];
    }

    public Int3 Size { get; }

    public int Count => _cells.Length;

    public MaterialTable Materials { get; }

    public ReadOnlySpan<ushort> Raw => _cells;

    public MaterialId this[Int3 p]
    {
        get => new(_cells[CheckedIndex(p)]);
        set => Set(CheckedIndex(p), value);
    }

    public MaterialId this[int x, int y, int z]
    {
        get => this[new Int3(x, y, z)];
        set => this[new Int3(x, y, z)] = value;
    }

    public bool InBounds(Int3 p) =>
        (uint)p.X < (uint)Size.X && (uint)p.Y < (uint)Size.Y && (uint)p.Z < (uint)Size.Z;

    public int IndexOf(Int3 p) => p.X + Size.X * (p.Y + Size.Y * p.Z);

    public Int3 PositionOf(int index)
    {
        int x = index % Size.X;
        int rest = index / Size.X;
        return new Int3(x, rest % Size.Y, rest / Size.Y);
    }

    public MaterialId Get(int index) => new(_cells[index]);

    public void Set(int index, MaterialId material)
    {
        if (material.Value >= Materials.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(material), material, "Unknown material.");
        }

        ref ushort cell = ref _cells[index];
        if (cell == material.Value)
        {
            return;
        }

        cell = material.Value;
        if (_trackChanges)
        {
            _changes.Add(index);
        }
    }

    /// <summary>Material at <paramref name="p"/>, or <paramref name="outside"/> when p is out of bounds.</summary>
    public MaterialId GetOrDefault(Int3 p, MaterialId outside) => InBounds(p) ? new(_cells[IndexOf(p)]) : outside;

    /// <summary>Fills the box [min, maxExclusive), clipped to the world.</summary>
    public void Fill(Int3 min, Int3 maxExclusive, MaterialId material)
    {
        int x0 = Math.Max(min.X, 0), x1 = Math.Min(maxExclusive.X, Size.X);
        int y0 = Math.Max(min.Y, 0), y1 = Math.Min(maxExclusive.Y, Size.Y);
        int z0 = Math.Max(min.Z, 0), z1 = Math.Min(maxExclusive.Z, Size.Z);
        for (int z = z0; z < z1; z++)
        {
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    Set(IndexOf(new Int3(x, y, z)), material);
                }
            }
        }
    }

    /// <summary>Starts recording the indices of changed voxels, for viewers and recorders.</summary>
    public void EnableChangeTracking() => _trackChanges = true;

    /// <summary>Moves the indices changed since the last drain into <paramref name="into"/>. May contain duplicates.</summary>
    public void DrainChanges(List<int> into)
    {
        into.AddRange(_changes);
        _changes.Clear();
    }

    private int CheckedIndex(Int3 p) =>
        InBounds(p) ? IndexOf(p) : throw new ArgumentOutOfRangeException(nameof(p), p, "Position is outside the world.");
}
