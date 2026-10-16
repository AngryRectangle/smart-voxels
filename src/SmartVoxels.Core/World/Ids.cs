namespace SmartVoxels;

public readonly record struct MaterialId(ushort Value)
{
    public static readonly MaterialId Air = new(0);

    public bool IsAir => Value == 0;

    public override string ToString() => $"material#{Value}";
}

/// <summary>Stable entity identity. Ids are never reused within a world; 0 means "no entity".</summary>
public readonly record struct EntityId(uint Value)
{
    public static readonly EntityId None = default;

    public bool IsValid => Value != 0;

    public override string ToString() => $"entity#{Value}";
}

public readonly record struct EntityTypeId(ushort Value);

public readonly record struct GlobalId(int Index);
