namespace SmartVoxels.Samples.AntNest;

/// <summary>
/// Aphids drip honeydew: an aphid voxel with no droplet next to it now and then puts one into a free neighbouring
/// voxel beside or below it. Foragers who climb the trunk find it there.
/// </summary>
internal sealed class Aphids(Terrain terrain, NestMaterials materials) : ISystem
{
    private const float DripChance = 0.08f;

    private static readonly Direction[] Sides = [Direction.PosX, Direction.NegX, Direction.PosY, Direction.NegY, Direction.Down];

    public void Run(SystemContext context)
    {
        var world = context.World;
        var voxels = world.Voxels;
        Span<Int3> free = stackalloc Int3[Sides.Length];
        foreach (var tree in terrain.Trees)
        {
            foreach (var aphid in tree.Aphids)
            {
                if (voxels[aphid] != materials.Aphids)
                {
                    continue;
                }

                int count = 0;
                bool dripping = false;
                foreach (var side in Sides)
                {
                    var cell = aphid + side.ToOffset();
                    dripping |= voxels[cell] == materials.Honeydew;
                    if (voxels[cell].IsAir && !world.Occupancy.IsOccupied(voxels.IndexOf(cell)))
                    {
                        free[count++] = cell;
                    }
                }

                var rng = context.Random((ulong)voxels.IndexOf(aphid));
                if (!dripping && count > 0 && rng.Chance(DripChance))
                {
                    voxels[free[rng.NextInt(count)]] = materials.Honeydew;
                }
            }
        }
    }
}

/// <summary>Trees drop seeds onto the grass under their crowns, a few at a time.</summary>
internal sealed class SeedFall(Terrain terrain, NestMaterials materials) : ISystem
{
    private const float DropChance = 0.12f;
    private const int MaxSeedsPerTree = 3;

    public void Run(SystemContext context)
    {
        var world = context.World;
        var voxels = world.Voxels;
        for (int i = 0; i < terrain.Trees.Count; i++)
        {
            var tree = terrain.Trees[i];
            var rng = context.Random((ulong)i);
            if (!rng.Chance(DropChance) || SeedsUnder(world, tree) >= MaxSeedsPerTree)
            {
                continue;
            }

            int x = tree.X + rng.NextInt(-tree.Crown, tree.Crown + 1), y = tree.Y + rng.NextInt(-tree.Crown, tree.Crown + 1);
            if (!voxels.InBounds(new Int3(x, y, 0)))
            {
                continue;
            }

            var top = new Int3(x, y, terrain.HeightAt(x, y));
            var ground = voxels[top + Direction.Down.ToOffset()];
            if (voxels[top].IsAir && (ground == materials.Grass || ground == materials.Trampled) && !world.Occupancy.IsOccupied(voxels.IndexOf(top)))
            {
                voxels[top] = materials.Seeds;
            }
        }
    }

    private int SeedsUnder(World world, Tree tree)
    {
        int seeds = 0;
        for (int y = tree.Y - tree.Crown; y <= tree.Y + tree.Crown; y++)
        {
            for (int x = tree.X - tree.Crown; x <= tree.X + tree.Crown; x++)
            {
                var top = new Int3(x, y, 0);
                if (world.Voxels.InBounds(top) && world.Voxels[top with { Z = terrain.HeightAt(x, y) }] == materials.Seeds)
                {
                    seeds++;
                }
            }
        }

        return seeds;
    }
}

/// <summary>
/// Ants wear paths into the forest floor. Grass under a worker carrying food may get trampled, trampled grass may
/// wear down to a bare trail, and uncovered ground grows back slowly. Only loaded ants wear the ground, as only ants
/// returning with food lay trail pheromone, so a trail is the colony's memory of where food was found: foragers
/// prefer worn ground and wear it further, and trails to trees that stopped giving fade.
/// </summary>
internal sealed class Trampling(Terrain terrain, NestMaterials materials, IReadOnlyList<(EntityTypeId Worker, ColumnRef<ushort> Carrying)> workers, GlobalId trailCells) : ISystem
{
    private const float WearGrass = 0.25f;
    private const float WearTrampled = 0.12f;
    private const int RegrowEvery = 10;
    private const float RegrowTrail = 0.01f;
    private const float RegrowTrampled = 0.02f;

