using SmartVoxels.Actuators;
using SmartVoxels.Sensors;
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

    public static AntColony Create(Int3 size, ulong seed)
    {
        var terrain = Terrain.Generate(size, seed);
        var spec = new WorldSpec(size, seed);

        var stone = spec.AddMaterial("stone", color: 0x7c7f87);
        var soil = spec.AddMaterial("soil", color: 0x8b5a34);
        var grass = spec.AddMaterial("grass", color: 0x5f9e3b);
        var food = spec.AddMaterial("food", color: 0xf2c14e);

        var globals = new ColonyGlobals(
            Food: spec.AddGlobal("colony_food", AntRules.InitialFood),
            Delivered: spec.AddGlobal("food_delivered"),
            Born: spec.AddGlobal("ants_born"),
            Died: spec.AddGlobal("ants_died"));

        var ant = spec.AddEntityType("ant", new Body(Solid: true, Locomotion.Clinging), color: 0x2b1b14);
        var energy = ant.AddColumn("energy", AntRules.MaxEnergy);
        var carrying = ant.AddColumn<ushort>("carrying");

        var eyes = new LocalVoxels(radius: 3);
        var body = new AntBody(
            Eyes: eyes,
            EyesSensor: ant.AddSensor(eyes),
            SelfSensor: ant.AddSensor(new SelfState(energy, carrying)),
            HomeSensor: ant.AddSensor(new Beacon(terrain.NestCenter)),
            FacingSensor: ant.AddSensor(new Facing()),
            Move: ant.AddActuator(new Move()),
            Dig: ant.AddActuator(new Dig(soil, grass)),
            PickUp: ant.AddActuator(new PickUp(carrying, food)),
            Drop: ant.AddActuator(new Place(carrying)));
        ant.Policy = new ScriptedAnt(body, food, [soil, grass], terrain);

        spec.AddSystem(new Gravity());
        spec.AddSystem(new Metabolism(ant.Id, energy, carrying, globals), every: 10);
        spec.AddSystem(new Nest(terrain, ant.Id, energy, food, globals), every: 5);
        spec.AddSystem(new FoodRegrowth(terrain, food, grass), every: 25);

        var world = World.Create(spec);
        terrain.Build(world, stone, soil, grass, food);

        var rng = Rng.For(seed, 0, 2, RngStreams.WorldGen);
        for (int spawned = 0, attempts = 0; spawned < AntRules.InitialAnts && attempts < 1000; attempts++)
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

        return new AntColony(world, terrain, carrying, globals);
    }
}
