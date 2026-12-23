using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace MavLink.Net.TestKit;

/// <summary>A golden-vector file: one dialect XML file's vectors, as pymavlink's mavgen_vectors.py writes them.</summary>
/// <param name="Dialect"> The dialect (XML base name). </param>
/// <param name="XmlFile"> The XML file name the vectors were generated from. </param>
/// <param name="XmlHash"> SHA-256 of that file's LF-normalised text. </param>
/// <param name="Pymavlink"> The pymavlink commit that generated them. </param>
/// <param name="Vectors"> The vectors. </param>
public sealed record VectorFile(string Dialect, string XmlFile, string XmlHash, string Pymavlink, IReadOnlyList<Vector> Vectors);

/// <summary>One golden vector: a message's field values and the exact frame pymavlink encodes them as.</summary>
/// <param name="Name"> The message name. </param>
/// <param name="Id"> The message id. </param>
/// <param name="Case"> zeros, max, random or trailing. </param>
/// <param name="Sys"> Sending system id. </param>
/// <param name="Comp"> Sending component id. </param>
/// <param name="Seq"> Frame sequence number. </param>
/// <param name="Fields"> Field values by MAVLink name (see mavgen_vectors.py for the JSON rules). </param>
/// <param name="Frame"> The frame bytes. </param>
public sealed record Vector(string Name, uint Id, string Case, byte Sys, byte Comp, byte Seq, JsonElement Fields, byte[] Frame)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Name} ({Id}) {Case}";
}

/// <summary>
/// Checks generated C# against the language-neutral golden vectors in <c>tests/vectors</c>.
/// </summary>
/// <remarks>
/// <para>
/// The vectors come from pymavlink's Python implementation (<c>tools/mavgen_vectors.py</c> in the
/// pymavlink fork), which computes CRC_EXTRA, field order and MAVLink 2 truncation independently of the
/// C# generator and of <see cref="MavlinkFrameWriter"/>/<see cref="MavlinkFrameReader"/>. Matching them
/// proves wire compatibility with pymavlink -- and with any other language that matches them too.
/// </para>
/// <para>
/// Each vector is checked both ways: the frame decodes to the listed field values, and the field values
/// encode to exactly the frame. The file's XML hash must match the one the generated code was built from
/// (<c>MavlinkBuildInfo.XmlHashes</c>), so moving the XML pin without regenerating the vectors fails.
/// </para>
/// </remarks>
public static class GoldenVectors
{
    private static readonly string[] Cases = ["zeros", "max", "random", "trailing"];

    // Per-message tests load the same file once per message; parse it once.
    private static readonly ConcurrentDictionary<string, VectorFile> Cache = new(StringComparer.Ordinal);

    /// <summary>Gets the repo's <c>tests/vectors</c> folder.</summary>
    public static string Directory { get; } = Path.Combine(FindRepoRoot(), "tests", "vectors");

    /// <summary>Loads <c>tests/vectors/&lt;dialect&gt;.v2.json</c>, parsing each file once per process.</summary>
    /// <param name="dialect"> The dialect (XML base name), e.g. <c>common</c>. </param>
    /// <returns> The vectors. </returns>
    public static VectorFile Load(string dialect) => Cache.GetOrAdd(dialect, Parse);

    private static VectorFile Parse(string dialect)
    {
        using var stream = File.OpenRead(Path.Combine(Directory, $"{dialect}.v2.json"));
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;

        var vectors = root.GetProperty("vectors").EnumerateArray().Select(v => new Vector(
            v.GetProperty("name").GetString()!,
            v.GetProperty("id").GetUInt32(),
            v.GetProperty("case").GetString()!,
            v.GetProperty("sys").GetByte(),
            v.GetProperty("comp").GetByte(),
            v.GetProperty("seq").GetByte(),
            v.GetProperty("fields").Clone(),
            Convert.FromHexString(v.GetProperty("frame").GetString()!))).ToList();

        return new VectorFile(
            root.GetProperty("dialect").GetString()!,
            root.GetProperty("xmlFile").GetString()!,
            root.GetProperty("xmlHash").GetString()!,
            root.GetProperty("pymavlink").GetString()!,
            vectors);
    }

