using SmartVoxels.Actuators;
using SmartVoxels.Policies;
using SmartVoxels.Sensors;

namespace SmartVoxels.Tests;

public class MovePredictionTests
{
    /// <summary>Policies predict moves from their observation; the engine decides from the world. They must agree.</summary>
    [Fact]
    public void Prediction_from_local_voxels_matches_the_engine()
    {
        var rng = new Rng(2026);
        int successes = 0, wraps = 0;
        for (int trial = 0; trial < 500; trial++)
        {
            var spec = new WorldSpec(new Int3(6, 6, 6), (ulong)trial);
            var stone = spec.AddMaterial("stone");
            var bot = spec.AddEntityType("bot", new Body(Solid: true, Locomotion.Clinging));
            var eyes = new LocalVoxels(radius: 2);
            var eyesSensor = bot.AddSensor(eyes);
            var move = bot.AddActuator(new Move());
            var direction = (Direction)rng.NextInt(Directions.Count);
            bool predicted = false;
            Int3 predictedOffset = default;
            bot.Policy = new DelegatePolicy((batch, row) =>
            {
                predicted = Move.TryPredict(eyes.Read(batch.Observation(row, eyesSensor)), Locomotion.Clinging, direction, out predictedOffset);
                return move.With(direction);
            });

            var world = World.Create(spec);
            for (int i = 0; i < world.Voxels.Count; i++)
            {
                if (rng.Chance(0.3f))
                {
                    world.Voxels.Set(i, stone);
                }
            }

            var start = new Int3(rng.NextInt(6), rng.NextInt(6), rng.NextInt(6));
            world.Voxels[start] = MaterialId.Air;
            var id = world.Spawn(bot, start);

            world.Step();

            var result = world.Entities[bot].LastResults[0];
            Assert.Equal(predicted, result == ActionResult.Success);
            if (predicted)
            {
                Assert.Equal(start + predictedOffset, world.Entity(id).Position);
                Assert.True(world.View.HasSupport(world.Entity(id).Position));
                successes++;
                wraps += predictedOffset.ManhattanLength == 2 ? 1 : 0;
            }
        }

        Assert.True(successes > 100, $"only {successes} successful moves were checked");
        Assert.True(wraps > 10, $"only {wraps} wrapping moves were checked");
    }
}
