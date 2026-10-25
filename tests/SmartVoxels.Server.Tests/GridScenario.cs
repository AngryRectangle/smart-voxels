using System.ComponentModel;
using SmartVoxels.Actuators;
using SmartVoxels.Policies;
using SmartVoxels.Sensors;

namespace SmartVoxels.Server.Tests;

public enum GridFloor
{
    Stone,
    BareGround,
}

public sealed class GridSettings
{
    [Description("Edge length of the square floor.")]
    public int Width { get; init; } = 8;

    [Description("Bots placed along x = 1.")]
    public int Bots { get; init; } = 3;

    public GridFloor Floor { get; init; } = GridFloor.Stone;

    public float[] Weights { get; init; } = [0.5f, 1.5f];

    /// <summary>A broken scenario: adds a sensor only for odd seeds.</summary>
    public bool SeedDependentLayout { get; init; }
}

/// <summary>
/// Bots on a floor that earn 1 per successful move; bots reaching the far edge leave with a reward of -5.
/// A scripted "drone" type circles in place so tests can observe a type they do not control.
/// </summary>
internal sealed class GridScenario : Scenario<GridSettings>
{
    public override string Name => "grid";

    public override string Description => "Bots on a floor.";

    public override World Create(GridSettings settings, ScenarioContext context)
    {
        var spec = new WorldSpec(new Int3(settings.Width, settings.Width, 3), context.Seed);
        var stone = spec.AddMaterial("stone", color: 0x777777);
        spec.AddGlobal("moves");
        spec.AddGlobal("seed_parity", context.Seed % 2);

        var bot = spec.AddEntityType("bot", new Body(Solid: true));
        var reward = bot.AddRewardColumn();
        bot.AddSensor(new Facing());
        bot.AddSensor(new Beacon(Int3.Zero), "origin");
        if (settings.SeedDependentLayout && context.Seed % 2 == 1)
        {
            bot.AddSensor(new Beacon(Int3.Zero), "extra");
        }

        bot.AddActuator(new Move());
        bot.AddActuator(new Turn());
        bot.Policy = new DelegatePolicy((_, _) => ActionRequest.None);

        var drone = spec.AddEntityType("drone", new Body(Solid: false));
        drone.AddSensor(new Facing());
        var turn = drone.AddActuator(new Turn());
        drone.Policy = new DelegatePolicy((batch, row) => turn.With((Direction)(batch.Tick % 4)));

        spec.AddSystem("pay", ctx =>
        {
            var bots = ctx.World.Entities[bot];
            var rewards = bots.Column(reward);
            for (int row = 0; row < bots.Count; row++)
            {
                if (bots.LastResults[row] == ActionResult.Success)
                {
                    rewards[row] += 1;
                    ctx.World.Globals[new GlobalId(0)] += 1;
                }

                if (bots.Positions[row].X == settings.Width - 1)
                {
                    rewards[row] -= 5;
                    ctx.Commands.Despawn(bots.Ids[row]);
                }
            }
        });

        var world = context.CreateWorld(spec);
        if (settings.Floor == GridFloor.Stone)
        {
            world.Voxels.Fill(Int3.Zero, new Int3(settings.Width, settings.Width, 1), stone);
        }

        for (int i = 0; i < settings.Bots; i++)
        {
            world.Spawn(bot, new Int3(1, 1 + i, 1));
        }

        world.Spawn(drone, new Int3(0, 0, 2));
        return world;
    }
}

/// <summary>Builds its world with World.Create, bypassing the context.</summary>
internal sealed class RogueScenario : Scenario<GridSettings>
{
    public override string Name => "rogue";

    public override World Create(GridSettings settings, ScenarioContext context) =>
        World.Create(new WorldSpec(new Int3(4, 4, 4), context.Seed));
}
