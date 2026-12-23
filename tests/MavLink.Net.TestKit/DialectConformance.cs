using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MavLink.Net.TestKit;

/// <summary>
/// Structural checks and a write/read round trip for every message of a generated dialect.
/// </summary>
/// <remarks>
/// <para>
/// Registry- and reflection-driven, so any <see cref="IMavlinkDialect"/> -- the built-ins, an
/// autopilot library's, a custom firmware's -- is covered without naming its messages. Use it from a
/// test as <c>DialectConformance.Check(MyDialect.Instance).ShouldBeEmpty()</c>; every failure is listed.
/// For one test result per message, use <see cref="CheckMessage(IMavlinkDialect, MavlinkMessageInfo)"/> with
/// <see cref="DialectMessages.Rows"/>, plus <see cref="CheckCommands(IMavlinkDialect)"/>.
/// </para>
/// <para>
/// What it proves is internal consistency: the struct, its metadata and the frame writer/reader agree.
/// Agreement with other implementations (CRC_EXTRA, field order, truncation) is the golden vectors'
/// job -- see <see cref="GoldenVectors"/>.
/// </para>
/// </remarks>
public static class DialectConformance
{
    /// <summary>
    /// Checks every message and command of <paramref name="dialect"/>. Registers the dialect in
    /// <see cref="MavlinkRegistry"/> (keeping existing entries) so frames can be read back.
    /// </summary>
    /// <param name="dialect"> The dialect. </param>
    /// <returns> Every failure found; empty when the dialect conforms. </returns>
    public static IReadOnlyList<string> Check(IMavlinkDialect dialect)
    {
        ArgumentNullException.ThrowIfNull(dialect);

        MavlinkRegistry.RegisterDialect(dialect, MavlinkConflictPolicy.KeepExisting);

        var failures = new List<string>();

        foreach (var message in dialect.Messages)
        {
            CheckMessage(dialect, message, failures);
        }

        failures.AddRange(CheckCommands(dialect));

        return failures;
    }

    /// <summary>
    /// Checks one message of <paramref name="dialect"/>. Registers the dialect in
    /// <see cref="MavlinkRegistry"/> (keeping existing entries) so frames can be read back.
    /// </summary>
    /// <param name="dialect"> The dialect. </param>
    /// <param name="message"> The message, one of the dialect's own. </param>
    /// <returns> Every failure found; empty when the message conforms. </returns>
    public static IReadOnlyList<string> CheckMessage(IMavlinkDialect dialect, MavlinkMessageInfo message)
    {
        ArgumentNullException.ThrowIfNull(dialect);

        MavlinkRegistry.RegisterDialect(dialect, MavlinkConflictPolicy.KeepExisting);

        var failures = new List<string>();
        CheckMessage(dialect, message, failures);

        return failures;
    }

    /// <summary>Checks the command list of <paramref name="dialect"/>.</summary>
    /// <param name="dialect"> The dialect. </param>
    /// <returns> Every failure found; empty when the commands conform. </returns>
    public static IReadOnlyList<string> CheckCommands(IMavlinkDialect dialect)
    {
        ArgumentNullException.ThrowIfNull(dialect);

        var failures = new List<string>();

        foreach (var command in dialect.Commands)
        {
            if (command.Dialect != dialect.Name)
            {
                failures.Add($"command {command.Id} {command.Name}: dialect '{command.Dialect}', expected '{dialect.Name}'");
            }
        }

        foreach (var duplicate in dialect.Commands.GroupBy(c => c.Id).Where(g => g.Count() > 1))
        {
            failures.Add($"command id {duplicate.Key} listed {duplicate.Count()} times");
        }

        return failures;
    }

