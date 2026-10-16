namespace SmartVoxels;

public enum Locomotion : byte
{
    /// <summary>Can move into any non-solid voxel (flying, swimming).</summary>
    Free,

    /// <summary>
    /// Can only move into voxels touching solid material (any of the 26 neighbours), so it crawls on floors,
    /// walls and ceilings. Unsupported bodies fall under <see cref="Systems.Gravity"/>.
    /// </summary>
    Clinging,
}

/// <summary>Physical properties of an entity type.</summary>
/// <param name="Solid">Solid bodies occupy their voxel exclusively and block other solid bodies.</param>
public sealed record Body(bool Solid = true, Locomotion Locomotion = Locomotion.Free);
