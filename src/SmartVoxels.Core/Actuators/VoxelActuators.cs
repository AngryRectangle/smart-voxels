namespace SmartVoxels.Actuators;

/// <summary>Removes an adjacent voxel of one of the given materials, leaving air.</summary>
public sealed class Dig(params MaterialId[] diggable) : IActuator
{
    private readonly HashSet<MaterialId> _diggable = [.. diggable];

    public string Name => "dig";

    public int ArgumentCount => Directions.Count;

    public IReadOnlyList<string> ArgumentNames => Directions.Names;

    public IReadOnlyDictionary<string, object> Properties =>
        new Dictionary<string, object> { ["materials"] = diggable.Select(m => (int)m.Value).ToArray() };

    public ActionResult Propose(in EntityView self, int argument, out Proposal proposal)
    {
        proposal = default;
        var target = self.Position + ((Direction)argument).ToOffset();
        if (!self.World.InBounds(target))
        {
            return ActionResult.OutOfBounds;
        }

        if (!_diggable.Contains(self.World.MaterialAt(target)))
        {
            return ActionResult.WrongMaterial;
        }

        proposal = Proposal.Claim(target);
        return ActionResult.Success;
    }

    public void Apply(in ApplyContext context, int argument, in Proposal proposal) =>
        context.World.Voxels[proposal.Target] = MaterialId.Air;
}

/// <summary>Takes an adjacent voxel of one of the given materials into a single-item carry slot.</summary>
public sealed class PickUp(ColumnRef<ushort> carry, params MaterialId[] materials) : IActuator
{
    private readonly HashSet<MaterialId> _materials = [.. materials];

    private string _carryName = "";

    public string Name => "pick_up";

    public int ArgumentCount => Directions.Count;

    public IReadOnlyList<string> ArgumentNames => Directions.Names;

    public IReadOnlyDictionary<string, object> Properties => new Dictionary<string, object>
    {
        ["materials"] = materials.Select(m => (int)m.Value).ToArray(),
        ["carry_column"] = _carryName,
    };

    public void Attach(EntityType owner)
    {
        owner.EnsureOwns(carry);
        _carryName = owner.ColumnName(carry);
    }

    public ActionResult Propose(in EntityView self, int argument, out Proposal proposal)
    {
        proposal = default;
        if (self.Get(carry) != 0)
        {
            return ActionResult.HandsFull;
        }

        var target = self.Position + ((Direction)argument).ToOffset();
        if (!self.World.InBounds(target))
        {
            return ActionResult.OutOfBounds;
        }

        if (!_materials.Contains(self.World.MaterialAt(target)))
        {
            return ActionResult.WrongMaterial;
        }

        proposal = Proposal.Claim(target);
        return ActionResult.Success;
    }

    public void Apply(in ApplyContext context, int argument, in Proposal proposal)
    {
        var voxels = context.World.Voxels;
        context.Get(carry) = voxels[proposal.Target].Value;
        voxels[proposal.Target] = MaterialId.Air;
    }
}

/// <summary>Puts the carried material into an adjacent empty voxel.</summary>
public sealed class Place(ColumnRef<ushort> carry) : IActuator
{
    private string _carryName = "";

    public string Name => "place";

    public int ArgumentCount => Directions.Count;

    public IReadOnlyList<string> ArgumentNames => Directions.Names;

    public IReadOnlyDictionary<string, object> Properties => new Dictionary<string, object> { ["carry_column"] = _carryName };

    public void Attach(EntityType owner)
    {
        owner.EnsureOwns(carry);
        _carryName = owner.ColumnName(carry);
    }

    public ActionResult Propose(in EntityView self, int argument, out Proposal proposal)
    {
        proposal = default;
        if (self.Get(carry) == 0)
        {
            return ActionResult.HandsEmpty;
        }

        var target = self.Position + ((Direction)argument).ToOffset();
        var world = self.World;
        if (!world.InBounds(target))
        {
            return ActionResult.OutOfBounds;
        }

        if (!world.MaterialAt(target).IsAir)
        {
            return ActionResult.Blocked;
        }

        if (world.OccupantAt(target).IsValid)
        {
            return ActionResult.Occupied;
        }

        proposal = Proposal.Claim(target);
        return ActionResult.Success;
    }

    public void Apply(in ApplyContext context, int argument, in Proposal proposal)
    {
        ref ushort carried = ref context.Get(carry);
        context.World.Voxels[proposal.Target] = new MaterialId(carried);
        carried = 0;
    }
}
