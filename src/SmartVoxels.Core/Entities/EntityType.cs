namespace SmartVoxels;

/// <summary>Name and element type of a per-entity data column.</summary>
public sealed record ColumnInfo(string Name, Type ElementType);

/// <summary>
/// Declares a kind of entity: its body, per-entity data columns, sensors, actuators and policy.
/// Created with <see cref="WorldSpec.AddEntityType"/> and frozen once a world is built from the spec.
/// </summary>
public sealed class EntityType
{
    private readonly List<ColumnSpec> _columnSpecs = [];
    private readonly List<ColumnInfo> _columns = [];
    private readonly List<ISensor> _sensors = [];
    private readonly List<string> _sensorNames = [];
    private readonly List<SensorHandle> _sensorHandles = [];
    private readonly List<IActuator> _actuators = [];
    private readonly List<string> _actuatorNames = [];
    private IPolicy? _policy;
    private bool _frozen;

    internal EntityType(EntityTypeId id, string name, Body body, uint color)
    {
        Id = id;
        Name = name;
        Body = body;
        Color = color;
    }

    public EntityTypeId Id { get; }

    public string Name { get; }

    public Body Body { get; }

    /// <summary>Display colour (0xRRGGBB) for viewers.</summary>
    public uint Color { get; }

    /// <summary>Chooses actions for entities of this type. Entities without a policy do nothing.</summary>
    public IPolicy? Policy
    {
        get => _policy;
        set
        {
            ThrowIfFrozen();
            _policy = value;
        }
    }

    public IReadOnlyList<ColumnInfo> Columns => _columns;

    public IReadOnlyList<ISensor> Sensors => _sensors;

    /// <summary>Unique name of each sensor on this type, parallel to <see cref="Sensors"/>.</summary>
    public IReadOnlyList<string> SensorNames => _sensorNames;

    public IReadOnlyList<SensorHandle> SensorHandles => _sensorHandles;

    public IReadOnlyList<IActuator> Actuators => _actuators;

    /// <summary>Unique name of each actuator on this type, parallel to <see cref="Actuators"/>.</summary>
    public IReadOnlyList<string> ActuatorNames => _actuatorNames;

    /// <summary>Number of floats each entity's observation occupies (all sensors concatenated).</summary>
    public int ObservationSize { get; private set; }

    /// <summary>
    /// Per-entity reward for learning policies, or null. The engine zeroes it at the start of every step, after
    /// policies have decided; actuators and systems add to it. After a step it holds what each entity earned in
    /// that step, and entities despawned during the step report theirs in <see cref="StepStats.Departures"/>.
    /// </summary>
    public ColumnRef<float>? RewardColumn { get; private set; }

    internal IReadOnlyList<ColumnSpec> ColumnSpecs => _columnSpecs;

    public ColumnRef<T> AddColumn<T>(string name, T initial = default)
        where T : unmanaged
    {
        ThrowIfFrozen();
        if (_columns.Any(c => c.Name == name))
        {
            throw new ArgumentException($"Entity type '{Name}' already has a column '{name}'.", nameof(name));
        }

        _columnSpecs.Add(new ColumnSpec(name, typeof(T), () => new Column<T>(name, initial)));
        _columns.Add(new ColumnInfo(name, typeof(T)));
        return new ColumnRef<T>(Id, _columns.Count - 1);
    }

    /// <summary>Adds the float column that holds each entity's reward (see <see cref="RewardColumn"/>).</summary>
    public ColumnRef<float> AddRewardColumn(string name = "reward")
    {
        if (RewardColumn is not null)
        {
            throw new InvalidOperationException($"Entity type '{Name}' already has a reward column.");
        }

        var column = AddColumn<float>(name);
        RewardColumn = column;
        return column;
    }

    /// <param name="name">Unique name on this type; defaults to the sensor's <see cref="ISensor.Name"/>.</param>
    public SensorHandle AddSensor(ISensor sensor, string? name = null)
    {
        ThrowIfFrozen();
        name ??= sensor.Name;
        if (_sensorNames.Contains(name))
        {
            throw new ArgumentException($"Entity type '{Name}' already has a sensor named '{name}'; pass a different name.", nameof(name));
        }

        int size = 1;
        foreach (int dim in sensor.Shape)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dim, nameof(sensor));
            size = checked(size * dim);
        }

        sensor.Attach(this);
        var handle = new SensorHandle(Id, _sensors.Count, ObservationSize, size);
        _sensors.Add(sensor);
        _sensorNames.Add(name);
        _sensorHandles.Add(handle);
        ObservationSize += size;
        return handle;
    }

    /// <param name="name">Unique name on this type; defaults to the actuator's <see cref="IActuator.Name"/>.</param>
    public ActuatorHandle AddActuator(IActuator actuator, string? name = null)
    {
        ThrowIfFrozen();
        name ??= actuator.Name;
        if (_actuatorNames.Contains(name))
        {
            throw new ArgumentException($"Entity type '{Name}' already has an actuator named '{name}'; pass a different name.", nameof(name));
        }

        if (_actuators.Count >= byte.MaxValue)
        {
            throw new InvalidOperationException($"Entity type '{Name}' has too many actuators.");
        }

        if (actuator.ArgumentCount is < 1 or > 256)
        {
            throw new ArgumentException("Actuators must accept between 1 and 256 argument values.", nameof(actuator));
        }

        if (actuator.ArgumentNames is { } labels && labels.Count != actuator.ArgumentCount)
        {
            throw new ArgumentException($"Actuator '{name}' names {labels.Count} arguments but accepts {actuator.ArgumentCount}.", nameof(actuator));
        }

        actuator.Attach(this);
        _actuators.Add(actuator);
        _actuatorNames.Add(name);

        // Code 0 means "no action", so actuator i is addressed by code i + 1.
        return new ActuatorHandle(Id, (byte)_actuators.Count);
    }

    /// <summary>Name of one of this type's columns.</summary>
    public string ColumnName(IColumnRef column)
    {
        EnsureOwns(column);
        return _columns[column.Index].Name;
    }

    /// <summary>Throws unless <paramref name="column"/> is a column of this type holding <typeparamref name="T"/>.</summary>
    public void EnsureOwns<T>(ColumnRef<T> column)
        where T : unmanaged
    {
        EnsureOwns((IColumnRef)column);
        if (_columns[column.Index].ElementType != typeof(T))
        {
            throw new ArgumentException(
                $"Column '{_columns[column.Index].Name}' of '{Name}' holds {_columns[column.Index].ElementType.Name}, not {typeof(T).Name}.");
        }
    }

    public void EnsureOwns(IColumnRef column)
    {
        if (column.Type != Id || column.Index < 0 || column.Index >= _columns.Count)
        {
            throw new ArgumentException($"The column does not belong to entity type '{Name}'.");
        }
    }

    internal void Freeze() => _frozen = true;

    private void ThrowIfFrozen()
    {
        if (_frozen)
        {
            throw new InvalidOperationException($"Entity type '{Name}' cannot change after a world has been created from it.");
        }
    }
}
