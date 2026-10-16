namespace SmartVoxels;

public sealed class Material
{
    internal Material(MaterialId id, string name, bool isSolid, uint color)
    {
        Id = id;
        Name = name;
        IsSolid = isSolid;
        Color = color;
    }

    public MaterialId Id { get; }

    public string Name { get; }

    /// <summary>Solid voxels block movement and give support to clinging bodies.</summary>
    public bool IsSolid { get; }

    /// <summary>Display colour (0xRRGGBB) for viewers. Has no effect on the simulation.</summary>
    public uint Color { get; }
}

/// <summary>Per-material properties, indexed by <see cref="MaterialId"/>. Id 0 is always air.</summary>
public sealed class MaterialTable
{
    private readonly List<Material> _materials = [];
    private bool[] _solid = [];
    private bool _frozen;

    internal MaterialTable()
    {
        Add("air", isSolid: false, color: 0x000000);
    }

    public int Count => _materials.Count;

    public IReadOnlyList<Material> All => _materials;

    public Material this[MaterialId id] => _materials[id.Value];

    public bool IsSolid(MaterialId id) => _solid[id.Value];

    public MaterialId? Find(string name)
    {
        foreach (var material in _materials)
        {
            if (material.Name == name)
            {
                return material.Id;
            }
        }

        return null;
    }

    internal MaterialId Add(string name, bool isSolid, uint color)
    {
        if (_frozen)
        {
            throw new InvalidOperationException("Materials cannot be added after a world has been created from the spec.");
        }

        if (_materials.Count > ushort.MaxValue)
        {
            throw new InvalidOperationException("Too many materials.");
        }

        if (Find(name) is not null)
        {
            throw new ArgumentException($"Material '{name}' already exists.", nameof(name));
        }

        var id = new MaterialId((ushort)_materials.Count);
        _materials.Add(new Material(id, name, isSolid, color));
        _solid = _materials.Select(m => m.IsSolid).ToArray();
        return id;
    }

    internal void Freeze() => _frozen = true;
}
