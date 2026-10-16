namespace SmartVoxels.Samples.AntColony;

internal static class AntRules
{
    public const float MaxEnergy = 100;

    /// <summary>Energy lost per metabolism run (every 10 ticks).</summary>
    public const float EnergyPerRun = 1;

    /// <summary>Ants below this go home to eat.</summary>
    public const float HungryBelow = 35;

    /// <summary>Ants in the chamber below this are fed from the colony store.</summary>
    public const float FedBelow = 70;

    public const int BirthCost = 4;
    public const int MaxPopulation = 400;
    public const int InitialAnts = 40;
    public const int InitialFood = 10;
}

internal sealed record ColonyGlobals(GlobalId Food, GlobalId Delivered, GlobalId Born, GlobalId Died);

/// <summary>Ants burn energy; starved ants die and leave their load where they fell.</summary>
internal sealed class Metabolism(EntityTypeId ant, ColumnRef<float> energy, ColumnRef<ushort> carrying, ColonyGlobals globals) : ISystem
{
    public void Run(SystemContext context)
    {
        var ants = context.World.Entities[ant];
        var energies = ants.Column(energy);
        var loads = ants.Column(carrying);
        for (int row = 0; row < ants.Count; row++)
        {
            energies[row] -= AntRules.EnergyPerRun;
            if (energies[row] > 0)
            {
                continue;
            }

            context.Commands.Despawn(ants.Ids[row]);
            if (loads[row] != 0)
            {
                context.Commands.SetVoxel(ants.Positions[row], new MaterialId(loads[row]));
            }

            context.World.Globals[globals.Died] += 1;
        }
    }
}

/// <summary>
/// The colony itself: food dropped in the chamber goes into the store, hungry ants in the chamber eat from it,
/// and surplus food hatches new ants on the chamber floor.
/// </summary>
internal sealed class Nest(Terrain terrain, EntityTypeId ant, ColumnRef<float> energy, MaterialId food, ColonyGlobals globals) : ISystem
{
    public void Run(SystemContext context)
    {
        var world = context.World;
        var voxels = world.Voxels;
        var store = world.Globals;

        for (int z = terrain.ChamberMin.Z; z <= terrain.ChamberMax.Z; z++)
        {
            for (int y = terrain.ChamberMin.Y; y <= terrain.ChamberMax.Y; y++)
            {
                for (int x = terrain.ChamberMin.X; x <= terrain.ChamberMax.X; x++)
                {
                    if (voxels[x, y, z] == food)
                    {
                        voxels[x, y, z] = MaterialId.Air;
                        store[globals.Food] += 1;
                        store[globals.Delivered] += 1;
                    }
                }
            }
        }

        var ants = world.Entities[ant];
        var energies = ants.Column(energy);
        for (int row = 0; row < ants.Count && store[globals.Food] >= 1; row++)
        {
            if (energies[row] < AntRules.FedBelow && terrain.InChamber(ants.Positions[row]))
            {
                energies[row] = AntRules.MaxEnergy;
                store[globals.Food] -= 1;
            }
        }

        var rng = context.Random();
        var chosen = new HashSet<Int3>();
        for (int attempt = 0; attempt < 16; attempt++)
        {
            if (store[globals.Food] < AntRules.BirthCost || ants.Count + chosen.Count >= AntRules.MaxPopulation)
            {
                break;
            }

            var cell = new Int3(
                rng.NextInt(terrain.ChamberMin.X, terrain.ChamberMax.X + 1),
                rng.NextInt(terrain.ChamberMin.Y, terrain.ChamberMax.Y + 1),
                terrain.ChamberMin.Z);
            if (world.Occupancy.IsOccupied(voxels.IndexOf(cell)) || !voxels[cell].IsAir || !chosen.Add(cell))
            {
                continue;
            }

            context.Commands.Spawn(ant, cell, (Direction)rng.NextInt(4));
            store[globals.Food] -= AntRules.BirthCost;
            store[globals.Born] += 1;
        }
    }
}

/// <summary>Food slowly regrows on the grass of its patch.</summary>
internal sealed class FoodRegrowth(Terrain terrain, MaterialId food, MaterialId grass) : ISystem
{
    public void Run(SystemContext context)
    {
        var world = context.World;
        var voxels = world.Voxels;
        for (int i = 0; i < terrain.FoodPatches.Count; i++)
        {
            var patch = terrain.FoodPatches[i];
            var rng = context.Random((ulong)i);
            int x = rng.NextInt(patch.X - patch.Radius, patch.X + patch.Radius + 1);
            int y = rng.NextInt(patch.Y - patch.Radius, patch.Y + patch.Radius + 1);
            if (!patch.Contains(x, y))
            {
                continue;
            }

            var top = new Int3(x, y, terrain.HeightAt(x, y));
            if (voxels[top].IsAir && voxels[top + Direction.Down.ToOffset()] == grass && !world.Occupancy.IsOccupied(voxels.IndexOf(top)))
            {
                voxels[top] = food;
            }
        }
    }
}
