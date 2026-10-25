namespace SmartVoxels;

public enum Locomotion : byte
{
    /// <summary>Can move into any non-solid voxel (flying, swimming).</summary>
    Free,

    /// <summary>
    /// Must keep solid material against one of its 6 faces, so it crawls on floors, walls and ceilings.
    /// A move that would lose contact wraps around the edge being held instead (see <see cref="Actuators.Move"/>).
    /// Unsupported bodies fall under <see cref="Systems.Gravity"/>.
    /// </summary>
    Clinging,
}

/// <summary>Physical properties of an entity type.</summary>
/// <param name="Solid">Solid bodies occupy their voxel exclusively and block other solid bodies.</param>
public sealed record Body(bool Solid = true, Locomotion Locomotion = Locomotion.Free);
