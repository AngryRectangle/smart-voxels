using System.Collections.ObjectModel;

namespace SmartVoxels;

/// <summary>
/// One thing an entity can do. Actuators run in two phases: <see cref="Propose"/> checks preconditions against the
/// frozen state S(t) and declares an intent; after conflicts are resolved, <see cref="Apply"/> runs for committed
/// intents only. Movement itself (position and occupancy) is applied by the engine before Apply is called.
/// </summary>
public interface IActuator
{
    /// <summary>Kind of actuator, e.g. "move". Also its default name on an entity type.</summary>
    string Name { get; }

    /// <summary>Number of discrete argument values, e.g. 6 for a direction.</summary>
    int ArgumentCount { get; }

    /// <summary>A label per argument value (e.g. direction names) for external policies, or null.</summary>
    IReadOnlyList<string>? ArgumentNames => null;

    /// <summary>Extra description for external policies; same rules as <see cref="ISensor.Properties"/>.</summary>
    IReadOnlyDictionary<string, object> Properties => ReadOnlyDictionary<string, object>.Empty;

    /// <summary>Called when the actuator is added to an entity type; validate column handles here.</summary>
    void Attach(EntityType owner)
    {
    }

    ActionResult Propose(in EntityView self, int argument, out Proposal proposal);

    void Apply(in ApplyContext context, int argument, in Proposal proposal);
}
