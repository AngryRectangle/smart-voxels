using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SmartVoxels;

/// <summary>Untyped reference to a per-entity data column.</summary>
public interface IColumnRef
{
    EntityTypeId Type { get; }

    int Index { get; }
}

/// <summary>Typed handle to a per-entity data column, returned by <see cref="EntityType.AddColumn{T}"/>.</summary>
public readonly record struct ColumnRef<T>(EntityTypeId Type, int Index) : IColumnRef
    where T : unmanaged;

internal sealed record ColumnSpec(string Name, Type ElementType, Func<IColumn> Create);

internal interface IColumn
{
    string Name { get; }

    Type ElementType { get; }

    void Resize(int capacity);

    void Move(int from, int to);

    void Reset(int row);

    float ReadAsFloat(int row);

    ReadOnlySpan<byte> RowBytes(int row);
}

internal sealed class Column<T>(string name, T initial) : IColumn
    where T : unmanaged
{
    public T[] Data = [];

    public string Name { get; } = name;

    public Type ElementType => typeof(T);

    public void Resize(int capacity) => Array.Resize(ref Data, capacity);

    public void Move(int from, int to) => Data[to] = Data[from];

    public void Reset(int row) => Data[row] = initial;

    public ReadOnlySpan<byte> RowBytes(int row) => MemoryMarshal.AsBytes(Data.AsSpan(row, 1));

    public float ReadAsFloat(int row)
    {
        T value = Data[row];
        if (typeof(T) == typeof(float)) return Unsafe.As<T, float>(ref value);
        if (typeof(T) == typeof(double)) return (float)Unsafe.As<T, double>(ref value);
        if (typeof(T) == typeof(int)) return Unsafe.As<T, int>(ref value);
        if (typeof(T) == typeof(uint)) return Unsafe.As<T, uint>(ref value);
        if (typeof(T) == typeof(short)) return Unsafe.As<T, short>(ref value);
        if (typeof(T) == typeof(ushort)) return Unsafe.As<T, ushort>(ref value);
        if (typeof(T) == typeof(byte)) return Unsafe.As<T, byte>(ref value);
        if (typeof(T) == typeof(sbyte)) return Unsafe.As<T, sbyte>(ref value);
        if (typeof(T) == typeof(bool)) return Unsafe.As<T, bool>(ref value) ? 1f : 0f;
        throw new NotSupportedException($"Column '{Name}' of type {typeof(T).Name} cannot be read as a number.");
    }
}
