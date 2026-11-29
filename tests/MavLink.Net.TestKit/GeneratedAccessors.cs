using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace MavLink.Net.TestKit;

/// <summary>
/// Exercises every accessor property the split-layout generator emits on a dialect's payload structs,
/// and checks each reads and writes exactly its own field's bytes.
/// </summary>
/// <remarks>
/// <para>
/// Generated structs keep arrays in private fixed buffers and expose them through accessors: a
/// <see cref="Span{T}"/> over a numeric array, a <see cref="string"/> property over a <c>char[N]</c>
/// text field plus a raw-bytes span beside it, and a checked <c>_enum</c> view of a field narrower than
/// its enum. Each is generated code per message, so a sample-based test leaves most of them unrun.
/// </para>
/// <para>
/// Reflection cannot call a property that returns a <see cref="Span{T}"/> (a ref struct), so each
/// accessor is invoked through a small emitted method that calls it directly on a <c>byte[]</c> used
/// as the struct's storage. That also lets every check look at the raw bytes: an accessor must see a
/// value written into its own field's bytes, and a value written through it must land in exactly those
/// bytes and nowhere else -- which is what would break if a buffer were sized, typed or placed wrongly.
/// </para>
/// </remarks>
public static class GeneratedAccessors
{
    /// <summary>What a check covered, and everything that was wrong.</summary>
    /// <param name="Checked"> How many accessor properties were exercised. </param>
    /// <param name="Failures"> One line per problem, naming the struct and property. </param>
    public sealed record Report(int Checked, IReadOnlyList<string> Failures);

    /// <summary>Checks every accessor on every payload struct of <paramref name="dialect"/>.</summary>
    /// <param name="dialect"> The generated dialect. </param>
    /// <returns> What was checked, and what failed. </returns>
    public static Report Check(IMavlinkDialect dialect)
    {
        ArgumentNullException.ThrowIfNull(dialect);

        var failures = new List<string>();
        int checkedCount = 0;

        foreach (var message in dialect.Messages)
        {
            var type = message.PayloadType;
            int size = Marshal.SizeOf(type);

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                string where = $"{type.Name}.{property.Name}";

                try
                {
                    if (IsSpan(property.PropertyType, out var element))
                    {
                        CheckSpan(type, size, property, element, where, failures);
                    }
                    else if (property.PropertyType == typeof(string))
                    {
                        CheckText(type, size, property, where, failures);
                    }
                    else if (property.PropertyType.IsEnum && property.Name.EndsWith("_enum", StringComparison.Ordinal))
                    {
                        CheckEnumView(type, size, property, where, failures);
                    }
                    else
                    {
                        // A new kind of accessor needs a check here, not silent omission.
                        failures.Add($"{where}: unrecognised accessor of type {property.PropertyType.Name}");
                        continue;
                    }

                    checkedCount++;
                }
                catch (Exception e)
                {
                    failures.Add($"{where}: {e.GetType().Name}: {e.Message}");
                }
            }
        }

