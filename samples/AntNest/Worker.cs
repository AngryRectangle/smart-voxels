using SmartVoxels.Actuators;
using SmartVoxels.Sensors;

namespace SmartVoxels.Samples.AntNest;

/// <summary>Everything a worker can sense and do, as handles into the worker entity type.</summary>
internal sealed record WorkerBody(
    LocalVoxels Eyes,
    SensorHandle EyesSensor,
    SensorHandle SelfSensor,
    SensorHandle HomeSensor,
    SensorHandle FacingSensor,
    Locomotion Locomotion,
    ActuatorHandle Move,
    ActuatorHandle Excavate,
    ActuatorHandle PickUp,
    ActuatorHandle Place,
    ActuatorHandle Feed,
    ActuatorHandle Store);

/// <summary>
/// A worker is a mob that decides from its own senses and state alone: the voxels around it, what it carries, its
/// age, when the queen last turned it away, the offset to its nest entrance and its facing. Nothing assigns it work.
/// <list type="bullet">
/// <item>Young workers work inside: they dig out the nest plan, carry the spoil to the mound and keep the nest clear,
/// and rest in a chamber when there is nothing to do.</item>
/// <item>Older workers forage: seeds on the forest floor, honeydew from the aphids up in the trees.</item>
/// <item>A forager home with food gives it to the first hungry larva it sees, else to the queen while few eggs lie
/// around her, else stores it as honey. Brood comes first only because the nursery is on the way down.</item>
/// </list>
/// </summary>
internal sealed class Worker(WorkerBody body, NestMaterials materials, NestPlan plan) : IPolicy
{
    /// <summary>Workers younger than this work inside the nest; older ones forage (age polyethism).</summary>
    public const int InsideAge = 1000;

    private const float FacingBonus = 0.35f;
    private const float Noise = 0.6f;
    private const float DigChance = 0.6f;

    /// <summary>A goal-directed step may climb a little against the goal, to get over bumps and the mound.</summary>
    private const float Detour = -0.35f;

    /// <summary>
    /// A goal-directed step may run into another ant: the engine lets it through if that ant moves on or the two
    /// swap. The penalty makes free cells preferable.
    /// </summary>
    private const float CrowdPenalty = 0.5f;

    /// <summary>Spoil is dropped no nearer to the shaft axis than this, and no farther than <see cref="DumpMax"/>.</summary>
    private const int DumpMin = 3;
    private const int DumpMax = 5;

    /// <summary>Foragers leaving the nest head straight out until they are clear of the mound.</summary>
    private const int MoundClearance = 6;

    /// <summary>Foragers that have strayed this far turn back towards home.</summary>
    private const int ForageRange = 32;

    /// <summary>Young workers switch the chamber they look after at this interval.</summary>
    private const ulong ShiftLength = 400;

    /// <summary>For this long after the queen turned it away, a worker takes its food elsewhere.</summary>
    private const int RebuffMemory = 400;

    /// <summary>With this many eggs in sight of the queen, workers store their food instead of feeding her.</summary>
    private const int EggsEnough = 3;

    /// <summary>Per tick: a forager at a trunk starts climbing, or heads for a tree it sees.</summary>
    private const float ClimbChance = 0.15f;
    private const float TreeLure = 0.15f;

    /// <summary>Per tick: a forager waiting at aphids that have no honeydew gives up and climbs down.</summary>
    private const float GiveUpChance = 0.03f;

    public void Decide(PolicyBatch batch)
    {
        var actions = batch.Actions;
        for (int row = 0; row < batch.Count; row++)
        {
            var rng = batch.RandomFor(row);
            var eyes = body.Eyes.Read(batch.Observation(row, body.EyesSensor));
            var self = batch.Observation(row, body.SelfSensor);
            var here = -Beacon.Read(batch.Observation(row, body.HomeSensor));
            var facing = Facing.Read(batch.Observation(row, body.FacingSensor));
            var ant = new Self(Carrying: (int)self[0], Age: self[1], Rebuffed: batch.Tick - self[2] < RebuffMemory, Shift(batch.Ids[row], batch.Tick));
            actions[row] = Think(eyes, here, facing, ant, ref rng);
        }
    }