    /// <summary>
    /// Checks every vector of <paramref name="file"/> against the dialect's generated code. The dialect
    /// must be registered with <see cref="MavlinkRegistry"/> (the reader looks messages up by id).
    /// </summary>
    /// <param name="file"> The vectors. </param>
    /// <returns> Every failure found; empty when everything matches. </returns>
    public static IReadOnlyList<string> Check(VectorFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        var failures = new List<string>();

        foreach (var vector in file.Vectors)
        {
            try
            {
                CheckVector(vector, failures);
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or KeyNotFoundException or TargetInvocationException)
            {
                failures.Add($"{vector}: {ex.GetType().Name}: {ex.InnerException?.Message ?? ex.Message}");
            }
        }

        return failures;
    }

    /// <summary>
    /// Checks one message's vectors: that <paramref name="file"/> has exactly the four cases for it, and that
    /// each matches the generated code. The dialect must be registered, as for <see cref="Check"/>.
    /// </summary>
    /// <param name="file"> The vectors of the message's dialect. </param>
    /// <param name="message"> The message. </param>
    /// <returns> Every failure found; empty when everything matches. </returns>
    public static IReadOnlyList<string> CheckMessage(VectorFile file, MavlinkMessageInfo message)
    {
        ArgumentNullException.ThrowIfNull(file);

        var vectors = file.Vectors.Where(v => v.Id == message.MsgId).ToList();
        var failures = new List<string>();

        if (!vectors.Select(v => v.Case).Order(StringComparer.Ordinal).SequenceEqual(Cases.Order(StringComparer.Ordinal)))
        {
            failures.Add($"{message.Name} ({message.MsgId}): vector cases [{string.Join(", ", vectors.Select(v => v.Case))}], expected [{string.Join(", ", Cases)}]");
        }

        failures.AddRange(Check(file with { Vectors = vectors }));

        return failures;
    }

