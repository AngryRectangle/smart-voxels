namespace SmartVoxels.Samples.AntNest;

/// <summary>
/// Digs out an adjacent voxel and carries it in the single-item slot. Like <see cref="Actuators.PickUp"/>, except
/// the material changes on the way: dug soil becomes loose soil, so spoil heaps can be told apart from the ground.
/// </summary>
internal sealed class Excavate(ColumnRef<ushort> carry, IReadOnlyDictionary<MaterialId, MaterialId> loosened) : IActuator
{
    public string Name => "excavate";

    public int ArgumentCount => Directions.Count;

    public void Attach(EntityType owner) => owner.EnsureOwns(carry);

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

        if (!loosened.ContainsKey(self.World.MaterialAt(target)))
        {
            return ActionResult.WrongMaterial;
        }

        proposal = Proposal.Claim(target);
        return ActionResult.Success;
    }

    public void Apply(in ApplyContext context, int argument, in Proposal proposal)
    {
        var voxels = context.World.Voxels;
        context.Get(carry) = loosened[voxels[proposal.Target]].Value;
        voxels[proposal.Target] = MaterialId.Air;
    }
}

/// <summary>
/// Gives the carried food to the nestmate in front. A hungry larva (a voxel) becomes a fed larva. The queen (an
/// entity) adds it to her reserve, unless the reserve is full: then she rebuffs the worker, which keeps its food and
/// remembers when that happened, so it can take the food elsewhere.
/// </summary>
internal sealed class Feed(
    ColumnRef<ushort> carry,
    ColumnRef<int> rebuffedAt,
    NestMaterials materials,
    EntityTypeId queen,
    ColumnRef<byte> reserve,
    GlobalId fed) : IActuator
{
    public const int MaxReserve = 2;

    public string Name => "feed";

    public int ArgumentCount => Directions.Count;

    public void Attach(EntityType owner)
    {
        owner.EnsureOwns(carry);
        owner.EnsureOwns(rebuffedAt);
    }

    public ActionResult Propose(in EntityView self, int argument, out Proposal proposal)
    {
        proposal = default;
        if (!materials.IsFood(self.Get(carry)))
        {
            return ActionResult.HandsEmpty;
        }

        var target = self.Position + ((Direction)argument).ToOffset();
        if (!self.World.InBounds(target))
        {
            return ActionResult.OutOfBounds;
        }

        if (self.World.MaterialAt(target) != materials.Larva && !self.World.OccupantAt(target).IsValid)
        {
            return ActionResult.WrongMaterial;
        }

        proposal = Proposal.Claim(target);
        return ActionResult.Success;
    }

    public void Apply(in ApplyContext context, int argument, in Proposal proposal)
    {
        var world = context.World;
        if (world.Voxels[proposal.Target] == materials.Larva)
        {
            world.Voxels[proposal.Target] = materials.FedLarva;
            context.Get(carry) = 0;
            world.Globals[fed] += 1;
            return;
        }

        if (!world.Entities.TryLocate(world.View.OccupantAt(proposal.Target), out var at) || at.Type != queen)
        {
            return;
        }

        ref byte stock = ref world.Entities[queen].Column(reserve)[at.Row];
        if (stock < MaxReserve)
        {
            stock++;
            context.Get(carry) = 0;
            world.Globals[fed] += 1;
        }
        else
        {
            context.Get(rebuffedAt) = (int)world.Tick;
        }
    }
}

/// <summary>Regurgitates the carried food into an adjacent empty voxel as a voxel of honey.</summary>
internal sealed class Store(ColumnRef<ushort> carry, NestMaterials materials, GlobalId stored) : IActuator
{
    public string Name => "store";

    public int ArgumentCount => Directions.Count;

    public void Attach(EntityType owner) => owner.EnsureOwns(carry);

    public ActionResult Propose(in EntityView self, int argument, out Proposal proposal)
    {
        proposal = default;
        if (!materials.IsFood(self.Get(carry)))
        {
            return ActionResult.HandsEmpty;
        }

        var target = self.Position + ((Direction)argument).ToOffset();
        if (!self.World.InBounds(target))
        {
            return ActionResult.OutOfBounds;
        }

        if (!self.World.MaterialAt(target).IsAir)
        {
            return ActionResult.Blocked;
        }

        if (self.World.OccupantAt(target).IsValid)
        {
            return ActionResult.Occupied;
        }

        proposal = Proposal.Claim(target);
        return ActionResult.Success;
    }

    public void Apply(in ApplyContext context, int argument, in Proposal proposal)
    {
        context.World.Voxels[proposal.Target] = materials.Honey;
        context.Get(carry) = 0;
        context.World.Globals[stored] += 1;
    }
}

/// <summary>
/// The queen lays an egg from her reserve onto an empty floor voxel near her: any of the cells within two voxels in
/// her own layer, as she places eggs with her mouthparts rather than where she stands.
/// </summary>
internal sealed class Lay(ColumnRef<byte> reserve, ColumnRef<byte> offspring, MaterialId egg, GlobalId laid) : IActuator
{
    private static readonly Int3[] Spots = BuildSpots();

    public static ReadOnlySpan<Int3> Offsets => Spots;

    public string Name => "lay";

    public int ArgumentCount => Spots.Length;

    public void Attach(EntityType owner)
    {
        owner.EnsureOwns(reserve);
        owner.EnsureOwns(offspring);
    }

    public ActionResult Propose(in EntityView self, int argument, out Proposal proposal)
    {
        proposal = default;
        if (self.Get(reserve) == 0)
        {
            return ActionResult.HandsEmpty;
        }

        var target = self.Position + Spots[argument];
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

        if (!world.IsSolid(target + Direction.Down.ToOffset()))
        {
            return ActionResult.NoSupport;
        }

        proposal = Proposal.Claim(target);
        return ActionResult.Success;
    }

    public void Apply(in ApplyContext context, int argument, in Proposal proposal)
    {
        context.World.Voxels[proposal.Target] = egg;
        context.Get(reserve)--;
        context.Get(offspring)++;
        context.World.Globals[laid] += 1;
    }

    private static Int3[] BuildSpots()
    {
        var spots = new List<Int3>();
        for (int dy = -2; dy <= 2; dy++)
        {
            for (int dx = -2; dx <= 2; dx++)
            {
                if (dx != 0 || dy != 0)
                {
                    spots.Add(new Int3(dx, dy, 0));
                }
            }
        }

        return [.. spots];
    }
}