    private ActionRequest Think(LocalVoxelsReader eyes, Int3 here, Direction facing, Self ant, ref Rng rng)
    {
        if (materials.IsFood(ant.Carrying))
        {
            return Deliver(eyes, here, facing, ant, ref rng);
        }

        if (ant.Carrying != 0)
        {
            return CarrySpoil(eyes, here, facing, ref rng);
        }

        bool inNest = plan.Contains(here);
        if ((inNest || plan.IsForecourt(here)) && TryClear(eyes, here, ref rng, out var clear))
        {
            return clear;
        }

        return ant.Age < InsideAge ? WorkInside(eyes, here, facing, ant.Shift, ref rng) : Forage(eyes, here, facing, ref rng);
    }

    /// <summary>Food goes to hungry larvae first, then to the queen, and what nobody needs becomes honey.</summary>
    private ActionRequest Deliver(LocalVoxelsReader eyes, Int3 here, Direction facing, Self ant, ref Rng rng)
    {
        if (!plan.Contains(here))
        {
            return GoHome(eyes, here, facing, new Int3(0, 0, -1), ref rng);
        }

        if (TryFindNearest(eyes, materials.Larva.Value, out var larva))
        {
            return larva.ManhattanLength == 1 ? body.Feed.With(Directions.FromOffset(larva)!.Value) : GoToward(eyes, here, facing, larva, ref rng);
        }

        var queen = plan.QueenOffset - here;
        if (!ant.Rebuffed && queen.ChebyshevLength <= eyes.Radius && Count(eyes, materials.Egg.Value) < EggsEnough)
        {
            return queen.ManhattanLength == 1 ? body.Feed.With(Directions.FromOffset(queen)!.Value) : GoToward(eyes, here, facing, queen, ref rng);
        }

        if (TryStore(eyes, here, out var store))
        {
            return store;
        }

        // Look for room in this shift's chamber, from the shaft outwards. Shifts move carriers between the vault
        // chambers and the queen's, so a carrier with food nobody wanted passes by her again.
        return TryGoToChamber(eyes, here, facing, ant.Shift, ref rng, out var go) ? go : WanderOutward(eyes, here, facing, ref rng);
    }

    /// <summary>Young workers: dig where the plan is unfinished, otherwise rest in this shift's chamber.</summary>
    private ActionRequest WorkInside(LocalVoxelsReader eyes, Int3 here, Direction facing, int chamber, ref Rng rng)
    {
        if (!plan.Contains(here))
        {
            return GoHome(eyes, here, facing, new Int3(0, 0, -2), ref rng);
        }

        Span<Direction> faces = stackalloc Direction[Directions.Count];
        int count = 0;
        for (int d = 0; d < Directions.Count; d++)
        {
            var offset = ((Direction)d).ToOffset();
            if (materials.IsDiggable(eyes.MaterialAt(offset)) && plan.Contains(here + offset))
            {
                faces[count++] = (Direction)d;
            }
        }

        if (count > 0 && rng.Chance(DigChance))
        {
            return body.Excavate.With(faces[rng.NextInt(count)]);
        }

        if (TryFindFrontier(eyes, here, out var frontier))
        {
            return GoToward(eyes, here, facing, frontier, ref rng);
        }

        // Nothing to dig in sight: go to this shift's chamber. Where the nest does not reach that deep yet, the ant
        // ends up at the bottom of the shaft, which is a dig face.
        if (TryGoToChamber(eyes, here, facing, chamber, ref rng, out var go))
        {
            return go;
        }

        // Rest, out of the shaft traffic.
        return !NestPlan.IsShaftColumn(here) && rng.Chance(0.8f) ? ActionRequest.None : WanderOutward(eyes, here, facing, ref rng);
    }

