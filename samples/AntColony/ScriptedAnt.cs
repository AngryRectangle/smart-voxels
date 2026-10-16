using SmartVoxels.Sensors;

namespace SmartVoxels.Samples.AntColony;

/// <summary>Everything an ant can sense and do, as handles into the ant entity type.</summary>
internal sealed record AntBody(
    LocalVoxels Eyes,
    SensorHandle EyesSensor,
    SensorHandle SelfSensor,
    SensorHandle HomeSensor,
    SensorHandle FacingSensor,
    ActuatorHandle Move,
    ActuatorHandle Dig,
    ActuatorHandle PickUp,
    ActuatorHandle Drop);

/// <summary>
/// A memoryless forager. It only sees its observation: nearby voxels, its own energy and load, the offset to
/// the nest and its facing. Persistence comes from the world (facing, tunnels), not from hidden policy state.
/// </summary>
internal sealed class ScriptedAnt(AntBody body, MaterialId food, IReadOnlyCollection<MaterialId> diggable, Terrain terrain) : IPolicy
{
    private const float KeepHeading = 0.75f;
    private const float DigChance = 0.35f;

    private readonly HashSet<int> _diggable = diggable.Select(m => (int)m.Value).ToHashSet();

    public void Decide(PolicyBatch batch)
    {
        var actions = batch.Actions;
        for (int row = 0; row < batch.Count; row++)
        {
            var rng = batch.RandomFor(row);
            var eyes = body.Eyes.Read(batch.Observation(row, body.EyesSensor));
            var self = batch.Observation(row, body.SelfSensor);
            var home = Beacon.Read(batch.Observation(row, body.HomeSensor));
            var facing = Facing.Read(batch.Observation(row, body.FacingSensor));
            actions[row] = Think(eyes, energy: self[0], carrying: (ushort)self[1], home, facing, ref rng);
        }
    }

    private ActionRequest Think(LocalVoxelsReader eyes, float energy, ushort carrying, Int3 home, Direction facing, ref Rng rng)
    {
        bool inChamber = InChamber(home);
        if (carrying != 0)
        {
            return inChamber && TryDrop(eyes, out var drop) ? drop : GoToward(eyes, home, facing, dig: true, ref rng);
        }

        if (energy < AntRules.HungryBelow)
        {
            // Wait in the chamber to be fed.
            return inChamber ? ActionRequest.None : GoToward(eyes, home, facing, dig: true, ref rng);
        }

        for (int d = 0; d < Directions.Count; d++)
        {
            if (eyes.MaterialAt(((Direction)d).ToOffset()) == food.Value)
            {
                return body.PickUp.With((Direction)d);
            }
        }

        if (TryFindNearest(eyes, food.Value, out var target))
        {
            return GoToward(eyes, target, facing, dig: false, ref rng);
        }

        if (BelowNestSurface(home))
        {
            return GoToward(eyes, new Int3(0, 0, 1), facing, dig: true, ref rng);
        }

        return Wander(eyes, facing, ref rng);
    }

    /// <summary>Greedy step towards a goal, digging through soil when the way is blocked; wanders when stuck.</summary>
    private ActionRequest GoToward(LocalVoxelsReader eyes, Int3 goal, Direction facing, bool dig, ref Rng rng)
    {
        if (goal == Int3.Zero)
        {
            return Wander(eyes, facing, ref rng);
        }

        float length = MathF.Sqrt(Int3.Dot(goal, goal));
        Span<float> scores = stackalloc float[Directions.Count];
        for (int d = 0; d < Directions.Count; d++)
        {
            scores[d] = Progress(d) + rng.NextFloat() * 0.3f + (d == (int)facing ? 0.15f : 0f);
        }

        for (int attempt = 0; attempt < Directions.Count; attempt++)
        {
            int best = 0;
            for (int d = 1; d < Directions.Count; d++)
            {
                if (scores[d] > scores[best])
                {
                    best = d;
                }
            }

            scores[best] = float.NegativeInfinity;
            float progress = Progress(best);
            if (progress < 0)
            {
                break;
            }

            var direction = (Direction)best;
            var offset = direction.ToOffset();
            if (CanStep(eyes, offset))
            {
                return body.Move.With(direction);
            }

            if (dig && progress > 0 && _diggable.Contains(eyes.MaterialAt(offset)) && rng.Chance(DigChance))
            {
                return body.Dig.With(direction);
            }
        }

        return Wander(eyes, facing, ref rng);

        float Progress(int d) => Int3.Dot(((Direction)d).ToOffset(), goal) / length;
    }

    /// <summary>Correlated random walk: usually keeps its heading, otherwise picks any possible step.</summary>
    private ActionRequest Wander(LocalVoxelsReader eyes, Direction facing, ref Rng rng)
    {
        if (rng.Chance(KeepHeading) && CanStep(eyes, facing.ToOffset()))
        {
            return body.Move.With(facing);
        }

        Span<Direction> options = stackalloc Direction[Directions.Count];
        int count = 0;
        for (int d = 0; d < Directions.Count; d++)
        {
            if (CanStep(eyes, ((Direction)d).ToOffset()))
            {
                options[count++] = (Direction)d;
            }
        }

        return count == 0 ? ActionRequest.None : body.Move.With(options[rng.NextInt(count)]);
    }

    private bool TryDrop(LocalVoxelsReader eyes, out ActionRequest drop)
    {
        for (int d = 0; d < Directions.Count; d++)
        {
            var offset = ((Direction)d).ToOffset();
            if (eyes.MaterialAt(offset) == MaterialId.Air.Value && !eyes.IsOccupied(offset))
            {
                drop = body.Drop.With((Direction)d);
                return true;
            }
        }

        drop = default;
        return false;
    }

    private static bool CanStep(LocalVoxelsReader eyes, Int3 offset) => eyes.IsFree(offset) && HasSupport(eyes, offset);

    /// <summary>Mirrors the engine's clinging rule: some solid material among the 26 neighbours.</summary>
    private static bool HasSupport(LocalVoxelsReader eyes, Int3 offset)
    {
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    var q = offset + new Int3(dx, dy, dz);
                    if ((dx | dy | dz) != 0 && eyes.Contains(q) && eyes.MaterialAt(q) > 0 && eyes.IsSolid(q))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool TryFindNearest(LocalVoxelsReader eyes, int material, out Int3 nearest)
    {
        nearest = default;
        int best = int.MaxValue;
        int r = eyes.Radius;
        for (int dz = -r; dz <= r; dz++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    var offset = new Int3(dx, dy, dz);
                    int distance = offset.ManhattanLength;
                    if (distance < best && eyes.MaterialAt(offset) == material)
                    {
                        best = distance;
                        nearest = offset;
                    }
                }
            }
        }

        return best != int.MaxValue;
    }

    private bool InChamber(Int3 home)
    {
        var half = terrain.ChamberHalfExtent;
        return Math.Abs(home.X) <= half.X && Math.Abs(home.Y) <= half.Y && Math.Abs(home.Z) <= half.Z;
    }

    /// <summary>Inside the nest or its shafts: foragers head up and out.</summary>
    private bool BelowNestSurface(Int3 home)
    {
        var half = terrain.ChamberHalfExtent;
        return Math.Abs(home.X) <= half.X + 2 && Math.Abs(home.Y) <= half.Y + 2 && -home.Z < terrain.SurfaceAboveNest;
    }
}
