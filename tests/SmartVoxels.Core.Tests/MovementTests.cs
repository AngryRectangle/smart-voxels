using SmartVoxels.Systems;

namespace SmartVoxels.Tests;

public class MovementTests
{
    [Fact]
    public void Move_into_free_voxel_succeeds_and_faces_the_movement()
    {
        var s = Scenario.Create();
        var a = s.Spawn(1, 1, 1);

        s.Move(a, Direction.NegY);
        s.Step();

        Assert.Equal(ActionResult.Success, s.ResultOf(a));
        Assert.Equal(new Int3(1, 0, 1), s.PositionOf(a));
        Assert.Equal(Direction.NegY, s.World.Entity(a).Facing);
        s.AssertOccupancyConsistent();
    }

    [Fact]
    public void Move_into_solid_material_is_blocked()
    {
        var s = Scenario.Create();
        s.World.Voxels[2, 1, 1] = s.Stone;
        var a = s.Spawn(1, 1, 1);

        s.Move(a, Direction.PosX);
        s.Step();

        Assert.Equal(ActionResult.Blocked, s.ResultOf(a));
        Assert.Equal(new Int3(1, 1, 1), s.PositionOf(a));
    }

    [Fact]
    public void Move_out_of_the_world_fails()
    {
        var s = Scenario.Create();
        var a = s.Spawn(0, 0, 0);

        s.Move(a, Direction.NegX);
        s.Step();

        Assert.Equal(ActionResult.OutOfBounds, s.ResultOf(a));
    }

    [Fact]
    public void Two_movers_into_one_voxel_exactly_one_wins()
    {
        var s = Scenario.Create();
        var a = s.Spawn(1, 2, 0);
        var b = s.Spawn(3, 2, 0);

        s.Move(a, Direction.PosX);
        s.Move(b, Direction.NegX);
        s.Step();

        var results = new[] { s.ResultOf(a), s.ResultOf(b) };
        Assert.Contains(ActionResult.Success, results);
        Assert.Contains(ActionResult.LostConflict, results);
        s.AssertOccupancyConsistent();
    }

    [Fact]
    public void Conflict_winner_depends_only_on_the_seed()
    {
        static bool FirstWins(ulong seed)
        {
            var s = Scenario.Create(seed: seed);
            var a = s.Spawn(1, 2, 0);
            var b = s.Spawn(3, 2, 0);
            s.Move(a, Direction.PosX);
            s.Move(b, Direction.NegX);
            s.Step();
            return s.ResultOf(a) == ActionResult.Success;
        }

        var outcomes = Enumerable.Range(1, 32).Select(seed => FirstWins((ulong)seed)).ToArray();
        Assert.Equal(outcomes, Enumerable.Range(1, 32).Select(seed => FirstWins((ulong)seed)));
        Assert.Contains(true, outcomes);
        Assert.Contains(false, outcomes);
    }

    [Fact]
    public void Chain_of_movers_into_vacated_voxels_all_succeed()
    {
        var s = Scenario.Create();
        var a = s.Spawn(1, 0, 0);
        var b = s.Spawn(2, 0, 0);
        var c = s.Spawn(3, 0, 0);

        s.Move(a, Direction.PosX);
        s.Move(b, Direction.PosX);
        s.Move(c, Direction.PosX);
        s.Step();

        Assert.All(new[] { a, b, c }, id => Assert.Equal(ActionResult.Success, s.ResultOf(id)));
        Assert.Equal(new Int3(2, 0, 0), s.PositionOf(a));
        Assert.Equal(new Int3(3, 0, 0), s.PositionOf(b));
        Assert.Equal(new Int3(4, 0, 0), s.PositionOf(c));
        s.AssertOccupancyConsistent();
    }

    [Fact]
    public void Chain_fails_entirely_when_its_head_is_blocked()
    {
        var s = Scenario.Create();
        s.World.Voxels[3, 0, 0] = s.Stone;
        var a = s.Spawn(1, 0, 0);
        var b = s.Spawn(2, 0, 0);

        s.Move(a, Direction.PosX);
        s.Move(b, Direction.PosX);
        s.Step();

        Assert.Equal(ActionResult.Blocked, s.ResultOf(b));
        Assert.Equal(ActionResult.Occupied, s.ResultOf(a));
        Assert.Equal(new Int3(1, 0, 0), s.PositionOf(a));
    }