    /// <summary>Along the shaft wall to a chamber's depth, keeping to its lane. False once the ant is in the chamber.</summary>
    private bool TryGoToChamber(LocalVoxelsReader eyes, Int3 here, Direction facing, int chamber, ref Rng rng, out ActionRequest go)
    {
        int level = NestPlan.ChamberLevel(chamber), depth = -here.Z;
        if (depth == level || depth == level - 1)
        {
            go = default;
            return false;
        }

        var toShaft = NestPlan.IsShaftColumn(here) ? Int3.Zero : new Int3(-here.X, -here.Y, 0);
        go = GoToward(eyes, here, facing, toShaft + new Int3(0, 0, depth - level), ref rng);
        return true;
    }

    private ActionRequest WanderOutward(LocalVoxelsReader eyes, Int3 here, Direction facing, ref Rng rng)
    {
        var outward = Outward(here, 0.6f);
        return Step(eyes, here, facing, new Pull(outward.X, outward.Y, 0, StayInside: true), ref rng);
    }

    /// <summary>Up the shaft, out of the entrance, and over the crest of the mound, where the load is dropped.</summary>
    private ActionRequest CarrySpoil(LocalVoxelsReader eyes, Int3 here, Direction facing, ref Rng rng)
    {
        if (plan.Contains(here))
        {
            return GoOut(eyes, here, facing, ref rng);
        }

        int r2 = here.X * here.X + here.Y * here.Y;
        if (r2 >= DumpMin * DumpMin)
        {
            var away = AwayFromAxis(here);
            var ahead = away.ToOffset();
            bool crest = IsOpen(eyes, ahead) && !eyes.IsSolid(ahead + Direction.Down.ToOffset());
            if ((crest || r2 >= DumpMax * DumpMax) && TryDump(eyes, here, away, out var dump))
            {
                return dump;
            }
        }

        var outward = Outward(here, 1f);
        var step = Step(eyes, here, facing, new Pull(outward.X, outward.Y, 0, MinProgress: Detour), ref rng);
        return step.IsNone ? Step(eyes, here, facing, new Pull(0, 0, 0), ref rng) : step;
    }

    private ActionRequest Forage(LocalVoxelsReader eyes, Int3 here, Direction facing, ref Rng rng)
    {
        if (plan.Contains(here))
        {
            return GoOut(eyes, here, facing, ref rng);
        }

        if (TryFindFood(eyes, out var food))
        {
            return food.ManhattanLength == 1 ? body.PickUp.With(Directions.FromOffset(food)!.Value) : GoToward(eyes, here, facing, food, ref rng);
        }

        bool atTree = Touches(eyes, materials.IsTree);
        bool onGround = eyes.IsSolid(Direction.Down.ToOffset()) && !materials.IsTree(eyes.MaterialAt(Direction.Down.ToOffset()));
        if (atTree && !onGround)
        {
            // Up a tree: tend the aphids for a while, otherwise keep climbing towards the crown.
            if (Count(eyes, materials.Aphids.Value) > 0)
            {
                return rng.Chance(GiveUpChance) ? Climb(eyes, here, facing, -1, ref rng) : rng.Chance(0.5f) ? ActionRequest.None : Climb(eyes, here, facing, 0, ref rng);
            }

            return Climb(eyes, here, facing, rng.Chance(0.85f) ? 1 : -1, ref rng);
        }

        if (atTree && rng.Chance(ClimbChance))
        {
            return Climb(eyes, here, facing, 1, ref rng);
        }

        if (rng.Chance(TreeLure) && TryFindNearest(eyes, materials.Wood.Value, out var trunk))
        {
            return GoToward(eyes, here, facing, trunk, ref rng);
        }

        // Head out past the mound, then follow worn ground away from home or wander, never too far.
        int r2 = here.X * here.X + here.Y * here.Y;
        float drift = r2 < MoundClearance * MoundClearance ? 0.8f : r2 > ForageRange * ForageRange ? -0.6f : OnWornGround(eyes) ? 0.3f : 0f;
        var outward = Outward(here, drift);
        return Step(eyes, here, facing, new Pull(outward.X, outward.Y, 0, Trail: 0.9f), ref rng);
    }

