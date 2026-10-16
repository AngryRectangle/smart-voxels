namespace SmartVoxels.Actuators;

/// <summary>Moves one voxel in a <see cref="Direction"/>. Facing follows the movement.</summary>
public sealed class Move : IActuator
{
    public string Name => "move";

    public int ArgumentCount => Directions.Count;

    public ActionResult Propose(in EntityView self, int argument, out Proposal proposal)
    {
        proposal = default;
        var target = self.Position + ((Direction)argument).ToOffset();
        var world = self.World;
        if (!world.InBounds(target))
        {
            return ActionResult.OutOfBounds;
        }

        if (world.IsSolid(target))
        {
            return ActionResult.Blocked;
        }

        if (self.Type.Body.Locomotion == Locomotion.Clinging && !world.HasSupport(target))
        {
            return ActionResult.NoSupport;
        }

        // Whether another body is in the way is decided during conflict resolution, because it may be leaving.
        proposal = Proposal.Move(target);
        return ActionResult.Success;
    }

    public void Apply(in ApplyContext context, int argument, in Proposal proposal)
    {
    }
}

/// <summary>Turns to face a <see cref="Direction"/> without moving.</summary>
public sealed class Turn : IActuator
{
    public string Name => "turn";

    public int ArgumentCount => Directions.Count;

    public ActionResult Propose(in EntityView self, int argument, out Proposal proposal)
    {
        proposal = Proposal.Self();
        return ActionResult.Success;
    }

    public void Apply(in ApplyContext context, int argument, in Proposal proposal) =>
        context.SetFacing((Direction)argument);
}