    [Fact]
    public void Moving_into_an_entity_that_stays_fails()
    {
        var s = Scenario.Create();
        var a = s.Spawn(1, 0, 0);
        s.Spawn(2, 0, 0);

        s.Move(a, Direction.PosX);
        s.Step();

        Assert.Equal(ActionResult.Occupied, s.ResultOf(a));
    }

    [Fact]
    public void Swaps_are_rejected_by_default()
    {
        var s = Scenario.Create();
        var a = s.Spawn(1, 0, 0);
        var b = s.Spawn(2, 0, 0);

        s.Move(a, Direction.PosX);
        s.Move(b, Direction.NegX);
        s.Step();

        Assert.Equal(ActionResult.Occupied, s.ResultOf(a));
        Assert.Equal(ActionResult.Occupied, s.ResultOf(b));
        Assert.Equal(new Int3(1, 0, 0), s.PositionOf(a));
    }

    [Fact]
    public void Swaps_succeed_when_allowed()
    {
        var s = Scenario.Create(configure: spec => spec.AllowSwaps = true);
        var a = s.Spawn(1, 0, 0);
        var b = s.Spawn(2, 0, 0);

        s.Move(a, Direction.PosX);
        s.Move(b, Direction.NegX);
        s.Step();

        Assert.Equal(new Int3(2, 0, 0), s.PositionOf(a));
        Assert.Equal(new Int3(1, 0, 0), s.PositionOf(b));
        s.AssertOccupancyConsistent();
    }

    [Fact]
    public void Four_entities_in_a_square_rotate_together()
    {
        var s = Scenario.Create();
        var a = s.Spawn(0, 0, 0);
        var b = s.Spawn(1, 0, 0);
        var c = s.Spawn(1, 1, 0);
        var d = s.Spawn(0, 1, 0);

        s.Move(a, Direction.PosX);
        s.Move(b, Direction.PosY);
        s.Move(c, Direction.NegX);
        s.Move(d, Direction.NegY);
        s.Step();

        Assert.Equal(new Int3(1, 0, 0), s.PositionOf(a));
        Assert.Equal(new Int3(1, 1, 0), s.PositionOf(b));
        Assert.Equal(new Int3(0, 1, 0), s.PositionOf(c));
        Assert.Equal(new Int3(0, 0, 0), s.PositionOf(d));
        s.AssertOccupancyConsistent();
    }

    [Fact]
    public void Clinging_bodies_need_something_to_hold_on_to()
    {
        var s = Scenario.Create(locomotion: Locomotion.Clinging);
        s.World.Voxels.Fill(new Int3(0, 0, 0), new Int3(8, 8, 1), s.Stone);
        var a = s.Spawn(2, 2, 1);

        s.Move(a, Direction.Up);
        s.Step();
        Assert.Equal(ActionResult.NoSupport, s.ResultOf(a));

        s.Move(a, Direction.PosX);
        s.Step();
        Assert.Equal(ActionResult.Success, s.ResultOf(a));
    }

    [Fact]
    public void Touching_solid_only_along_an_edge_is_not_support()
    {
        var s = Scenario.Create(locomotion: Locomotion.Clinging, configure: spec => spec.AddSystem(new Gravity()));
        s.World.Voxels[3, 3, 1] = s.Stone;
        var a = s.Spawn(2, 3, 2);

        s.Step();
        Assert.Equal(new Int3(2, 3, 1), s.PositionOf(a));
        s.Step();
        Assert.Equal(new Int3(2, 3, 1), s.PositionOf(a));
    }

    [Fact]
    public void Clinging_bodies_step_up_onto_a_block_one_voxel_higher()
    {
        var s = Scenario.Create(locomotion: Locomotion.Clinging);
        s.World.Voxels.Fill(new Int3(0, 0, 0), new Int3(8, 8, 1), s.Stone);
        s.World.Voxels[3, 2, 1] = s.Stone;
        var a = s.Spawn(2, 2, 1);

        s.Move(a, Direction.Up);
        s.Step();

        Assert.Equal(ActionResult.Success, s.ResultOf(a));
        Assert.Equal(new Int3(3, 2, 2), s.PositionOf(a));
        Assert.Equal(Direction.PosX, s.World.Entity(a).Facing);
        s.AssertOccupancyConsistent();
    }

