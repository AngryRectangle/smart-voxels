using SmartVoxels.Actuators;
using SmartVoxels.Policies;
using SmartVoxels.Sensors;

namespace SmartVoxels.Tests;

public class ExternalControlTests
{
    private sealed record Setup(World World, EntityType Bot, ExternalPolicy Policy, ActuatorHandle Move, ColumnRef<float> Reward);

    private static Setup Create(Action<WorldSpec, EntityType, ColumnRef<float>>? configure = null)
    {
        var spec = new WorldSpec(new Int3(8, 8, 4), seed: 3);
        var bot = spec.AddEntityType("bot");
        var reward = bot.AddRewardColumn();
        bot.AddSensor(new Facing());
        bot.AddSensor(new Beacon(new Int3(0, 0, 0)), "origin");
        var move = bot.AddActuator(new Move());
        var policy = new ExternalPolicy();
        bot.Policy = policy;
        configure?.Invoke(spec, bot, reward);
        return new Setup(World.Create(spec), bot, policy, move, reward);
    }

    [Fact]
    public void Observe_exposes_what_the_policy_will_see_and_step_reuses_it()
    {
        var s = Create();
        s.World.Spawn(s.Bot, new Int3(2, 3, 1), Direction.PosY);

        s.World.Observe();
        var observation = s.World.ObservationsOf(s.Bot).ToArray();

        Assert.Equal(s.Bot.ObservationSize, observation.Length);
        Assert.Equal(1f, observation[(int)Direction.PosY]);
        Assert.Equal([-2f, -3f, -1f], observation[6..9]);
    }

    [Fact]
    public void External_actions_are_applied_in_row_order()
    {
        var s = Create();
        var a = s.World.Spawn(s.Bot, new Int3(1, 1, 1));
        var b = s.World.Spawn(s.Bot, new Int3(5, 5, 1));

        s.World.Observe();
        s.Policy.SetActions([s.Move.With(Direction.PosX), s.Move.With(Direction.NegY)]);
        s.World.Step();

        Assert.Equal(new Int3(2, 1, 1), s.World.Entity(a).Position);
        Assert.Equal(new Int3(5, 4, 1), s.World.Entity(b).Position);

        s.World.Step();
        Assert.Equal(new Int3(2, 1, 1), s.World.Entity(a).Position);
        Assert.Equal(ActionResult.None, s.World.Entities[s.Bot].LastResults[0]);
    }

    [Fact]
    public void Action_count_must_match_the_observed_entities()
    {
        var s = Create();
        s.World.Spawn(s.Bot, new Int3(1, 1, 1));
        s.World.Spawn(s.Bot, new Int3(5, 5, 1));

        s.World.Observe();
        s.Policy.SetActions([s.Move.With(Direction.PosX)]);

        Assert.Throws<InvalidOperationException>(s.World.Step);
    }

    [Fact]
    public void Observations_are_stale_after_the_world_changes()
    {
        var s = Create();
        s.World.Spawn(s.Bot, new Int3(1, 1, 1));
        s.World.Observe();

        s.World.Spawn(s.Bot, new Int3(5, 5, 1));
        Assert.Throws<InvalidOperationException>(() => s.World.ObservationsOf(s.Bot).Length);

        s.World.Observe();
        Assert.Equal(2 * s.Bot.ObservationSize, s.World.ObservationsOf(s.Bot).Length);

        s.World.Step();
        Assert.Throws<InvalidOperationException>(() => s.World.ObservationsOf(s.Bot).Length);
    }

    [Fact]
    public void Rewards_hold_what_was_earned_in_the_last_step_and_survive_despawn()
    {
        EntityId doomed = default;
        var s = Create((spec, bot, reward) =>
        {
            spec.AddSystem("pay", ctx =>
            {
                var bots = ctx.World.Entities[bot];
                var rewards = bots.Column(reward);
                for (int row = 0; row < bots.Count; row++)
                {
                    rewards[row] += 1f;
                    if (bots.Ids[row] == doomed && ctx.Tick == 1)
                    {
                        rewards[row] -= 10f;
                        ctx.Commands.Despawn(bots.Ids[row]);
                    }
                }
            });
        });
        var keeper = s.World.Spawn(s.Bot, new Int3(1, 1, 1));
        doomed = s.World.Spawn(s.Bot, new Int3(5, 5, 1));

        s.World.Step();
        s.World.Step();

        Assert.Equal(1f, s.World.Entity(keeper).Get(s.Reward));
        var departure = Assert.Single(s.World.LastStep!.Departures);
        Assert.Equal(new Departure(doomed, s.Bot.Id, -9f), departure);
    }

    [Fact]
    public void Sensor_and_actuator_names_are_unique_per_type()
    {
        var spec = new WorldSpec(new Int3(4, 4, 4));
        var bot = spec.AddEntityType("bot");
        bot.AddSensor(new Beacon(Int3.Zero));

        Assert.Throws<ArgumentException>(() => bot.AddSensor(new Beacon(new Int3(1, 1, 1))));
        bot.AddSensor(new Beacon(new Int3(1, 1, 1)), "other");
        Assert.Equal(["beacon", "other"], bot.SensorNames);

        bot.AddActuator(new Move());
        Assert.Throws<ArgumentException>(() => bot.AddActuator(new Move()));
        Assert.Equal(["move"], bot.ActuatorNames);
    }

    [Fact]
    public void Sensors_and_actuators_describe_their_layout()
    {
        var spec = new WorldSpec(new Int3(4, 4, 4));
        var soil = spec.AddMaterial("soil");
        var bot = spec.AddEntityType("bot");
        var energy = bot.AddColumn("energy", 1f);
        var carry = bot.AddColumn<ushort>("carry");
        ISensor eyes = new LocalVoxels(radius: 1, VoxelChannels.Material | VoxelChannels.Occupied);
        ISensor self = new SelfState(energy, carry);
        bot.AddSensor(eyes);
        bot.AddSensor(self);
        IActuator pickUp = new PickUp(carry, soil);
        bot.AddActuator(pickUp);

        Assert.Equal(["material", "occupied"], (IEnumerable<string>)eyes.Properties["channels"]);
        Assert.Equal(["energy", "carry"], (IEnumerable<string>)self.Properties["columns"]);
        Assert.Equal(Directions.Names, pickUp.ArgumentNames);
        Assert.Equal("carry", pickUp.Properties["carry_column"]);
        Assert.Equal([new ColumnInfo("energy", typeof(float)), new ColumnInfo("carry", typeof(ushort))], bot.Columns);
    }
}
