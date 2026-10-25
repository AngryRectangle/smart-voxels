namespace SmartVoxels;

/// <summary>
/// Structural changes requested during a tick. They are applied in request order at the end of the tick, so
/// entities spawned or removed by systems first appear (or disappear) in S(t + 1).
/// </summary>
public sealed class CommandBuffer
{
    private readonly List<Command> _commands = [];

    public int Count => _commands.Count;

    /// <summary>Spawns an entity. Rejected at playback if the voxel is out of bounds, solid, or occupied.</summary>
    public void Spawn(EntityTypeId type, Int3 position, Direction facing = Direction.PosX, Action<EntityRef>? init = null) =>
        _commands.Add(new Command(CommandKind.Spawn, type, position, facing, EntityId.None, default, init));

    public void Despawn(EntityId entity) =>
        _commands.Add(new Command(CommandKind.Despawn, default, default, default, entity, default, null));

    /// <summary>Writes a voxel after the commands before it, e.g. leaving an item where a despawned entity stood.</summary>
    public void SetVoxel(Int3 position, MaterialId material) =>
        _commands.Add(new Command(CommandKind.SetVoxel, default, position, default, EntityId.None, material, null));

    internal void Playback(World world, StepStats stats)
    {
        foreach (var command in _commands)
        {
            switch (command.Kind)
            {
                case CommandKind.Spawn:
                    var id = world.Entities.Create(command.Type, command.Position, command.Facing);
                    if (id.IsValid)
                    {
                        stats.Spawned++;
                        command.Init?.Invoke(new EntityRef(world, id));
                    }
                    else
                    {
                        stats.SpawnsRejected++;
                    }

                    break;

                case CommandKind.Despawn:
                    if (world.Entities.TryLocate(command.Entity, out var location))
                    {
                        var table = world.Entities[location.Type];
                        float reward = table.Type.RewardColumn is { } column ? table.Column(column)[location.Row] : 0f;
                        world.Entities.Destroy(command.Entity);
                        stats.AddDeparture(new Departure(command.Entity, location.Type, reward));
                    }

                    break;

                case CommandKind.SetVoxel:
                    if (world.Voxels.InBounds(command.Position))
                    {
                        world.Voxels[command.Position] = command.Material;
                    }

                    break;
            }
        }

        _commands.Clear();
    }

    private enum CommandKind : byte
    {
        Spawn,
        Despawn,
        SetVoxel,
    }

    private readonly record struct Command(
        CommandKind Kind,
        EntityTypeId Type,
        Int3 Position,
        Direction Facing,
        EntityId Entity,
        MaterialId Material,
        Action<EntityRef>? Init);
}
