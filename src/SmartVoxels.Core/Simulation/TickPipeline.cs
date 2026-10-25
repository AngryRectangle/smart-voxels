namespace SmartVoxels;

/// <summary>
/// One step, S(t) to S(t + 1): observe, decide, collect intents, resolve conflicts, apply, systems,
/// deferred commands. Everything up to apply reads only S(t), so entity processing order never matters.
/// </summary>
internal sealed class TickPipeline
{
    private readonly World _world;
    private readonly ScheduledSystem[] _systems;
    private readonly SystemContext[] _systemContexts;
    private readonly IConflictResolver _resolver;
    private readonly bool _allowSwaps;
    private readonly CommandBuffer _commands = new();
    private readonly float[][] _observations;
    private readonly Dictionary<EntityId, int> _moveOf = [];
    private readonly List<int> _path = [];

    private Intent[] _intents = new Intent[64];
    private int _intentCount;
    private long[] _claimKeys = new long[64];
    private int[] _claimIntents = new int[64];
    private Contender[] _contenders = new Contender[8];
    private long _observedTick = -1;

    public TickPipeline(World world, WorldSpec spec)
    {
        _world = world;
        _systems = spec.Systems.ToArray();
        _systemContexts = _systems.Select((_, i) => new SystemContext(world, _commands, i)).ToArray();
        _resolver = spec.ConflictResolver;
        _allowSwaps = spec.AllowSwaps;
        _observations = spec.EntityTypes.Select(_ => Array.Empty<float>()).ToArray();
    }

    private enum MoveState : byte
    {
        Unresolved,
        Visiting,
        Resolved,
    }

    public StepStats Run()
    {
        var stats = new StepStats { Tick = _world.Tick };
        if (_observedTick != _world.Tick)
        {
            Observe();
        }

        Decide();
        ClearRewards();
        Collect();
        ResolveClaims();
        ResolveMoves();
        Apply();
        CountResults(stats);
        RunSystems();
        _commands.Playback(_world, stats);
        _observedTick = -1;
        return stats;
    }

    /// <summary>Observations of S(t) for every entity type with a policy; the next <see cref="Run"/> reuses them.</summary>
    public void Observe()
    {
        var view = _world.View;
        foreach (var table in _world.Entities.Tables)
        {
            var type = table.Type;
            int size = type.ObservationSize;
            if (type.Policy is null || table.Count == 0 || size == 0)
            {
                continue;
            }

            ref float[] buffer = ref _observations[type.Id.Value];
            if (buffer.Length < table.Count * size)
            {
                buffer = new float[Math.Max(table.Count * size, buffer.Length * 2)];
            }

            var sensors = type.Sensors;
            var handles = type.SensorHandles;
            for (int row = 0; row < table.Count; row++)
            {
                var self = new EntityView(view, table, row);
                var observation = buffer.AsSpan(row * size, size);
                observation.Clear();
                for (int s = 0; s < sensors.Count; s++)
                {
                    sensors[s].Observe(self, observation.Slice(handles[s].Offset, handles[s].Size));
                }
            }
        }

        _observedTick = _world.Tick;
    }

    public void InvalidateObservations() => _observedTick = -1;

    public ReadOnlySpan<float> ObservationsOf(EntityType type)
    {
        if (_observedTick != _world.Tick)
        {
            throw new InvalidOperationException("Call World.Observe() first; observations are not current.");
        }

        if (type.Policy is null)
        {
            throw new InvalidOperationException($"Entity type '{type.Name}' has no policy, so it is not observed.");
        }

        return _observations[type.Id.Value].AsSpan(0, _world.Entities[type].Count * type.ObservationSize);
    }

    private void Decide()
    {
        foreach (var table in _world.Entities.Tables)
        {
            table.Actions.AsSpan(0, table.Count).Clear();
            var policy = table.Type.Policy;
            if (policy is not null && table.Count > 0)
            {
                policy.Decide(new PolicyBatch(table, _observations[table.Type.Id.Value], _world.Seed, _world.Tick));
            }
        }
    }

    /// <summary>Rewards count what happens from here on, so they are cleared after policies have read the state.</summary>
    private void ClearRewards()
    {
        foreach (var table in _world.Entities.Tables)
        {
            if (table.Type.RewardColumn is { } column)
            {
                table.Column(column).Clear();
            }
        }
    }

