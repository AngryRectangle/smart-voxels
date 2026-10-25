namespace SmartVoxels;

/// <summary>
/// Read-only access to the world state S(t). Sensors and actuator preconditions only see the world through this,
/// so every entity decides from the same frozen state.
/// </summary>
public readonly struct WorldView
{
    private readonly World _world;

    internal WorldView(World world)
    {
        _world = world;
    }

    public Int3 Size => _world.Size;

    public long Tick => _world.Tick;

    public MaterialTable Materials => _world.Materials;

    public bool InBounds(Int3 p) => _world.Voxels.InBounds(p);

    public MaterialId MaterialAt(Int3 p) => _world.Voxels[p];

    public MaterialId MaterialAtOrDefault(Int3 p, MaterialId outside) => _world.Voxels.GetOrDefault(p, outside);

    /// <summary>True if p is inside the world and holds solid material. Outside the world counts as not solid.</summary>
    public bool IsSolid(Int3 p) => _world.Voxels.InBounds(p) && _world.Materials.IsSolid(_world.Voxels[p]);

    /// <summary>The solid entity at p, or None.</summary>
    public EntityId OccupantAt(Int3 p) =>
        _world.Voxels.InBounds(p) ? _world.Occupancy.Get(_world.Voxels.IndexOf(p)) : EntityId.None;

    /// <summary>
    /// True if solid material touches one of the 6 faces of p: what a clinging body can hold on to.
    /// Touching only along an edge or at a corner does not count.
    /// </summary>
    public bool HasSupport(Int3 p)
    {
        foreach (var offset in Directions.AllOffsets)
        {
            if (IsSolid(p + offset))
            {
                return true;
            }
        }

        return false;
    }

    public double Global(GlobalId id) => _world.Globals[id];
}