    /// <summary>Along a trunk or crown: up (1), down (-1) or around (0).</summary>
    private ActionRequest Climb(LocalVoxelsReader eyes, Int3 here, Direction facing, int up, ref Rng rng)
    {
        var step = Step(eyes, here, facing, new Pull(0, 0, up, MinProgress: up == 0 ? float.NegativeInfinity : 0), ref rng);
        return step.IsNone ? Step(eyes, here, facing, new Pull(0, 0, 0), ref rng) : step;
    }

    /// <summary>
    /// Out of the nest: towards the shaft and up it, and from the funnel at the top up and away from the axis, onto
    /// the ground around the mouth.
    /// </summary>
    private ActionRequest GoOut(LocalVoxelsReader eyes, Int3 here, Direction facing, ref Rng rng)
    {
        var goal = -here.Z <= 1 ? new Int3(here.X, here.Y, 2) : new Int3(-here.X, -here.Y, 1 - here.Z);
        return GoToward(eyes, here, facing, goal, ref rng);
    }

    /// <summary>
    /// To a place in the nest. Outside, the ant homes in on the entrance first: down out of a tree, then at ground
    /// level, which takes it over the mound instead of into its flank. It heads down once it is above the shaft.
    /// </summary>
    private ActionRequest GoHome(LocalVoxelsReader eyes, Int3 here, Direction facing, Int3 target, ref Rng rng)
    {
        var goal = plan.Contains(here) || NestPlan.IsShaftColumn(here)
            ? target - here
            : new Int3(-here.X, -here.Y, here.Z > 2 ? -2 * here.Z : 0);
        return GoToward(eyes, here, facing, goal, ref rng, trail: 0.5f);
    }

    private ActionRequest GoToward(LocalVoxelsReader eyes, Int3 here, Direction facing, Int3 goal, ref Rng rng, float trail = 0f)
    {
        if (goal != Int3.Zero)
        {
            float length = MathF.Sqrt(Int3.Dot(goal, goal));

            // In tunnels an ant presses on into a busy cell; in the open it steps around.
            var pull = new Pull(goal.X / length, goal.Y / length, goal.Z / length, Detour, trail, Push: plan.Contains(here));
            var toward = Step(eyes, here, facing, pull, ref rng);
            if (!toward.IsNone)
            {
                return toward;
            }
        }

        return Step(eyes, here, facing, new Pull(0, 0, 0, Trail: trail), ref rng);
    }

    /// <summary>
    /// Takes the best possible step. A step scores by how far its landing cell (after any wrap around an edge) gets
    /// along the pull, whether it keeps the heading, how worn the ground under the landing cell is, and noise.
    /// </summary>
    private ActionRequest Step(LocalVoxelsReader eyes, Int3 here, Direction facing, Pull pull, ref Rng rng)
    {
        int best = -1;
        float bestScore = float.NegativeInfinity;
        for (int d = 0; d < Directions.Count; d++)
        {
            var direction = (Direction)d;
            if (!Move.TryPredict(eyes, body.Locomotion, direction, out var landing))
            {
                continue;
            }

            bool crowded = eyes.IsOccupied(landing);
            if ((crowded && !pull.Push) || (pull.StayInside && !plan.Contains(here + landing)))
            {
                continue;
            }

            float progress = landing.X * pull.X + landing.Y * pull.Y + landing.Z * pull.Z;
            if (progress < pull.MinProgress)
            {
                continue;
            }

            float score = progress + (direction == facing ? FacingBonus : 0f) + pull.Trail * Wear(eyes, landing) + Noise * rng.NextFloat()
                - (crowded ? CrowdPenalty : 0f);
            if (score > bestScore)
            {
                bestScore = score;
                best = d;
            }
        }

        return best < 0 ? ActionRequest.None : body.Move.With((Direction)best);
    }

