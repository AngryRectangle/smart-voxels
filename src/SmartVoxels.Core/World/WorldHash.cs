using System.Runtime.InteropServices;

namespace SmartVoxels;

internal static class WorldHash
{
    private const ulong FnvOffset = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    public static ulong Compute(World world)
    {
        ulong h = FnvOffset;
        h = Add(h, world.Tick);
        h = Add(h, world.Entities.NextId);
        h = Add(h, MemoryMarshal.AsBytes(world.Voxels.Raw));
        h = Add(h, MemoryMarshal.AsBytes(world.Globals.Values));

        // Rows depend on despawn history, so hash entities in id order.
        var entities = new List<(EntityId Id, EntityTable Table, int Row)>(world.Entities.Count);
        foreach (var table in world.Entities.Tables)
        {
            for (int row = 0; row < table.Count; row++)
            {
                entities.Add((table.Ids[row], table, row));
            }
        }

        entities.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        foreach (var (id, table, row) in entities)
        {
            h = Add(h, id.Value);
            h = Add(h, table.Type.Id.Value);
            h = Add(h, table.Positions[row]);
            h = Add(h, (byte)table.Facings[row]);
            h = Add(h, (byte)table.LastResults[row]);
            for (int c = 0; c < table.ColumnCount; c++)
            {
                h = Add(h, table.RawColumn(c).RowBytes(row));
            }
        }

        return h;
    }

    private static ulong Add<T>(ulong h, T value)
        where T : unmanaged => Add(h, MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value)));

    private static ulong Add(ulong h, ReadOnlySpan<byte> data)
    {
        foreach (byte b in data)
        {
            h = (h ^ b) * FnvPrime;
        }

        return h;
    }
}
