using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using SmartVoxels.Policies;
using SmartVoxels.Recording;

namespace SmartVoxels.Server;

/// <summary>What a client chose when it made an environment.</summary>
/// <param name="Seed">World i starts its first episode with seed Seed + i; later episodes derive theirs from it.</param>
/// <param name="Control">Entity types whose actions the client sends.</param>
/// <param name="Observe">Entity types the client watches while their own policy acts (e.g. to imitate them).</param>
/// <param name="MaxTicks">Episodes are truncated at this tick; 0 means never.</param>
/// <param name="RecordPath">World 0 is recorded here; "{episode}" in the path is replaced by the episode number.</param>
internal sealed record EnvOptions(
    int Worlds,
    ulong Seed,
    IReadOnlySet<string> Control,
    IReadOnlySet<string> Observe,
    long MaxTicks,
    int Threads,
    string? RecordPath);

/// <summary>
/// A batch of worlds built from one scenario and its settings and stepped together, so one request advances all
/// of them. The worlds share nothing, so they step in parallel without affecting each other's results.
/// </summary>
/// <remarks>
/// Reset and step answer with one block per world, in this layout (little-endian, sizes from the header):
/// <code>
/// pad to 8, f64 × globals
/// per reported entity type, in spec order:
///     u32 ids[n], f32 observations[n × observation_size], f32 rewards[n], u8 results[n], u8 actions[n × 2],
///     pad to 4, u32 departed_ids[k], f32 departed_rewards[k]
/// </code>
/// A step request carries, per world and per controlled type: u32 n, u8 actions[n × 2] (actuator code, argument),
/// pad to 4. n must equal the type's entity count from the last observation, or be 0 for no actions.
/// </remarks>
internal sealed class EnvSession : IDisposable
{
    private readonly IScenario _scenario;
    private readonly object _settings;
    private readonly EnvOptions _options;
    private readonly HashSet<string> _reported;
    private readonly ParallelOptions _parallel;
    private readonly Slot[] _slots;
    private string? _layout;
    private int[] _controlledTypes = [];
    private int[] _reportedTypes = [];

    public EnvSession(int id, IScenario scenario, object settings, EnvOptions options)
    {
        if (options.Worlds is < 1 or > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Worlds, "An environment holds between 1 and 4096 worlds.");
        }

