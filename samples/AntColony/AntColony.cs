using SmartVoxels.Actuators;
using SmartVoxels.Sensors;
using SmartVoxels.Server;
using SmartVoxels.Systems;

namespace SmartVoxels.Samples.AntColony;

/// <summary>Builds the ant colony world entirely through the public engine API.</summary>
internal sealed class AntColony
{
    private AntColony(World world, Terrain terrain, ColumnRef<ushort> carrying, ColonyGlobals globals)
    {
        World = world;
        Terrain = terrain;
        Carrying = carrying;
        Globals = globals;
    }

    public World World { get; }

    public Terrain Terrain { get; }

    public ColumnRef<ushort> Carrying { get; }

    public ColonyGlobals Globals { get; }

    /// <param name="context">Seed, and which entity types a host controls (only "ant" can be).</param>
    public static AntColony Create(AntColonySettings settings, ScenarioContext context)
    {
        bool scripted = !context.Controlled.Contains("ant");
        settings.Validate(scripted);
        ulong seed = context.Seed;
        var size = settings.WorldSize;
        var terrain = Terrain.Generate(size, seed);
        var spec = new WorldSpec(size, seed);

        var stone = spec.AddMaterial("stone", color: 0x7c7f87);
        var soil = spec.AddMaterial("soil", color: 0x8b5a34);
        var grass = spec.AddMaterial("grass", color: 0x5f9e3b);
        var food = spec.AddMaterial("food", color: 0xf2c14e);

        var globals = new ColonyGlobals(
            Food: spec.AddGlobal("colony_food", settings.InitialFood),
            Delivered: spec.AddGlobal("food_delivered"),
            Born: spec.AddGlobal("ants_born"),
            Died: spec.AddGlobal("ants_died"));

        var ant = spec.AddEntityType("ant", new Body(Solid: true, Locomotion.Clinging), color: 0x2b1b14);
        var columns = new AntColumns(
            Ant: ant.Id,
            Energy: ant.AddColumn("energy", settings.MaxEnergy),
            Carrying: ant.AddColumn<ushort>("carrying"),
            CarriedBefore: ant.AddColumn<ushort>("carried_before"),
            Reward: ant.AddRewardColumn());

        var eyes = new LocalVoxels(settings.EyeRadius);
        var body = new AntBody(
            Eyes: eyes,
            EyesSensor: ant.AddSensor(eyes, "eyes"),
            SelfSensor: ant.AddSensor(new SelfState(columns.Energy, columns.Carrying)),
            HomeSensor: ant.AddSensor(new Beacon(terrain.NestCenter), "home"),
            FacingSensor: ant.AddSensor(new Facing()),
            Locomotion: ant.Body.Locomotion,
            Move: ant.AddActuator(new Move()),
            Dig: ant.AddActuator(new Dig(soil, grass)),
            PickUp: ant.AddActuator(new PickUp(columns.Carrying, food)),
            Drop: ant.AddActuator(new Place(columns.Carrying), "drop"));
        if (scripted)
        {
            ant.Policy = new ScriptedAnt(body, food, [soil, grass], terrain, settings.HungryBelow);
        }

        spec.AddSystem(new Metabolism(columns, globals, settings), every: 10);
        spec.AddSystem(new Nest(terrain, columns, food, globals, settings), every: 5);
        spec.AddSystem(new FoodRegrowth(terrain, food, grass), every: settings.FoodRegrowthInterval);
        spec.AddSystem(new ForagingRewards(terrain, columns, food, settings));

        // Last, so ants that lost their footing to the systems above fall in the same tick.
        spec.AddSystem(new Gravity());

        context.ShowHeldMaterial(columns.Carrying);
        var world = context.CreateWorld(spec);
        terrain.Build(world, stone, soil, grass, food);

        var rng = Rng.For(seed, 0, 2, RngStreams.WorldGen);
        for (int spawned = 0, attempts = 0; spawned < settings.Ants && attempts < 1000; attempts++)
        {
            var cell = new Int3(
                rng.NextInt(terrain.ChamberMin.X, terrain.ChamberMax.X + 1),
                rng.NextInt(terrain.ChamberMin.Y, terrain.ChamberMax.Y + 1),
                terrain.ChamberMin.Z);
            if (world.Spawn(ant, cell, (Direction)rng.NextInt(4)).IsValid)
            {
                spawned++;
            }
        }

        return new AntColony(world, terrain, columns.Carrying, globals);
    }
}
