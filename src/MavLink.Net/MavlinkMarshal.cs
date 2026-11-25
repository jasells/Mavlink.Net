using System.Reflection;

namespace MavLink.Net;

/// <summary>
/// Marshalling for payload structs that cannot be blitted: the ones with fixed-size array fields.
/// </summary>
/// <remarks>
/// <para>
/// Generated payload structs carry arrays as <c>byte[]</c> (or another element type) with
/// <c>[MarshalAs(UnmanagedType.ByValArray, SizeConst = n)]</c>. That makes them managed types, so they
/// go through <see cref="Marshal"/> rather than a reinterpret of the bytes.
/// </para>
/// <para>
/// <see cref="Marshal.StructureToPtr{T}(T, IntPtr, bool)"/> throws on a ByValArray field that is null
/// -- which is what <c>default(T)</c> and every object initializer that skips the array give you -- and
/// silently misbehaves on one of the wrong length. <see cref="ToBytes{T}"/> normalizes each such field
/// to exactly <c>SizeConst</c> elements first, padding with zeros or truncating.
/// </para>
/// <para>
/// Core's own implementation, so it does not depend on the generator's templates.
/// </para>
/// </remarks>
internal static class MavlinkMarshal
{
    /// <summary>
    /// Serializes a payload struct to its full, untruncated wire bytes.
    /// </summary>
    /// <typeparam name="T"> The payload struct. </typeparam>
    /// <param name="payload"> The payload. </param>
    /// <returns> <see cref="Marshal.SizeOf{T}()"/> bytes. </returns>
    public static byte[] ToBytes<T>(in T payload)
        where T : struct
    {
        object boxed = payload;
        ArrayFields<T>.Normalize(boxed);

        byte[] bytes = new byte[Marshal.SizeOf<T>()];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);

        try
        {
            Marshal.StructureToPtr(boxed, handle.AddrOfPinnedObject(), fDeleteOld: false);
        }
        finally
        {
            handle.Free();
        }

        return bytes;
    }

    /// <summary>
    /// Deserializes a payload struct, zero-extending a payload shorter than the struct.
    /// </summary>
    /// <typeparam name="T"> The payload struct. </typeparam>
    /// <param name="payload"> The payload bytes, possibly MAVLink 2-truncated. </param>
    /// <returns> The payload. </returns>
    public static T FromBytes<T>(ReadOnlySpan<byte> payload)
        where T : struct
    {
        int size = Marshal.SizeOf<T>();

        // Anything the sender truncated stays zero, which is the MAVLink 2 rule.
        byte[] buffer = new byte[Math.Max(size, payload.Length)];
        payload.CopyTo(buffer);

        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);

        try
        {
            return Marshal.PtrToStructure<T>(handle.AddrOfPinnedObject());
        }
        finally
        {
            handle.Free();
        }
    }

    /// <summary>The ByValArray fields of one struct type, found once.</summary>
    private static class ArrayFields<T>
    {
        private static readonly (FieldInfo Field, int Size)[] Fields =
        [
            .. typeof(T).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(f => f.FieldType.IsArray)
                .Select(f => (Field: f, Attribute: f.GetCustomAttribute<MarshalAsAttribute>()))
                .Where(x => x.Attribute is { Value: UnmanagedType.ByValArray })
                .Select(x => (x.Field, x.Attribute!.SizeConst)),
        ];

        /// <summary>Resizes every ByValArray field of a boxed <typeparamref name="T"/> to its SizeConst.</summary>
        /// <param name="boxed"> The boxed struct, modified in place. </param>
        public static void Normalize(object boxed)
        {
            foreach (var (field, size) in Fields)
            {
                var current = (Array?)field.GetValue(boxed);

                if (current is not null && current.Length == size)
                {
                    continue;
                }

                var resized = Array.CreateInstance(field.FieldType.GetElementType()!, size);

                if (current is not null)
                {
                    Array.Copy(current, resized, Math.Min(current.Length, size));
                }

                field.SetValue(boxed, resized);
            }
        }
    }
}
