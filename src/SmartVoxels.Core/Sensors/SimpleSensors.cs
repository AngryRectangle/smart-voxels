namespace SmartVoxels.Sensors;

/// <summary>The entity's own column values (proprioception: energy, what it carries...). Shape [columns].</summary>
public sealed class SelfState(params IColumnRef[] columns) : ISensor
{
    private readonly IColumnRef[] _columns = [.. columns];
    private string[] _names = [];

    public string Name => "self";

    public IReadOnlyList<int> Shape => [_columns.Length];

    public IReadOnlyDictionary<string, object> Properties => new Dictionary<string, object> { ["columns"] = _names };

    public void Attach(EntityType owner)
    {
        foreach (var column in _columns)
        {
            owner.EnsureOwns(column);
        }

        _names = _columns.Select(owner.ColumnName).ToArray();
    }

    public void Observe(in EntityView self, Span<float> output)
    {
        for (int i = 0; i < _columns.Length; i++)
        {
            output[i] = self.GetAsFloat(_columns[i]);
        }
    }
}

/// <summary>Offset from the entity to a fixed point, like a homing sense. Shape [3] = (dx, dy, dz).</summary>
public sealed class Beacon(Int3 target) : ISensor
{
    public string Name => "beacon";

    public IReadOnlyList<int> Shape => [3];

    public Int3 Target => target;

    // The target itself is left out: it usually depends on the world's seed.
    public IReadOnlyDictionary<string, object> Properties => new Dictionary<string, object> { ["components"] = new[] { "dx", "dy", "dz" } };

    public void Observe(in EntityView self, Span<float> output)
    {
        var offset = target - self.Position;
        output[0] = offset.X;
        output[1] = offset.Y;
        output[2] = offset.Z;
    }

    public static Int3 Read(ReadOnlySpan<float> observation) =>
        new((int)observation[0], (int)observation[1], (int)observation[2]);
}

/// <summary>Which way the entity faces, one-hot over <see cref="Direction"/>. Shape [6].</summary>
public sealed class Facing : ISensor
{
    public string Name => "facing";

    public IReadOnlyList<int> Shape => [Directions.Count];

    public IReadOnlyDictionary<string, object> Properties =>
        new Dictionary<string, object> { ["encoding"] = "one_hot", ["labels"] = Directions.Names };

    public void Observe(in EntityView self, Span<float> output) => output[(int)self.Facing] = 1f;

    public static Direction Read(ReadOnlySpan<float> observation) => (Direction)observation.IndexOf(1f);
}