    /// <summary>
    /// Checks that the vectors were generated from the same XML as the code: the file's xmlHash against
    /// <c>MavlinkBuildInfo.XmlHashes</c> in the assembly that holds the dialect's generated types.
    /// </summary>
    /// <param name="file"> The vectors. </param>
    /// <param name="dialect"> The dialect whose generated code they test. </param>
    /// <returns> A failure message, or null when the hashes match. </returns>
    public static string? CheckXmlHash(VectorFile file, IMavlinkDialect dialect)
    {
        var assembly = dialect.Messages.FirstOrDefault().PayloadType?.Assembly ?? dialect.GetType().Assembly;
        var buildInfo = assembly.GetTypes().FirstOrDefault(t => t.Name == "MavlinkBuildInfo");

        if (buildInfo?.GetField("XmlHashes", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not IReadOnlyDictionary<string, string> hashes)
        {
            return $"{assembly.GetName().Name} has no MavlinkBuildInfo.XmlHashes (not generated by MavLink.Net.CodeGen?)";
        }

        if (!hashes.TryGetValue(file.XmlFile, out var built))
        {
            return $"{assembly.GetName().Name} was not generated from {file.XmlFile}";
        }

        return built == file.XmlHash
            ? null
            : $"{file.XmlFile}: vectors hash {file.XmlHash[..12]}, code built from {built[..12]}. "
              + "The vectors are stale: regenerate the vectors by rebuilding (they regenerate with the code, MavlinkGenerateVectors) and commit them.";
    }

    private static void CheckVector(Vector vector, List<string> failures)
    {
        if (!MavlinkRegistry.TryGet(vector.Id, out var info))
        {
            failures.Add($"{vector}: message id not registered");
            return;
        }

        if (info.Name != vector.Name)
        {
            failures.Add($"{vector}: registered as {info.Name}");
            return;
        }

        var layout = PayloadLayout.Of(info.PayloadType);
        var expected = BuildPayload(vector, layout, info.PayloadLength, failures);
        if (expected is null)
        {
            return;
        }

        // ---- decode: frame -> header + fields ----
        var status = MavlinkFrameReader.TryRead(vector.Frame, null, DateTime.UtcNow, out var frame, out int consumed);
        if (status != MavlinkFrameStatus.Ok)
        {
            failures.Add($"{vector}: frame read as {status} (CRC_EXTRA or length disagree with pymavlink)");
            return;
        }

        if (consumed != vector.Frame.Length || frame.MsgId != vector.Id || frame.SystemId != vector.Sys
            || frame.ComponentId != vector.Comp || frame.Sequence != vector.Seq)
        {
            failures.Add($"{vector}: header did not decode as sent");
        }

        var decoded = new byte[info.PayloadLength];
        frame.CopyPayloadTo(decoded);

        if (!decoded.AsSpan().SequenceEqual(expected))
        {
            int at = decoded.AsSpan().CommonPrefixLength(expected);
            var field = layout.Fields.FirstOrDefault(f => at >= f.Offset && at < f.Offset + f.Size);
            failures.Add($"{vector}: decoded field '{field?.Name}' differs from the vector (byte {at})");
        }

        // ---- encode: fields -> frame, byte for byte ----
        var encoded = PayloadLayout.Encode(info.PayloadType, expected, vector.Sys, vector.Comp, vector.Seq);
        if (!encoded.AsSpan().SequenceEqual(vector.Frame))
        {
            failures.Add($"{vector}: encoded frame differs from pymavlink's "
                         + $"(ours {encoded.Length} bytes, theirs {vector.Frame.Length}; first difference at byte {encoded.AsSpan().CommonPrefixLength(vector.Frame)})");
        }
    }

    // The payload the vector's field values describe, laid out as the generated struct.
    private static byte[]? BuildPayload(Vector vector, PayloadLayout layout, int length, List<string> failures)
    {
        var payload = new byte[length];
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var property in vector.Fields.EnumerateObject())
        {
            seen.Add(property.Name);

            if (layout.Find(property.Name) is not { } field)
            {
                failures.Add($"{vector}: the vector has field '{property.Name}', the struct doesn't");
                return null;
            }

            var span = payload.AsSpan(field.Offset, field.Size);
            var value = property.Value;

            if (field.IsArray && value.ValueKind == JsonValueKind.String)
            {
                // char[N]: hex bytes.
                var bytes = Convert.FromHexString(value.GetString()!);
                if (bytes.Length != field.Size)
                {
                    failures.Add($"{vector}: '{field.Name}' has {bytes.Length} bytes, the struct {field.Size}");
                    return null;
                }

                bytes.CopyTo(span);
            }
            else if (field.IsArray)
            {
                int i = 0;
                foreach (var element in value.EnumerateArray())
                {
                    Write(span.Slice(i++ * field.ElementSize, field.ElementSize), field.ElementType, element);
                }

                if (i != field.Length)
                {
                    failures.Add($"{vector}: '{field.Name}' has {i} elements, the struct {field.Length}");
                    return null;
                }
            }
            else
            {
                Write(span, field.ElementType, value);
            }
        }

        foreach (var missing in layout.Fields.Where(f => !seen.Contains(f.Name)))
        {
            failures.Add($"{vector}: the struct has field '{missing.Name}', the vector doesn't");
            return null;
        }

        return payload;
    }

    private static void Write(Span<byte> destination, Type type, JsonElement value)
    {
        if (type == typeof(float) || type == typeof(double))
        {
            PayloadLayout.WriteElement(destination, type, 0, value.GetDouble());
            return;
        }

        // 64-bit integers are strings in the JSON, so they keep full precision.
        decimal integer = value.ValueKind == JsonValueKind.String
            ? decimal.Parse(value.GetString()!, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)
            : value.GetDecimal();

        PayloadLayout.WriteElement(destination, type, integer, 0);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MavLink.Net.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repo root (MavLink.Net.slnx) not found above " + AppContext.BaseDirectory);
    }
}
