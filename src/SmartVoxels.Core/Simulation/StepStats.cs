namespace SmartVoxels;

/// <summary>What happened during one step.</summary>
public sealed class StepStats
{
    public static readonly int ResultKinds = Enum.GetValues<ActionResult>().Length;

    private readonly int[] _results = new int[ResultKinds];

    /// <summary>The tick that was computed (the step from S(Tick) to S(Tick + 1)).</summary>
    public long Tick { get; internal set; }

    public int Spawned { get; internal set; }

    public int SpawnsRejected { get; internal set; }

    public int Despawned { get; internal set; }

    /// <summary>Number of entities per <see cref="ActionResult"/>, indexed by the enum value.</summary>
    public ReadOnlySpan<int> Results => _results;

    public int Count(ActionResult result) => _results[(int)result];

    internal void AddResult(ActionResult result) => _results[(int)result]++;
}
