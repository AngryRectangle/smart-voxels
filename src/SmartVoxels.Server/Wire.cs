using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SmartVoxels.Server;

/// <summary>
/// Message framing, the same in both directions:
/// <code>u32 header length, u32 body length, header (UTF-8 JSON object), body (raw little-endian arrays)</code>
/// The header says what the message is; the body carries bulk data (observations, actions) whose layout the
/// header and the environment spec determine.
/// </summary>
internal static class Wire
{
    /// <summary>Reads one message, or returns false if the stream ended cleanly before it.</summary>
    public static bool TryRead(Stream stream, out JsonObject header, out byte[] body)
    {
        Span<byte> prefix = stackalloc byte[8];
        int read = stream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
        if (read == 0)
        {
            header = [];
            body = [];
            return false;
        }

        if (read < prefix.Length)
        {
            throw new EndOfStreamException("The connection closed in the middle of a message.");
        }

        int headerLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(prefix));
        int bodyLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(prefix[4..]));
        var headerBytes = new byte[headerLength];
        stream.ReadExactly(headerBytes);
        body = new byte[bodyLength];
        stream.ReadExactly(body);
        header = JsonNode.Parse(headerBytes) as JsonObject ?? throw new InvalidDataException("A message header must be a JSON object.");
        return true;
    }

    public static void Write(Stream stream, JsonObject header, ReadOnlySpan<byte> body)
    {
        var headerBytes = JsonSerializer.SerializeToUtf8Bytes(header);
        Span<byte> prefix = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(prefix, (uint)headerBytes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix[4..], (uint)body.Length);
        stream.Write(prefix);
        stream.Write(headerBytes);
        stream.Write(body);
        stream.Flush();
    }
}

/// <summary>Builds a message body from typed arrays. Reused between messages.</summary>
internal sealed class PayloadWriter
{
    private byte[] _buffer = new byte[1 << 16];

    public int Length { get; private set; }

    public ReadOnlySpan<byte> Written => _buffer.AsSpan(0, Length);

    public void Clear() => Length = 0;

    public void Write<T>(ReadOnlySpan<T> values)
        where T : unmanaged => WriteBytes(MemoryMarshal.AsBytes(values));

    public void Write<T>(T value)
        where T : unmanaged => WriteBytes(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value)));

    /// <summary>Pads with zeros to a multiple of <paramref name="alignment"/> bytes.</summary>
    public void Align(int alignment)
    {
        int padding = (alignment - Length % alignment) % alignment;
        Reserve(padding).Clear();
    }

    private void WriteBytes(ReadOnlySpan<byte> bytes) => bytes.CopyTo(Reserve(bytes.Length));

    private Span<byte> Reserve(int count)
    {
        if (Length + count > _buffer.Length)
        {
            Array.Resize(ref _buffer, Math.Max(Length + count, _buffer.Length * 2));
        }

        var span = _buffer.AsSpan(Length, count);
        Length += count;
        return span;
    }
}

/// <summary>Reads typed arrays from a message body in order.</summary>
internal ref struct PayloadReader(ReadOnlySpan<byte> body)
{
    private readonly ReadOnlySpan<byte> _body = body;
    private int _position;

    public readonly int Position => _position;

    public readonly bool AtEnd => _position == _body.Length;

    public T Read<T>()
        where T : unmanaged => MemoryMarshal.Read<T>(Take(Unsafe.SizeOf<T>()));

    public ReadOnlySpan<T> Read<T>(int count)
        where T : unmanaged => MemoryMarshal.Cast<byte, T>(Take(checked(count * Unsafe.SizeOf<T>())));

    public void Align(int alignment) => Take((alignment - _position % alignment) % alignment);

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count > _body.Length - _position)
        {
            throw new InvalidDataException("The message body is shorter than its header says.");
        }

        var span = _body.Slice(_position, count);
        _position += count;
        return span;
    }
}
