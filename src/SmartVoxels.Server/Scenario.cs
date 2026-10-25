using SmartVoxels.Policies;

namespace SmartVoxels.Server;

/// <summary>
/// A world recipe that a host builds from settings; external clients ask for it by <see cref="Name"/>. The
/// settings are a plain class with defaults, whose public properties are the settings a client can pass
/// (in snake_case).
/// </summary>
public interface IScenario
{
    string Name { get; }

    string Description { get; }

    Type SettingsType { get; }

    /// <summary>Builds a fresh world. The world must be created with <see cref="ScenarioContext.CreateWorld"/>.</summary>
    World Create(object settings, ScenarioContext context);

    /// <summary>Whether the episode has ended for a reason of the scenario's own. Checked after every step.</summary>
    bool IsOver(World world) => false;
}

/// <summary>Base class for scenarios with a typed settings class.</summary>
public abstract class Scenario<TSettings> : IScenario
    where TSettings : class, new()
{
    public abstract string Name { get; }

    public virtual string Description => "";

    public Type SettingsType => typeof(TSettings);

    public abstract World Create(TSettings settings, ScenarioContext context);

    public virtual bool IsOver(World world) => false;

    World IScenario.Create(object settings, ScenarioContext context) => Create((TSettings)settings, context);
}

/// <summary>What a host tells a scenario while it builds one world, and what the scenario tells the host back.</summary>
public sealed class ScenarioContext
{
    private readonly HashSet<string> _controlled;
    private readonly List<ColumnRef<ushort>> _heldMaterials = [];

    public ScenarioContext(ulong seed, IEnumerable<string>? controlled = null)
    {
        Seed = seed;
        _controlled = [.. controlled ?? []];
    }

    /// <summary>Seed for the world's spec and everything random about its layout.</summary>
    public ulong Seed { get; }

    /// <summary>Entity types the host decides for. <see cref="CreateWorld"/> gives them an <see cref="ExternalPolicy"/>.</summary>
    public IReadOnlySet<string> Controlled => _controlled;

    /// <summary>The world built by <see cref="CreateWorld"/>, or null before that.</summary>
    public World? World { get; private set; }

    public IReadOnlyList<ColumnRef<ushort>> HeldMaterialColumns => _heldMaterials;

    /// <summary>Creates the world from a finished spec; scenarios call this instead of <see cref="SmartVoxels.World.Create"/>.</summary>
    public World CreateWorld(WorldSpec spec)
    {
        if (World is not null)
        {
            throw new InvalidOperationException("A scenario context creates exactly one world.");
        }

        foreach (string name in _controlled)
        {
            if (!spec.EntityTypes.Any(t => t.Name == name))
            {
                throw new ArgumentException(
                    $"Cannot control '{name}': the world's entity types are {string.Join(", ", spec.EntityTypes.Select(t => $"'{t.Name}'"))}.");
            }
        }

        foreach (var type in spec.EntityTypes)
        {
            if (_controlled.Contains(type.Name))
            {
                type.Policy = new ExternalPolicy();
            }
        }

        World = SmartVoxels.World.Create(spec);
        return World;
    }

    /// <summary>Recordings show the material id in this column as an item the entity carries.</summary>
    public void ShowHeldMaterial(ColumnRef<ushort> column) => _heldMaterials.Add(column);
}
