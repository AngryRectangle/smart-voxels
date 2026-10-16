namespace SmartVoxels;

/// <summary>
/// One thing an entity can do. Actuators run in two phases: <see cref="Propose"/> checks preconditions against the
/// frozen state S(t) and declares an intent; after conflicts are resolved, <see cref="Apply"/> runs for committed
/// intents only. Movement itself (position and occupancy) is applied by the engine before Apply is called.
/// </summary>
public interface IActuator
{
    string Name { get; }

    /// <summary>Number of discrete argument values, e.g. 6 for a direction.</summary>
    int ArgumentCount { get; }

    /// <summary>Called when the actuator is added to an entity type; validate column handles here.</summary>
    void Attach(EntityType owner)
    {
    }

    ActionResult Propose(in EntityView self, int argument, out Proposal proposal);

    void Apply(in ApplyContext context, int argument, in Proposal proposal);
}
