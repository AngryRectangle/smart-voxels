namespace SmartVoxels;

/// <summary>
/// What a policy asks one entity to do this tick: an actuator code (0 = nothing) and a discrete argument.
/// The same shape is what external policies will send over IPC.
/// </summary>
public readonly record struct ActionRequest(byte Actuator, byte Argument)
{
    public static ActionRequest None => default;

    public bool IsNone => Actuator == 0;
}

/// <summary>Addresses one actuator of an entity type. Returned by <see cref="EntityType.AddActuator"/>.</summary>
public readonly record struct ActuatorHandle(EntityTypeId Type, byte Code)
{
    public ActionRequest With(int argument) => new(Code, checked((byte)argument));

    public ActionRequest With(Direction direction) => new(Code, (byte)direction);
}

/// <summary>Outcome of an entity's action in the last step. Written for every entity, every step.</summary>
public enum ActionResult : byte
{
    /// <summary>No action was requested.</summary>
    None = 0,
    Success,

    /// <summary>Unknown actuator code or argument out of range.</summary>
    InvalidAction,
    OutOfBounds,

    /// <summary>The target voxel holds solid material.</summary>
    Blocked,

    /// <summary>The target voxel holds a solid entity that is not moving away.</summary>
    Occupied,

    /// <summary>A clinging body would have nothing to hold on to.</summary>
    NoSupport,

    /// <summary>The target material is not one this actuator works on.</summary>
    WrongMaterial,
    HandsFull,
    HandsEmpty,

    /// <summary>Another entity claimed the same voxel and the resolver picked it.</summary>
    LostConflict,
}

public enum IntentKind : byte
{
    /// <summary>Affects only the acting entity; never conflicts.</summary>
    Self,

    /// <summary>Exclusively claims the target voxel for this tick (dig, place, pick up).</summary>
    Claim,

    /// <summary>
    /// Claims the target voxel and moves the entity into it. Succeeds if the voxel is free, or is being vacated
    /// by a move that itself succeeds.
    /// </summary>
    Move,
}

/// <summary>What an actuator intends to do, produced from S(t) before conflicts are resolved.</summary>
/// <param name="Facing">For moves: the facing the entity takes if the move commits. Null means "towards the target".</param>
public readonly record struct Proposal(IntentKind Kind, Int3 Target, Direction? Facing = null)
{
    public static Proposal Self() => new(IntentKind.Self, default);

    public static Proposal Claim(Int3 target) => new(IntentKind.Claim, target);

    public static Proposal Move(Int3 target, Direction? facing = null) => new(IntentKind.Move, target, facing);
}
