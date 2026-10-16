namespace SmartVoxels.Tests;

public class LifecycleTests
{
    [Fact]
    public void Entities_spawned_by_systems_appear_at_the_end_of_the_tick()
    {
        int countDuringSystem = -1;
        var s = Scenario.Create(configure: spec =>
        {
            var bot = spec.EntityTypes[0].Id;
            spec.AddSystem("spawner", ctx =>
            {
                ctx.Commands.Spawn(bot, new Int3(4, 4, 1));
                countDuringSystem = ctx.World.Entities.Count;
            });
        });
        s.Spawn(1, 1, 1);

        s.Step();

        Assert.Equal(1, countDuringSystem);
        Assert.Equal(2, s.World.Entities.Count);
        Assert.Equal(1, s.World.LastStep!.Spawned);
        s.AssertOccupancyConsistent();
    }

    [Fact]
    public void Spawn_initialisers_set_columns()
    {
        EntityId spawned = default;
        var s = Scenario.Create(configure: spec =>
        {
            var bot = spec.EntityTypes[0];
            var carry = new ColumnRef<ushort>(bot.Id, 0);
            spec.AddSystem("spawner", ctx => ctx.Commands.Spawn(bot.Id, new Int3(4, 4, 1), init: e =>
            {
                e.Get(carry) = 7;
                spawned = e.Id;
            }));
        });

        s.Step();

        Assert.Equal(7, s.World.Entity(spawned).Get(s.Carry));
    }

    [Fact]
    public void Spawning_into_an_occupied_voxel_is_rejected()
    {
        var s = Scenario.Create(configure: spec =>
        {
            var bot = spec.EntityTypes[0].Id;
            spec.AddSystem("spawner", ctx => ctx.Commands.Spawn(bot, new Int3(1, 1, 1)));
        });
        s.Spawn(1, 1, 1);

        s.Step();

        Assert.Equal(1, s.World.Entities.Count);
        Assert.Equal(1, s.World.LastStep!.SpawnsRejected);
    }

    [Fact]
    public void Entities_cannot_spawn_inside_solid_material()
    {
        var s = Scenario.Create();
        s.World.Voxels[1, 1, 1] = s.Stone;

        Assert.False(s.World.Spawn(s.Bot, new Int3(1, 1, 1)).IsValid);
    }

    [Fact]
    public void Despawning_moves_rows_but_ids_stay_valid()
    {
        var s = Scenario.Create();
        var a = s.Spawn(1, 1, 1);
        var b = s.Spawn(2, 2, 1);
        var c = s.Spawn(3, 3, 1);

        Assert.True(s.World.Despawn(a));

        Assert.False(s.World.Entities.Contains(a));
        Assert.Equal(new Int3(2, 2, 1), s.PositionOf(b));
        Assert.Equal(new Int3(3, 3, 1), s.PositionOf(c));
        s.AssertOccupancyConsistent();
        Assert.True(s.World.Spawn(s.Bot, new Int3(1, 1, 1)).IsValid);
    }

    [Fact]
    public void Despawns_from_systems_free_the_voxel_at_the_end_of_the_tick()
    {
        var s = Scenario.Create(configure: spec =>
        {
            var bot = spec.EntityTypes[0].Id;
            spec.AddSystem("reaper", ctx =>
            {
                foreach (var id in ctx.World.Entities[bot].Ids)
                {
                    ctx.Commands.Despawn(id);
                }
            });
        });
        s.Spawn(1, 1, 1);
        s.Spawn(2, 1, 1);

        s.Step();

        Assert.Equal(0, s.World.Entities.Count);
        Assert.Equal(2, s.World.LastStep!.Despawned);
        s.AssertOccupancyConsistent();
    }

    [Fact]
    public void Systems_run_on_their_interval()
    {
        var ticks = new List<long>();
        var s = Scenario.Create(configure: spec => spec.AddSystem("probe", ctx => ticks.Add(ctx.Tick), every: 3, offset: 1));

        for (int i = 0; i < 10; i++)
        {
            s.Step();
        }

        Assert.Equal(new long[] { 1, 4, 7 }, ticks);
    }

    [Fact]
    public void Spawning_directly_during_a_step_throws()
    {
        var s = Scenario.Create(configure: spec =>
        {
            var bot = spec.EntityTypes[0];
            spec.AddSystem("bad", ctx => ctx.World.Spawn(bot, new Int3(1, 1, 1)));
        });

        Assert.Throws<InvalidOperationException>(s.Step);
    }

    [Fact]
    public void The_spec_is_frozen_once_a_world_exists()
    {
        var s = Scenario.Create();

        Assert.Throws<InvalidOperationException>(() => s.World.Spec.AddMaterial("late"));
        Assert.Throws<InvalidOperationException>(() => s.Bot.AddColumn<int>("late"));
    }
}
