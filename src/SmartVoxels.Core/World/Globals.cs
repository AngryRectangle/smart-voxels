namespace SmartVoxels;

/// <summary>Named world-level numbers (counters, weather, scores). Declared in the spec.</summary>
public sealed class Globals
{
    private readonly string[] _names;
    private readonly double[] _values;

    internal Globals(IReadOnlyList<(string Name, double Initial)> declarations)
    {
        _names = declarations.Select(d => d.Name).ToArray();
        _values = declarations.Select(d => d.Initial).ToArray();
    }

    public int Count => _values.Length;

    public IReadOnlyList<string> Names => _names;

    public ReadOnlySpan<double> Values => _values;

    public double this[GlobalId id]
    {
        get => _values[id.Index];
        set => _values[id.Index] = value;
    }
}