    [Fact]
    public void Clinging_bodies_step_down_off_a_ledge()
    {
        var s = Scenario.Create(locomotion: Locomotion.Clinging);
        s.World.Voxels.Fill(new Int3(0, 0, 0), new Int3(8, 8, 1), s.Stone);
        s.World.Voxels[2, 2, 1] = s.Stone;
        var a = s.Spawn(2, 2, 2);

        s.Move(a, Direction.PosX);
        s.Step();

        Assert.Equal(ActionResult.Success, s.ResultOf(a));
        Assert.Equal(new Int3(3, 2, 1), s.PositionOf(a));
        Assert.Equal(Direction.PosX, s.World.Entity(a).Facing);
    }

    [Fact]
    public void Clinging_bodies_crawl_over_the_top_of_a_wall()
    {
        var s = Scenario.Create(size: new Int3(8, 8, 6), locomotion: Locomotion.Clinging);
        s.World.Voxels.Fill(new Int3(4, 2, 0), new Int3(5, 3, 3), s.Stone);
        var a = s.Spawn(3, 2, 1);

        s.Move(a, Direction.Up);
        s.Step();
        Assert.Equal(new Int3(3, 2, 2), s.PositionOf(a));

        s.Move(a, Direction.Up);
        s.Step();
        Assert.Equal(new Int3(4, 2, 3), s.PositionOf(a));
        Assert.Equal(Direction.PosX, s.World.Entity(a).Facing);
    }

    [Fact]
    public void Clinging_bodies_cannot_let_go_of_a_ceiling()
    {
        var s = Scenario.Create(locomotion: Locomotion.Clinging);
        s.World.Voxels.Fill(new Int3(0, 0, 3), new Int3(8, 8, 4), s.Stone);
        var a = s.Spawn(2, 2, 2);

        s.Move(a, Direction.Down);
        s.Step();
        Assert.Equal(ActionResult.NoSupport, s.ResultOf(a));

        s.Move(a, Direction.PosX);
        s.Step();
        Assert.Equal(new Int3(3, 2, 2), s.PositionOf(a));
    }

    [Fact]
    public void Wrapping_needs_the_corner_to_be_open()
    {
        var s = Scenario.Create(locomotion: Locomotion.Clinging);
        s.World.Voxels.Fill(new Int3(0, 0, 0), new Int3(8, 8, 1), s.Stone);
        s.World.Voxels[3, 2, 1] = s.Stone;
        s.World.Voxels[2, 2, 2] = s.Stone;
        var a = s.Spawn(2, 2, 1);

        s.Move(a, Direction.Up);
        s.Step();

        Assert.Equal(ActionResult.Blocked, s.ResultOf(a));
    }

    [Fact]
    public void Gravity_drops_unsupported_clinging_bodies_until_they_land()
    {
        var s = Scenario.Create(locomotion: Locomotion.Clinging, configure: spec => spec.AddSystem(new Gravity()));
        s.World.Voxels.Fill(new Int3(0, 0, 0), new Int3(8, 8, 1), s.Stone);
        var a = s.Spawn(2, 2, 3);

        s.Step();
        Assert.Equal(2, s.PositionOf(a).Z);
        s.Step();
        Assert.Equal(1, s.PositionOf(a).Z);
        s.Step();
        Assert.Equal(1, s.PositionOf(a).Z);
        s.AssertOccupancyConsistent();
    }

    [Fact]
    public void Unknown_actuator_or_argument_is_invalid()
    {
        var s = Scenario.Create();
        var a = s.Spawn(1, 1, 1);
        var b = s.Spawn(3, 3, 1);

        s.Order(a, new ActionRequest(200, 0));
        s.Order(b, new ActionRequest(s.MoveAction.Code, 6));
        s.Step();

        Assert.Equal(ActionResult.InvalidAction, s.ResultOf(a));
        Assert.Equal(ActionResult.InvalidAction, s.ResultOf(b));
    }
}
