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

    /// <summary>True if any of the 26 neighbours of p is solid material (what a clinging body can hold on to).</summary>
    public bool HasSupport(Int3 p)
    {
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if ((dx | dy | dz) != 0 && IsSolid(new Int3(p.X + dx, p.Y + dy, p.Z + dz)))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public double Global(GlobalId id) => _world.Globals[id];
}