    private void Collect()
    {
        _intentCount = 0;
        var view = _world.View;
        var voxels = _world.Voxels;
        foreach (var table in _world.Entities.Tables)
        {
            var actuators = table.Type.Actuators;
            bool solid = table.Type.Body.Solid;
            for (int row = 0; row < table.Count; row++)
            {
                var request = table.Actions[row];
                if (request.IsNone)
                {
                    table.Results[row] = ActionResult.None;
                    continue;
                }

                if (request.Actuator > actuators.Count || request.Argument >= actuators[request.Actuator - 1].ArgumentCount)
                {
                    table.Results[row] = ActionResult.InvalidAction;
                    continue;
                }

                var actuator = actuators[request.Actuator - 1];
                var result = actuator.Propose(new EntityView(view, table, row), request.Argument, out var proposal);
                if (result == ActionResult.Success && proposal.Kind != IntentKind.Self && !voxels.InBounds(proposal.Target))
                {
                    result = ActionResult.OutOfBounds;
                }

                if (result != ActionResult.Success)
                {
                    table.Results[row] = result;
                    continue;
                }

                if (_intentCount == _intents.Length)
                {
                    Array.Resize(ref _intents, _intents.Length * 2);
                }

                bool isMove = proposal.Kind == IntentKind.Move;
                _intents[_intentCount++] = new Intent
                {
                    Table = table,
                    Row = row,
                    Entity = table.Ids[row],
                    Actuator = actuator,
                    Code = request.Actuator,
                    Argument = request.Argument,
                    Proposal = proposal,
                    Source = table.Positions[row],
                    TargetIndex = proposal.Kind == IntentKind.Self ? -1 : voxels.IndexOf(proposal.Target),

                    // Non-solid bodies pass through each other, so their moves claim nothing.
                    Claims = proposal.Kind == IntentKind.Claim || (isMove && solid),
                    SolidMove = isMove && solid,
                    Result = ActionResult.Success,
                };
            }
        }
    }

    /// <summary>Each voxel goes to at most one claimant; the resolver picks among several.</summary>
    private void ResolveClaims()
    {
        if (_claimKeys.Length < _intentCount)
        {
            _claimKeys = new long[_intents.Length];
            _claimIntents = new int[_intents.Length];
        }

        int n = 0;
        for (int i = 0; i < _intentCount; i++)
        {
            ref var intent = ref _intents[i];
            if (intent.Claims)
            {
                _claimKeys[n] = ((long)intent.TargetIndex << 32) | intent.Entity.Value;
                _claimIntents[n] = i;
                n++;
            }
        }

        // Sorting by (voxel, entity id) groups claims per voxel in an order that does not depend on storage.
        Array.Sort(_claimKeys, _claimIntents, 0, n);
        var view = _world.View;
        for (int start = 0; start < n;)
        {
            int target = (int)(_claimKeys[start] >> 32);
            int end = start + 1;
            while (end < n && (int)(_claimKeys[end] >> 32) == target)
            {
                end++;
            }

            if (end - start > 1)
            {
                Contest(start, end - start, target, view);
            }

            start = end;
        }
    }

    private void Contest(int start, int count, int target, WorldView view)
    {
        if (_contenders.Length < count)
        {
            _contenders = new Contender[count * 2];
        }

        for (int k = 0; k < count; k++)
        {
            ref var intent = ref _intents[_claimIntents[start + k]];
            _contenders[k] = new Contender(intent.Entity, intent.Table.Type.Id, intent.Code, intent.Proposal.Kind);
        }

        var context = new ConflictContext(view, _world.Voxels.PositionOf(target), target, _world.Seed);
        int winner = _resolver.PickWinner(_contenders.AsSpan(0, count), context);
        if (winner < -1 || winner >= count)
        {
            throw new InvalidOperationException($"{_resolver.GetType().Name} returned winner {winner} for {count} contenders.");
        }

        for (int k = 0; k < count; k++)
        {
            if (k != winner)
            {
                _intents[_claimIntents[start + k]].Result = ActionResult.LostConflict;
            }
        }
    }

