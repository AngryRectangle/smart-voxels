namespace SmartVoxels;

/// <summary>
/// Declares a kind of entity: its body, per-entity data columns, sensors, actuators and policy.
/// Created with <see cref="WorldSpec.AddEntityType"/> and frozen once a world is built from the spec.
/// </summary>
public sealed class EntityType
{
    private readonly List<ColumnSpec> _columns = [];
    private readonly List<ISensor> _sensors = [];
    private readonly List<SensorHandle> _sensorHandles = [];
    private readonly List<IActuator> _actuators = [];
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

    public IReadOnlyList<ISensor> Sensors => _sensors;

    public IReadOnlyList<SensorHandle> SensorHandles => _sensorHandles;

    public IReadOnlyList<IActuator> Actuators => _actuators;

    /// <summary>Number of floats each entity's observation occupies (all sensors concatenated).</summary>
    public int ObservationSize { get; private set; }

    internal IReadOnlyList<ColumnSpec> Columns => _columns;

    public ColumnRef<T> AddColumn<T>(string name, T initial = default)
        where T : unmanaged
    {
        ThrowIfFrozen();
        if (_columns.Any(c => c.Name == name))
        {
            throw new ArgumentException($"Entity type '{Name}' already has a column '{name}'.", nameof(name));
        }

        _columns.Add(new ColumnSpec(name, typeof(T), () => new Column<T>(name, initial)));
        return new ColumnRef<T>(Id, _columns.Count - 1);
    }

    public SensorHandle AddSensor(ISensor sensor)
    {
        ThrowIfFrozen();
        int size = 1;
        foreach (int dim in sensor.Shape)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dim, nameof(sensor));
            size = checked(size * dim);
        }

        sensor.Attach(this);
        var handle = new SensorHandle(Id, _sensors.Count, ObservationSize, size);
        _sensors.Add(sensor);
        _sensorHandles.Add(handle);
        ObservationSize += size;
        return handle;
    }

    public ActuatorHandle AddActuator(IActuator actuator)
    {
        ThrowIfFrozen();
        if (_actuators.Count >= byte.MaxValue)
        {
            throw new InvalidOperationException($"Entity type '{Name}' has too many actuators.");
        }

        if (actuator.ArgumentCount is < 1 or > 256)
        {
            throw new ArgumentException("Actuators must accept between 1 and 256 argument values.", nameof(actuator));
        }

        actuator.Attach(this);
        _actuators.Add(actuator);

        // Code 0 means "no action", so actuator i is addressed by code i + 1.
        return new ActuatorHandle(Id, (byte)_actuators.Count);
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
