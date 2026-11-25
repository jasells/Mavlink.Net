namespace MavLink.Net;

/// <summary>
/// The units of a generated message field, from the XML <c>units</c> attribute (e.g. <c>[m/s]</c>).
/// </summary>
/// <remarks>
/// Prefixed with <c>Mavlink</c> so it never clashes with another library's <c>UnitsAttribute</c>.
/// </remarks>
/// <param name="unit"> The unit text; empty when the XML gives none. </param>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class MavlinkUnitsAttribute(string unit) : Attribute
{
    /// <summary>Gets the unit text.</summary>
    public string Unit { get; } = unit;
}

/// <summary>
/// The one-line description of a generated message, field, enum or enum entry, from the XML.
/// </summary>
/// <remarks>
/// Prefixed with <c>Mavlink</c> so code that also imports <c>System.ComponentModel</c> sees no
/// ambiguity with its <c>DescriptionAttribute</c>.
/// </remarks>
/// <param name="text"> The description. </param>
[AttributeUsage(AttributeTargets.All, Inherited = false)]
public sealed class MavlinkDescriptionAttribute(string text) : Attribute
{
    /// <summary>Gets the description.</summary>
    public string Text { get; } = text;
}

/// <summary>
/// Converts MAVLink <c>char[N]</c> fields to and from strings.
/// </summary>
/// <remarks>
/// MAVLink text fields are fixed-length and NUL-padded; a string that fills the field exactly has no
/// terminator. Text is UTF-8, as the spec states for STATUSTEXT; plain ASCII is a subset.
/// </remarks>
public static class MavlinkText
{
    /// <summary>
    /// Decodes a fixed-length text field, stopping at the first NUL if there is one.
    /// </summary>
    /// <param name="field"> The field bytes. </param>
    /// <returns> The text; empty when the field starts with NUL. </returns>
    public static string Decode(ReadOnlySpan<byte> field)
    {
        int end = field.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? field : field[..end]);
    }

    /// <summary>
    /// Encodes text into a fixed-length field, NUL-padding the remainder.
    /// </summary>
    /// <remarks>
    /// Text longer than the field is truncated at a character boundary, so the field never ends in a
    /// partial UTF-8 sequence.
    /// </remarks>
    /// <param name="text"> The text; null is treated as empty. </param>
    /// <param name="field"> The field to fill. </param>
    public static void Encode(string? text, Span<byte> field)
    {
        field.Clear();

        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var encoder = Encoding.UTF8.GetEncoder();
        encoder.Convert(text.AsSpan(), field, flush: true, out _, out _, out _);
    }
}
