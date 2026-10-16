using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace SmartVoxels.Recording;

/// <summary>
/// Writes a replay (.svrec) that viewers play back without touching the simulation. The file is one gzip stream:
/// <code>
/// "SVREC" 0x00, u16 version, u32 header length, header JSON
/// u16[X*Y*Z] materials at the first capture (index = x + X*(y + Y*z))
/// per capture: i64 tick
///              u32 n, n × (u32 voxel index, u16 material)          voxel changes since the previous capture
///              u32 m, m × (u32 id, u16 type, u16 x, u16 y, u16 z,   entities
///                          u8 facing, u8 last result, u16 held material)
///              f64 × globals, u32 × result kinds                    globals and action-result counts
/// </code>
/// All numbers are little-endian.
/// </summary>
public sealed class Recorder : IDisposable
{
    public const ushort FormatVersion = 1;

    private readonly World _world;
    private readonly BinaryWriter _writer;
    private readonly List<int> _changes = [];
    private readonly ColumnRef<ushort>?[] _heldColumns;
    private bool _started;
    private bool _disposed;

    public Recorder(World world, string path)
    {
        if (world.Size.X > ushort.MaxValue || world.Size.Y > ushort.MaxValue || world.Size.Z > ushort.MaxValue)
        {
            throw new NotSupportedException("Recordings support worlds up to 65535 voxels per axis.");
        }

        _world = world;
        _heldColumns = new ColumnRef<ushort>?[world.Spec.EntityTypes.Count];
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var gzip = new GZipStream(File.Create(path), CompressionLevel.Fastest);
        _writer = new BinaryWriter(gzip, Encoding.UTF8, leaveOpen: false);
        world.Voxels.EnableChangeTracking();
    }

    public int FrameCount { get; private set; }

    /// <summary>Viewers draw the material id stored in this column as an item the entity carries.</summary>
    public void ShowHeldMaterial(ColumnRef<ushort> column) => _heldColumns[column.Type.Value] = column;

    /// <summary>Appends the current world state as a frame. Call once before the first step and after each step.</summary>
    public void Capture()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _changes.Clear();
        _world.Voxels.DrainChanges(_changes);
        if (!_started)
        {
            WriteHeader();
            _changes.Clear();
            _started = true;
        }

        WriteFrame();
        FrameCount++;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _writer.Dispose();
    }

    private void WriteHeader()
    {
        var spec = _world.Spec;
        var header = new
        {
            format = "svrec",
            version = FormatVersion,
            size = new[] { _world.Size.X, _world.Size.Y, _world.Size.Z },
            up = "z",
            seed = _world.Seed,
            materials = _world.Materials.All.Select(m => new { id = m.Id.Value, name = m.Name, solid = m.IsSolid, color = Hex(m.Color) }),
            entityTypes = spec.EntityTypes.Select(t => new { id = t.Id.Value, name = t.Name, solid = t.Body.Solid, color = Hex(t.Color) }),
            globals = _world.Globals.Names,
            results = Enum.GetNames<ActionResult>(),
        };

        var json = JsonSerializer.SerializeToUtf8Bytes(header);
        _writer.Write("SVREC"u8);
        _writer.Write((byte)0);
        _writer.Write(FormatVersion);
        _writer.Write(json.Length);
        _writer.Write(json);
        _writer.Write(MemoryMarshal.AsBytes(_world.Voxels.Raw));
    }

    private void WriteFrame()
    {
        _writer.Write(_world.Tick);

        // The journal may repeat an index; write each changed voxel once, with its current material.
        _changes.Sort();
        int unique = 0;
        for (int i = 0; i < _changes.Count; i++)
        {
            if (i == 0 || _changes[i] != _changes[i - 1])
            {
                _changes[unique++] = _changes[i];
            }
        }

        _writer.Write(unique);
        for (int i = 0; i < unique; i++)
        {
            _writer.Write(_changes[i]);
            _writer.Write(_world.Voxels.Get(_changes[i]).Value);
        }

        _writer.Write(_world.Entities.Count);
        foreach (var table in _world.Entities.Tables)
        {
            var held = _heldColumns[table.Type.Id.Value] is { } column ? table.Column(column) : default;
            for (int row = 0; row < table.Count; row++)
            {
                var p = table.Positions[row];
                _writer.Write(table.Ids[row].Value);
                _writer.Write(table.Type.Id.Value);
                _writer.Write((ushort)p.X);
                _writer.Write((ushort)p.Y);
                _writer.Write((ushort)p.Z);
                _writer.Write((byte)table.Facings[row]);
                _writer.Write((byte)table.LastResults[row]);
                _writer.Write(held.IsEmpty ? (ushort)0 : held[row]);
            }
        }

        foreach (double value in _world.Globals.Values)
        {
            _writer.Write(value);
        }

        var stats = _world.LastStep;
        for (int kind = 0; kind < StepStats.ResultKinds; kind++)
        {
            _writer.Write(stats is null ? 0 : stats.Results[kind]);
        }
    }

    private static string Hex(uint rgb) => $"#{rgb & 0xFFFFFF:x6}";
}
