namespace SmartVoxels;

/// <summary>
/// Turns the true world state into what one entity can know. Every sensor has a fixed output shape, so an
/// entity type's observation is a fixed-size float vector (all sensors concatenated).
/// </summary>
public interface ISensor
{
    string Name { get; }

    /// <summary>Output shape, row-major. The sensor writes exactly product(Shape) floats.</summary>
    IReadOnlyList<int> Shape { get; }

    /// <summary>Called when the sensor is added to an entity type; validate column handles here.</summary>
    void Attach(EntityType owner)
    {
    }

    void Observe(in EntityView self, Span<float> output);
}

/// <summary>Locates one sensor's slice inside an entity type's observation vector.</summary>
public readonly record struct SensorHandle(EntityTypeId Type, int Index, int Offset, int Size);
