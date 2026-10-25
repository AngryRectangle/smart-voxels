using SmartVoxels.Actuators;
using SmartVoxels.Sensors;
using SmartVoxels.Systems;

namespace SmartVoxels.Samples.AntNest;

/// <summary>One colony: its nest plan, its worker and queen types, and the columns the sample reads back.</summary>
internal sealed record Colony(string Name, NestPlan Plan, EntityType Worker, EntityType Queen, ColumnRef<ushort> Carrying, ColonyStats Stats);

/// <summary>Builds a forest with ant colonies in it, entirely through the public engine API.</summary>
internal sealed class AntNest
{
    /// <summary>How far from an entrance spoil is simulated as sand; covers the mound with room to spare.</summary>
    private const int SettlingRadius = 14;

    private static readonly (string Name, uint Worker, uint Queen)[] Species =
    [
        ("black", 0x1d1410, 0x7a3cc8),
        ("red", 0xb3261a, 0xe05cff),
        ("yellow", 0xd9a21b, 0x9c5cff),
        ("brown", 0x6e4320, 0xb05cff),
    ];

    private AntNest(World world, Terrain terrain, NestMaterials materials, IReadOnlyList<Colony> colonies, GlobalId trailCells)
    {
        World = world;
        TrailCells = trailCells;
        Terrain = terrain;
        Materials = materials;
        Colonies = colonies;
    }

    public static int MaxColonies => Species.Length;

    public World World { get; }

    public Terrain Terrain { get; }

    public NestMaterials Materials { get; }

    public IReadOnlyList<Colony> Colonies { get; }

    public GlobalId TrailCells { get; }

    public static AntNest Create(Int3 size, ulong seed, int colonies)
    {
        var terrain = Terrain.Generate(size, seed, colonies);

        // Ants squeeze past each other in tunnels.
        var spec = new WorldSpec(size, seed) { AllowSwaps = true };
        var materials = new NestMaterials(spec);
        var trailCells = spec.AddGlobal("trail_cells");

        var built = new List<(Colony Colony, ColumnRef<int> Age, ColumnRef<byte> Reserve, ColumnRef<byte> Offspring)>();
        for (int c = 0; c < colonies; c++)
        {
            built.Add(AddColony(spec, materials, new NestPlan(terrain.Sites[c], seed), Species[c]));
        }

        spec.AddSystem(new Aphids(terrain, materials), every: 10);
        spec.AddSystem(new SeedFall(terrain, materials), every: 20);
        spec.AddSystem(new Trampling(terrain, materials, built.Select(b => (b.Colony.Worker.Id, b.Colony.Carrying)).ToArray(), trailCells));
        spec.AddSystem(new Gravity());

        var world = World.Create(spec);
        terrain.Build(world, materials);
        var rng = Rng.For(seed, 0, 2, RngStreams.WorldGen);
        foreach (var (colony, age, reserve, offspring) in built)
        {
            Found(world, colony, age, reserve, offspring, ref rng);
        }

        return new AntNest(world, terrain, materials, built.Select(b => b.Colony).ToArray(), trailCells);
    }

    /// <summary>Loose spoil outside a colony's nest, and how high its mound rises above the entrance.</summary>
    public (int Spoil, int Height) SurveyMound(Colony colony)
    {
        var voxels = World.Voxels;
        var e = colony.Plan.Entrance;
        int spoil = 0, top = e.Z - 1;
        for (int z = e.Z - 1; z < World.Size.Z; z++)
        {
            for (int y = Math.Max(0, e.Y - SettlingRadius); y <= Math.Min(World.Size.Y - 1, e.Y + SettlingRadius); y++)
            {
                for (int x = Math.Max(0, e.X - SettlingRadius); x <= Math.Min(World.Size.X - 1, e.X + SettlingRadius); x++)
                {
                    var p = new Int3(x, y, z);
                    if (Materials.IsLoose(voxels[p]) && !colony.Plan.Contains(p - e))
                    {
                        spoil++;
                        top = Math.Max(top, z);
                    }
                }
            }
        }

        return (spoil, top - e.Z + 1);
    }

