using SmartVoxels.Actuators;
using SmartVoxels.Policies;
using SmartVoxels.Systems;

namespace SmartVoxels.Tests;

public class DeterminismTests
{
    [Fact]
    public void Same_seed_gives_identical_runs()
    {
        Assert.Equal(RunHashes(seed: 7, ticks: 300), RunHashes(seed: 7, ticks: 300));
    }

    [Fact]
    public void Different_seeds_diverge()
    {
        Assert.NotEqual(RunHashes(seed: 7, ticks: 50)[^1], RunHashes(seed: 8, ticks: 50)[^1]);
    }

    /// <summary>Random walkers that also dig, pick up and place, with gravity and random spawns/despawns.</summary>
    private static List<ulong> RunHashes(ulong seed, int ticks)
    {
        var spec = new WorldSpec(new Int3(16, 16, 8), seed);
        var stone = spec.AddMaterial("stone");
        var soil = spec.AddMaterial("soil");
        var bot = spec.AddEntityType("bot", new Body(Solid: true, Locomotion.Clinging));
        var carry = bot.AddColumn<ushort>("carry");
        var move = bot.AddActuator(new Move());
        var dig = bot.AddActuator(new Dig(soil));
        var pickUp = bot.AddActuator(new PickUp(carry, soil));
        var place = bot.AddActuator(new Place(carry));
        bot.Policy = new DelegatePolicy((batch, row) =>
        {
            var rng = batch.RandomFor(row);
            var direction = (Direction)rng.NextInt(Directions.Count);
            return rng.NextInt(5) switch
            {
                0 => dig.With(direction),
                1 => pickUp.With(direction),
                2 => place.With(direction),
                _ => move.With(direction),
            };
        });
        spec.AddSystem(new Gravity());
        spec.AddSystem("churn", ctx =>
        {
            var rng = ctx.Random();
            var bots = ctx.World.Entities[bot];
            if (bots.Count > 0 && rng.Chance(0.5f))
            {
                ctx.Commands.Despawn(bots.Ids[rng.NextInt(bots.Count)]);
            }

            ctx.Commands.Spawn(bot.Id, new Int3(rng.NextInt(16), rng.NextInt(16), 4));
        }, every: 5);

        var world = World.Create(spec);
        world.Voxels.Fill(Int3.Zero, new Int3(16, 16, 2), stone);
        world.Voxels.Fill(new Int3(0, 0, 2), new Int3(16, 16, 4), soil);
        var placement = new Rng(seed);
        for (int i = 0; i < 60; i++)
        {
            world.Spawn(bot, new Int3(placement.NextInt(16), placement.NextInt(16), 4));
        }

        var hashes = new List<ulong>();
        for (int t = 0; t < ticks; t++)
        {
            world.Step();
            hashes.Add(world.ComputeHash());
        }

        return hashes;
    }
}