    /// <summary>
    /// Housekeeping that every idle ant does: spoil that rolled back into the nest or onto the cleared ground around
    /// the entrance is carried out again.
    /// </summary>
    private bool TryClear(LocalVoxelsReader eyes, Int3 here, ref Rng rng, out ActionRequest clear)
    {
        for (int d = 0; d < Directions.Count; d++)
        {
            var offset = ((Direction)d).ToOffset();
            int material = eyes.MaterialAt(offset);
            if (material > 0 && materials.IsLoose(new MaterialId((ushort)material)) && (plan.Contains(here + offset) || plan.IsForecourt(here + offset)) && rng.Chance(DigChance))
            {
                clear = body.Excavate.With((Direction)d);
                return true;
            }
        }

        clear = default;
        return false;
    }

    /// <summary>
    /// Stores food as honey in a free vault voxel next to the ant, on the floor or hanging from the ceiling as
    /// honeypot ants do. The voxel must be backed by something solid on its far side from the shaft, so each chamber
    /// fills from its walls inwards; it must be no closer to the shaft than the ant, so the ant stays on the open
    /// side; and no other ant may be next to it, so nobody is walled in.
    /// </summary>
    private bool TryStore(LocalVoxelsReader eyes, Int3 here, out ActionRequest store)
    {
        int reach = here.X * here.X + here.Y * here.Y;
        for (int d = 0; d < Directions.Count; d++)
        {
            var offset = ((Direction)d).ToOffset();
            var cell = here + offset;
            if (IsOpen(eyes, offset) && plan.IsVault(cell) && cell.X * cell.X + cell.Y * cell.Y >= reach
                && eyes.IsSolid(offset + AwayFromAxis(cell).ToOffset()) && !NextToOtherAnt(eyes, offset))
            {
                store = body.Store.With((Direction)d);
                return true;
            }
        }

        store = default;
        return false;
    }

    private static bool NextToOtherAnt(LocalVoxelsReader eyes, Int3 cell)
    {
        foreach (var face in Directions.AllOffsets)
        {
            var neighbour = cell + face;
            if (neighbour != Int3.Zero && eyes.IsOccupied(neighbour))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Drops spoil ahead, or failing that to a side that does not lead back to the entrance.</summary>
    private bool TryDump(LocalVoxelsReader eyes, Int3 here, Direction away, out ActionRequest dump)
    {
        Span<Direction> order = [away, Direction.PosX, Direction.NegX, Direction.PosY, Direction.NegY, Direction.Up];
        foreach (var direction in order)
        {
            var offset = direction.ToOffset();
            var target = here + offset;
            if (IsOpen(eyes, offset) && target.X * target.X + target.Y * target.Y >= here.X * here.X + here.Y * here.Y)
            {
                dump = body.Place.With(direction);
                return true;
            }
        }

        dump = default;
        return false;
    }

    /// <summary>
    /// The nearest voxel of the plan still to be dug that another ant could get at: one with an open face and no
    /// more than one ant already next to it, so diggers spread over the dig face instead of mobbing one voxel.
    /// </summary>
    private bool TryFindFrontier(LocalVoxelsReader eyes, Int3 here, out Int3 nearest)
    {
        nearest = default;
        int best = int.MaxValue;

        // One short of the eyes' reach, so the faces around each candidate are in sight too.
        int r = eyes.Radius - 1;
        for (int dz = -r; dz <= r; dz++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    var offset = new Int3(dx, dy, dz);
                    int distance = offset.ManhattanLength;
                    if (distance >= best || !materials.IsDiggable(eyes.MaterialAt(offset)) || !plan.Contains(here + offset))
                    {
                        continue;
                    }

                    int open = 0, crowd = 0;
                    foreach (var face in Directions.AllOffsets)
                    {
                        var cell = offset + face;
                        if (cell == Int3.Zero)
                        {
                            continue;
                        }

                        if (eyes.IsOccupied(cell))
                        {
                            crowd++;
                        }
                        else if (eyes.MaterialAt(cell) == MaterialId.Air.Value)
                        {
                            open++;
                        }
                    }

                    if (open > 0 && crowd <= 1)
                    {
                        best = distance;
                        nearest = offset;
                    }
                }
            }
        }

        return best != int.MaxValue;
    }

