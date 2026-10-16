using SmartVoxels.Policies;
using SmartVoxels.Sensors;

namespace SmartVoxels.Tests;

public class SensorTests
{
    [Fact]
    public void Local_voxels_report_material_solidity_and_occupancy()
    {
        var spec = new WorldSpec(new Int3(5, 5, 5));
        var stone = spec.AddMaterial("stone");
        var probe = spec.AddEntityType("probe");
        var eyes = new LocalVoxels(radius: 1);
        var handle = probe.AddSensor(eyes);
        float[] observation = [];
        probe.Policy = new DelegatePolicy((batch, row) =>
        {
            if (batch.Ids[row] == new EntityId(1))
            {
                observation = batch.Observation(row, handle).ToArray();
            }

            return ActionRequest.None;
        });
        var world = World.Create(spec);
        world.Voxels[1, 0, 0] = stone;
        world.Spawn(probe, new Int3(0, 0, 0));
        world.Spawn(probe, new Int3(0, 1, 0));

        world.Step();

        var view = eyes.Read(observation);
        Assert.Equal(new[] { 3, 3, 3, 3 }, eyes.Shape);
        Assert.Equal(stone.Value, view.MaterialAt(new Int3(1, 0, 0)));
        Assert.True(view.IsSolid(new Int3(1, 0, 0)));
        Assert.False(view.IsSolid(new Int3(0, 0, 1)));
        Assert.Equal(-1, view.MaterialAt(new Int3(-1, 0, 0)));
        Assert.True(view.IsSolid(new Int3(-1, 0, 0)));
        Assert.True(view.IsOccupied(new Int3(0, 1, 0)));
        Assert.True(view.IsOccupied(Int3.Zero));
        Assert.False(view.IsOccupied(new Int3(1, 1, 0)));
    }

    [Fact]
    public void Observation_is_the_concatenation_of_all_sensors()
    {
        var spec = new WorldSpec(new Int3(5, 5, 5));
        var probe = spec.AddEntityType("probe");
        var energy = probe.AddColumn("energy", 42.5f);
        var self = probe.AddSensor(new SelfState(energy));
        var beacon = probe.AddSensor(new Beacon(new Int3(4, 4, 4)));
        var facing = probe.AddSensor(new Facing());
        float[] observation = [];
        probe.Policy = new DelegatePolicy((batch, row) =>
        {
            observation = batch.Observation(row).ToArray();
            return ActionRequest.None;
        });
        var world = World.Create(spec);
        world.Spawn(probe, new Int3(1, 2, 3), Direction.NegY);

        world.Step();

        Assert.Equal(10, probe.ObservationSize);
        Assert.Equal((0, 1), (self.Offset, self.Size));
        Assert.Equal((1, 3), (beacon.Offset, beacon.Size));
        Assert.Equal((4, 6), (facing.Offset, facing.Size));
        Assert.Equal(new[] { 42.5f, 3, 2, 1, 0, 0, 0, 1, 0, 0 }, observation);
        Assert.Equal(Direction.NegY, Facing.Read(observation.AsSpan(facing.Offset, facing.Size)));
    }

    [Fact]
    public void Sensors_reject_columns_of_other_entity_types()
    {
        var spec = new WorldSpec(new Int3(5, 5, 5));
        var a = spec.AddEntityType("a");
        var b = spec.AddEntityType("b");
        var energy = a.AddColumn<float>("energy");

        Assert.Throws<ArgumentException>(() => b.AddSensor(new SelfState(energy)));
    }
}