    private static void CheckMessage(IMavlinkDialect dialect, MavlinkMessageInfo message, List<string> failures)
    {
        string where = $"{message.Name} ({message.MsgId})";
        var type = message.PayloadType;

        void Fail(string what) => failures.Add($"{where}: {what}");

        // ---- metadata ----
        if (message.Dialect != dialect.Name)
        {
            Fail($"dialect '{message.Dialect}', expected '{dialect.Name}'");
        }

        if (type.Namespace != dialect.Namespace)
        {
            Fail($"namespace '{type.Namespace}', expected '{dialect.Namespace}'");
        }

        if (message.MinPayloadLength <= 0 || message.MinPayloadLength > message.PayloadLength || message.PayloadLength > MavlinkMessageFrame.MaxPayloadLength)
        {
            Fail($"lengths min {message.MinPayloadLength}, full {message.PayloadLength}");
        }

        if (type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IMavlinkMessage<>)))
        {
            var self = (MavlinkMessageInfo)typeof(MavlinkMessageInfo).GetMethod(nameof(MavlinkMessageInfo.Of))!
                .MakeGenericMethod(type).Invoke(null, [message.Dialect])!;

            if (!self.IsSameMessageAs(message))
            {
                Fail("the struct's static IMavlinkMessage members disagree with the registered metadata");
            }
        }

        // ---- layout ----
        bool managed = (bool)typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.IsReferenceOrContainsReferences))!
            .MakeGenericMethod(type).Invoke(null, null)!;

        if (managed)
        {
            Fail("contains references; payload structs must be unmanaged");
            return;
        }

        int size = Marshal.SizeOf(type);
        if (size != message.PayloadLength)
        {
            Fail($"struct is {size} bytes, payload is {message.PayloadLength}");
            return;
        }

        var layout = PayloadLayout.Of(type);
        int expectedOffset = 0;
        int previousElementSize = int.MaxValue;

        foreach (var field in layout.Fields)
        {
            if (field.Offset != expectedOffset)
            {
                Fail($"field {field.Name} at offset {field.Offset}, expected {expectedOffset} (gap or overlap)");
                return;
            }

            // MAVLink 2 wire order: base fields sorted by element size, largest first, then extensions
            // in declaration order (they start at MinPayloadLength).
            if (field.Offset < message.MinPayloadLength)
            {
                if (field.ElementSize > previousElementSize)
                {
                    Fail($"base field {field.Name} ({field.ElementSize}-byte elements) follows a smaller one: not in wire order");
                }

                previousElementSize = field.ElementSize;
            }

            expectedOffset += field.Size;
        }

        if (expectedOffset != message.PayloadLength)
        {
            Fail($"fields total {expectedOffset} bytes, payload is {message.PayloadLength}");
            return;
        }

        if (message.MinPayloadLength < message.PayloadLength && layout.Fields.All(f => f.Offset != message.MinPayloadLength))
        {
            Fail($"no field starts at the extensions boundary ({message.MinPayloadLength})");
        }

        // ---- round trip: full, then with the trailing half zero (MAVLink 2 truncation) ----
        RoundTrip(message, Pattern(message, zeroFrom: message.PayloadLength), Fail);
        RoundTrip(message, Pattern(message, zeroFrom: message.PayloadLength / 2), Fail);
    }

    // Deterministic, varying per message and offset; non-zero up to zeroFrom.
    private static byte[] Pattern(MavlinkMessageInfo message, int zeroFrom)
    {
        var bytes = new byte[message.PayloadLength];
        for (int i = 0; i < zeroFrom; i++)
        {
            bytes[i] = (byte)(((i * 31) + (int)(message.MsgId % 251) + 1) % 255 + 1);
        }

        return bytes;
    }

    private static void RoundTrip(MavlinkMessageInfo message, byte[] payload, Action<string> fail)
    {
        byte[] frame;
        try
        {
            frame = PayloadLayout.Encode(message.PayloadType, payload, sys: 42, comp: 7, seq: 99);
        }
        catch (TargetInvocationException ex)
        {
            fail($"write failed: {ex.InnerException?.Message}");
            return;
        }

        var status = MavlinkFrameReader.TryRead(frame, null, DateTime.UtcNow, out var decoded, out int consumed);
        if (status != MavlinkFrameStatus.Ok)
        {
            fail($"read back as {status}");
            return;
        }

        int trimmed = payload.Length;
        while (trimmed > 1 && payload[trimmed - 1] == 0)
        {
            trimmed--;
        }

        if (consumed != frame.Length || decoded.MsgId != message.MsgId || decoded.SystemId != 42 || decoded.ComponentId != 7 || decoded.Sequence != 99)
        {
            fail("header did not round-trip");
        }

        if (decoded.WirePayloadLength != trimmed)
        {
            fail($"wire payload {decoded.WirePayloadLength} bytes, expected {trimmed} after trimming trailing zeros");
        }

        var back = new byte[message.PayloadLength];
        decoded.CopyPayloadTo(back);

        if (!back.AsSpan().SequenceEqual(payload))
        {
            int at = back.AsSpan().CommonPrefixLength(payload);
            fail($"payload differs at byte {at} after the round trip");
        }
    }
}