    public void Run(SystemContext context)
    {
        var world = context.World;
        var voxels = world.Voxels;
        foreach (var (worker, carrying) in workers)
        {
            var table = world.Entities[worker];
            var loads = table.Column(carrying);
            for (int row = 0; row < table.Count; row++)
            {
                var below = table.Positions[row] + Direction.Down.ToOffset();
                if (!materials.IsFood(loads[row]) || !voxels.InBounds(below))
                {
                    continue;
                }

                var ground = voxels[below];
                var rng = context.Random(table.Ids[row].Value);
                if (ground == materials.Grass && rng.Chance(WearGrass))
                {
                    voxels[below] = materials.Trampled;
                }
                else if (ground == materials.Trampled && rng.Chance(WearTrampled))
                {
                    voxels[below] = materials.Trail;
                }
            }
        }

        if (context.Tick % RegrowEvery != 0)
        {
            return;
        }

        // Worn ground can only be where grass was: the top voxel of the untouched terrain.
        int trail = 0;
        for (int y = 0; y < world.Size.Y; y++)
        {
            for (int x = 0; x < world.Size.X; x++)
            {
                var cell = new Int3(x, y, terrain.HeightAt(x, y) - 1);
                var ground = voxels[cell];
                if (ground != materials.Trail && ground != materials.Trampled)
                {
                    continue;
                }

                // Subjects above any entity id, so cells do not share random numbers with the ants above.
                var rng = context.Random((1UL << 40) + (ulong)voxels.IndexOf(cell));
                bool covered = !voxels[cell + Direction.Up.ToOffset()].IsAir;
                if (ground == materials.Trail)
                {
                    if (!covered && rng.Chance(RegrowTrail))
                    {
                        voxels[cell] = materials.Trampled;
                    }
                    else
                    {
                        trail++;
                    }
                }
                else if (!covered && rng.Chance(RegrowTrampled))
                {
                    voxels[cell] = materials.Grass;
                }
            }
        }

        world.Globals[trailCells] = trail;
    }
}

/// <summary>
/// Earth cannot stand on its own: a voxel of the nest plan held by at most one solid face crumbles into loose
/// spoil, which falls and is carried out like any other. Without this, digging around the shaft would leave thin
/// pillars in the middle of the chambers.
/// </summary>
internal sealed class Crumbling(NestPlan plan, NestMaterials materials) : ISystem
{
    public void Run(SystemContext context)
    {
        var world = context.World;
        var voxels = world.Voxels;
        foreach (var cell in plan.Cells)
        {
            var m = voxels[cell];
            if (!materials.IsDiggable(m.Value) || materials.IsLoose(m))
            {
                continue;
            }

            int held = 0;
            foreach (var offset in Directions.AllOffsets)
            {
                if (world.View.IsSolid(cell + offset))
                {
                    held++;
                }
            }

            if (held <= 1)
            {
                voxels[cell] = materials.Loosened[m];
            }
        }
    }
}

/// <summary>
/// Loose spoil behaves like dry sand: a grain with nothing under it falls, and a grain on a slope steeper than 45°
/// slides one step down it. Dumped earth heaps up at its angle of repose; grains that roll into the entrance fall
/// down the shaft for the ants to carry out again. Grains never come to rest in or against a voxel with an ant, so
/// ants are never buried: a grain above an ant waits until it moves on.
/// </summary>
internal sealed class Settling(NestPlan plan, NestMaterials materials, int radius) : ISystem
{
    private const float SlideChance = 0.5f;

    public void Run(SystemContext context)
    {
        var world = context.World;
        var voxels = world.Voxels;
        var occupancy = world.Occupancy;
        var size = world.Size;
        var e = plan.Entrance;
        int x0 = Math.Max(2, e.X - radius), x1 = Math.Min(size.X - 3, e.X + radius);
        int y0 = Math.Max(2, e.Y - radius), y1 = Math.Min(size.Y - 3, e.Y + radius);
        int z0 = Math.Max(2, e.Z - NestPlan.Depth - 1);
        int layer = size.X * size.Y;
        Span<int> sides = [1, -1, size.X, -size.X];
        Span<int> open = stackalloc int[4];

        // Bottom up, so a grain moves at most once per run: it only ever moves into layers already visited.
        for (int z = z0; z < size.Z - 1; z++)
        {
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    int i = voxels.IndexOf(new Int3(x, y, z));
                    var grain = voxels.Get(i);
                    if (!materials.IsLoose(grain))
                    {
                        continue;
                    }

                    int target = -1;
                    if (CanSettle(voxels, occupancy, i - layer, size.X, layer))
                    {
                        target = i - layer;
                    }
                    else
                    {
                        var rng = context.Random((ulong)i);
                        if (!rng.Chance(SlideChance))
                        {
                            continue;
                        }

                        int count = 0;
                        foreach (int side in sides)
                        {
                            if (IsOpen(voxels, occupancy, i + side) && CanSettle(voxels, occupancy, i + side - layer, size.X, layer))
                            {
                                open[count++] = i + side - layer;
                            }
                        }

                        if (count > 0)
                        {
                            target = open[rng.NextInt(count)];
                        }
                    }

                    if (target >= 0)
                    {
                        voxels.Set(target, grain);
                        voxels.Set(i, MaterialId.Air);
                    }
                }
            }
        }
    }

    private static bool IsOpen(VoxelGrid voxels, OccupancyIndex occupancy, int index) =>
        voxels.Get(index).IsAir && !occupancy.IsOccupied(index);

    private static bool CanSettle(VoxelGrid voxels, OccupancyIndex occupancy, int index, int row, int layer) =>
        IsOpen(voxels, occupancy, index)
        && !occupancy.IsOccupied(index + 1) && !occupancy.IsOccupied(index - 1)
        && !occupancy.IsOccupied(index + row) && !occupancy.IsOccupied(index - row)
        && !occupancy.IsOccupied(index + layer) && !occupancy.IsOccupied(index - layer);
}
