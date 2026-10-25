namespace SmartVoxels.Systems;

/// <summary>Wraps a delegate as a system.</summary>
public sealed class DelegateSystem(string name, Action<SystemContext> run) : ISystem
{
    public string Name { get; } = name;

    public void Run(SystemContext context) => run(context);

    public override string ToString() => Name;
}

/// <summary>
/// Clinging bodies with nothing against any face fall one voxel per run. Add it after systems that remove
/// voxels, so bodies that lose their footing fall in the same tick.
/// </summary>
public sealed class Gravity : ISystem
{
    public void Run(SystemContext context)
    {
        var world = context.World;
        var view = world.View;
        foreach (var table in world.Entities.Tables)
        {
            if (table.Type.Body.Locomotion != Locomotion.Clinging)
            {
                continue;
            }

            for (int row = 0; row < table.Count; row++)
            {
                var position = table.Positions[row];
                if (!view.HasSupport(position))
                {
                    world.TryTeleport(table.Ids[row], position + Direction.Down.ToOffset());
                }
            }
        }
    }
}
