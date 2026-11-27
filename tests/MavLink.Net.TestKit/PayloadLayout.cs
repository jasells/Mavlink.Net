using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MavLink.Net.TestKit;

/// <summary>One field of a generated payload struct: where it sits and what it holds.</summary>
/// <param name="Name"> The MAVLink (XML) field name. </param>
/// <param name="Offset"> Byte offset in the payload. </param>
/// <param name="ElementType"> The wire element type (an enum field's underlying type). </param>
/// <param name="Length"> Element count: 1 for a scalar, N for an array. </param>
/// <param name="IsArray"> Whether the field is an array (a fixed buffer). </param>
public sealed record PayloadField(string Name, int Offset, Type ElementType, int Length, bool IsArray)
{
    /// <summary>Gets the size of one element in bytes.</summary>
    public int ElementSize => Marshal.SizeOf(ElementType);

    /// <summary>Gets the field's total size in bytes.</summary>
    public int Size => ElementSize * Length;
}

/// <summary>
/// The byte layout of a generated payload struct, found by reflection.
/// </summary>
/// <remarks>
/// Works at the byte level because the generated array properties return <see cref="Span{T}"/>, which
/// reflection cannot read or write (a ref struct can't be boxed). Scalar fields are the public fields;
/// arrays are the private <c>_name</c> fixed buffers, whose element type and length come from
/// <see cref="FixedBufferAttribute"/>. Offsets come from <see cref="Marshal.OffsetOf(Type, string)"/>.
/// </remarks>
public sealed class PayloadLayout
{
    private static readonly ConcurrentDictionary<Type, PayloadLayout> Cache = new();

    private readonly Dictionary<string, PayloadField> _byName;

    private PayloadLayout(Type type, IReadOnlyList<PayloadField> fields)
    {
        PayloadType = type;
        Fields = fields;
        _byName = fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
    }

    /// <summary>Gets the payload struct.</summary>
    public Type PayloadType { get; }

    /// <summary>Gets the fields in wire (offset) order.</summary>
    public IReadOnlyList<PayloadField> Fields { get; }

    /// <summary>Gets the layout of a generated payload struct.</summary>
    /// <param name="payloadType"> The struct. </param>
    /// <returns> Its layout. </returns>
    public static PayloadLayout Of(Type payloadType) => Cache.GetOrAdd(payloadType, Build);

    /// <summary>Finds a field by its MAVLink name.</summary>
    /// <param name="name"> The XML field name. </param>
    /// <returns> The field, or null. </returns>
    public PayloadField? Find(string name) => _byName.GetValueOrDefault(name);

    private static PayloadLayout Build(Type type)
    {
        var fields = new List<PayloadField>();

        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            int offset = (int)Marshal.OffsetOf(type, field.Name);

            if (field.GetCustomAttribute<FixedBufferAttribute>() is { } buffer)
            {
                fields.Add(new PayloadField(field.Name.TrimStart('_'), offset, buffer.ElementType, buffer.Length, IsArray: true));
            }
            else
            {
                var element = field.FieldType.IsEnum ? Enum.GetUnderlyingType(field.FieldType) : field.FieldType;
                fields.Add(new PayloadField(field.Name, offset, element, 1, IsArray: false));
            }
        }

        return new PayloadLayout(type, [.. fields.OrderBy(f => f.Offset)]);
    }

    /// <summary>Reads one element as a <see cref="decimal"/> (integers) or <see cref="double"/> (floats).</summary>
    internal static object ReadElement(ReadOnlySpan<byte> bytes, Type type) => type switch
    {
        _ when type == typeof(byte) => (decimal)bytes[0],
        _ when type == typeof(sbyte) => (decimal)(sbyte)bytes[0],
        _ when type == typeof(short) => (decimal)BinaryPrimitives.ReadInt16LittleEndian(bytes),
        _ when type == typeof(ushort) => (decimal)BinaryPrimitives.ReadUInt16LittleEndian(bytes),
        _ when type == typeof(int) => (decimal)BinaryPrimitives.ReadInt32LittleEndian(bytes),
        _ when type == typeof(uint) => (decimal)BinaryPrimitives.ReadUInt32LittleEndian(bytes),
        _ when type == typeof(long) => (decimal)BinaryPrimitives.ReadInt64LittleEndian(bytes),
        _ when type == typeof(ulong) => (decimal)BinaryPrimitives.ReadUInt64LittleEndian(bytes),
        _ when type == typeof(float) => (double)BinaryPrimitives.ReadSingleLittleEndian(bytes),
        _ when type == typeof(double) => BinaryPrimitives.ReadDoubleLittleEndian(bytes),
        _ => throw new NotSupportedException($"Element type {type}."),
    };

    /// <summary>Writes one element from a <see cref="decimal"/> (integers) or <see cref="double"/> (floats).</summary>
    internal static void WriteElement(Span<byte> bytes, Type type, decimal integer, double real)
    {
        if (type == typeof(byte)) bytes[0] = (byte)integer;
        else if (type == typeof(sbyte)) bytes[0] = unchecked((byte)(sbyte)integer);
        else if (type == typeof(short)) BinaryPrimitives.WriteInt16LittleEndian(bytes, (short)integer);
        else if (type == typeof(ushort)) BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)integer);
        else if (type == typeof(int)) BinaryPrimitives.WriteInt32LittleEndian(bytes, (int)integer);
        else if (type == typeof(uint)) BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)integer);
        else if (type == typeof(long)) BinaryPrimitives.WriteInt64LittleEndian(bytes, (long)integer);
        else if (type == typeof(ulong)) BinaryPrimitives.WriteUInt64LittleEndian(bytes, (ulong)integer);
        else if (type == typeof(float)) BinaryPrimitives.WriteSingleLittleEndian(bytes, (float)real);
        else if (type == typeof(double)) BinaryPrimitives.WriteDoubleLittleEndian(bytes, real);
        else throw new NotSupportedException($"Element type {type}.");
    }

    /// <summary>Builds a payload struct from its bytes and frames it with <see cref="MavlinkFrameWriter"/>.</summary>
    internal static byte[] Encode(Type payloadType, byte[] payload, byte sys, byte comp, byte seq)
        => (byte[])EncodeMethod.MakeGenericMethod(payloadType).Invoke(null, [payload, sys, comp, seq])!;

    private static readonly MethodInfo EncodeMethod =
        typeof(PayloadLayout).GetMethod(nameof(EncodeTyped), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static byte[] EncodeTyped<T>(byte[] payload, byte sys, byte comp, byte seq)
        where T : struct
    {
        var value = MemoryMarshal.Read<T>(payload);
        var frame = new byte[MavlinkFrameWriter.MaxFrameLength];

        if (!MavlinkFrameWriter.TryWrite(in value, frame, sys, comp, seq, out int written))
        {
            throw new InvalidOperationException($"{typeof(T).Name} could not be written: not a registered or self-describing message.");
        }

        return frame[..written];
    }
}