    private bool TryFindFood(LocalVoxelsReader eyes, out Int3 nearest)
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
                    if (distance < best && materials.IsFood(eyes.MaterialAt(offset)))
                    {
                        best = distance;
                        nearest = offset;
                    }
                }
            }
        }

        return best != int.MaxValue;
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

    private static int Count(LocalVoxelsReader eyes, int material)
    {
        int count = 0, r = eyes.Radius;
        for (int dz = -r; dz <= r; dz++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (eyes.MaterialAt(new Int3(dx, dy, dz)) == material)
                    {
                        count++;
                    }
                }
            }
        }

        return count;
    }

    private static bool Touches(LocalVoxelsReader eyes, Func<int, bool> material)
    {
        foreach (var offset in Directions.AllOffsets)
        {
            if (material(eyes.MaterialAt(offset)))
            {
                return true;
            }
        }

        return false;
    }

    private bool OnWornGround(LocalVoxelsReader eyes) => Wear(eyes, Int3.Zero) > 0;

    /// <summary>How worn the ground under a cell is: 1 for trail, 0.5 for trampled grass.</summary>
    private float Wear(LocalVoxelsReader eyes, Int3 cell)
    {
        int below = eyes.MaterialAt(cell + Direction.Down.ToOffset());
        return below == materials.Trail.Value ? 1f : below == materials.Trampled.Value ? 0.5f : 0f;
    }

    private static bool IsOpen(LocalVoxelsReader eyes, Int3 offset) =>
        eyes.MaterialAt(offset) == MaterialId.Air.Value && !eyes.IsOccupied(offset);

    /// <summary>
    /// The chamber a young worker looks after this shift. Shifts last <see cref="ShiftLength"/> ticks and are
    /// staggered by ant, so young workers spread over the chambers without having to remember where they were.
    /// </summary>
    private static int Shift(EntityId id, long tick) =>
        (int)(Rng.Hash(id.Value, ((ulong)tick + id.Value * 37) / ShiftLength, 0, 0) % NestPlan.ChamberCount);

    /// <summary>The horizontal direction that leads most directly away from the shaft axis.</summary>
    private static Direction AwayFromAxis(Int3 here) =>
        Math.Abs(here.X) >= Math.Abs(here.Y)
            ? here.X >= 0 ? Direction.PosX : Direction.NegX
            : here.Y >= 0 ? Direction.PosY : Direction.NegY;

    /// <summary>Horizontal unit vector away from the shaft axis, scaled.</summary>
    private static (float X, float Y) Outward(Int3 here, float scale)
    {
        float length = MathF.Sqrt(here.X * here.X + here.Y * here.Y);
        return length == 0 ? (0f, 0f) : (here.X / length * scale, here.Y / length * scale);
    }

    /// <summary>What the worker knows about itself.</summary>
    private readonly record struct Self(int Carrying, float Age, bool Rebuffed, int Shift);

    /// <summary>Where a step should lead: a direction to make progress along, and what else counts.</summary>
    private readonly record struct Pull(
        float X,
        float Y,
        float Z,
        float MinProgress = float.NegativeInfinity,
        float Trail = 0f,
        bool StayInside = false,
        bool Push = false);
}
