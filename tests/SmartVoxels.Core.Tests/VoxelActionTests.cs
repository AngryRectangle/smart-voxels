namespace SmartVoxels.Tests;

public class VoxelActionTests
{
    [Fact]
    public void Dig_turns_the_voxel_into_air()
    {
        var s = Scenario.Create();
        s.World.Voxels[2, 1, 1] = s.Soil;
        var a = s.Spawn(1, 1, 1);

        s.Order(a, s.DigAction.With(Direction.PosX));
        s.Step();

        Assert.Equal(ActionResult.Success, s.ResultOf(a));
        Assert.Equal(MaterialId.Air, s.World.Voxels[2, 1, 1]);
    }

    [Fact]
    public void Dig_only_works_on_its_materials()
    {
        var s = Scenario.Create();
        s.World.Voxels[2, 1, 1] = s.Stone;
        var a = s.Spawn(1, 1, 1);

        s.Order(a, s.DigAction.With(Direction.PosX));
        s.Step();

        Assert.Equal(ActionResult.WrongMaterial, s.ResultOf(a));
        Assert.Equal(s.Stone, s.World.Voxels[2, 1, 1]);
    }

    [Fact]
    public void Picked_up_material_can_be_placed_elsewhere()
    {
        var s = Scenario.Create();
        s.World.Voxels[2, 1, 1] = s.Soil;
        var a = s.Spawn(1, 1, 1);

        s.Order(a, s.PickUpAction.With(Direction.PosX));
        s.Step();
        Assert.Equal(s.Soil.Value, s.World.Entity(a).Get(s.Carry));
        Assert.Equal(MaterialId.Air, s.World.Voxels[2, 1, 1]);

        s.Order(a, s.PlaceAction.With(Direction.Up));
        s.Step();
        Assert.Equal(ActionResult.Success, s.ResultOf(a));
        Assert.Equal(0, s.World.Entity(a).Get(s.Carry));
        Assert.Equal(s.Soil, s.World.Voxels[1, 1, 2]);
    }

    [Fact]
    public void Carry_slot_holds_one_item()
    {
        var s = Scenario.Create();
        s.World.Voxels[2, 1, 1] = s.Soil;
        s.World.Voxels[0, 1, 1] = s.Soil;
        var a = s.Spawn(1, 1, 1);

        s.Order(a, s.PickUpAction.With(Direction.PosX));
        s.Step();
        s.Order(a, s.PickUpAction.With(Direction.NegX));
        s.Step();

        Assert.Equal(ActionResult.HandsFull, s.ResultOf(a));
        Assert.Equal(s.Soil, s.World.Voxels[0, 1, 1]);
    }

    [Fact]
    public void Placing_with_empty_hands_fails()
    {
        var s = Scenario.Create();
        var a = s.Spawn(1, 1, 1);

        s.Order(a, s.PlaceAction.With(Direction.Up));
        s.Step();

        Assert.Equal(ActionResult.HandsEmpty, s.ResultOf(a));
    }

    [Fact]
    public void Two_diggers_on_one_voxel_exactly_one_succeeds()
    {
        var s = Scenario.Create();
        s.World.Voxels[2, 1, 1] = s.Soil;
        var a = s.Spawn(1, 1, 1);
        var b = s.Spawn(3, 1, 1);

        s.Order(a, s.DigAction.With(Direction.PosX));
        s.Order(b, s.DigAction.With(Direction.NegX));
        s.Step();

        var results = new[] { s.ResultOf(a), s.ResultOf(b) };
        Assert.Contains(ActionResult.Success, results);
        Assert.Contains(ActionResult.LostConflict, results);
    }

    [Fact]
    public void Placing_into_a_voxel_someone_moves_into_is_a_conflict()
    {
        var s = Scenario.Create();
        var builder = s.Spawn(1, 1, 1);
        var walker = s.Spawn(3, 1, 1);
        s.World.Entity(builder).Get(s.Carry) = s.Soil.Value;

        s.Order(builder, s.PlaceAction.With(Direction.PosX));
        s.Move(walker, Direction.NegX);
        s.Step();

        var results = new[] { s.ResultOf(builder), s.ResultOf(walker) };
        Assert.Contains(ActionResult.Success, results);
        Assert.Contains(ActionResult.LostConflict, results);
        bool placed = s.World.Voxels[2, 1, 1] == s.Soil;
        bool moved = s.PositionOf(walker) == new Int3(2, 1, 1);
        Assert.True(placed ^ moved);
        s.AssertOccupancyConsistent();
    }

    [Fact]
    public void Turning_changes_facing_without_moving()
    {
        var s = Scenario.Create();
        var a = s.Spawn(1, 1, 1);

        s.Order(a, s.TurnAction.With(Direction.Down));
        s.Step();

        Assert.Equal(Direction.Down, s.World.Entity(a).Facing);
        Assert.Equal(new Int3(1, 1, 1), s.PositionOf(a));
    }
}
