using System.IO.Compression;
using System.Text.Json;
using SmartVoxels.Recording;

namespace SmartVoxels.Tests;

public class RecorderTests
{
    [Fact]
    public void Recording_follows_the_documented_format()
    {
        var s = Scenario.Create();
        var a = s.Spawn(1, 1, 1);
        s.World.Voxels[2, 1, 1] = s.Soil;
        string path = Path.Combine(Path.GetTempPath(), $"svrec-test-{Guid.NewGuid():N}.svrec");
        try
        {
            using (var recorder = new Recorder(s.World, path))
            {
                recorder.ShowHeldMaterial(s.Carry);
                recorder.Capture();
                s.Order(a, s.PickUpAction.With(Direction.PosX));
                s.Step();
                recorder.Capture();
                s.Move(a, Direction.PosY);
                s.Step();
                recorder.Capture();
                Assert.Equal(3, recorder.FrameCount);
            }

            using var input = new BinaryReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress));
            Assert.Equal("SVREC"u8.ToArray(), input.ReadBytes(5));
            Assert.Equal(0, input.ReadByte());
            Assert.Equal(Recorder.FormatVersion, input.ReadUInt16());
            var header = JsonDocument.Parse(input.ReadBytes(input.ReadInt32())).RootElement;
            Assert.Equal(new[] { 8, 8, 4 }, header.GetProperty("size").EnumerateArray().Select(e => e.GetInt32()));
            int globals = header.GetProperty("globals").GetArrayLength();
            int resultKinds = header.GetProperty("results").GetArrayLength();

            var voxels = input.ReadBytes(8 * 8 * 4 * sizeof(ushort));
            Assert.Equal(s.Soil.Value, BitConverter.ToUInt16(voxels, sizeof(ushort) * (2 + 8 * (1 + 8 * 1))));

            var frames = new List<(long Tick, int Changes, ushort Y, byte Result, ushort Held)>();
            for (int f = 0; f < 3; f++)
            {
                long tick = input.ReadInt64();
                int changes = input.ReadInt32();
                input.ReadBytes(changes * (sizeof(uint) + sizeof(ushort)));
                Assert.Equal(1, input.ReadInt32());
                input.ReadUInt32(); // id
                input.ReadUInt16(); // type
                input.ReadUInt16(); // x
                ushort y = input.ReadUInt16();
                input.ReadUInt16(); // z
                input.ReadByte(); // facing
                byte result = input.ReadByte();
                ushort held = input.ReadUInt16();
                input.ReadBytes(globals * sizeof(double) + resultKinds * sizeof(uint));
                frames.Add((tick, changes, y, result, held));
            }

            Assert.Equal(-1, input.BaseStream.ReadByte());
            Assert.Equal((0L, 0, (ushort)1, (byte)ActionResult.None, (ushort)0), frames[0]);
            Assert.Equal((1L, 1, (ushort)1, (byte)ActionResult.Success, s.Soil.Value), frames[1]);
            Assert.Equal((2L, 0, (ushort)2, (byte)ActionResult.Success, s.Soil.Value), frames[2]);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