        return new Report(checkedCount, failures);
    }

    // ---- Span<T>: numeric arrays, and the raw bytes of text fields ---------------------------------

    private static void CheckSpan(Type type, int size, PropertyInfo property, Type element, string where, List<string> failures)
    {
        // name -> _name; a text field's raw span name_span (or name_bytes) -> _name.
        string storageName = "_" + property.Name;
        foreach (string suffix in (string[])["_span", "_bytes"])
        {
            if (property.Name.EndsWith(suffix, StringComparison.Ordinal)
                && type.GetProperty(property.Name[..^suffix.Length])?.PropertyType == typeof(string))
            {
                storageName = "_" + property.Name[..^suffix.Length];
            }
        }

        var (offset, length, stored) = Storage(type, storageName);
        if (stored != element)
        {
            failures.Add($"{where}: Span<{element.Name}> over a {stored.Name} buffer");
            return;
        }

        int regionLength = length * Marshal.SizeOf(element);
        var get = Getter(property);
        var fill = Filler(property, element);

        // Read: bytes written into the field are what the span shows, and the span is the field's length.
        byte[] storage = new byte[size];
        byte[] pattern = Pattern(regionLength);
        pattern.CopyTo(storage, offset);

        var array = (Array)get(storage)!;
        if (array.Length != length)
        {
            failures.Add($"{where}: span length {array.Length}, field holds {length}");
            return;
        }

        byte[] seen = new byte[regionLength];
        Buffer.BlockCopy(array, 0, seen, 0, regionLength);
        if (!seen.AsSpan().SequenceEqual(pattern))
        {
            failures.Add($"{where}: does not read its own field's bytes");
        }

        // Write: filling through the span changes the field's bytes and nothing else.
        storage = new byte[size];
        fill(storage, array.GetValue(0)!);

        byte[] expected = new byte[size];
        for (int i = 0; i < length; i++)
        {
            Array.Copy(pattern, 0, expected, offset + (i * (regionLength / length)), regionLength / length);
        }

        if (!storage.AsSpan().SequenceEqual(expected))
        {
            failures.Add($"{where}: writing through the span does not change exactly its own field");
        }
    }

    // ---- string over char[N]: MavlinkText encode/decode -------------------------------------------

    private static void CheckText(Type type, int size, PropertyInfo property, string where, List<string> failures)
    {
        var (offset, length, stored) = Storage(type, "_" + property.Name);
        if (stored != typeof(byte))
        {
            failures.Add($"{where}: text over a {stored.Name} buffer");
            return;
        }

        if (property.SetMethod is null)
        {
            failures.Add($"{where}: text field has no setter");
            return;
        }

        var get = Getter(property);
        var set = Setter(property);

        string full = Text(length);
        byte[] storage = new byte[size];

        // Shorter than the field: NUL-padded, read back as written.
        set(storage, "AB");
        Expect(storage, offset, length, "AB", where, "a short value", failures);
        if ((string?)get(storage) != "AB")
        {
            failures.Add($"{where}: wrote \"AB\", read \"{get(storage)}\"");
        }

        // Exactly the field's length: no terminator.
        set(storage, full);
        Expect(storage, offset, length, full, where, "a full-length value", failures);
        if ((string?)get(storage) != full)
        {
            failures.Add($"{where}: a full-length value did not round-trip");
        }

        // Longer: truncated to the field.
        set(storage, full + "XYZ");
        if ((string?)get(storage) != full)
        {
            failures.Add($"{where}: an over-long value was not truncated to {length} bytes");
        }

        // Null clears.
        set(storage, null);
        if (storage.Any(b => b != 0))
        {
            failures.Add($"{where}: setting null did not clear the field");
        }

        // Read: bytes placed in the field are what the property returns.
        byte[] raw = new byte[size];
        Encoding.ASCII.GetBytes("Hi").CopyTo(raw, offset);
        if ((string?)get(raw) != "Hi")
        {
            failures.Add($"{where}: does not read its own field's bytes");
        }
    }

    private static void Expect(byte[] storage, int offset, int length, string text, string where, string what, List<string> failures)
    {
        byte[] expected = new byte[storage.Length];
        Encoding.ASCII.GetBytes(text).CopyTo(expected, offset);

        if (!storage.AsSpan().SequenceEqual(expected))
        {
            failures.Add($"{where}: {what} did not land in exactly its own {length}-byte field, NUL-padded");
        }
    }

    // ---- checked enum view of a narrower wire field -----------------------------------------------

    private static void CheckEnumView(Type type, int size, PropertyInfo property, string where, List<string> failures)
    {
        string wireName = property.Name[..^"_enum".Length];
        var wire = type.GetField(wireName, BindingFlags.Public | BindingFlags.Instance);
        if (wire is null || !IsInteger(wire.FieldType))
        {
            failures.Add($"{where}: no integer wire field {wireName}");
            return;
        }

        if (property.SetMethod is null)
        {
            failures.Add($"{where}: enum view has no setter");
            return;
        }

        var enumType = property.PropertyType;
        var underlying = Enum.GetUnderlyingType(enumType);
        int offset = (int)Marshal.OffsetOf(type, wireName);
        var (wireMin, wireMax) = Range(wire.FieldType);
        var (enumMin, enumMax) = Range(underlying);

        var get = Getter(property);
        var set = Setter(property);

        // A defined, non-zero member that fits the wire field, so a write is visible; else 1.
        decimal value = Enum.GetValues(enumType).Cast<object>()
                            .Select(v => Convert.ToDecimal(v, System.Globalization.CultureInfo.InvariantCulture))
                            .Where(v => v != 0 && v >= wireMin && v <= wireMax)
                            .DefaultIfEmpty(1m)
                            .First();

        // Write: lands in the wire field's bytes.
        byte[] storage = new byte[size];
        set(storage, ToEnum(enumType, underlying, value));
        if (ReadInteger(storage, offset, wire.FieldType) != value)
        {
            failures.Add($"{where}: wrote {value}, wire field {wireName} holds {ReadInteger(storage, offset, wire.FieldType)}");
        }

        if (storage.Where((_, i) => i < offset || i >= offset + Marshal.SizeOf(wire.FieldType)).Any(b => b != 0))
        {
            failures.Add($"{where}: a write changed bytes outside {wireName}");
        }

        // Read: the wire field's value, typed.
        byte[] raw = new byte[size];
        WriteInteger(raw, offset, wire.FieldType, value);
        if (Convert.ToDecimal(get(raw), System.Globalization.CultureInfo.InvariantCulture) != value)
        {
            failures.Add($"{where}: does not read {wireName}");
        }

        // A value the wire field cannot hold is refused, not truncated.
        if (enumMax > wireMax)
        {
            try
            {
                set(new byte[size], ToEnum(enumType, underlying, wireMax + 1));
                failures.Add($"{where}: {wireMax + 1} does not fit {wire.FieldType.Name} but was accepted");
            }
            catch (OverflowException)
            {
                // Expected.
            }
        }

        if (enumMin < wireMin)
        {
            try
            {
                set(new byte[size], ToEnum(enumType, underlying, wireMin - 1));
                failures.Add($"{where}: {wireMin - 1} does not fit {wire.FieldType.Name} but was accepted");
            }
            catch (OverflowException)
            {
                // Expected.
            }
        }
    }

    // ---- storage ------------------------------------------------------------------------------------

    private static (int Offset, int Length, Type Element) Storage(Type type, string fieldName)
    {
        var field = type.GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance)
                    ?? throw new InvalidOperationException($"no storage field {fieldName}");
        var buffer = field.GetCustomAttribute<FixedBufferAttribute>()
                     ?? throw new InvalidOperationException($"{fieldName} is not a fixed buffer");

        return ((int)Marshal.OffsetOf(type, fieldName), buffer.Length, buffer.ElementType);
    }

    private static byte[] Pattern(int length)
    {
        // Non-zero and varying, so a read from the wrong place or of the wrong length shows.
        byte[] bytes = new byte[length];
        for (int i = 0; i < length; i++)
        {
            bytes[i] = (byte)(((i * 37) + 11) % 251 + 1);
        }

        return bytes;
    }

    private static string Text(int length)
        => new([.. Enumerable.Range(0, length).Select(i => (char)('A' + (i % 26)))]);

    // ---- emitted accessor calls ---------------------------------------------------------------------
    //
    // Each loads a managed pointer to element 0 of the byte[] and calls the accessor with it as `this`:
    // the array is the struct's storage. Generated structs are Pack=1, so alignment does not matter.

    private static Func<byte[], object?> Getter(PropertyInfo property)
    {
        var method = Emit($"get_{property.Name}", typeof(object), [typeof(byte[])], il =>
        {
            LoadStorage(il);
            il.Emit(OpCodes.Call, property.GetMethod!);

            var type = property.PropertyType;
            if (IsSpan(type, out _))
            {
                var span = il.DeclareLocal(type);
                il.Emit(OpCodes.Stloc, span);
                il.Emit(OpCodes.Ldloca, span);
                il.Emit(OpCodes.Call, type.GetMethod(nameof(Span<byte>.ToArray))!);
            }
            else if (type.IsValueType)
            {
                il.Emit(OpCodes.Box, type);
            }

            il.Emit(OpCodes.Ret);
        });

        return method.CreateDelegate<Func<byte[], object?>>();
    }

    private static Action<byte[], object?> Setter(PropertyInfo property)
    {
        var method = Emit($"set_{property.Name}", typeof(void), [typeof(byte[]), typeof(object)], il =>
        {
            LoadStorage(il);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(property.PropertyType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, property.PropertyType);
            il.Emit(OpCodes.Call, property.SetMethod!);
            il.Emit(OpCodes.Ret);
        });

        return method.CreateDelegate<Action<byte[], object?>>();
    }

    private static Action<byte[], object> Filler(PropertyInfo property, Type element)
    {
        var method = Emit($"fill_{property.Name}", typeof(void), [typeof(byte[]), typeof(object)], il =>
        {
            var span = il.DeclareLocal(property.PropertyType);
            LoadStorage(il);
            il.Emit(OpCodes.Call, property.GetMethod!);
            il.Emit(OpCodes.Stloc, span);
            il.Emit(OpCodes.Ldloca, span);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Unbox_Any, element);
            il.Emit(OpCodes.Call, property.PropertyType.GetMethod(nameof(Span<byte>.Fill))!);
            il.Emit(OpCodes.Ret);
        });

        return method.CreateDelegate<Action<byte[], object>>();
    }

    private static DynamicMethod Emit(string name, Type returnType, Type[] parameters, Action<ILGenerator> body)
    {
        var method = new DynamicMethod(name, returnType, parameters, typeof(GeneratedAccessors).Module, skipVisibility: true);
        body(method.GetILGenerator());
        return method;
    }

    private static void LoadStorage(ILGenerator il)
    {
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ldelema, typeof(byte));
    }

    // ---- integers -----------------------------------------------------------------------------------

    private static bool IsSpan(Type type, out Type element)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Span<>))
        {
            element = type.GetGenericArguments()[0];
            return true;
        }

        element = typeof(void);
        return false;
    }

    private static bool IsInteger(Type type)
        => Type.GetTypeCode(type) is TypeCode.Byte or TypeCode.SByte or TypeCode.Int16 or TypeCode.UInt16
                                     or TypeCode.Int32 or TypeCode.UInt32 or TypeCode.Int64 or TypeCode.UInt64;

    private static (decimal Min, decimal Max) Range(Type type) => Type.GetTypeCode(type) switch
    {
        TypeCode.Byte => (byte.MinValue, byte.MaxValue),
        TypeCode.SByte => (sbyte.MinValue, sbyte.MaxValue),
        TypeCode.UInt16 => (ushort.MinValue, ushort.MaxValue),
        TypeCode.Int16 => (short.MinValue, short.MaxValue),
        TypeCode.UInt32 => (uint.MinValue, uint.MaxValue),
        TypeCode.Int32 => (int.MinValue, int.MaxValue),
        TypeCode.UInt64 => (ulong.MinValue, ulong.MaxValue),
        TypeCode.Int64 => (long.MinValue, long.MaxValue),
        _ => throw new NotSupportedException(type.Name),
    };

    private static object ToEnum(Type enumType, Type underlying, decimal value)
        => Enum.ToObject(enumType, Convert.ChangeType(value, underlying, System.Globalization.CultureInfo.InvariantCulture));

    private static decimal ReadInteger(byte[] bytes, int offset, Type type)
    {
        var span = bytes.AsSpan(offset);
        return Type.GetTypeCode(type) switch
        {
            TypeCode.Byte => span[0],
            TypeCode.SByte => (sbyte)span[0],
            TypeCode.UInt16 => BitConverter.ToUInt16(span),
            TypeCode.Int16 => BitConverter.ToInt16(span),
            TypeCode.UInt32 => BitConverter.ToUInt32(span),
            TypeCode.Int32 => BitConverter.ToInt32(span),
            TypeCode.UInt64 => BitConverter.ToUInt64(span),
            TypeCode.Int64 => BitConverter.ToInt64(span),
            _ => throw new NotSupportedException(type.Name),
        };
    }

    private static void WriteInteger(byte[] bytes, int offset, Type type, decimal value)
    {
        var span = bytes.AsSpan(offset);
        bool ok = Type.GetTypeCode(type) switch
        {
            TypeCode.Byte => Set(span, (byte)value),
            TypeCode.SByte => Set(span, (byte)(sbyte)value),
            TypeCode.UInt16 => BitConverter.TryWriteBytes(span, (ushort)value),
            TypeCode.Int16 => BitConverter.TryWriteBytes(span, (short)value),
            TypeCode.UInt32 => BitConverter.TryWriteBytes(span, (uint)value),
            TypeCode.Int32 => BitConverter.TryWriteBytes(span, (int)value),
            TypeCode.UInt64 => BitConverter.TryWriteBytes(span, (ulong)value),
            TypeCode.Int64 => BitConverter.TryWriteBytes(span, (long)value),
            _ => throw new NotSupportedException(type.Name),
        };

        if (!ok)
        {
            throw new InvalidOperationException($"could not write {value} as {type.Name}");
        }

        static bool Set(Span<byte> s, byte b)
        {
            s[0] = b;
            return true;
        }
    }
}
