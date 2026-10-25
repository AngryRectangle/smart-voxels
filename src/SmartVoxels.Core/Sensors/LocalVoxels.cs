namespace SmartVoxels.Sensors;

[Flags]
public enum VoxelChannels
{
    None = 0,

    /// <summary>Material id as a float; -1 outside the world.</summary>
    Material = 1,

    /// <summary>1 if the voxel holds solid material; 1 outside the world (an edge is a wall).</summary>
    Solid = 2,

    /// <summary>1 if a solid entity is in the voxel.</summary>
    Occupied = 4,

    All = Material | Solid | Occupied,
}

/// <summary>
/// The cube of voxels around the entity, world-aligned. Shape is [channels, D, D, D] with D = 2 * radius + 1,
/// indexed [channel][z][y][x]. Use <see cref="Read"/> to decode it in a C# policy.
/// </summary>
public sealed class LocalVoxels : ISensor
{
    private readonly int _materialChannel;
    private readonly int _solidChannel;
    private readonly int _occupiedChannel;
    private readonly int[] _shape;

    public LocalVoxels(int radius, VoxelChannels channels = VoxelChannels.All)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(radius);
        if (channels == VoxelChannels.None)
        {
            throw new ArgumentException("At least one channel is required.", nameof(channels));
        }

        Radius = radius;
        Channels = channels;
        int next = 0;
        _materialChannel = channels.HasFlag(VoxelChannels.Material) ? next++ : -1;
        _solidChannel = channels.HasFlag(VoxelChannels.Solid) ? next++ : -1;
        _occupiedChannel = channels.HasFlag(VoxelChannels.Occupied) ? next++ : -1;
        _shape = [next, Diameter, Diameter, Diameter];
    }

    public string Name => "local_voxels";

    public IReadOnlyList<int> Shape => _shape;

    public int Radius { get; }

    public int Diameter => 2 * Radius + 1;

    public VoxelChannels Channels { get; }

    public IReadOnlyDictionary<string, object> Properties
    {
        get
        {
            var channels = new List<string>();
            var outside = new Dictionary<string, float>();
            Add(_materialChannel, "material", -1f);
            Add(_solidChannel, "solid", 1f);
            Add(_occupiedChannel, "occupied", 0f);
            return new Dictionary<string, object>
            {
                ["radius"] = Radius,
                ["axes"] = new[] { "channel", "z", "y", "x" },
                ["channels"] = channels,
                ["outside_world"] = outside,
                ["frame"] = "world",
            };

            void Add(int channel, string name, float outsideValue)
            {
                if (channel >= 0)
                {
                    channels.Add(name);
                    outside[name] = outsideValue;
                }
            }
        }
    }

    public void Observe(in EntityView self, Span<float> output)
    {
        var world = self.World;
        var materials = world.Materials;
        var center = self.Position;
        int cells = Diameter * Diameter * Diameter;
        var material = _materialChannel >= 0 ? output.Slice(_materialChannel * cells, cells) : default;
        var solid = _solidChannel >= 0 ? output.Slice(_solidChannel * cells, cells) : default;
        var occupied = _occupiedChannel >= 0 ? output.Slice(_occupiedChannel * cells, cells) : default;

        int i = 0;
        for (int dz = -Radius; dz <= Radius; dz++)
        {
            for (int dy = -Radius; dy <= Radius; dy++)
            {
                for (int dx = -Radius; dx <= Radius; dx++, i++)
                {
                    var p = new Int3(center.X + dx, center.Y + dy, center.Z + dz);
                    if (!world.InBounds(p))
                    {
                        if (!material.IsEmpty) material[i] = -1f;
                        if (!solid.IsEmpty) solid[i] = 1f;
                        continue;
                    }

                    var m = world.MaterialAt(p);
                    if (!material.IsEmpty) material[i] = m.Value;
                    if (!solid.IsEmpty) solid[i] = materials.IsSolid(m) ? 1f : 0f;
                    if (!occupied.IsEmpty) occupied[i] = world.OccupantAt(p).IsValid ? 1f : 0f;
                }
            }
        }
    }

    /// <summary>Decodes this sensor's slice of an observation (see <see cref="PolicyBatch.Observation(int, SensorHandle)"/>).</summary>
    public LocalVoxelsReader Read(ReadOnlySpan<float> observation) =>
        new(observation, Radius, _materialChannel, _solidChannel, _occupiedChannel);
}

/// <summary>Reads a <see cref="LocalVoxels"/> observation by offset from the observing entity.</summary>
public readonly ref struct LocalVoxelsReader
{
    private readonly ReadOnlySpan<float> _data;
    private readonly int _diameter;
    private readonly int _cells;
    private readonly int _material;
    private readonly int _solid;
    private readonly int _occupied;

    internal LocalVoxelsReader(ReadOnlySpan<float> data, int radius, int material, int solid, int occupied)
    {
        _data = data;
        Radius = radius;
        _diameter = 2 * radius + 1;
        _cells = _diameter * _diameter * _diameter;
        _material = material;
        _solid = solid;
        _occupied = occupied;
    }

    public int Radius { get; }

    public bool Contains(Int3 offset) => offset.ChebyshevLength <= Radius;

    /// <summary>Material id at the offset, or -1 outside the world.</summary>
    public int MaterialAt(Int3 offset) => (int)_data[ChannelStart(_material, "Material") + Cell(offset)];

    public bool IsSolid(Int3 offset) => _data[ChannelStart(_solid, "Solid") + Cell(offset)] != 0f;

    public bool IsOccupied(Int3 offset) => _data[ChannelStart(_occupied, "Occupied") + Cell(offset)] != 0f;

    /// <summary>Not solid and no entity in the way.</summary>
    public bool IsFree(Int3 offset) => !IsSolid(offset) && !IsOccupied(offset);

    /// <summary>False if the offset lies outside the world. Needs the Material channel.</summary>
    public bool IsInsideWorld(Int3 offset) => MaterialAt(offset) >= 0;

    private int Cell(Int3 o)
    {
        if (!Contains(o))
        {
            throw new ArgumentOutOfRangeException(nameof(o), o, $"Offset is outside the sensor radius {Radius}.");
        }

        return (o.X + Radius) + _diameter * ((o.Y + Radius) + _diameter * (o.Z + Radius));
    }

    private int ChannelStart(int channel, string name) =>
        channel >= 0 ? channel * _cells : throw new InvalidOperationException($"The sensor has no {name} channel.");
}