        _scenario = scenario;
        _settings = settings;
        _options = options;
        _reported = [.. options.Control, .. options.Observe];
        _parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, options.Threads) };
        _slots = new Slot[options.Worlds];

        // World 0 first: it fixes the layout the others are checked against, and fails fast on bad settings.
        _slots[0] = Build(0, episode: 0, SeedFor(0, 0), out var layout);
        Parallel.For(1, _slots.Length, _parallel, i => _slots[i] = Build(i, episode: 0, SeedFor(i, 0), out _));

        Spec = new JsonObject
        {
            ["env"] = id,
            ["scenario"] = scenario.Name,
            ["settings"] = ScenarioSettings.ToJson(settings),
            ["worlds"] = options.Worlds,
            ["seed"] = options.Seed,
            ["max_ticks"] = options.MaxTicks,
        };
        foreach (var (key, value) in layout)
        {
            Spec[key] = value?.DeepClone();
        }
    }

    public JsonObject Spec { get; }

    public int WorldCount => _slots.Length;

    public World WorldAt(int index) => _slots[index].World;

    /// <summary>
    /// Starts new episodes in some or all worlds and reports their first observations. Without explicit seeds, a
    /// world that has not been stepped since it was built is kept as it is, so the first reset after make starts
    /// world i at seed + i.
    /// </summary>
    public JsonObject Reset(IReadOnlyList<int>? worlds, IReadOnlyList<ulong>? seeds, PayloadWriter payload)
    {
        var indices = worlds ?? Enumerable.Range(0, _slots.Length).ToArray();
        if (indices.Any(i => i < 0 || i >= _slots.Length) || indices.Distinct().Count() != indices.Count)
        {
            throw new ArgumentException($"World indices must be distinct and between 0 and {_slots.Length - 1}.");
        }

        if (seeds is not null && seeds.Count != indices.Count)
        {
            throw new ArgumentException($"Got {seeds.Count} seeds for {indices.Count} worlds.");
        }

        Parallel.For(0, indices.Count, _parallel, k =>
        {
            int i = indices[k];
            if (seeds is null && _slots[i].World.Tick == 0)
            {
                return;
            }

            int episode = _slots[i].Episode + 1;
            _slots[i].Dispose();
            _slots[i] = Build(i, episode, seeds?[k] ?? SeedFor(i, episode), out _);
        });

        return Report(indices, payload);
    }

    /// <summary>Applies the client's actions, steps every world once and reports the new observations.</summary>
    public JsonObject Step(ReadOnlySpan<byte> body, PayloadWriter payload)
    {
        // Check every world's actions before handing any of them over, so a bad request changes nothing.
        var reader = new PayloadReader(body);
        var ranges = new (int Offset, int Count)[_slots.Length, _controlledTypes.Length];
        for (int i = 0; i < _slots.Length; i++)
        {
            for (int c = 0; c < _controlledTypes.Length; c++)
            {
                int count = checked((int)reader.Read<uint>());
                ranges[i, c] = (reader.Position, count);
                reader.Read<ActionRequest>(count);
                reader.Align(4);
                var table = _slots[i].World.Entities.Tables[_controlledTypes[c]];
                if (count != 0 && count != table.Count)
                {
                    throw new ArgumentException($"World {i}: got {count} actions for {table.Count} '{table.Type.Name}' entities.");
                }
            }
        }

        if (!reader.AtEnd)
        {
            throw new ArgumentException("The step request has more action data than the environment has worlds and controlled types.");
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            for (int c = 0; c < _controlledTypes.Length; c++)
            {
                var (start, count) = ranges[i, c];
                var actions = MemoryMarshal.Cast<byte, ActionRequest>(body.Slice(start, 2 * count));
                _slots[i].Policies[c].SetActions(actions);
            }
        }

        Parallel.For(0, _slots.Length, _parallel, i =>
        {
            var slot = _slots[i];
            slot.World.Step();
            slot.World.Observe();
            slot.Recorder?.Capture();
        });

        return Report(Enumerable.Range(0, _slots.Length).ToArray(), payload);
    }

    public void Dispose()
    {
        foreach (var slot in _slots)
        {
            slot?.Dispose();
        }
    }

    private ulong SeedFor(int world, int episode) =>
        episode == 0 ? _options.Seed + (ulong)world : Rng.Hash(_options.Seed, (ulong)world, (ulong)episode, RngStreams.WorldGen);

    private Slot Build(int index, int episode, ulong seed, out JsonObject layout)
    {
        var context = new ScenarioContext(seed, _options.Control);
        var world = _scenario.Create(_settings, context);
        if (!ReferenceEquals(context.World, world))
        {
            throw new InvalidOperationException($"Scenario '{_scenario.Name}' must create its world with ScenarioContext.CreateWorld.");
        }

        layout = WorldDescription.Describe(world, _options.Control, _reported);
        string text = layout.ToJsonString();
        lock (_slots)
        {
            if (_layout is null)
            {
                AdoptLayout(world);
                _layout = text;
            }
            else if (text != _layout)
            {
                throw new InvalidOperationException(
                    $"Scenario '{_scenario.Name}' built a different layout with seed {seed}; columns, sensors and actuators must not depend on the seed.");
            }
        }

        world.Observe();
        var types = world.Spec.EntityTypes;
        var policies = _controlledTypes.Select(t => (ExternalPolicy)types[t].Policy!).ToArray();
        Recorder? recorder = null;
        if (index == 0 && _options.RecordPath is { } path)
        {
            recorder = new Recorder(world, path.Replace("{episode}", episode.ToString()));
            foreach (var column in context.HeldMaterialColumns)
            {
                recorder.ShowHeldMaterial(column);
            }

            recorder.Capture();
        }

        return new Slot(world, episode, seed, policies, recorder);
    }

    private void AdoptLayout(World world)
    {
        var types = world.Spec.EntityTypes;
        foreach (string name in _options.Observe)
        {
            var type = types.FirstOrDefault(t => t.Name == name)
                ?? throw new ArgumentException($"Cannot observe '{name}': the world's entity types are {string.Join(", ", types.Select(t => $"'{t.Name}'"))}.");
            if (type.Policy is null)
            {
                throw new ArgumentException($"Cannot observe '{name}': it has no policy of its own. Control it instead.");
            }
        }

        _controlledTypes = types.Where(t => _options.Control.Contains(t.Name)).Select(t => (int)t.Id.Value).ToArray();
        _reportedTypes = types.Where(t => _reported.Contains(t.Name)).Select(t => (int)t.Id.Value).ToArray();
    }

    private JsonObject Report(IReadOnlyList<int> indices, PayloadWriter payload)
    {
        payload.Clear();
        var worlds = new JsonArray();
        var departedIds = new List<uint>();
        var departedRewards = new List<float>();
        foreach (int i in indices)
        {
            var slot = _slots[i];
            var world = slot.World;
            payload.Align(8);
            payload.Write(world.Globals.Values);

            var agents = new JsonArray();
            foreach (int t in _reportedTypes)
            {
                var table = world.Entities.Tables[t];
                payload.Write(table.Ids);
                payload.Write(world.ObservationsOf(table.Type));
                if (table.Type.RewardColumn is { } reward)
                {
                    payload.Write<float>(table.Column(reward));
                }
                else
                {
                    payload.Write<float>(new float[table.Count]);
                }

                payload.Write(table.LastResults);
                payload.Write(table.LastActions);
                payload.Align(4);

                departedIds.Clear();
                departedRewards.Clear();
                foreach (var departure in world.LastStep?.Departures ?? [])
                {
                    if (departure.Type.Value == t)
                    {
                        departedIds.Add(departure.Id.Value);
                        departedRewards.Add(departure.Reward);
                    }
                }

                payload.Write<uint>(CollectionsMarshal.AsSpan(departedIds));
                payload.Write<float>(CollectionsMarshal.AsSpan(departedRewards));
                agents.Add(new JsonArray(table.Count, departedIds.Count));
            }

            bool extinct = _controlledTypes.Length > 0 && _controlledTypes.All(t => world.Entities.Tables[t].Count == 0);
            bool terminated = extinct || _scenario.IsOver(world);
            worlds.Add(new JsonObject
            {
                ["index"] = i,
                ["tick"] = world.Tick,
                ["episode"] = slot.Episode,
                ["seed"] = slot.Seed,
                ["terminated"] = terminated,
                ["truncated"] = !terminated && _options.MaxTicks > 0 && world.Tick >= _options.MaxTicks,
                ["agents"] = agents,
            });
        }

        return new JsonObject { ["worlds"] = worlds };
    }

    private sealed class Slot(World world, int episode, ulong seed, ExternalPolicy[] policies, Recorder? recorder) : IDisposable
    {
        public World World { get; } = world;

        public int Episode { get; } = episode;

        public ulong Seed { get; } = seed;

        /// <summary>One per controlled type, in spec order.</summary>
        public ExternalPolicy[] Policies { get; } = policies;

        public Recorder? Recorder { get; } = recorder;

        public void Dispose() => Recorder?.Dispose();
    }
}
