using SmartVoxels.Actuators;
using SmartVoxels.Policies;

namespace SmartVoxels.Tests;

/// <summary>A small world of "bots" that do exactly what each test orders.</summary>
internal sealed class Scenario
{
    private readonly Dictionary<EntityId, ActionRequest> _orders = [];

    private Scenario(Int3 size, ulong seed, Locomotion locomotion, Action<WorldSpec>? configure)
    {
        var spec = new WorldSpec(size, seed);
        Stone = spec.AddMaterial("stone");
        Soil = spec.AddMaterial("soil");
        Bot = spec.AddEntityType("bot", new Body(Solid: true, locomotion));
        Carry = Bot.AddColumn<ushort>("carry");
        MoveAction = Bot.AddActuator(new Move());
        DigAction = Bot.AddActuator(new Dig(Soil));
        PickUpAction = Bot.AddActuator(new PickUp(Carry, Soil));
        PlaceAction = Bot.AddActuator(new Place(Carry));
        TurnAction = Bot.AddActuator(new Turn());
        Bot.Policy = new DelegatePolicy((batch, row) =>
            _orders.TryGetValue(batch.Ids[row], out var order) ? order : ActionRequest.None);
        configure?.Invoke(spec);
        World = World.Create(spec);
    }

    public World World { get; }

    public MaterialId Stone { get; }

    public MaterialId Soil { get; }

    public EntityType Bot { get; }

    public ColumnRef<ushort> Carry { get; }

    public ActuatorHandle MoveAction { get; }

    public ActuatorHandle DigAction { get; }

    public ActuatorHandle PickUpAction { get; }

    public ActuatorHandle PlaceAction { get; }

    public ActuatorHandle TurnAction { get; }

    public static Scenario Create(
        Int3? size = null,
        ulong seed = 1,
        Locomotion locomotion = Locomotion.Free,
        Action<WorldSpec>? configure = null) =>
        new(size ?? new Int3(8, 8, 4), seed, locomotion, configure);

    public EntityId Spawn(int x, int y, int z)
    {
        var id = World.Spawn(Bot, new Int3(x, y, z));
        Assert.True(id.IsValid, $"Could not spawn at ({x}, {y}, {z}).");
        return id;
    }

    public void Order(EntityId id, ActionRequest request) => _orders[id] = request;

    public void Move(EntityId id, Direction direction) => Order(id, MoveAction.With(direction));

    public void Step()
    {
        World.Step();
        _orders.Clear();
    }

    public Int3 PositionOf(EntityId id) => World.Entity(id).Position;

    public ActionResult ResultOf(EntityId id)
    {
        Assert.True(World.Entities.TryLocate(id, out var location));
        return World.Entities[location.Type].LastResults[location.Row];
    }

    /// <summary>Every solid bot is indexed exactly at its position.</summary>
    public void AssertOccupancyConsistent()
    {
        var table = World.Entities[Bot];
        int occupied = 0;
        for (int i = 0; i < World.Voxels.Count; i++)
        {
            if (World.Occupancy.IsOccupied(i))
            {
                occupied++;
            }
        }

        Assert.Equal(table.Count, occupied);
        for (int row = 0; row < table.Count; row++)
        {
            Assert.Equal(table.Ids[row], World.Occupancy.Get(World.Voxels.IndexOf(table.Positions[row])));
        }
    }
}
