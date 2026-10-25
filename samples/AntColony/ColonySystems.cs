namespace SmartVoxels.Samples.AntColony;

internal sealed record ColonyGlobals(GlobalId Food, GlobalId Delivered, GlobalId Born, GlobalId Died);

/// <summary>Per-ant data columns the colony systems work on.</summary>
internal sealed record AntColumns(
    EntityTypeId Ant,
    ColumnRef<float> Energy,
    ColumnRef<ushort> Carrying,
    ColumnRef<ushort> CarriedBefore,
    ColumnRef<float> Reward);

/// <summary>Ants burn energy; starved ants die and leave their load where they fell.</summary>
internal sealed class Metabolism(AntColumns columns, ColonyGlobals globals, AntColonySettings settings) : ISystem
{
    public void Run(SystemContext context)
    {
        var ants = context.World.Entities[columns.Ant];
        var energies = ants.Column(columns.Energy);
        var loads = ants.Column(columns.Carrying);
        var rewards = ants.Column(columns.Reward);
        for (int row = 0; row < ants.Count; row++)
        {
            energies[row] -= settings.MetabolismCost;
            if (energies[row] > 0)
            {
                continue;
            }

            rewards[row] += settings.DeathReward;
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
internal sealed class Nest(Terrain terrain, AntColumns columns, MaterialId food, ColonyGlobals globals, AntColonySettings settings) : ISystem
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

        var ants = world.Entities[columns.Ant];
        var energies = ants.Column(columns.Energy);
        for (int row = 0; row < ants.Count && store[globals.Food] >= 1; row++)
        {
            if (energies[row] < settings.FedBelow && terrain.InChamber(ants.Positions[row]))
            {
                energies[row] = settings.MaxEnergy;
                store[globals.Food] -= 1;
            }
        }

        var rng = context.Random();
        var chosen = new HashSet<Int3>();
        for (int attempt = 0; attempt < 16; attempt++)
        {
            if (store[globals.Food] < settings.BirthCost || ants.Count + chosen.Count >= settings.MaxPopulation)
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

            context.Commands.Spawn(columns.Ant, cell, (Direction)rng.NextInt(4));
            store[globals.Food] -= settings.BirthCost;
            store[globals.Born] += 1;
        }
    }
}

/// <summary>
/// Pays ants for foraging: for picking up food, and for dropping it while inside the nest chamber. Scripted ants
/// ignore rewards; they are for policies that learn.
/// </summary>
internal sealed class ForagingRewards(Terrain terrain, AntColumns columns, MaterialId food, AntColonySettings settings) : ISystem
{
    public void Run(SystemContext context)
    {
        var ants = context.World.Entities[columns.Ant];
        var loads = ants.Column(columns.Carrying);
        var before = ants.Column(columns.CarriedBefore);
        var rewards = ants.Column(columns.Reward);
        for (int row = 0; row < ants.Count; row++)
        {
            if (before[row] == 0 && loads[row] == food.Value)
            {
                rewards[row] += settings.PickUpReward;
            }
            else if (before[row] == food.Value && loads[row] == 0 && terrain.InChamber(ants.Positions[row]))
            {
                rewards[row] += settings.DeliveryReward;
            }

            before[row] = loads[row];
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