    private static (Colony, ColumnRef<int>, ColumnRef<byte>, ColumnRef<byte>) AddColony(
        WorldSpec spec, NestMaterials materials, NestPlan plan, (string Name, uint Worker, uint Queen) species)
    {
        var stats = ColonyStats.Declare(spec, species.Name);

        var queen = spec.AddEntityType($"{species.Name} queen", new Body(Solid: true, Locomotion.Clinging), species.Queen);
        var reserve = queen.AddColumn<byte>("reserve");
        var offspring = queen.AddColumn<byte>("offspring");
        var queenEyes = new LocalVoxels(radius: 2);
        queen.Policy = new Queen(new QueenBody(
            Eyes: queenEyes,
            EyesSensor: queen.AddSensor(queenEyes),
            SelfSensor: queen.AddSensor(new SelfState(reserve, offspring)),
            Lay: queen.AddActuator(new Lay(reserve, offspring, materials.Egg, stats.Laid))));

        var worker = spec.AddEntityType($"{species.Name} worker", new Body(Solid: true, Locomotion.Clinging), species.Worker);
        var carrying = worker.AddColumn<ushort>("carrying");
        var age = worker.AddColumn<int>("age");
        var rebuffedAt = worker.AddColumn("rebuffed_at", -1_000_000);
        var eyes = new LocalVoxels(radius: 3);
        worker.Policy = new Worker(
            new WorkerBody(
                Eyes: eyes,
                EyesSensor: worker.AddSensor(eyes),
                SelfSensor: worker.AddSensor(new SelfState(carrying, age, rebuffedAt)),
                HomeSensor: worker.AddSensor(new Beacon(plan.Entrance)),
                FacingSensor: worker.AddSensor(new Facing()),
                Locomotion: worker.Body.Locomotion,
                Move: worker.AddActuator(new Move()),
                Excavate: worker.AddActuator(new Excavate(carrying, materials.Loosened)),
                PickUp: worker.AddActuator(new PickUp(carrying, materials.Seeds, materials.Honeydew)),
                Place: worker.AddActuator(new Place(carrying)),
                Feed: worker.AddActuator(new Feed(carrying, rebuffedAt, materials, queen.Id, reserve, stats.Fed)),
                Store: worker.AddActuator(new Store(carrying, materials, stats.Stored))),
            materials,
            plan);

        spec.AddSystem(new Brood(plan, materials, worker.Id, stats), every: Brood.Every);
        spec.AddSystem(new Aging(worker.Id, age, carrying, queen.Id, offspring, materials, stats), every: Aging.Every);
        spec.AddSystem(new Census(plan, materials, worker.Id, stats), every: 10);
        spec.AddSystem(new Crumbling(plan, materials), every: 10);
        spec.AddSystem(new Settling(plan, materials, SettlingRadius), every: 2);

        return (new Colony(species.Name, plan, worker, queen, carrying, stats), age, reserve, offspring);
    }

    /// <summary>
    /// A newly founded colony: the top of the shaft and the founding chamber dug (through any roots in the way), the
    /// queen in her spot with a little reserve, and a few workers of mixed ages, so some dig and some forage.
    /// </summary>
    private static void Found(World world, Colony colony, ColumnRef<int> age, ColumnRef<byte> reserve, ColumnRef<byte> offspring, ref Rng rng)
    {
        var plan = colony.Plan;
        foreach (var cell in plan.Cells)
        {
            if (plan.IsFounding(cell - plan.Entrance))
            {
                world.Voxels[cell] = MaterialId.Air;
            }
        }

        var queen = world.Entity(world.Spawn(colony.Queen, plan.Entrance + plan.QueenOffset));
        queen.Get(reserve) = ColonyRules.InitialReserve;
        queen.Get(offspring) = ColonyRules.InitialWorkers;

        var floor = plan.Cells
            .Where(c => plan.IsFounding(c - plan.Entrance) && c.Z == plan.Entrance.Z - NestPlan.FirstChamberLevel && world.Voxels[c].IsAir)
            .ToArray();
        for (int spawned = 0, attempts = 0; spawned < ColonyRules.InitialWorkers && attempts < 1000; attempts++)
        {
            var id = world.Spawn(colony.Worker, floor[rng.NextInt(floor.Length)], (Direction)rng.NextInt(4));
            if (id.IsValid)
            {
                world.Entity(id).Get(age) = spawned * Worker.InsideAge / 2;
                spawned++;
            }
        }
    }
}
