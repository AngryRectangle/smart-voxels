namespace SmartVoxels;

/// <summary>An entity despawned during a step, with the reward it earned in that step (0 without a reward column).</summary>
public readonly record struct Departure(EntityId Id, EntityTypeId Type, float Reward);

/// <summary>What happened during one step.</summary>
public sealed class StepStats
{
    public static readonly int ResultKinds = Enum.GetValues<ActionResult>().Length;

    private readonly int[] _results = new int[ResultKinds];
    private readonly List<Departure> _departures = [];

    /// <summary>The tick that was computed (the step from S(Tick) to S(Tick + 1)).</summary>
    public long Tick { get; internal set; }

    public int Spawned { get; internal set; }

    public int SpawnsRejected { get; internal set; }

    public int Despawned => _departures.Count;

    /// <summary>Entities removed by the step's commands, in the order they were removed.</summary>
    public IReadOnlyList<Departure> Departures => _departures;

    /// <summary>Number of entities per <see cref="ActionResult"/>, indexed by the enum value.</summary>
    public ReadOnlySpan<int> Results => _results;

    public int Count(ActionResult result) => _results[(int)result];

    internal void AddResult(ActionResult result) => _results[(int)result]++;

    internal void AddDeparture(Departure departure) => _departures.Add(departure);
}
