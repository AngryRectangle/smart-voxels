namespace SmartVoxels.Policies;

/// <summary>
/// Actions decided outside the engine, e.g. by a Python learner. The host calls <see cref="World.Observe"/>, sends
/// <see cref="World.ObservationsOf"/> out, passes one action per entity back to <see cref="SetActions"/> (in the same
/// row order), then steps. If no actions were set for a step, the entities do nothing.
/// </summary>
public sealed class ExternalPolicy : IPolicy
{
    private ActionRequest[] _actions = [];
    private int _count = -1;

    /// <summary>
    /// Actions for the next step, one per entity in table row order at the time of observation. An empty span
    /// means no actions.
    /// </summary>
    public void SetActions(ReadOnlySpan<ActionRequest> actions)
    {
        if (actions.IsEmpty)
        {
            _count = -1;
            return;
        }

        if (_actions.Length < actions.Length)
        {
            _actions = new ActionRequest[Math.Max(actions.Length, _actions.Length * 2)];
        }

        actions.CopyTo(_actions);
        _count = actions.Length;
    }

    public void Decide(PolicyBatch batch)
    {
        if (_count < 0)
        {
            return;
        }

        int count = _count;
        _count = -1;
        if (count != batch.Count)
        {
            throw new InvalidOperationException(
                $"Got {count} actions for {batch.Count} entities of type '{batch.Type.Name}'; actions must follow the last observation.");
        }

        _actions.AsSpan(0, count).CopyTo(batch.Actions);
    }
}
