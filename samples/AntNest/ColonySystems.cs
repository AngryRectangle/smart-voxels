namespace SmartVoxels.Samples.AntNest;

internal static class ColonyRules
{
    /// <summary>A colony never has more members than this: the queen, her workers and her brood.</summary>
    public const int Capacity = 30;

    public const int InitialWorkers = 4;

    /// <summary>Meals the founding queen carries, so she lays her first eggs before anyone has foraged.</summary>
    public const int InitialReserve = 2;

    /// <summary>Workers live between these many ticks, set per ant.</summary>
    public const int MinLifespan = 3500;
    public const int MaxLifespan = 5000;
}

/// <summary>
/// Per-colony numbers for the viewer and the console. The ants never read them: counters are bumped by the actions
/// and life events they count, and <see cref="Census"/> takes stock of the nest.
/// </summary>
internal sealed record ColonyStats(
    GlobalId Workers,
    GlobalId Eggs,
    GlobalId Larvae,
    GlobalId Pupae,
    GlobalId Honey,
    GlobalId NestDug,
    GlobalId Laid,
    GlobalId Emerged,
    GlobalId Died,
    GlobalId Fed,
    GlobalId Stored)
{
    public static ColonyStats Declare(WorldSpec spec, string colony)
    {
        GlobalId Add(string name) => spec.AddGlobal($"{colony}_{name}");
        return new ColonyStats(
            Add("workers"), Add("eggs"), Add("larvae"), Add("pupae"), Add("honey"), Add("nest_dug"),
            Add("eggs_laid"), Add("emerged"), Add("died"), Add("meals_given"), Add("honey_stored"));
    }
}

/// <summary>
/// Brood develops by itself in the nest: an egg hatches into a hungry larva, which waits until a worker feeds it; a
/// fed larva pupates, and a pupa emerges as a worker of the colony. Each step happens with a fixed chance per run, so
/// development times vary as in real brood and no voxel needs a timer.
/// </summary>
internal sealed class Brood(NestPlan plan, NestMaterials materials, EntityTypeId worker, ColonyStats stats) : ISystem
{
    public const int Every = 10;

    // Mean stage lengths of about 200, 150 and 200 ticks.
    private const float HatchChance = Every / 200f;
    private const float PupateChance = Every / 150f;
    private const float EmergeChance = Every / 200f;

    public void Run(SystemContext context)
    {
        var voxels = context.World.Voxels;
        foreach (var cell in plan.Cells)
        {
            var m = voxels[cell];
            if (m != materials.Egg && m != materials.FedLarva && m != materials.Pupa)
            {
                continue;
            }

            var rng = context.Random((ulong)voxels.IndexOf(cell));
            if (m == materials.Egg && rng.Chance(HatchChance))
            {
                voxels[cell] = materials.Larva;
            }
            else if (m == materials.FedLarva && rng.Chance(PupateChance))
            {
                voxels[cell] = materials.Pupa;
            }
            else if (m == materials.Pupa && rng.Chance(EmergeChance))
            {
                context.Commands.SetVoxel(cell, MaterialId.Air);
                context.Commands.Spawn(worker, cell, (Direction)rng.NextInt(4));
                context.World.Globals[stats.Emerged] += 1;
            }
        }
    }
}

/// <summary>
/// Workers age and die at the end of their own lifespan. Spoil they were carrying drops where they die; food is
/// lost with them. The queen's count of living offspring goes down by one, so she lays a replacement once fed.
/// </summary>
internal sealed class Aging(
    EntityTypeId worker,
    ColumnRef<int> age,
    ColumnRef<ushort> carrying,
    EntityTypeId queen,
    ColumnRef<byte> offspring,
    NestMaterials materials,
    ColonyStats stats) : ISystem
{
    public const int Every = 10;

    private const ulong LifespanStream = 0x6c69666573706e;

    public void Run(SystemContext context)
    {
        var world = context.World;
        var workers = world.Entities[worker];
        var ages = workers.Column(age);
        var loads = workers.Column(carrying);
        for (int row = 0; row < workers.Count; row++)
        {
            ages[row] += Every;
            if (ages[row] < Lifespan(world.Seed, workers.Ids[row]))
            {
                continue;
            }

            context.Commands.Despawn(workers.Ids[row]);
            if (loads[row] != 0 && !materials.IsFood(loads[row]))
            {
                context.Commands.SetVoxel(workers.Positions[row], new MaterialId(loads[row]));
            }

            var queens = world.Entities[queen];
            if (queens.Count > 0 && queens.Column(offspring)[0] > 0)
            {
                queens.Column(offspring)[0]--;
            }

            world.Globals[stats.Died] += 1;
        }
    }

    private static int Lifespan(ulong seed, EntityId id) =>
        ColonyRules.MinLifespan + (int)(Rng.Hash(seed, id.Value, 0, LifespanStream) % (ColonyRules.MaxLifespan - ColonyRules.MinLifespan));
}

/// <summary>Takes stock of a colony for the viewer. Read-only as far as the simulation is concerned.</summary>
internal sealed class Census(NestPlan plan, NestMaterials materials, EntityTypeId worker, ColonyStats stats) : ISystem
{
    public void Run(SystemContext context)
    {
        var world = context.World;
        int eggs = 0, larvae = 0, pupae = 0, honey = 0, dug = 0;
        foreach (var cell in plan.Cells)
        {
            var m = world.Voxels[cell];
            eggs += m == materials.Egg ? 1 : 0;
            larvae += m == materials.Larva || m == materials.FedLarva ? 1 : 0;
            pupae += m == materials.Pupa ? 1 : 0;
            honey += m == materials.Honey ? 1 : 0;
            dug += materials.IsDiggable(m.Value) ? 0 : 1;
        }

        var g = world.Globals;
        g[stats.Workers] = world.Entities[worker].Count;
        g[stats.Eggs] = eggs;
        g[stats.Larvae] = larvae;
        g[stats.Pupae] = pupae;
        g[stats.Honey] = honey;
        g[stats.NestDug] = dug;
    }
}
