using SmartVoxels.Sensors;

namespace SmartVoxels.Samples.AntNest;

/// <summary>Everything a queen can sense and do, as handles into the queen entity type.</summary>
internal sealed record QueenBody(LocalVoxels Eyes, SensorHandle EyesSensor, SensorHandle SelfSensor, ActuatorHandle Lay);

/// <summary>
/// The queen never moves. Workers feed her; she lays one egg per meal onto an empty floor voxel near her, while her
/// count of living offspring stays under the colony size. The count is her own, like a spawner keeping track of the
/// mobs it spawned: it goes up when she lays and down when one of her workers dies.
/// </summary>
internal sealed class Queen(QueenBody body) : IPolicy
{
    public void Decide(PolicyBatch batch)
    {
        var actions = batch.Actions;
        Span<int> spots = stackalloc int[Lay.Offsets.Length];
        for (int row = 0; row < batch.Count; row++)
        {
            var self = batch.Observation(row, body.SelfSensor);
            float reserve = self[0], offspring = self[1];
            if (reserve < 1 || offspring + 1 >= ColonyRules.Capacity)
            {
                continue;
            }

            var eyes = body.Eyes.Read(batch.Observation(row, body.EyesSensor));
            int count = 0;
            for (int i = 0; i < Lay.Offsets.Length; i++)
            {
                var spot = Lay.Offsets[i];
                if (eyes.MaterialAt(spot) == MaterialId.Air.Value && !eyes.IsOccupied(spot) && eyes.IsSolid(spot + Direction.Down.ToOffset()))
                {
                    spots[count++] = i;
                }
            }

            if (count > 0)
            {
                var rng = batch.RandomFor(row);
                actions[row] = body.Lay.With(spots[rng.NextInt(count)]);
            }
        }
    }
}
