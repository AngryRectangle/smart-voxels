namespace SmartVoxels;

/// <summary>One of the six axis-aligned unit directions. Opposite directions differ only in the lowest bit.</summary>
public enum Direction : byte
{
    PosX = 0,
    NegX = 1,
    PosY = 2,
    NegY = 3,
    Up = 4,
    Down = 5,
}

public static class Directions
{
    public const int Count = 6;

    private static readonly Int3[] Offsets =
    [
        new(1, 0, 0), new(-1, 0, 0),
        new(0, 1, 0), new(0, -1, 0),
        new(0, 0, 1), new(0, 0, -1),
    ];

    public static ReadOnlySpan<Int3> AllOffsets => Offsets;

    /// <summary>Names in enum order, as external tools see them.</summary>
    public static IReadOnlyList<string> Names { get; } = ["pos_x", "neg_x", "pos_y", "neg_y", "up", "down"];

    public static Int3 ToOffset(this Direction direction) => Offsets[(int)direction];

    public static Direction Opposite(this Direction direction) => (Direction)((int)direction ^ 1);

    /// <summary>Returns the direction of a unit axis-aligned offset, or null for any other offset.</summary>
    public static Direction? FromOffset(Int3 offset)
    {
        for (int i = 0; i < Offsets.Length; i++)
        {
            if (Offsets[i] == offset)
            {
                return (Direction)i;
            }
        }

        return null;
    }
}
