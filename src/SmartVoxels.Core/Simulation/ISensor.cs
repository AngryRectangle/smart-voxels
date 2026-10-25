using System.Collections.ObjectModel;

namespace SmartVoxels;

/// <summary>
/// Turns the true world state into what one entity can know. Every sensor has a fixed output shape, so an
/// entity type's observation is a fixed-size float vector (all sensors concatenated).
/// </summary>
public interface ISensor
{
    /// <summary>Kind of sensor, e.g. "local_voxels". Also its default name on an entity type.</summary>
    string Name { get; }

    /// <summary>Output shape, row-major. The sensor writes exactly product(Shape) floats.</summary>
    IReadOnlyList<int> Shape { get; }

    /// <summary>
    /// How to read the output, for external policies: axis names, channel labels, encodings. Values are numbers,
    /// strings or lists and dictionaries of them. They describe the layout only, so they must not depend on the
    /// world's contents (every world built from the same settings must report the same properties).
    /// </summary>
    IReadOnlyDictionary<string, object> Properties => ReadOnlyDictionary<string, object>.Empty;

    /// <summary>Called when the sensor is added to an entity type; validate column handles here.</summary>
    void Attach(EntityType owner)
    {
    }

    void Observe(in EntityView self, Span<float> output);
}

/// <summary>Locates one sensor's slice inside an entity type's observation vector.</summary>
public readonly record struct SensorHandle(EntityTypeId Type, int Index, int Offset, int Size);