    /// <summary>
    /// A move into an occupied voxel succeeds only if the occupant's own move succeeds. Following those
    /// dependencies gives chains (resolved from the free end) and cycles (rotations; two-cycles are swaps).
    /// </summary>
    private void ResolveMoves()
    {
        _moveOf.Clear();
        for (int i = 0; i < _intentCount; i++)
        {
            ref var intent = ref _intents[i];
            intent.MoveState = MoveState.Unresolved;
            if (intent.SolidMove && intent.Result == ActionResult.Success)
            {
                _moveOf[intent.Entity] = i;
            }
        }

        var occupancy = _world.Occupancy;
        for (int i = 0; i < _intentCount; i++)
        {
            ref var first = ref _intents[i];
            if (!first.SolidMove || first.Result != ActionResult.Success || first.MoveState != MoveState.Unresolved)
            {
                continue;
            }

            _path.Clear();
            int current = i;
            while (true)
            {
                _intents[current].MoveState = MoveState.Visiting;
                _path.Add(current);

                var occupant = occupancy.Get(_intents[current].TargetIndex);
                if (!occupant.IsValid)
                {
                    FinishPath(success: true);
                    break;
                }

                if (!_moveOf.TryGetValue(occupant, out int next))
                {
                    FinishPath(success: false);
                    break;
                }

                var state = _intents[next].MoveState;
                if (state == MoveState.Resolved)
                {
                    FinishPath(_intents[next].Result == ActionResult.Success);
                    break;
                }

                if (state == MoveState.Visiting)
                {
                    int length = _path.Count - _path.IndexOf(next);
                    FinishPath(success: length != 2 || _allowSwaps);
                    break;
                }

                current = next;
            }
        }
    }

    private void FinishPath(bool success)
    {
        foreach (int index in _path)
        {
            ref var intent = ref _intents[index];
            intent.MoveState = MoveState.Resolved;
            if (!success)
            {
                intent.Result = ActionResult.Occupied;
            }
        }
    }

    private void Apply()
    {
        var voxels = _world.Voxels;
        var occupancy = _world.Occupancy;

        // Moves land simultaneously: vacate every source first, then fill targets, so chains and rotations work.
        for (int i = 0; i < _intentCount; i++)
        {
            ref var intent = ref _intents[i];
            if (intent.SolidMove && intent.Result == ActionResult.Success)
            {
                occupancy.Clear(voxels.IndexOf(intent.Source), intent.Entity);
            }
        }

        for (int i = 0; i < _intentCount; i++)
        {
            ref var intent = ref _intents[i];
            if (intent.Proposal.Kind != IntentKind.Move || intent.Result != ActionResult.Success)
            {
                continue;
            }

            if (intent.SolidMove)
            {
                occupancy.Set(intent.TargetIndex, intent.Entity);
            }

            intent.Table.SetPosition(intent.Row, intent.Proposal.Target);
            if ((intent.Proposal.Facing ?? Directions.FromOffset(intent.Proposal.Target - intent.Source)) is { } facing)
            {
                intent.Table.SetFacing(intent.Row, facing);
            }
        }

        for (int i = 0; i < _intentCount; i++)
        {
            ref var intent = ref _intents[i];
            if (intent.Result == ActionResult.Success)
            {
                intent.Actuator.Apply(new ApplyContext(_world, intent.Table, intent.Row), intent.Argument, intent.Proposal);
            }

            intent.Table.Results[intent.Row] = intent.Result;
        }
    }

    private void CountResults(StepStats stats)
    {
        foreach (var table in _world.Entities.Tables)
        {
            foreach (var result in table.LastResults)
            {
                stats.AddResult(result);
            }
        }
    }

    private void RunSystems()
    {
        long tick = _world.Tick;
        for (int i = 0; i < _systems.Length; i++)
        {
            if (_systems[i].IsDue(tick))
            {
                _systems[i].System.Run(_systemContexts[i]);
            }
        }
    }

    private struct Intent
    {
        public EntityTable Table;
        public int Row;
        public EntityId Entity;
        public IActuator Actuator;
        public byte Code;
        public byte Argument;
        public Proposal Proposal;
        public Int3 Source;
        public int TargetIndex;
        public bool Claims;
        public bool SolidMove;
        public ActionResult Result;
        public MoveState MoveState;
    }
}
