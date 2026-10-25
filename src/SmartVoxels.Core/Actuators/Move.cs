using SmartVoxels.Sensors;

namespace SmartVoxels.Actuators;

/// <summary>
/// Moves one voxel in a <see cref="Direction"/>. Clinging bodies must keep solid material against one of their
/// faces: a move that would lose contact wraps around the edge being held instead, in the same tick. That is how
/// they step up onto a block one voxel higher, step down off a ledge and crawl over the lip of a wall:
/// <code>
/// step up (move Up)      step down (move PosX)
/// . . . .    . . A .     . A . .    . . . .
/// . A # # →  . . # #     # # . . →  # # A .
/// # # # #    # # # #     # # # #    # # # #
/// </code>
/// The corner the body swings through must hold no solid material.
/// </summary>
public sealed class Move : IActuator
{
    // When several held faces allow a wrap, prefer stepping down, then sideways, then up.
    private static readonly Direction[] WrapPreference =
        [Direction.Down, Direction.PosX, Direction.NegX, Direction.PosY, Direction.NegY, Direction.Up];

    private interface ISpace
    {
        bool IsInside(Int3 offset);

        bool IsSolid(Int3 offset);
    }

    public string Name => "move";

    public int ArgumentCount => Directions.Count;

    public IReadOnlyList<string> ArgumentNames => Directions.Names;

    public IReadOnlyDictionary<string, object> Properties => new Dictionary<string, object>
    {
        ["wrap_preference"] = WrapPreference.Select(d => Directions.Names[(int)d]).ToArray(),
    };

    /// <summary>
    /// Predicts the outcome of a move from the mover's own <see cref="LocalVoxels"/> observation, using the same
    /// rule as the engine. Needs radius 2 or more and the Material and Solid channels. Other entities are ignored:
    /// check the destination with <see cref="LocalVoxelsReader.IsOccupied"/>.
    /// </summary>
    /// <param name="destination">Where the mover would end up, relative to itself.</param>
    public static bool TryPredict(LocalVoxelsReader eyes, Locomotion locomotion, Direction direction, out Int3 destination)
    {
        if (eyes.Radius < 2)
        {
            throw new ArgumentException("Predicting moves needs a LocalVoxels radius of at least 2.", nameof(eyes));
        }

        return Resolve(new EyesSpace(eyes), locomotion, direction, out destination, out _) == ActionResult.Success;
    }

    public ActionResult Propose(in EntityView self, int argument, out Proposal proposal)
    {
        var result = Resolve(new WorldSpace(self.World, self.Position), self.Type.Body.Locomotion, (Direction)argument, out var offset, out var facing);

        // Whether another body is in the way is decided during conflict resolution, because it may be leaving.
        proposal = result == ActionResult.Success ? Proposal.Move(self.Position + offset, facing) : default;
        return result;
    }

    public void Apply(in ApplyContext context, int argument, in Proposal proposal)
    {
    }

    /// <summary>The movement rule, on offsets relative to the mover (which stands at the origin).</summary>
    private static ActionResult Resolve<TSpace>(TSpace space, Locomotion locomotion, Direction direction, out Int3 destination, out Direction facing)
        where TSpace : ISpace, allows ref struct
    {
        var step = direction.ToOffset();
        destination = step;
        facing = direction;
        if (!space.IsInside(step))
        {
            return ActionResult.OutOfBounds;
        }

        if (space.IsSolid(step))
        {
            return ActionResult.Blocked;
        }

        if (locomotion == Locomotion.Free || TouchesSolid(space, step))
        {
            return ActionResult.Success;
        }

        foreach (var held in WrapPreference)
        {
            if (held == direction || held == direction.Opposite() || !space.IsSolid(held.ToOffset()))
            {
                continue;
            }

            // Swing around the held voxel's edge. The landing cell is a face neighbour of the empty corner cell, so
            // it holds no solid material, and it touches the held voxel, so it has support.
            destination = step + held.ToOffset();
            facing = direction is Direction.Up or Direction.Down ? held : direction;
            return ActionResult.Success;
        }

        return ActionResult.NoSupport;
    }

    private static bool TouchesSolid<TSpace>(TSpace space, Int3 cell)
        where TSpace : ISpace, allows ref struct
    {
        foreach (var offset in Directions.AllOffsets)
        {
            if (space.IsSolid(cell + offset))
            {
                return true;
            }
        }

        return false;
    }

    private readonly struct WorldSpace(WorldView world, Int3 origin) : ISpace
    {
        public bool IsInside(Int3 offset) => world.InBounds(origin + offset);

        public bool IsSolid(Int3 offset) => world.IsSolid(origin + offset);
    }

    private readonly ref struct EyesSpace(LocalVoxelsReader eyes) : ISpace
    {
        private readonly LocalVoxelsReader _eyes = eyes;

        public bool IsInside(Int3 offset) => _eyes.IsInsideWorld(offset);

        // The sensor reports the world edge as solid; the engine does not let bodies hold on to it.
        public bool IsSolid(Int3 offset) => _eyes.IsInsideWorld(offset) && _eyes.IsSolid(offset);
    }
}

/// <summary>Turns to face a <see cref="Direction"/> without moving.</summary>
public sealed class Turn : IActuator
{
    public string Name => "turn";

    public int ArgumentCount => Directions.Count;

    public IReadOnlyList<string> ArgumentNames => Directions.Names;

    public ActionResult Propose(in EntityView self, int argument, out Proposal proposal)
    {
        proposal = Proposal.Self();
        return ActionResult.Success;
    }

    public void Apply(in ApplyContext context, int argument, in Proposal proposal) =>
        context.SetFacing((Direction)argument);
}
